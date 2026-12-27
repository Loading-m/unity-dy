import { readFile } from 'node:fs/promises';
import { homedir } from 'node:os';
import { randomUUID } from 'node:crypto';
import { setTimeout as delay } from 'node:timers/promises';
import WebSocket from '../DyHub/node_modules/ws/wrapper.mjs';
import { observe } from './observe.mjs';
import { MAX_FRAME } from './decode.mjs';

export const isRoom = s => typeof s === 'string' && /^[1-9][0-9]{0,19}$/.test(s);

export function localEndpoint(marker) {
  const [port, path, extra] = marker.trim().split(/\r?\n/);
  if (port !== '9222' || extra !== undefined ||
      !/^\/devtools\/browser\/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(path)) {
    throw new Error('Chrome 未提供有效的 9222 本机调试端点');
  }
  return 'ws://127.0.0.1:9222' + path;
}

// No profile search, /json/list, Target.getTargets or target discovery.
export async function chromeEndpoint() {
  const marker = await readFile(homedir() + '/Library/Application Support/Google/Chrome/DevToolsActivePort', 'utf8')
    .catch(() => { throw new Error('找不到 Chrome 的 DevToolsActivePort，未连接浏览器'); });
  return localEndpoint(marker);
}

// Only command responses from the browser and our own flattened session are consumed.
export async function openCdp(endpoint, signal) {
  signal.throwIfAborted();
  const ws = new WebSocket(endpoint, {
    handshakeTimeout: 60000, perMessageDeflate: false, maxPayload: 8 * 1024 * 1024
  });
  const pending = new Map();
  let seq = 0;
  const terminate = () => ws.terminate();
  ws.on('error', () => {});
  ws.on('close', () => {
    for (const { reject } of pending.values()) reject(new Error('Chrome 调试连接已关闭'));
    pending.clear();
  });
  ws.on('message', raw => {
    let msg;
    try { msg = JSON.parse(raw.toString()); } catch { return; }
    const wait = pending.get(msg.id);
    if (!wait || wait.session !== msg.sessionId) return;
    if (msg.error) wait.reject(new Error('CDP 调用未获允许或已失效 ' + wait.method));
    else wait.resolve(msg.result);
  });
  signal.addEventListener('abort', terminate, { once: true });
  try {
    await new Promise((resolve, reject) => {
      ws.once('open', resolve);
      ws.once('close', () => reject(new Error('无法连接 Chrome，请检查调试会话是否已获授权')));
    });
  } finally {
    signal.removeEventListener('abort', terminate);
  }
  return {
    call(method, params = {}, session, timeout = 5000) {
      if (ws.readyState !== WebSocket.OPEN) return Promise.reject(new Error('Chrome 已断开'));
      const id = ++seq;
      let timer;
      return new Promise((resolve, reject) => {
        timer = setTimeout(() => reject(new Error('CDP 超时 ' + method)), timeout);
        pending.set(id, { method, session, resolve, reject });
        ws.send(JSON.stringify({ id, method, params, sessionId: session }));
      }).finally(() => { clearTimeout(timer); pending.delete(id); });
    },
    close: terminate
  };
}

export async function watchRoom(cdp, { room, internalRoom = '' }, signal, onBatch) {
  if (!isRoom(room) || (internalRoom && !isRoom(internalRoom))) throw new Error('需要明确的测试房间号');
  signal.throwIfAborted();
  const key = JSON.stringify('fh_' + randomUUID());
  const { targetId } = await cdp.call('Target.createTarget', { url: 'about:blank', background: false });
  if (!targetId) throw new Error('无法创建专用观看页');
  signal.throwIfAborted();
  const { sessionId } = await cdp.call('Target.attachToTarget', { targetId, flatten: true });
  if (!sessionId) throw new Error('无法附加到专用观看页');
  const call = (method, params, timeout) => cdp.call(method, params, sessionId, timeout);
  const poll = stop => call('Runtime.evaluate', {
    expression: 'globalThis[' + key + ']?.(' + stop + ')',
    returnByValue: true, silent: true
  }, stop ? 1000 : 5000);
  let script;
  try {
    signal.throwIfAborted();
    // Chromium only runs new-document scripts after Page is enabled on
    // this target. Keep Network and browser-wide target discovery off.
    await call('Page.enable');
    signal.throwIfAborted();
    const source = '(' + observe.toString() + ')(' +
      [JSON.stringify(room), JSON.stringify(internalRoom), key, MAX_FRAME].join(',') + ')';
    script = await call('Page.addScriptToEvaluateOnNewDocument', { source });
    signal.throwIfAborted();
    const nav = await call('Page.navigate', { url: 'https://live.douyin.com/' + room }, 20000);
    if (nav.errorText || nav.isDownload) throw new Error('无法进入指定观看页');
    const deadline = Date.now() + 15000;
    let started = false, pinned = internalRoom;
    while (!signal.aborted) {
      const { result, exceptionDetails } = await poll(false);
      const batch = result?.value;
      if (!batch || exceptionDetails) {
        if (started || Date.now() > deadline) throw new Error('观看页已离开指定房间或未就绪，采集已停止');
      } else {
        if (!Array.isArray(batch.frames) || batch.frames.length > 128 ||
            ![batch.active, batch.refused, batch.dropped].every(n => Number.isSafeInteger(n) && n >= 0) ||
            (batch.pinned !== '' && !isRoom(batch.pinned)) ||
            (pinned && batch.pinned !== pinned) || ((batch.frames.length || batch.active) && !batch.pinned)) {
          throw new Error('房间标识变化或数据不合法，采集已停止');
        }
        if (!started) {
          // Never install the observer in a subsequent document.
          await call('Page.removeScriptToEvaluateOnNewDocument', { identifier: script.identifier });
          script = null;
          started = true;
        }
        pinned = batch.pinned;
        if (!signal.aborted) onBatch(batch);
      }
      await delay(250, undefined, { signal });
    }
  } finally {
    if (script) await call('Page.removeScriptToEvaluateOnNewDocument', { identifier: script.identifier }, 1000).catch(() => {});
    await poll(true).catch(() => {});
    await cdp.call('Target.detachFromTarget', { sessionId }, undefined, 1000).catch(() => {});
  }
}
