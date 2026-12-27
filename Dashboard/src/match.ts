export const defaultMatch = { mode: 'DuelSiege', duelAttacker: 'Qi', duelDefender: 'Zhao' };
export const nationIds = ['Qi','Chu','Yan','Zhao'];
export const modeLabels: Record<string, string> = {
  DuelSiege: '两国攻城 · 一国攻，一国守',
  DualAlliance: '双盟攻关 · 两国攻，两国守',
  ThreeSiegeOne: '三国围城 · 三国攻，一国守',
  OneSiegeThree: '三国联防 · 一国攻，三国守',
  FourSeals: '四国夺印 · 分兵争三营',
  DiplomacyWar: '合纵连横 · 结盟争三营'
};

export const siegeMode = (mode: string) => ['DuelSiege','DualAlliance','ThreeSiegeOne','OneSiegeThree'].includes(mode);
export const coalitionSizes:Record<string,number>={DualAlliance:2,ThreeSiegeOne:3,OneSiegeThree:1};
export const coalitionRules:Record<string,string>={
  DualAlliance:'两国进攻、两国防守',
  ThreeSiegeOne:'三国进攻、一国防守',
  OneSiegeThree:'一国进攻、三国联合防守'
};
export function validPair(a: string, d: string) {
  return a !== d && nationIds.includes(a) && nationIds.includes(d);
}
export function pairSides(a: string, d: string): Record<string,string> {
  return Object.fromEntries(nationIds.map(id => [id, id === a ? 'Attacker' : id === d ? 'Defender' : 'Neutral']));
}
export function participants(snapshot: any): any[] {
  const list: any[] = snapshot?.nations ?? [];
  if (snapshot?.mode !== 'DuelSiege') return list.filter(n => n.side !== 'Neutral');
  // Never infer the pair from array order. All four nations are present on the wire.
  const attackers = list.filter(n => n.side === 'Attacker');
  const defenders = list.filter(n => n.side === 'Defender');
  return attackers.length === 1 && defenders.length === 1 && validPair(attackers[0].id, defenders[0].id)
    ? [attackers[0], defenders[0]] : [];
}
export function nextMatchOptions(s:any) {
  const mode=Object.hasOwn(modeLabels,s?.mode)?s.mode:defaultMatch.mode;
  const side=(key:string)=>participants(s).filter(n=>n.side===key && nationIds.includes(n.id)).map(n=>n.id);
  const attackers=side('Attacker'), defenders=side('Defender');
  const pair=mode==='DuelSiege' && validPair(attackers[0],defenders[0]);
  return {
    mode,
    duelAttacker:pair?attackers[0]:defaultMatch.duelAttacker,
    duelDefender:pair?defenders[0]:defaultMatch.duelDefender,
    oneSiegeAttacker:mode==='OneSiegeThree' && attackers.length===1?attackers[0]:'Qi',
    threeSiegeDefender:mode==='ThreeSiegeOne' && defenders.length===1?defenders[0]:'Zhao',
    rotateSides:mode==='DualAlliance' && attackers.length===2 && ['Yan','Zhao'].every(id=>attackers.includes(id))
  };
}
// Like receipts count the full valid request. Drum energy is a separate,
// per-nation balance. Do not predict a tactical effect for a spectator.
export function likePreview(s:any,viewer:any,count:number,available=true) {
  const option=(text:string,note:string)=>({count,label:'点赞 ×'+count+' · '+text,note});
  if(!available || !s || viewer?.isBlocked)return option('暂不可用','当前无法演练点赞。');
  if(s.settled || s.phase==='Settlement')return option('仅助威','本局已结束，点赞只计助威。');
  const nation=viewer?.joinedCurrentMatch && participants(s).find(n=>n.id===viewer.nationId);
  if(!nation)return option('仅助威','这位观众尚未入国，点赞只计助威。免费选国后，点赞可给本国战鼓蓄力。');
  const energy=nation.warDrumEnergy;
  if(!Number.isFinite(energy))return option('战鼓待同步','本国战鼓正在同步，实际变化以战场为准。');
  const balance=Math.max(0,Math.min(100,Math.trunc(energy)));
  const gain=Math.min(50,count,100-balance);
  const name=nation.name || nation.shortName || '本国';
  return gain>0?option('战鼓最多 +'+gain,name+'战鼓 '+balance+'/100，本次最多增加 '+gain+' 点。实际变化以战场为准。'):
    option('战鼓已满',name+'战鼓已满，点赞仍可助威并获得功勋。');
}
export function troopBoost(multiplier?: number) {
  if (multiplier == null || !Number.isFinite(multiplier) || multiplier < 1 || multiplier > 2) return '待同步';
  return multiplier === 1 ? '与攻方相同' : '+' + Math.round((multiplier-1)*10000)/100 + '%';
}
export const sideLabel = (side: string) => side === 'Attacker' ? '攻方' : side === 'Defender' ? '守方' : '';
export function orderStamp(snapshot:any) {
  const id=snapshot?.battleId;
  return typeof id==='string' && id.trim()?{expectedBattleId:id}:null;
}

