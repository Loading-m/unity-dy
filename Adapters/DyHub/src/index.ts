import WebSocket from 'ws';
import crypto from 'node:crypto';

/**
 * 《四境烽火》DyHub (Chrome + CDP) 独立进程适配器
 * - 遵循统一事件协议 v1.0，可独立更新而无需重新编译 Unity 客户端
 * - 具备：90 秒无推送帧检测、断线自动重连、connectionEpoch 递增、分通道健康上报
 * - 连接上游 DyHub 服务 (ws://127.0.0.1:18080/ws) 并转发至本机游戏服务 (ws://127.0.0.1:17888/ws/ingest)
 */

interface UnifiedEvent {
  schemaVersion: '1.0';
  adapterId: string;
  connectionEpoch: number;
  sequence: number;
  platform: 'douyin' | 'kuaishou' | 'weixin_channels' | 'mock' | 'replay';
  roomId: string;
  eventId: string;
  type: 'comment' | 'gift' | 'like' | 'member_join' | 'follow' | 'room_status' | 'heartbeat';
  timestamp: number;
  user?: {
    id: string;
    secUid?: string;
    nickname: string;
    avatar?: string;
    payLevel?: number;
    clientDevice?: 'mobile' | 'desktop' | 'unknown';
  };
  content?: string;
  likeCount?: number;
  gift?: {
    giftId?: string;
    giftName: string;
    repeatCount: number;
    comboCount: number;
    groupCount: number;
    combo: boolean;
    sendType: number;
    groupId: string;
    repeatEnd: boolean;
    diamondValue?: number;
  };
  health?: {
    adapterId: string;
    connected: boolean;
    loggedIn: boolean;
    commentChannelOk: boolean;
    likeChannelOk: boolean;
    giftChannelOk: boolean;
    roomId: string;
    lastFrameAtMs: number;
    eventsReceived: number;
    eventsDropped: number;
    connectionEpoch: number;
    message: string;
  };
}

const DYHUB_WS_URL = process.env.DYHUB_WS_URL ?? 'ws://127.0.0.1:18080/ws';
const SERVER_INGEST_WS = process.env.FENGHUO_INGEST_WS ?? 'ws://127.0.0.1:17888/ws/ingest';
const ROOM_ID = process.env.FENGHUO_ROOM_ID?.trim() ?? '';
const NO_FRAME_TIMEOUT_MS = Number(process.env.DYHUB_NO_FRAME_TIMEOUT_MS ?? 90_000);

let connectionEpoch = Number(process.env.FENGHUO_EPOCH ?? 1);
let sequence = 0;
let eventsReceived = 0;
let eventsDropped = 0;
let lastFrameAtMs = 0;
let lastTrafficAtMs = 0;
let upstreamConnected = false;
let loggedIn: boolean | undefined;
let commentChannelOk = false;
let likeChannelOk = false;
let giftChannelOk = false;
let giftsEnabled = true;
let phase = '等待直播互动';

function resetEvidence(): void {
  loggedIn = undefined;
  commentChannelOk = likeChannelOk = giftChannelOk = false;
  giftsEnabled = true;
  lastFrameAtMs = 0;
  phase = '等待直播互动';
}

function receiveStatus(data: Record<string, unknown>): void {
  const statuses: Record<string, string> = {
    connecting: '直播间连接中', closed: '直播间已停止', stopped: '直播间已停止', error: '直播间异常',
    'waiting-socket': '等待直播间连接', 'waiting-push': '等待直播推送', quiet: '直播推送中断'
  };
  const reason = statuses[String(data.phase)] ?? statuses[String(data.status)];
  if (reason) {
    resetEvidence();
    phase = reason;
  } else {
    if (typeof data.loggedIn === 'boolean') {
      loggedIn = data.loggedIn;
      if (!loggedIn) giftChannelOk = false;
    }
    phase = lastFrameAtMs ? '收到直播互动' : data.phase === 'receiving' ? '收到推送，等待互动' : '等待直播互动';
  }
  if (typeof data.giftsEnabled === 'boolean') giftsEnabled = data.giftsEnabled;
  if (!giftsEnabled || data.giftChannelOk === false) giftChannelOk = false;
}

