import { defineStore } from 'pinia';
import { computed, ref, shallowRef } from 'vue';
import { parseBattleJson, periodKey, battleText } from '../match';

export const API_BASE = import.meta.env.VITE_API_BASE ?? '';

const fieldNations = ['Qi', 'Chu', 'Yan', 'Zhao'] as const;
const fieldTtlMs = 2500;
export interface FieldReport {
  battleId: string;
  roundNumber: number;
  nations: Record<string, { alive: number; attackPercent: number; morale?: number }>;
}

export const useFenghuoStore = defineStore('fenghuo', () => {
  const wsConnected = ref(false);
  const snapshot = ref<any>(null);
  // Unity's on-field roster is display-only and expires independently of admin state.
  const fieldReport = shallowRef<FieldReport | null>(null);
  let fieldTimer: number | undefined;
  let lastFieldAt = 0;
  function clearField() {
    window.clearTimeout(fieldTimer);
    fieldTimer = undefined;
    fieldReport.value = null;
    lastFieldAt = 0;
  }
  let rosterRead=0, backupRead=0, fullRead=0;
  function setSnapshot(next:any, refreshScope=true) {
    const prev=snapshot.value;
    const changed=!!prev && periodKey(next)!==periodKey(prev);
    const moved=prev?.battleId!==next?.battleId;
    if(changed || moved) {
      clearField();
      ++rosterRead;
      players.value=[];
    }
    if(changed){
      ++adapterRequest;
      adapterList.value=null;
      ++backupRead;
      backups.value=[];
    }
    // Keep the same authoritative snapshot for both scope and leaderboard.
    // Do not retain an older table if the source or calendar month changed.
    snapshot.value=next;
    if(refreshScope && prev && (changed || moved) && wsConnected.value){
      refreshScoped().catch(()=>{ /* A tab change or reconnect will retry. */ });
    }else if(refreshScope && wsConnected.value && adapterList.value &&
      ((next?.adapterHealth?.connectionEpoch>adapterList.value.connectionEpoch &&
        next.adapterHealth.connectionEpoch!==prev?.adapterHealth?.connectionEpoch) ||
        (typeof next?.connectionRequested==='boolean' && next.connectionRequested!==prev?.connectionRequested &&
         next.connectionRequested!==adapterList.value.connectionRequested))){
      // Another desk stopped or switched rooms. Refresh connectionRequested
      // before allowing any action on that room or its previous lock.
      refreshAdapters().catch(()=>{ /* Stale source stays guarded until refetched. */ });
    }
  }
  function receiveField(report: FieldReport | null, timestamp: number) {
    if (!wsConnected.value || !Number.isSafeInteger(timestamp) || timestamp < lastFieldAt) return;
    if (report === null) { clearField(); return; }
    const remaining = timestamp + fieldTtlMs - Date.now();
    if (remaining <= 0 || remaining > fieldTtlMs + 500 || !report?.battleId ||
        report.battleId !== snapshot.value?.battleId || report.roundNumber !== snapshot.value?.roundNumber ||
        !report.nations || Object.keys(report.nations).length !== fieldNations.length) return;
    let legacy: FieldReport['nations'] | undefined;
    for (const id of fieldNations) {
      const stat = report.nations[id];
      if (!stat || !Number.isInteger(stat.alive) || stat.alive < 0 || stat.alive > 2048 ||
          !Number.isFinite(stat.attackPercent) || stat.attackPercent < 0 || stat.attackPercent > 25 ||
          (stat.morale !== undefined && (!Number.isFinite(stat.morale) || stat.morale < 0 || stat.morale > 100))) return;
      // Older games sent only the count and attack percentage. Lock the closest
      // available morale at receipt so later snapshots cannot change half the pair.
      if (stat.morale === undefined && Array.isArray(snapshot.value?.nations)) {
        const morale = snapshot.value.nations.find((n: any) => n?.id === id)?.morale;
        if (Number.isFinite(morale)) {
          legacy ??= { ...report.nations };
          legacy[id] = { ...stat, morale };
        }
      }
    }
    window.clearTimeout(fieldTimer);
    fieldReport.value = legacy ? { ...report, nations: legacy } : report;
    lastFieldAt = timestamp;
    fieldTimer = window.setTimeout(clearField, Math.min(remaining, fieldTtlMs));
  }
  const config = ref<any>(null);
  const giftRules = ref<any[]>([]);
  const players = ref<any[]>([]);
  const adapterList = ref<any>(null);
  // Provider metadata comes from HTTP. Live status follows the admin socket.
  const adapters = computed(() => {
    const list = adapterList.value;
    if (!list?.providers) return list;
    const health = snapshot.value?.adapterHealth;
    return { ...list, providers: list.providers.map((provider: any) => {
      if (provider.adapterId !== 'dyhub') return provider;
      if (!wsConnected.value) {
        return { ...provider, health: { connected: false, message: '中控连接已断开，采集状态待确认' } };
      }
      if (health?.adapterId !== provider.adapterId || health.connectionEpoch < list.connectionEpoch) return provider;
      return { ...provider, health };
    }) };
  });
  const backups = ref<string[]>([]);
  let ws: WebSocket | null = null;
  let stopped=false;
  let reconnectTimer: number | null = null;

  async function api(path: string, options?: RequestInit) {
    const res = await fetch(`${API_BASE}${path}`, {
      ...options, cache:'no-store',
      headers: { 'Content-Type': 'application/json', ...(options?.headers ?? {}) }
    });
    if (!res.ok) {
      const txt = await res.text();
      let reason = '';
      try { reason = JSON.parse(txt)?.message || ''; } catch { /* Empty or HTML response */ }
      const readable=!!battleText(reason) && /[一-龥]/.test(reason) && reason.length<=130 && !/https?:|[{}<>]|[a-zA-Z_]{5,}/.test(reason);
      throw new Error(readable?reason:'未完成操作，请刷新页面并核对当前战局。');
    }
    return path==='/api/state' ? parseBattleJson(await res.text()) : res.json();
  }

  function disconnect() {
    stopped=true;
    clearField();++fullRead;++rosterRead;++backupRead;++adapterRequest;
    if(reconnectTimer!==null)window.clearTimeout(reconnectTimer);
    reconnectTimer=null;
    if(ws){ws.onclose=null;ws.close();ws=null;}
    wsConnected.value=false;
  }

  function connectWs() {
    stopped=false;
    if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) return;
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    const wsUrl = API_BASE
      ? API_BASE.replace(/^http/, 'ws') + '/ws/admin'
      : `${proto}//${location.host}/ws/admin`;

    clearField();
    const socket = new WebSocket(wsUrl);
    ws = socket;
    ws.onopen=()=>{
      if(socket!==ws || stopped)return;
      wsConnected.value=true;
      reconnectTimer=null;
      refreshAll().catch(()=>{ if(socket===ws)socket.close(); });
    };
    ws.onmessage = (e) => {
      if (socket !== ws) return;
      try {
        const msg = parseBattleJson(e.data);
        if (msg.kind === 'snapshot') {
          setSnapshot(msg.payload);
        } else if (msg.kind === 'field_report') {
          receiveField(msg.payload, msg.timestamp);
        } else if (msg.kind === 'event_log') {
          // The server announces each distinct new label once, including unknown
          // gifts. Read only the selected room, without touching an edited rule.
          if (msg.payload?.newRoomGift || (!adapterList.value?.liveLocked && !adapterList.value?.drillLocked && !readingLock)) {
            readingLock=true;
            refreshAdapters().catch(()=>{ /* Refetch on the next focus/reconnect. */ }).finally(()=>{readingLock=false;});
          }
        }
      } catch {
        // ignore
      }
    };
    ws.onclose = () => {
      if (socket !== ws) return;
      clearField();
      wsConnected.value = false;
      if(stopped)return;
      ++adapterRequest;++rosterRead;++backupRead;++fullRead;adapterList.value=null;
      if (reconnectTimer) window.clearTimeout(reconnectTimer);
      reconnectTimer = window.setTimeout(connectWs, 2500);
    };
  }

  // Switching capture must not overwrite unsaved match or gift-rule edits.
  let adapterRequest=0, readingLock=false;
  async function refreshAdapters(){
    const request=++adapterRequest;
    const data=await api('/api/adapters');
    if(request===adapterRequest&&!stopped)adapterList.value=data;
  }
  async function refreshPlayers(){
    const t=++rosterRead;
    const list=await api('/api/players');
    if(t===rosterRead && !stopped)players.value=Array.isArray(list)?list:[];
  }
  async function refreshBackups(){
    const t=++backupRead;
    const list=await api('/api/data/backups');
    if(t===backupRead && !stopped)backups.value=Array.isArray(list)?list:[];
  }
  async function refreshScoped(){
    await Promise.all([refreshPlayers(),refreshBackups(),refreshAdapters()]);
  }
  async function refreshAll(){
    const request=++fullRead;
    const prev=snapshot.value;
    const [st,cfg,rules]=await Promise.all([api('/api/state'),api('/api/config'),api('/api/gift-rules')]);
    if(request!==fullRead || stopped)return;
    if(snapshot.value===prev)setSnapshot(st,false);
    config.value=cfg;
    giftRules.value=rules;
    await refreshScoped();
  }
  return {wsConnected,snapshot,fieldReport,config,giftRules,players,adapters,backups,api,
    connectWs,disconnect,refreshPlayers,refreshBackups,refreshAdapters,refreshAll};
});