export const minutes=[10,15,25,45,90] as const;
export const prep=[0,30,45,60,120] as const;
export const presets=[
  {id:'light',name:'轻阵',factor:.5,guard:1.1,guide:'关口较易突破，适合熟悉路线'},
  {id:'normal',name:'标准',factor:1,guard:1.25,guide:'攻守均衡，适合常规对局'},
  {id:'hold',name:'坚守',factor:3,guard:1.5,guide:'关口更坚固，守军更多'}
] as const;
export const bases={qinglanduHp:1000,yunjinguanHp:1000,sanyintaiEachHp:800,wangqitaiHp:3000};
export function difficulty(cfg:any) {
  return presets.find(p=>cfg?.defenderTroopMultiplier===p.guard &&
    Object.entries(bases).every(([key,hp])=>cfg[key]===hp*p.factor));
}
// Rebuild all seven fields from the fixed choices. Never echo unrelated settings.
export function settingsPayload(seconds:number,preparation:number,id:string) {
  const p=presets.find(q=>q.id===id);
  if(!p || !minutes.some(m=>m*60===seconds) || !prep.some(n=>n===preparation))return null;
  return {matchDurationSeconds:seconds,prepDurationSeconds:preparation,
    ...Object.fromEntries(Object.entries(bases).map(([key,v])=>[key,v*p.factor])),
    defenderTroopMultiplier:p.guard};
}
export function settingsKey(c:any){
  return ['matchDurationSeconds','prepDurationSeconds',...Object.keys(bases),'defenderTroopMultiplier']
    .map(k=>String(c?.[k])).join('/');
}
export function periodKey(s:any) {
  return [s?.dataScope ?? s?.leaderboards?.dataScope, s?.periodId ?? s?.leaderboards?.periodId,
    s?.dataPartition ?? s?.leaderboards?.dataPartition,
    !!(s?.periodTransition ?? s?.leaderboards?.periodTransition)].join('/');
}
export function periodText(s:any){
  return s?.periodLabel || s?.leaderboards?.periodLabel || '本月有效，按北京时间每月 1 日零时更新';
}
// A room can still be pending, including retries and external forwarding.
// A retained room number alone never means an active connection.
export function captureState(s:any,a:any) {
  const h=a?.providers?.find((p:any)=>p.adapterId==='dyhub')?.health;
  const epoch=a?.connectionEpoch;
  const ahead=Number.isSafeInteger(epoch) &&
    (h?.connectionEpoch>epoch || s?.adapterHealth?.connectionEpoch>epoch);
  const stale=ahead || !!(h?.roomId && h.roomId!==a?.roomId && h.connectionEpoch>=epoch);
  // A local stop may already have returned a newer connection epoch than
  // the last socket snapshot. Otherwise use the live snapshot's request flag.
  const prior=Number.isSafeInteger(epoch) && Number.isSafeInteger(s?.adapterHealth?.connectionEpoch)
    && s.adapterHealth.connectionEpoch<epoch;
  const requestFlag=prior?a?.connectionRequested:(s?.connectionRequested ?? a?.connectionRequested);
  const stopped=requestFlag===false;
  const requested=requestFlag===true;
  const connected=!stopped && !!(h?.connected || (!prior && (s?.liveServiceConnected || s?.adapterHealth?.connected)));
  const waiting=requested && !connected;
  return {stopped,requested,connected,waiting,stale,active:connected || requested || ahead,
    upstreamOnly:connected && !h?.connected};
}
export function roomState(s:any,a:any) {
  const drill=(s?.drillLocked ?? a?.drillLocked)===true;
  const live=!!((s?.liveLocked ?? a?.liveLocked) || s?.liveParticipation);
  const scope=s?.dataScope ?? s?.leaderboards?.dataScope;
  const active=!!s?.battleId&&!s.settled;
  const receiver=captureState(s,a);
  const liveNow=live || (!drill && (scope==='live' || receiver.active));
  // An unassigned comment locks this round to its room, but no timer starts
  // until somebody joins. Keep the source lock and permit only a new round
  // from a confirmed empty preparation. Recheck after the confirmation dialog.
  const emptyPrep=s?.phase==='Preparing' && Array.isArray(s.nations) &&
    s.nations.length>0 && s.nations.every((n:any)=>n?.activePlayers===0);
  const inUse=liveNow && !emptyPrep;
  return {
    scope:scope==='live'?'直播':scope==='drill'?'演练':'等待同步',
    drill,live, liveNow,
    canOpen:!!s?.battleId && (!active || !inUse),
    canEnd:active && drill && !live && scope==='drill' && !receiver.active
  };
}
// These are service-generated action reports. A room comment is never a report.
const reports=new Set(['match_start','phase_change','pause','resume','settlement','office','arrived','move_lane',
  'command_expired','diplomacy_expired','diplomacy_formed','diplomacy_open','diplomacy_vote','gift_attack',
  'gift_cooldown','gift_defense','gift_guard','gift_prep','marshal_skill','outer_clear','ram','seal_support',
  'stage_unlock','stronghold_breached']);