let serverWs: WebSocket | null = null;
let upstreamWs: WebSocket | null = null;

let monitoring: NodeJS.Timeout | undefined;
let retryServer: NodeJS.Timeout | undefined;
let retryUpstream: NodeJS.Timeout | undefined;
let stopped = false;

// Never log an address or the exception thrown by an untrusted frame. Both
// can contain private data. The regular desktop launch needs no converter.
function validEndpoint(raw: string, ingest: boolean): boolean {
  try {
    const url = new URL(raw);
    if (url.protocol !== 'ws:' || !['127.0.0.1', '[::1]', 'localhost'].includes(url.hostname) ||
        url.port === '0' || url.username || url.password || url.hash || raw.includes('#')) return false;
    return ingest ? url.pathname === '/ws/ingest' && !url.search
      : ['/ws', '/'].includes(url.pathname) && (!url.search || url.search === '?roomId=' + ROOM_ID);
  } catch {
    return false;
  }
}

function stopUpstream(): void {
  clearTimeout(retryUpstream);
  const socket = upstreamWs;
  upstreamWs = null;
  upstreamConnected = false;
  resetEvidence();
  if (socket) {
    connectionEpoch++;
    socket.terminate();
  }
}

function stopAdapter(): void {
  stopped = true;
  clearInterval(monitoring);
  clearTimeout(retryServer);
  stopUpstream();
  const server = serverWs;
  serverWs = null;
  server?.terminate();
}

function connectServer(): void {
  if (stopped || serverWs) return;
  const socket = new WebSocket(SERVER_INGEST_WS, {
    handshakeTimeout: 8_000, headers: { 'X-Fenghuo-Room': ROOM_ID }
  });
  serverWs = socket;
  socket.on('open', () => {
    if (serverWs !== socket) return;
    sendHeartbeat();
    // No upstream connection until the service accepts this room.
    connectDyHub();
  });
  socket.on('unexpected-response', (_request, response) => {
    const status = response.statusCode ?? 0;
    if (serverWs === socket && status >= 300 && status < 500 && status !== 408 && status !== 429) {
      console.warn('[DyHubAdapter] 本机服务未准入当前房间，已停止重试。');
      stopAdapter();
    } else {
      socket.terminate();
    }
    response.destroy();
  });
  socket.on('close', code => {
    if (serverWs !== socket) return;
    serverWs = null;
    stopUpstream();
    if (code === 1000 || code === 1008) { stopAdapter(); return; }
    retryServer = setTimeout(connectServer, 3000);
  });
  socket.on('error', () => {
    if (serverWs === socket) console.warn('[DyHubAdapter] 本机服务连接中断。');
  });
}

function sendToServer(ev: UnifiedEvent): void {
  if (serverWs && serverWs.readyState === WebSocket.OPEN) {
    serverWs.send(JSON.stringify(ev));
  } else {
    eventsDropped++;
  }
}

function sendHeartbeat(message = '等待 DyHub 上游连接'): void {
  if (upstreamConnected) {
    const login = loggedIn === undefined ? '登录未确认' : loggedIn ? '上游已确认登录' : '上游未登录';
    const gift = !giftsEnabled ? '礼物已关闭' : giftChannelOk ? '已收到礼物' : '礼物待验证';
    message = ['采集器已连接', phase, login, gift].join(' · ');
  }
  sendToServer({
    schemaVersion: '1.0',
    adapterId: 'dyhub',
    connectionEpoch,
    sequence: ++sequence,
    platform: 'douyin',
    roomId: ROOM_ID,
    eventId: `hb_${Date.now()}_${crypto.randomBytes(3).toString('hex')}`,
    type: 'heartbeat',
    timestamp: Date.now(),
    health: {
      adapterId: 'dyhub',
      connected: upstreamConnected,
      loggedIn: upstreamConnected && loggedIn === true,
      commentChannelOk: upstreamConnected && commentChannelOk,
      likeChannelOk: upstreamConnected && likeChannelOk,
      giftChannelOk: upstreamConnected && giftChannelOk,
      roomId: ROOM_ID,
      lastFrameAtMs,
      eventsReceived,
      eventsDropped,
      connectionEpoch,
      message
    }
  });
}

// Never round a Douyin UID through a JS number.
function exactId(value: unknown): string | undefined {
  if (value == null) return undefined;
  if (typeof value === 'string' || Number.isSafeInteger(value)) return String(value);
  return '';
}

export function translateDyHubMessage(raw: Record<string, any>): UnifiedEvent | null {
  if (!raw || typeof raw !== 'object') return null;

  const rawType = String(raw.type ?? '');
  const typeMap: Record<string, UnifiedEvent['type']> = {
    chat: 'comment',
    comment: 'comment',
    gift: 'gift',
    like: 'like',
    member: 'member_join',
    member_join: 'member_join',
    follow: 'follow'
  };
  if (!Object.hasOwn(typeMap, rawType) || !String(raw.user?.id ?? '').trim()) return null;
  const mappedType = typeMap[rawType];
  // An explicit numeric room must come from the source. Do not certify a
  // missing room by pasting the operator's selection onto an interaction.
  if (/^[0-9]+$/.test(ROOM_ID) && exactId(raw.roomId) !== ROOM_ID) return null;

  const u = raw.user ?? {};
  const d = raw.data ?? {};
  const ts = raw.ts ?? raw.timestamp;
  if (!exactId(u.id)) return null;

  const ev: UnifiedEvent = {
    schemaVersion: '1.0',
    adapterId: 'dyhub',
    connectionEpoch,
    sequence: ++sequence,
    platform: raw.platform ?? 'douyin',
    roomId: exactId(raw.roomId) ?? ROOM_ID,
    eventId: String(raw.id ?? `dyhub_${Date.now()}_${sequence}`),
    type: mappedType,
    timestamp: Number.isSafeInteger(ts) && ts > 0 ? ts : Date.now(),
    user: u.id
      ? {
          id: String(u.id),
          secUid: u.secUid ? String(u.secUid) : undefined,
          nickname: String(u.nickname ?? '抖音观众'),
          avatar: u.avatar ? String(u.avatar) : undefined,
          payLevel: Number(u.payLevel ?? 0),
          clientDevice: u.clientDevice ?? 'unknown'
        }
      : undefined
  };

  if (mappedType === 'comment') {
    ev.content = String(d.content ?? '');
  } else if (mappedType === 'like') {
    ev.likeCount = Number(d.count ?? d.likeCount ?? 1);
  } else if (mappedType === 'gift') {
    const repeat = d.repeatCount ?? 0;
    const combo = d.comboCount ?? 0;
    const groupCount = d.groupCount ?? 1;
    const diamonds = d.diamondCount ?? d.diamondValue ?? 0;
    const sendType = d.sendType ?? 0;
    if (![repeat, combo, groupCount, diamonds, sendType].every(n =>
      Number.isInteger(n) && n >= 0 && n <= 2147483647)) return null;
    const groupId = String(d.groupId ?? '').trim();
    const hasGroup = groupId !== '' && groupId !== '0';
    const repeatEnd = d.repeatEnd === true;
    if (!hasGroup && (repeat > 1 || combo > 1 || repeatEnd)) return null;
    ev.gift = {
      giftId: d.giftId ? String(d.giftId) : undefined,
      giftName: String(d.giftName ?? ''),
      repeatCount: repeat || combo || 1,
      comboCount: combo,
      groupCount: groupCount || 1,
      combo: d.combo === true,
      sendType,
      groupId: hasGroup ? groupId : '',
      repeatEnd,
      diamondValue: diamonds
    };
  }

  if (!ev.user || ev.platform !== 'douyin' ||
      (mappedType === 'comment' && !ev.content?.trim()) ||
      (mappedType === 'like' && !(ev.likeCount! > 0)) ||
      (mappedType === 'gift' && (!ev.gift?.giftName.trim() || !(ev.gift.repeatCount > 0)))) return null;
  return ev;
}