export function battleText(v:unknown):string {
  return typeof v==='string' && v.length<=250 && !/(玩家|游戏|赛季|永久|血条|冷却|连杀|(?:^|[^a-z])(?:hp|buff)(?:$|[^a-z])|top\s*1|https?:|UID_|原始弹幕|原评论)/i.test(v) ? v.trim() : '';
}
export function recentReport(s:any){
  if(!s?.battleId || !Array.isArray(s?.recentReports))return '';
  for(const row of s.recentReports){
    if(row?.battleId!==s.battleId || !reports.has(row?.eventType))continue;
    if(['match_start','phase_change','diplomacy_vote'].includes(row.eventType))continue;
    const message=battleText(row.message);
    if(message)return message;
  }
  return '';
}
const cheerStatus:Record<string,string>={
  ok:'已为本局助威', order:'军令已发 · 以战场结果为准',
  stored:'本局已蓄招 · 命中才扣招', buff:'本局加成已刷新',guard:'本局援防',
  nation_required:'尚未选国 · 仅助威',gift_requires_nation:'尚未选国 · 仅助威',nation_inactive:'该国未参战 · 仅助威',
  gift_disabled:'该项已停用 · 仅助威',gift_unmapped:'未匹配战术 · 仅助威',
  match_settled:'本局已结束 · 仅助威',preparing:'备战中 · 仅助威',paused:'暂停中 · 仅助威',
  cooldown:'未到再次使用时间 · 仅助威',no_target:'暂无目标 · 仅助威',
  capped:'本次已达上限',unavailable:'指令未生效 · 仅助威'
};
export function receipt(reason:unknown){
  return typeof reason==='string' && Object.hasOwn(cheerStatus,reason)?cheerStatus[reason]:'已为本局助威';
}
export function cheers(s:any) {
  const types:Record<string,string>={gift:'礼物',like:'点赞',comment:'弹幕'};
  const list=Array.isArray(s?.recentCheers)?s.recentCheers:[];
  // Keep only the signed acknowledgement, never display a received comment.
  return list.filter((c:any)=>c && Object.hasOwn(types,c.kind))
    .map((c:any)=>({kind:types[c.kind],nickname:String(c.nickname || '观众'),reason:receipt(c.reason),
      timestamp:Number.isSafeInteger(c.timestampMs)?c.timestampMs:0,sequence:String(c.sequence??'')}))
    .sort((a:any,b:any)=>b.timestamp-a.timestamp || b.sequence.length-a.sequence.length ||
      b.sequence.localeCompare(a.sequence)).slice(0,16);
}
export function giftPatch(draft:any[],rules:any[]) {
  const ids=new Set(rules.map(r=>r.id)),names=new Set<string>();
  if(!draft.length || draft.length!==rules.length || ids.size!==rules.length)return null;
  const rows=[];
  for(const r of draft) {
    const name=typeof r.giftName==='string'?r.giftName.trim():'';
    if(!ids.delete(r.id) || !name || typeof r.enabled!=='boolean' || names.has(name.toLowerCase()))return null;
    names.add(name.toLowerCase());rows.push({id:r.id,giftName:name,enabled:r.enabled});
  }
  return rows;
}