function connectDyHub(): void {
  if (stopped || serverWs?.readyState !== WebSocket.OPEN || upstreamWs) return;
  const socket = new WebSocket(DYHUB_WS_URL, {
    handshakeTimeout: 8_000, headers: { 'X-Fenghuo-Room-Status': '1' }
  });
  upstreamWs = socket;
  socket.on('open', () => {
    if (upstreamWs !== socket) return;
    resetEvidence();
    eventsReceived = 0;
    upstreamConnected = true;
    lastTrafficAtMs = Date.now();
    console.log(`[DyHubAdapter] Upstream DyHub connected (epoch=${connectionEpoch})`);
    sendHeartbeat();
  });

  socket.on('message', (buf) => {
    if (upstreamWs !== socket || !upstreamConnected || serverWs?.readyState !== WebSocket.OPEN) return;
    try {
      const parsed = JSON.parse(buf.toString('utf8'));
      if (exactId(parsed?.roomId) !== ROOM_ID || (parsed.platform != null && parsed.platform !== 'douyin')) return;
      lastTrafficAtMs = Date.now();
      if (parsed?.type === 'roomStatus' || parsed?.type === 'room_status') {
        receiveStatus(parsed.data ?? {});
        sendHeartbeat();
        return;
      }
      const unified = translateDyHubMessage(parsed);
      if (unified && (unified.type !== 'gift' || giftsEnabled)) {
        const first = !lastFrameAtMs || (unified.type === 'gift' && !giftChannelOk)
          || (unified.type === 'comment' && !commentChannelOk) || (unified.type === 'like' && !likeChannelOk);
        commentChannelOk ||= unified.type === 'comment';
        likeChannelOk ||= unified.type === 'like';
        giftChannelOk ||= unified.type === 'gift';
        lastFrameAtMs = lastTrafficAtMs;
        phase = '收到直播互动';
        eventsReceived++;
        sendToServer(unified);
        if (first) sendHeartbeat();
      }
    } catch {
      eventsDropped++;
      console.warn('[DyHubAdapter] 已忽略无法解析的帧。');
    }
  });

  socket.on('close', () => {
    if (upstreamWs !== socket) return;
    upstreamWs = null;
    upstreamConnected = false;
    resetEvidence();
    connectionEpoch++;
    sendHeartbeat('DyHub 连接断开，正在自动重连');
    retryUpstream = setTimeout(connectDyHub, 3000);
  });
  socket.on('error', () => {
    if (upstreamWs !== socket) return;
    upstreamConnected = false;
    console.warn('[DyHubAdapter] 本机采集器连接中断。');
  });
}

function checkUpstream(): void {
  if (serverWs?.readyState !== WebSocket.OPEN) return;
  const silentMs = Date.now() - lastTrafficAtMs;
  if (upstreamConnected && silentMs > NO_FRAME_TIMEOUT_MS) {
    console.warn(`[DyHubAdapter] No frames received for ${Math.round(silentMs / 1000)}s (>90s threshold). Triggering reconnect.`);
    upstreamConnected = false;
    resetEvidence();
    sendHeartbeat('上游长时间无数据，正在重新连接');
    upstreamWs?.terminate();
  } else {
    sendHeartbeat();
  }
}

// Importing the translator for isolated checks must not open either socket.
if (import.meta.main) {
  if (!/^[1-9][0-9]{0,19}$/.test(ROOM_ID) || BigInt(ROOM_ID) > 18_446_744_073_709_551_615n ||
      !Number.isSafeInteger(connectionEpoch) || connectionEpoch < 1 ||
      !Number.isFinite(NO_FRAME_TIMEOUT_MS) || NO_FRAME_TIMEOUT_MS <= 0 ||
      !validEndpoint(SERVER_INGEST_WS, true) || !validEndpoint(DYHUB_WS_URL, false)) {
    console.error('[DyHubAdapter] 需要指定有效房间号及本机连接配置，未开始采集。');
    process.exitCode = 2;
  } else {
    monitoring = setInterval(checkUpstream, 15_000);
    connectServer();
  }
}