export function marshalArt(rule?: {id?:string; unitType?:string}) {
  return rule?.id==='g_marshal_arts' && rule.unitType==='MarshalSkill';
}
export function chargePreview(count:number) {
  return '本次可为本国存 '+count+' 招，不召将。备战和暂停也能存，交战中主将命中才扣招。';
}

// The service writes Int64 counters as plain JSON numbers. Preserve their
// decimal digits before JSON.parse can round a large total to the nearest float.
export function parseBattleJson(text:string) {
  return JSON.parse(text.replace(/("(?:marshal(?:Granted|Consumed)|cheer(?:Total|Comments|Gifts|Likes)|sequence)"\s*:\s*)(\d{16,})(?=\s*[,}])/g,'$1"$2"'));
}
// Only the service ledger can confirm a hit. Never add the host's preview,
// ribbons or received chat events to a snapshot a second time.
export function marshalBalance(snapshot:any, nation:any) {
  if (snapshot?.marshalLedger !== true || snapshot.settled) return null;
  const read = (v:unknown) => (typeof v==='string' && /^\d{1,19}$/.test(v)) ||
    (typeof v==='number' && Number.isSafeInteger(v) && v>=0) ? BigInt(v) : null;
  const granted = read(nation?.marshalGranted), spent = read(nation?.marshalConsumed);
  if (granted===null || spent===null || granted<spent) return null;
  return { stock: granted - spent, used: spent };
}

// Charges belong to the nation, even after the last viewer changes sides.
export function reservedNations(snapshot:any) {
  return participants(snapshot).filter(n=>n.activePlayers>0 || (marshalBalance(snapshot,n)?.stock ?? 0n)>0n).map(n=>n.id);
}

// A single accepted gift event calls one mounted group. Only infantry size
// scales with quantity. The game decides the escort from the available route.
export function summonPreview(rule:any, count:number) {
  if (!rule || rule.tier === 'Guard') return '';
  if (rule.unitType === 'General') return '每次触发出 1 名主将，按路线可带 2 名护骑。连送多份也只出 1 名主将。';
  if (rule.unitType === 'Cavalry') return '每次触发派 1 队骑兵，按路线出 1 或 3 骑。连送多份不增加队数。';
  if (rule.unitType === 'Infantry' && Number.isInteger(rule.infantryPerGift)) {
    const total = count * rule.infantryPerGift;
    return '每份 '+rule.infantryPerGift+' 名刀盾兵，本次最多增援 '+Math.min(12,total)+' 人。'+
      (total>12?'单次上限 12 人。':'')+'满员时可能无法补足。';
  }
  return '';
}

// Display words change when the host renames a nation or a gift. Only the
// first complete roster can seed a default. A withdrawn choice stays blank.
export type DeskChoice={key:string,value:string};
export function carryDeskChoice(value:string,before:readonly DeskChoice[]|undefined,after:readonly DeskChoice[]) {
  if(!before)return after[0]?.value ?? '';
  const selected=before.find(o=>o.value===value);
  return selected ? after.find(o=>o.key===selected.key)?.value ?? '' : '';
}
