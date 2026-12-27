<script setup lang="ts">
import { onMounted, onUnmounted, reactive, ref, computed, watch } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import { useFenghuoStore } from './stores/fenghuo';
import DyHubCapture from './DyHubCapture.vue';
import OfficeDialog from './OfficeDialog.vue';
import FieldLedger from './FieldLedger.vue';
import DuelPair from './DuelPair.vue';
import MarshalArts from './MarshalArts.vue';
import { carryDeskChoice, type DeskChoice, captureState, nextMatchOptions, modeLabels, likePreview, chargePreview, coalitionRules, coalitionSizes, defaultMatch, marshalArt, orderStamp, pairSides, participants, reservedNations, siegeMode, summonPreview, troopBoost, validPair, settingsPayload, settingsKey, difficulty, minutes, prep, presets, periodText, periodKey, roomState, receipt, giftPatch, cheers } from './match';

const store = useFenghuoStore();
const activeTab = ref('match');
const collector = computed(() => store.adapters?.providers?.find((p:any) => p.adapterId === 'dyhub')?.health);
const roomNumber = computed(() => /^\d+$/.test(store.adapters?.roomId || '') ? store.adapters.roomId : '');
const feed=computed(()=>captureState(store.snapshot,store.adapters));
const liveConnected = computed(()=>feed.value.connected);
const roomUnconfirmed = computed(()=>feed.value.stale || feed.value.upstreamOnly);
const captureLabel = computed(() => {
  if (!store.wsConnected || !collector.value) return '弹幕服务 · 等待同步';
  if(feed.value.stale)return '弹幕服务 · 请核对房号';
  if(feed.value.waiting)return '弹幕服务连接中'+(roomNumber.value?' · '+roomNumber.value:'');
  if(feed.value.stopped && roomNumber.value)return '已断开 · 保留房间 '+roomNumber.value;
  if (!liveConnected.value) return roomNumber.value ? '弹幕服务未连通 · '+roomNumber.value : '连接直播间';
  return roomNumber.value && !roomUnconfirmed.value ? '弹幕服务已接通 · 房间 ' + roomNumber.value : '弹幕服务已接通 · 请核对房号';
});
const roomStep=computed(()=>{
  if(!store.wsConnected || !collector.value)return '等待本机中控同步';
  if(feed.value.stale)return '连接状态已变化，请核对房号';
  if(feed.value.waiting)return '正在连接，打开弹幕服务可停止自动重试';
  if(feed.value.stopped && roomNumber.value)return '已断开，保留房间 '+roomNumber.value;
  if(!liveConnected.value)return '填写房间号，连接弹幕服务';
  if(!roomNumber.value || roomUnconfirmed.value)return '已接通，请核对直播间和房号';
  return collector.value.commentChannelOk?'已收到弹幕 · '+roomNumber.value:'房间 '+roomNumber.value+' · 等待弹幕';
});
function displayGift(value: string) {
  return value?.trim().toLowerCase() === 'thuglife' ? '墨镜' : value;
}
const fieldNations = computed(() => participants(store.snapshot));
const isDuel = computed(() => store.snapshot?.mode === 'DuelSiege');
const isSiege = computed(() => siegeMode(store.snapshot?.mode));
const palaceGuide=computed(()=>{
  if(!isSiege.value)return '';
  const total=fieldNations.value.filter(n=>n.side==='Defender').length;
  const entry=['','1 人走中门','2 人分走左右门','3 人各走一门'][total];
  return entry?'攻军抵达王旗台后，每个守国各出 1 位殿前主将，'+entry+'。守国无人入国也会出将。额外主将只由出将礼物召唤。':'';
});
const onField = (id:string) => fieldNations.value.some(n => n.id === id);
const fieldKey = computed(() => fieldNations.value.map(n=>[n.id,n.side,n.name].join('|')).join('/'));
const waitingForPlayers = computed(() => store.snapshot?.phase === 'Preparing' &&
  fieldNations.value.length>0 && !fieldNations.value.some(n => n.activePlayers > 0));
const canFight=computed(()=>store.snapshot?.phase==='Preparing' && fieldNations.value.some(n=>n.activePlayers>0));
const canRestore = computed(() => store.wsConnected && !!store.snapshot && !transition.value && (store.snapshot.settled || waitingForPlayers.value));
const wallRoles: Record<string,string> = {
  Stone: '城头投石', Timber: '城头滚木', Aim: '点射投手', Volley: '齐射城楼', Standard: '普通箭雨'
};
function wallHint(row: any) {
  return '守方' + (wallRoles[row.gateDefense] || '普通箭雨') + '，攻方' + (wallRoles[row.gateAttack] || '普通箭雨');
}
const rankSubTab = ref('match');

const source=computed(()=>roomState(store.snapshot,store.adapters));
const period=computed(()=>periodText(store.snapshot));
const transition=computed(()=>!!(store.snapshot?.periodTransition || store.snapshot?.leaderboards?.periodTransition));
const ledger=computed(()=>{
  const s=store.snapshot,l=s?.leaderboards;
  if(!l || (l.periodId && s.periodId && l.periodId!==s.periodId) ||
    (l.dataScope && s.dataScope && l.dataScope!==s.dataScope) ||
    (l.dataPartition && s.dataPartition && l.dataPartition!==s.dataPartition))return null;
  return l;
});
const scopeKey=computed(()=>periodKey(store.snapshot));
const recentCheers=computed(()=>cheers(store.snapshot));
const showClock=(t:number)=>t?new Date(t).toLocaleTimeString('zh-CN',{hour12:false}):'';
const canOpen=computed(()=>source.value.canOpen && !!store.adapters && (!transition.value || store.snapshot?.settled));
const canEnd=computed(()=>source.value.canEnd);
const sourceNote=computed(()=>{
  if(!store.wsConnected||!store.snapshot)return '正在连接本机战场，请保持窗口开启。';
  if(transition.value)return '上月战局收尾，本局功勋不计入本月。结束后请开启新局。';
  if(store.snapshot.settled)return '本局已结束。请在「战局与阵营」另开新局，再选用直播或演练。';
  if(source.value.drill)return '本局仅供演练。切换至直播请先开启新局，再接收真实互动。';
  if(source.value.live && canOpen.value)return '本局收到过直播互动，还没有人入国。换房或演练请先断开弹幕并在「战局与阵营」另开新局。';
  if(source.value.live && feed.value.stopped)return '已断开，本局只能重连原直播间。换房或改用演练请先另开新局。';
  if(source.value.live)return '本局仅接收原直播间的互动。结束后先开启新局，才能换房或改为演练。';
  if(feed.value.stale)return '直播间状态已变化，请到「弹幕服务」刷新确认。';
  if(feed.value.waiting)return '正在等待弹幕服务接入。想演练，请先到「弹幕服务」停止自动重试。';
  if(!liveConnected.value)return '还没接入直播间。可到「弹幕服务」核对房号，也可在「本机演练」试用。';
  return '弹幕服务已接通。请在「弹幕服务」核对本局助威记录。';
});

const startForm = reactive({
  ...defaultMatch,
  threeSiegeDefender: 'Zhao',
  oneSiegeAttacker: 'Qi',
  rotateSides: false
});

const settleForm = reactive({
  diplomacyWindowSeconds: 60,
  pauseReason: '主播战术解说暂停'
});
const nationThemePreset = ref('warring_states');
const nationSideForm = reactive(pairSides(defaultMatch.duelAttacker,defaultMatch.duelDefender));

// 3. 采集记录
const eventReason: Record<string, string> = {
  nation_inactive: '该国本局未出战，请选择参战国。仍在任职请先到旧名册卸任。',
  duel_invalid_pair: '请选择两个不同的国家分别进攻和防守。',
  sides_require_1v1: '请选一国进攻、一国防守。',
  sides_require_1v3: '请选择一国进攻、三国联合防守。',
  duel_nation_occupied: '已有人入国或仍有存招的国家不能退出本局，可对调攻守。',
  already_joined: '已在该国，兵力不会重复增加',
  nation_switch_locked: '开战后不能重复换国，请按当前所属国发令',
  office_transfer_requires_release: '当前仍在任职，请先在观众名册卸任再转国',
  wrong_live_source: '直播来源或房间号不匹配',
  gift_unmapped: '该礼物没有对应的战场效果',
  gift_disabled: '礼物规则已停用',
  gift_requires_nation: '已为本局助威。先免费选国，才可触发本国战术。',
  user_blocked: '该观众已屏蔽',
  missing_user: '请重新选择观众',
  duplicate_event_id: '同一事件已处理',
  match_settled: '本局已结算，请开启新局',
  diplomacy_unavailable: '仅合纵连横支持结盟',
  diplomacy_join_first: '请先入国再投票',
  cannot_ally_self: '请投给其他国家',
  voting_closed: '当前未开放合纵投票',
  already_allied: '已有盟约，本次未计票',
  alliance_occupied: '本国或对方已有盟约，到期后方可重新结盟。',
  duplicate_vote: '本次投票已记录，请勿重复',
  invalid_gift: '礼物名称或数量不完整',
  gift_unavailable: '该礼物已停用或不存在，请从已开启的礼物中重新选择。',
  invalid_like: '点赞次数必须大于 0。',
  live_match_active: '本局已有直播互动。请先断开弹幕服务，到「战局与阵营」另开新局再演练。已有观众入国时，需等本局结束。',
  drill_busy: '有演练操作正在进行，请稍后再试。',
  battle_changed: '战局已切换，刚才的操作没有带入新局',
  local_viewer_required: '只能选择本机演练角色，请重新选择'
};

// 只显示战场服务确认过的镜头值。手动环视角度由战场窗口单独保留。
const cameraBusy = ref(false);
const cameraForm = computed(() => {
  const c=store.snapshot?.camera;
  return {
    cameraPreset: c?.cameraPreset ?? 'overview',
    overviewZoom: c?.overviewZoom ?? 0,
    focusStrongholdId: store.snapshot?.strongholds?.some((h:any) => h.id===c?.focusStrongholdId) ? c.focusStrongholdId : 'auto',
    qualityLevel: c?.qualityLevel ?? 'high',
    vfxLevel: c?.vfxLevel ?? 'high',
    showSafeZones: !!c?.showSafeZones
  };
});

// 5. 模拟测试台预设名册（零手动输入，选人即自动带出 UID、昵称、观看设备）
const presetMockViewers = [
  { uid: 'uid_888', nickname: '醉清风', device: 'mobile', label: '醉清风（手机观众 · 先锋）' },
  { uid: 'uid_889', nickname: '破军星', device: 'desktop', label: '破军星（电脑观众 · 猛将）' },
  { uid: 'uid_890', nickname: '玄策子', device: 'mobile', label: '玄策子（手机观众 · 军师）' },
  { uid: 'uid_891', nickname: '白虎将', device: 'desktop', label: '白虎将（电脑观众 · 统领）' },
  { uid: 'uid_892', nickname: '青衫客', device: 'mobile', label: '青衫客（手机观众 · 机动游侠）' },
  { uid: 'uid_893', nickname: '长歌行', device: 'desktop', label: '长歌行（电脑观众 · 弓骑统帅）' },
  { uid: 'uid_894', nickname: '孤鸿影', device: 'mobile', label: '孤鸿影（手机观众 · 守城铁卫）' },
  { uid: 'uid_895', nickname: '凌云志', device: 'desktop', label: '凌云志（电脑观众 · 重甲先锋）' }
];

const selectableNations = computed(()=>fieldNations.value.map((n:any)=>({
  id:n.id as string, name:n.name as string, word:n.shortName as string
})) as Array<{id:string,name:string,word:string}>);
type Alliance={nationA:string,nationB:string,active?:boolean};
const alliances=computed<Alliance[]>(()=>store.snapshot?.mode==='DiplomacyWar'
  ? (store.snapshot.diplomacy?.activeAlliances ?? []).filter((a:Alliance)=>a.active!==false) : []);
const freeNations=computed(()=>selectableNations.value.filter(n=>
  !alliances.value.some(a=>a.nationA===n.id || a.nationB===n.id)));
const voteOptions=computed(()=>{
  const viewer=liveViewer.value;
  if(!viewer?.joinedCurrentMatch || !freeNations.value.some(n=>n.id===viewer.nationId))return [];
  return freeNations.value.filter(n=>n.id!==viewer.nationId);
});
const commandOptionGroups = computed(()=>[
  {
    label: '入国集结指令',
    options: selectableNations.value.map(n=>({key:"join:"+n.id,value:n.word,label:n.word+" · 加入"+n.name}))
  },
  {
    label: '战场调兵指令',
    options: [
      { value: '令1', label: '令1 —— 调往正面 / 中军大营' },
      { value: '令2', label: '令2 —— 调往左翼 / 左营' },
      { value: '令3', label: '令3 —— 调往右翼 / 右营' }
    ]
  },
  {
    label: '战术姿态指令',
    options: [
      { value: '冲锋', label: '冲锋 · 入国后本轮首次表态最多加 4 点战鼓' },
      { value: '防守', label: '防守 · 入国后与冲锋共用本轮首次表态机会' }
    ]
  },
  {
    label: '合纵连横外交投票',
    options: voteOptions.value.map(n=>({key:"ally:"+n.id,value:"盟"+n.word,label:"盟"+n.word+" · 投票与"+n.name+"结盟"}))
  }
].filter(g=>g.label!=='合纵连横外交投票'||(store.snapshot?.mode==='DiplomacyWar' && g.options.length)));

const mockForm = reactive({
  selectedViewerUid: 'uid_888',
  content: '',
  giftName: '',
  giftCount: 1,
  likeCount: 25,
  burstCount: 40,
  includeGifts: false,
  includeDiplomacy: false
});

const selectedRule = computed(() => store.giftRules.find(r => r.giftName === mockForm.giftName && r.enabled));
// A quantity belongs to one viewer, one gift and one match. A changed rule
// can retain its name, so also reset on a switch to another effect.
watch([()=>mockForm.giftName, ()=>mockForm.selectedViewerUid, ()=>store.snapshot?.battleId,
  ()=>selectedRule.value?.id, ()=>selectedRule.value?.unitType], () => { mockForm.giftCount=1; }, {flush:'sync'});
const squadPreview = computed(()=>summonPreview(selectedRule.value,mockForm.giftCount));
const additionalViewers = computed(() => store.players.filter(p => onField(p.nationId) && /^mock_u_[0-9a-f]{32}_(?:0|[1-9]\d?|[1-4]\d{2})$/i.test(p.uid)));
watch(additionalViewers, list=>{
  if(mockForm.selectedViewerUid.startsWith('mock_u_')&&!list.some(p=>p.uid===mockForm.selectedViewerUid))
    mockForm.selectedViewerUid='';
});
const selectedMockViewer = computed(() => {
  const fromPreset = presetMockViewers.find(v => v.uid === mockForm.selectedViewerUid);
  if (fromPreset) return fromPreset;
  const drill = additionalViewers.value.find(p => p.uid === mockForm.selectedViewerUid);
  if (drill) return { uid: drill.uid, nickname: drill.nickname, device: 'mobile', label: drill.nickname };
  return undefined;
});

const liveViewer = computed(() => store.players.find(p => p.uid === mockForm.selectedViewerUid));
function joinBlock(id:string) {
  const person=liveViewer.value;
  if(person?.nationId===id) return person.joinedCurrentMatch?'已入国':'';
  if(person?.officeTitle) return '须先卸任';
  return person?.joinedCurrentMatch && store.snapshot?.phase!=='Preparing' && !store.config?.allowMidMatchNationSwitch
    ? '当前不可换国' : '';
}
const commandBlock = computed(()=>{
  if(!mockForm.content)return '请重新选择指令';
  const option=selectableNations.value.find(n=>n.word===mockForm.content);
  if (option) return joinBlock(option.id);
  return mockForm.content.startsWith('盟') && !canVote.value ? '投票尚未开放' : '';
});
const idleOffice = computed(() => liveViewer.value?.officeTitle && !onField(liveViewer.value.nationId));
const protectedMatch=ref('');
const drillLock = computed(() => {
  if (!store.wsConnected || !store.snapshot?.battleId || !collector.value) return '正在确认直播连接，请稍候。';
  if (source.value.live || protectedMatch.value===store.snapshot.battleId) return eventReason.live_match_active;
  if (transition.value)return '上月战局收尾，请等本局结束后另开一局。';
  if(feed.value.stale)return '直播间状态已变化，请先到「弹幕服务」刷新确认。';
  if(feed.value.waiting)return '弹幕服务正在连接。请先到「弹幕服务」点「停止自动重试」，再开始演练。';
  if(liveConnected.value)return '已接通直播间。请先到「弹幕服务」点「断开并停止重试」，再开始演练。';
  if (store.snapshot.settled) return '本局已结束，请先到「战局与阵营」开启新一局。';
  if (!fieldNations.value.length) return '正在同步参战国，请稍候。';
  return '';
});
const participantReady=computed(()=>!drillLock.value && !!selectedMockViewer.value && !liveViewer.value?.isBlocked && !idleOffice.value);
const canAct=computed(()=>participantReady.value && !interactionBusy.value);
const likeOptions=computed(()=>[10,25,50].map(count=>likePreview(store.snapshot,liveViewer.value,count,participantReady.value)));
const likeNote=computed(()=>likeOptions.value.find(o=>o.count===mockForm.likeCount)?.note ?? '');
const canVote = computed(() => store.snapshot?.mode === 'DiplomacyWar' && inBattle.value && store.snapshot?.diplomacy?.votingOpen && voteOptions.value.length>0);
const commandNames = computed(() => {
  const s=store.snapshot;
  const atSeals=['FourSeals','DiplomacyWar'].includes(s?.mode) || s?.strongholds?.some((row:any) => row.stageOrder===3 && row.status==='Active');
  return atSeals?['中军大营','左营','右营']:['正面','左翼','右翼'];
});
// Only a confirmed new battle seeds the next match. Repeated snapshots and
// routine roster refreshes must not overwrite a host's unsubmitted lineup.
let seededBattle='';
watch(()=>store.snapshot?.mode && store.snapshot?.battleId, id => {
  if(!id || id===seededBattle)return;
  seededBattle=id;
  Object.assign(startForm,nextMatchOptions(store.snapshot));
  mockForm.includeDiplomacy=false;
  if(mockForm.content.startsWith('盟'))mockForm.content='';
},{immediate:true});
const interactionBusy = ref(false);
const inBattle = computed(() => ['Fighting', 'FinalBattle'].includes(store.snapshot?.phase));
// Only the live snapshot can confirm the game clock is stopped. Losing the
// dashboard socket or expiring a local troop sample alone is not enough.
const syncLost = computed(() => store.wsConnected && !!store.snapshot?.waitingForField &&
  !store.snapshot.settled && !waitingForPlayers.value &&
  (store.snapshot.phase==='Preparing' || inBattle.value));
const liveRuleNames = computed(() => store.giftRules.filter(r => r.enabled));
const joinWords = computed(() => selectableNations.value.map(n=>n.word).join('、'));
const marchOrders = computed(() => commandNames.value.map((name,i)=>'令'+(i+1)+' '+name).join('　'));
const battleHint = computed(() => {
  const s=store.snapshot;
  if (!store.wsConnected || !s) return '中控正在重连，先保持战场窗口开启。';
  if (s.settled) return '本局已结束。查看榜单，或在下方另开一局。';
  if (s.phase==='Paused') return '已暂停。点「继续本局」回到暂停前的阶段。';
  if (waitingForPlayers.value) return '等待第一位观众免费选国。已在备战，无需再开新局。';
  if (syncLost.value) return inBattle.value && s.deliveryLedger
    ? '同步后补派待收援军，存招保留。过期军令和箭雨不会重放。'
    : '本局进度已保留，无需手动继续或另开一局。';
  if (!inBattle.value) return '人数到齐后可提前开战，也可等待倒计时结束。';
  if (!store.fieldReport) return '请确认战场已打开并退出演武预览，等待兵力同步。';
  return '当前军令　'+marchOrders.value;
});
function giftEffect(rule:any) {
  if (marshalArt(rule)) return '主将绝技 · 每份蓄 1 招';
  if (isTimed(rule)) return timedEffect(rule)?.summary || '限时加成';
  if (rule.tier==='Guard' || rule.unitType==='ShieldGuard') {
    if (!rule.shieldOrHealValue || !rule.maxHpPercentCap) return '仅致谢，无援防';
    return isSiege.value?'守方加城防，攻方减伤':'本国兵将减伤 12 秒';
  }
  if (rule.unitType==='Infantry') return rule.infantryPerGift?'刀盾兵 +'+rule.infantryPerGift+' 人':'刀盾兵增援';
  if (rule.unitType==='Cavalry') return '骑兵冲阵 · 1 或 3 骑';
  if (rule.unitType==='General') return (rule.id==='g_sportscar'?'赤马主将':'白马主将')+' 1 名 · 士气最多 +'+(store.config?.generalMoraleGain ?? 30);
  if (rule.unitType==='Archer') return rule.id==='g_slap'?'火箭齐射':'弓手齐射';
  return '援军参战';
}
const timedEffects=[
  {key:'attackSpeed',id:'g_rose',unit:'AttackSpeed',effect:'刀枪步兵攻速',limit:12,seconds:10},
  {key:'heavyStrike',id:'g_heartstrike',unit:'HeavyStrike',effect:'兵器和箭矢伤害',limit:8,seconds:8}
] as const;
const percent=(ratio:number)=>Number((ratio*100).toFixed(2));
const battleEffects=computed(()=>timedEffects.map(t=>{
  const config=store.config;
  const bonus=config?.[t.key+'Bonus'];
  const span=config?.[t.key+'Seconds'];
  const ready=Number.isFinite(bonus) && Number.isInteger(span);
  const value=ready && bonus>0 && span>0?' +'+percent(bonus)+'% · '+span+' 秒':ready?' · 暂无加成':' · 读取中';
  return {...t,ready,bonus,span,summary:'本国'+t.effect+value};
}));
function timedEffect(r:any) {
  return battleEffects.value.find(t=>t.id===r?.id && t.unit===r?.unitType);
}
function isTimed(r:any) { return !!timedEffect(r); }
const fixedGift=(r:any)=>isTimed(r)||marshalArt(r);
const needsNation=computed(()=>!!selectedRule.value&&!liveViewer.value?.joinedCurrentMatch);
// A room may rename a gift or reuse a label for a different action.
let lastGifts:DeskChoice[]|undefined;
watch(()=>liveRuleNames.value.map(r=>({key:r.id+':'+r.unitType,value:r.giftName})), list=>{
  if(!lastGifts && !list.length)return;
  mockForm.giftName=carryDeskChoice(mockForm.giftName,lastGifts,list);
  lastGifts=list;
},{immediate:true});
const giftDraft = ref<any[]>([]);
function giftPart(r:any) {
  if(marshalArt(r))return '绝技';
  if(isTimed(r))return '限时加成';
  if(r.tier==='Guard' || r.unitType==='ShieldGuard')return '援防';
  if(r.unitType==='Archer')return '弓手';
  if(r.unitType==='Infantry')return '步兵';
  if(r.unitType==='Cavalry')return '骑兵';
  if(r.unitType==='General')return '主将';
  return '增援';
}
const draftCount=computed(()=>giftDraft.value.filter(r=>r.enabled).length);
function giftKey(g:string) {return g?.trim().toLowerCase() || '';}
const oldNames: Record<string, [string,string]>={
  g_beer:['大啤酒','啤酒'], g_slap:['加油鸭','大嘴巴'], g_parachute:['Thuglife','降落伞'],
  g_order:['热气球','将军令'], g_guard:['礼花筒','守护盾']
};
// Same precedence as receipt handling. Disabled exact names still own their mapping.
function usesAlias(r:any,key:string) {
  const alias=oldNames[r.id];
  return alias && giftKey(r.giftName)===giftKey(alias[0]) &&
    (alias[1]===key || (key==='墨镜' && r.id==='g_parachute'));
}
function ruleFor(name:string) {
  const key=giftKey(name);
  const exact=giftDraft.value.find(r=>giftKey(r.giftName)===key);
  if (exact) return exact;
  return giftDraft.value.find(r=>usesAlias(r,key));
}
const roomGifts=computed<string[]>(()=>{
  const names=store.adapters?.receivedGifts;
  return store.wsConnected && liveConnected.value && roomNumber.value && !roomUnconfirmed.value && Array.isArray(names)?names.filter((g:any)=>typeof g==='string' && g.trim()):[];
});
const unseenNames = computed(()=>roomGifts.value.filter(g=>!ruleFor(g)));
const selectedGiftName=(row:any)=>store.giftRules.find(r=>r.id===row.id)?.giftName ?? '';
function giftChoices(row:any) {
  const choices=[selectedGiftName(row),...roomGifts.value];
  return [...new Set(choices.filter(Boolean))].filter(n=>!giftDraft.value.some(r=>r.id!==row.id && (giftKey(r.giftName)===giftKey(n) || usesAlias(r,giftKey(n)))));
}
const draftBase = ref('[]');
const draftChanged = computed(() => JSON.stringify(giftDraft.value) !== draftBase.value);
const ruleBusy = ref(false);
function resetGiftDraft() {
  draftBase.value = JSON.stringify(store.giftRules);
  giftDraft.value = JSON.parse(draftBase.value);
}
watch(() => store.giftRules, () => { if (!draftChanged.value) resetGiftDraft(); }, { immediate: true });
const overlappingRules = computed(() => new Set(giftDraft.value.map(r => giftKey(r.giftName))).size !== giftDraft.value.length ||
  giftDraft.value.some(r=>giftDraft.value.some(other=>other!==r && usesAlias(other,giftKey(r.giftName)))));
const unnamedRule = computed(() => giftDraft.value.some(r => !r.giftName?.trim()));
const statusName: Record<string,string> = { Locked: '未开放', Active: '交战中', Breached: '已攻破', Captured: '已占领', Destroyed: '已摧毁' };
// A vacant capture zone is insufficient. A guard walking towards it already
// interrupts the hold. Never advance this countdown on the browser's clock.
const flagSecondsLeft = computed(() => {
  const s = store.snapshot;
  if (!store.wsConnected || !isSiege.value || s?.phase !== 'FinalBattle' || s.settled ||
      !s.fieldReady || s.waitingForField) return null;
  const flag = s.strongholds?.find((h:any) => h.id === 'wangqitai');
  // Only the authoritative hold timer knows whether relief is still on the way.
  return flag?.status==='Active' && flag.occupationSeconds>0 ? Math.max(0,7-flag.occupationSeconds) : null;
});
function objectiveStatus(row: any) {
  if(row.status==='Active' && !inBattle.value)return ({Preparing:'备战中',Paused:'已暂停',Settlement:'已结束'} as Record<string,string>)[store.snapshot?.phase] || '待命';
  if (row.awaitingMarch) return '行军途中';
  if (row.waitingForContact) return '守军赶赴渡口';
  if (row.awaitingClearance) return '击退守军';
  if (row.id === 'yunjinguan' && row.status === 'Active') return '撞门 ' + (row.ramHits || 0) + ' 击';
  return statusName[row.status] || row.status;
}
const playerFilter = reactive({
  nation: 'ALL',
  status: 'ALL',
  query: ''
});

const officeDialog=ref<InstanceType<typeof OfficeDialog>>();
const officeLabel=(p:any)=>p.officeTitle?p.officeTitle+' · '+(p.officePermanent?'至本月底':'仅本局'):'暂无官职';
const hasInactiveRoster = computed(()=>isDuel.value && store.players.some(p => p.nationId && !onField(p.nationId)));
watch([fieldKey,hasInactiveRoster],()=>{
  if(playerFilter.nation==='REST'? !hasInactiveRoster.value : !onField(playerFilter.nation)) playerFilter.nation='ALL';
});

const filteredPlayers = computed(() => {
  const query=playerFilter.query.trim().toLowerCase();
  return store.players.filter((p: any) => {
    if (query && !p.nickname?.toLowerCase().includes(query)) return false;
    if (playerFilter.nation==='REST') {
      if(!p.nationId || onField(p.nationId)) return false;
    } else {
      if(isDuel.value && p.nationId && !onField(p.nationId)) return false;
      if (playerFilter.nation !== 'ALL' && p.nationId !== playerFilter.nation) return false;
    }
    if (playerFilter.status === 'OFFICER' && !p.officeTitle) return false;
    if (playerFilter.status === 'BLOCKED' && !p.isBlocked) return false;
    if (playerFilter.status === 'ACTIVE' && (p.isBlocked || !p.joinedCurrentMatch)) return false;
    if (playerFilter.status === 'IDLE' && (p.isBlocked || p.joinedCurrentMatch)) return false;
    return true;
  });
});

async function refreshPlayers() {
  await store.refreshPlayers();
}
watch([activeTab, () => store.snapshot?.battleId, fieldKey,scopeKey,
  () => store.snapshot?.nations?.map((n: any) => n.activePlayers).join('/')], ([tab]) => {
  if (store.wsConnected && (tab === 'players' || tab === 'mock')) refreshPlayers().catch(() => ElMessage.error('名册读取失败，请刷新名册'));
});
watch(scopeKey,()=>{
  playerFilter.query='';playerFilter.nation='ALL';playerFilter.status='ALL';rankSubTab.value='match';
  mockForm.selectedViewerUid='uid_888';mockForm.giftCount=1;
});
const currentDifficulty=computed(()=>difficulty(store.config));
const choices=reactive<{duration?:number;preparation?:number;difficulty:string}>({difficulty:''});
const choicesBase=ref('');
const choicesDirty=computed(()=>choicesBase.value!==[choices.duration,choices.preparation,choices.difficulty].join('/'));
const savedProfile=ref('');
function resetChoices(){
  const c=store.config;
  choices.duration=minutes.some(m=>m*60===c?.matchDurationSeconds)?c.matchDurationSeconds:undefined;
  choices.preparation=prep.some(n=>n===c?.prepDurationSeconds)?c.prepDurationSeconds:undefined;
  choices.difficulty=difficulty(c)?.id ?? '';
  choicesBase.value=[choices.duration,choices.preparation,choices.difficulty].join('/');
  savedProfile.value=settingsKey(c);
}
watch(()=>settingsKey(store.config),()=>{if(!choicesBase.value || !choicesDirty.value)resetChoices();},{immediate:true});
const desired=computed(()=>settingsPayload(choices.duration ?? -1,choices.preparation ?? -1,choices.difficulty));
function durationLabel(seconds?:number) {
  if (!seconds || seconds<=0) return '待同步';
  const minutes=Math.floor(seconds/60);
  return (minutes?minutes+' 分钟':'')+(seconds%60?' '+seconds%60+' 秒':'');
}
const lockedDuration=computed(()=>durationLabel(store.snapshot?.matchDurationSeconds));
const nextDuration=computed(()=>durationLabel(store.config?.matchDurationSeconds));
const nextTroopBoost=computed(()=>troopBoost(store.config?.defenderTroopMultiplier));
const settingsBusy=ref(false);
const openingMatch=ref(false);
const nationBusy=ref(false);
const pendingOrder=ref('');
const deskBusy=computed(()=>openingMatch.value || !!pendingOrder.value || nationBusy.value);
const nationNames = reactive<Record<string,string>>({
  Qi: '齐国',
  Chu: '楚国',
  Yan: '燕国',
  Zhao: '赵国'
});
const themes: Record<string, Record<string, string>> = {
    warring_states: { Qi: '齐国', Chu: '楚国', Yan: '燕国', Zhao: '赵国' },
    three_kingdoms: { Qi: '魏国', Chu: '蜀国', Yan: '吴国', Zhao: '群雄' },
    four_guardians: { Qi: '青龙军', Chu: '朱雀军', Yan: '玄武军', Zhao: '白虎军' }
  };
const canEditSides=computed(()=>isSiege.value&&!store.snapshot?.settled&&store.snapshot?.phase==='Preparing');
const savedTheme=computed(()=>{
  const rows=store.snapshot?.nations || [];
  return rows.length===4?Object.keys(themes).find(k=>rows.every((n:any)=>themes[k][n.id]===n.name)) || '':'';
});
const legacyWords=computed(()=>savedTheme.value?'':selectableNations.value.map(n=>n.name+'发「'+n.word+'」').join('，'));
const nextSiege=computed(()=>siegeMode(startForm.mode));
const occupied=computed(()=>reservedNations(store.snapshot));
const draftAttacker=computed(()=>Object.keys(nationSideForm).find(id=>nationSideForm[id]==='Attacker')??'');
const draftDefender=computed(()=>Object.keys(nationSideForm).find(id=>nationSideForm[id]==='Defender')??'');
const dropsOccupied=computed(()=>occupied.value.some(id=>nationSideForm[id]==='Neutral'));
function nextPair(a:string,d:string) {
  if(validPair(a,d)) Object.assign(startForm,{duelAttacker:a,duelDefender:d});
}
function currentPair(a:string,d:string) {
  if(validPair(a,d) && occupied.value.every(id=>id===a || id===d)) Object.assign(nationSideForm,pairSides(a,d));
  else ElMessage.warning(eventReason.duel_nation_occupied);
}
watch(dropsOccupied, drops=>{
  if(!drops || !isDuel.value || !canEditSides.value) return;
  for(const n of store.snapshot.nations) nationSideForm[n.id]=n.side;
  ElMessage.info('原阵营已有观众或仍有存招，已恢复本局对阵。仍可互换攻守。');
});
const proposedNames=computed(()=>themes[nationThemePreset.value] ?? nationNames);
const themeDirty=computed(()=>!store.snapshot?.settled && !!store.snapshot?.nations?.some((n:any)=>
  proposedNames.value[n.id]!==n.name || (canEditSides.value && n.side!==nationSideForm[n.id])));
function resetNationDraft() {
  const countries=store.snapshot?.nations||[];
  if(!countries.length)return;
  for(const n of countries) if(n.name && Object.prototype.hasOwnProperty.call(nationNames,n.id)){
    nationNames[n.id]=n.name;
    nationSideForm[n.id]=n.side;
  }
  nationThemePreset.value=savedTheme.value;
}
watch(()=>[store.snapshot?.battleId,store.snapshot?.settled,...(store.snapshot?.nations??[]).map((n:any)=>n.id+'|'+n.name+'|'+n.side)].join('/'),
  resetNationDraft,{immediate:true});
// Remember the action and country, not their current spelling. Losing a
// vote target or a side must never turn the next click into a transfer.
let lastCommands:DeskChoice[]|undefined;
watch(()=>selectableNations.value.length ? commandOptionGroups.value.flatMap(g=>g.options.map(item=>({
  key:'key' in item?String(item.key):item.value,value:item.value
}))) : [],list=>{
  if(!lastCommands && !list.length)return;
  mockForm.content=carryDeskChoice(mockForm.content,lastCommands,list);
  lastCommands=list;
},{immediate:true});

const phaseLabels: Record<string, string> = {
  Preparing: '备战阶段',
  Fighting: '交战中',
  FinalBattle: '王旗台决战',
  Settlement: '战局结算',
  Paused: '已暂停'
};

const formattedTime = computed(() => {
  const s = store.snapshot?.remainingSeconds ?? 0;
  const m = Math.floor(s / 60);
  const r = s % 60;
  return `${String(m).padStart(2, '0')}:${String(r).padStart(2, '0')}`;
});

// F9 可能打开多份中控。只刷新已保存值，未提交的规则草稿由用户决定是否撤销。
let controlsRead=0;
async function refreshControls(){
  if(!store.wsConnected || settingsBusy.value || ruleBusy.value)return;
  const request=++controlsRead;
  const [config,rules]=await Promise.all([store.api('/api/config'),store.api('/api/gift-rules')]);
  if(!store.wsConnected || request!==controlsRead || settingsBusy.value || ruleBusy.value)return;
  store.config=config;
  store.giftRules=rules;
}
async function refreshVisible(onFocus=false) {
  if(!store.wsConnected)return;
  try {
    const tab=activeTab.value;
    if(tab==='leaderboards' || tab==='data')return await store.refreshAll();
    const pending:Promise<void>[]=[];
    if(onFocus || ['match','config','mock'].includes(tab))pending.push(refreshControls());
    if(onFocus || tab==='adapters' || tab==='config')pending.push(store.refreshAdapters());
    if(onFocus && (tab==='players'||tab==='mock'))pending.push(refreshPlayers());
    await Promise.all(pending);
  } catch { ElMessage.warning('部分信息未能更新，请检查中控连接后重试'); }
}
watch(activeTab,()=>refreshVisible());
const refreshOnFocus=()=>refreshVisible(true);

async function startMatch() {
  if(!store.wsConnected || !store.snapshot || !store.config || settingsBusy.value || deskBusy.value || !canOpen.value)return;
  if(!Object.hasOwn(modeLabels,startForm.mode))return ElMessage.warning('请选择已有玩法。');
  if(choicesDirty.value)return ElMessage.warning('下局设置有改动，请先保存或撤销。');
  if(themeDirty.value)return ElMessage.warning('请先套用或撤销本局的国号和攻守改动。');
  if(!desired.value)return ElMessage.warning('请先在「礼物与设置」选定下局时长和难度。');
  const {mode,duelAttacker,duelDefender,threeSiegeDefender,oneSiegeAttacker,rotateSides}=startForm;
  if(mode==='DuelSiege'&&!validPair(duelAttacker,duelDefender))return ElMessage.warning(eventReason.duel_invalid_pair);
  openingMatch.value=true;
  const match=store.snapshot.battleId, sourceAtStart=scopeKey.value;
  const options={mode,expectedBattleId:match,...(mode==='DuelSiege'?{duelAttacker,duelDefender}:
    mode==='ThreeSiegeOne'?{threeSiegeDefender}:mode==='OneSiegeThree'?{oneSiegeAttacker}:mode==='DualAlliance'?{rotateSides}:{})};
  const before=fieldKey.value;
  const pair=mode==='DuelSiege'?nationNames[duelAttacker]+'进攻，'+nationNames[duelDefender]+'防守。':
    mode==='OneSiegeThree'?nationNames[oneSiegeAttacker]+'进攻，其余三国联防。':
    mode==='ThreeSiegeOne'?nationNames[threeSiegeDefender]+'防守，其余三国围攻。':'';
  const strength=siegeMode(mode)?'守方常规兵额'+nextTroopBoost.value+'。':'';
  const pace=store.config;
  try {
    if (!store.snapshot.settled || !pace.prepDurationSeconds) {
      const warning=store.snapshot.settled?'':'将清空当前进度、存招和仅本局的官职，观众需重新入国。';
      const prep=!pace.prepDurationSeconds?'第一位观众入国后立即开战。':'等待新局第一位观众入国后开始备战倒计时。';
      const confirmed = await ElMessageBox.confirm(pair+'新局交战 '+nextDuration.value+'。'+strength+warning+prep, '新局 · '+modeLabels[options.mode],
        { confirmButtonText: '确认开新局', cancelButtonText: '保留当前对局', type: 'warning' }).then(() => true, () => false);
      if (!confirmed) return;
    }
    const latest=await store.api('/api/config');
    if(!store.wsConnected)return;
    if(match!==store.snapshot?.battleId || sourceAtStart!==scopeKey.value || !canOpen.value)return ElMessage.warning('当前局已变化，请重新核对。');
    if(themeDirty.value || before!==fieldKey.value)return ElMessage.warning('当前对阵已变动，请核对国号和攻守后再开局。');
    if(settingsKey(latest)!==settingsKey(pace)){
      store.config=latest;
      return ElMessage.warning('另一页调整了下局设置。请核对时长与难度后再开局。');
    }
    const started=await store.api('/api/match/start', { method: 'POST', body: JSON.stringify(options) });
    await store.refreshAll();
    ElMessage.success('已开启新局 · '+modeLabels[started.mode]);
  } finally { openingMatch.value=false; }
}

async function matchAction(endpoint: 'force-fight'|'pause'|'resume'|'settle'|'open-voting') {
  if(!['force-fight','pause','resume','settle','open-voting'].includes(endpoint))return;
  if(!store.wsConnected || deskBusy.value || store.snapshot?.settled || (endpoint==='settle'&&!canEnd.value))return;
  if(endpoint==='force-fight' && !canFight.value)return;
  const sourceAtRequest=scopeKey.value;
  const stamp=orderStamp(store.snapshot);
  if(!stamp)return ElMessage.warning('正在同步战局，请稍候。');
  pendingOrder.value=endpoint;
  try {
    if(endpoint==='settle'){
      const yes=await ElMessageBox.confirm('结束演练不判胜负，未使用的存招会清空。','提前结束本机演练',
        {confirmButtonText:'结束演练',cancelButtonText:'保留本局',type:'warning'}).then(()=>true,()=>false);
      if(!yes || !canEnd.value)return;
    }
    if(!store.wsConnected || sourceAtRequest!==scopeKey.value || stamp.expectedBattleId!==store.snapshot?.battleId)return ElMessage.warning(eventReason.battle_changed);
    if(store.snapshot.settled)return ElMessage.warning(eventReason.match_settled);
    const path=endpoint==='open-voting'?'/api/diplomacy/open-voting':'/api/match/'+endpoint;
    const body=endpoint==='pause'?{reason:settleForm.pauseReason}:
      endpoint==='open-voting'?{windowSeconds:settleForm.diplomacyWindowSeconds}:{};
    await store.api(path,{method:'POST',body:JSON.stringify({...body,...stamp})});
    await store.refreshAll();
    if(endpoint==='settle')ElMessage.success('已提前结束本机演练，不判胜负。');
  } finally { pendingOrder.value=''; }
}

async function applyNationPreset() {
  if(!themeDirty.value || deskBusy.value || !store.wsConnected || !store.snapshot?.battleId)return;
  const editSides=canEditSides.value;
  if(editSides&&isDuel.value){
    if(!validPair(draftAttacker.value,draftDefender.value))return ElMessage.warning(eventReason.sides_require_1v1);
    if(dropsOccupied.value)return ElMessage.warning(eventReason.duel_nation_occupied);
  } else if(editSides&&Object.values(nationSideForm).filter(x=>x==='Attacker').length!==coalitionSizes[store.snapshot.mode])
    return ElMessage.warning('请分配'+coalitionRules[store.snapshot.mode]);
  nationBusy.value=true;
  try {
    await store.api('/api/nations', {
      method:'PUT',body:JSON.stringify({
        expectedBattleId:store.snapshot.battleId,
        names:themes[nationThemePreset.value] || null,
        sides:editSides ? (isDuel.value ? pairSides(draftAttacker.value,draftDefender.value) : nationSideForm) : null
      })
    });
    await store.refreshAll();
    ElMessage.success(editSides?'已套用本局阵营设置':'已更新国号，攻守保持不变');
  } finally { nationBusy.value=false; }
}

async function saveConfig(){
  if(!store.config || !store.wsConnected || settingsBusy.value || ruleBusy.value || !desired.value || !choicesDirty.value)return;
  controlsRead++;
  settingsBusy.value=true;
  try{
    const current=await store.api('/api/config');
    if(!store.wsConnected)return;
    if(settingsKey(current)!==savedProfile.value){
      store.config=current;
      ElMessage.warning('其他页面已修改设置。点「恢复已保存设置」核对后再选。');
      return;
    }
    const saved=await store.api('/api/config',{method:'PUT',body:JSON.stringify(desired.value)});
    if(!saved?.matchDurationSeconds || settingsKey(saved)!==settingsKey(desired.value))
      throw new Error('请重新读取设置');
    store.config=saved;
    resetChoices();
    ElMessage.success('已保存，开启新局时生效。');
  }catch{ElMessage.error('保存结果尚未确认。请刷新并核对下局时长与难度。');}
  finally{settingsBusy.value=false;}
}

async function saveGiftRules() {
  if (!store.wsConnected || !draftChanged.value || settingsBusy.value || ruleBusy.value || unnamedRule.value || overlappingRules.value || giftDraft.value.length === 0) return;
  if (draftBase.value !== JSON.stringify(store.giftRules)) {
    return ElMessage.warning('另一页已保存新规则。请点「撤销修改」查看最新规则，再重新编辑。');
  }
  controlsRead++;
  ruleBusy.value = true;
  try {
    const origin=scopeKey.value, room=roomNumber.value;
    const current=await store.api('/api/gift-rules?versioned=true');
    if(!store.wsConnected || origin!==scopeKey.value || room!==roomNumber.value) return ElMessage.warning('房间或名册已变，请重新核对礼物设置。');
    if (!current?.revision || !Array.isArray(current.rules))
      return ElMessage.warning('暂时无法核对最新礼物规则，草稿已保留。请刷新规则后重试。');
    if(JSON.stringify(current.rules)!==draftBase.value) {
      store.giftRules=current.rules;
      return ElMessage.warning('另一页已保存新规则。请点「撤销修改」查看最新规则，再重新编辑。');
    }
    const payload=giftPatch(giftDraft.value,current.rules);
    if(!payload || giftDraft.value.some(r=>!giftChoices(r).includes(r.giftName)))
      return ElMessage.warning('请从当前直播间已收到的礼物中选择名称，或恢复原名。');
    const sent=JSON.stringify(giftDraft.value);
    try {
      store.giftRules=await store.api('/api/gift-rules?expectedRevision='+encodeURIComponent(current.revision),
        {method:'PUT',body:JSON.stringify(payload)});
    } catch (error) {
      // A second desk may have won the race after our GET. Keep the draft
      // visible and make "撤销修改" load the newly committed server version.
      const latest=await store.api('/api/gift-rules').catch(()=>null);
      if (Array.isArray(latest)) store.giftRules=latest;
      throw error;
    }
    if (JSON.stringify(giftDraft.value)===sent) resetGiftDraft();
    else draftBase.value=JSON.stringify(store.giftRules);
    if (store.config) for (const spec of timedEffects) store.config[spec.key+'Enabled']=!!store.giftRules.find(r=>r.id===spec.id)?.enabled;
    ElMessage.success(draftChanged.value?'已保存上次提交，还有修改待保存':'已保存，接下来收到的礼物将按新规则生效');
  } finally { ruleBusy.value = false; }
}

function restoreView() {
  return updateCamera({cameraPreset:'overview',focusStrongholdId:null,overviewZoom:0},true);
}
async function updateCamera(patch:Record<string,unknown>,recall=false) {
  if(cameraBusy.value || !store.wsConnected || !store.snapshot?.camera)return;
  const match=store.snapshot.battleId;
  cameraBusy.value=true;
  try {
    const current=await store.api('/api/camera');
    if(!store.wsConnected || match!==store.snapshot?.battleId)return;
    await store.api('/api/camera'+(recall?'?recall=true':''), {
      method:'PUT', body:JSON.stringify({...current,...patch})
    });
    ElMessage.success('镜头设置已发送');
  } finally { cameraBusy.value=false; }
}

async function toggleBlock(p: any) {
  if(!store.wsConnected || !p?.uid || !store.snapshot?.battleId)return;
  const scope=scopeKey.value, battle=store.snapshot.battleId, blocked=!!p.isBlocked;
  if (!p.isBlocked && !await ElMessageBox.confirm('屏蔽后，'+p.nickname+' 暂时不能参与本机战场互动，也不显示在观众排行中。已入账功勋保留。如果结算时仍被屏蔽，本局功勋不计入月榜。'+(p.officeTitle?'已有官职需另行卸任。':'')+'抖音直播间的发言权限不变。','确认屏蔽',
    {confirmButtonText:'屏蔽观众',cancelButtonText:'取消',type:'warning'}).then(()=>true,()=>false))return;
  if(!store.wsConnected || scope!==scopeKey.value || battle!==store.snapshot?.battleId ||
    !store.players.some(q=>q.uid===p.uid && !!q.isBlocked===blocked))
    return ElMessage.info('名册已变，请刷新后核对。');
  await store.api(`/api/players/${encodeURIComponent(p.uid)}/block`, {
    method: 'POST',
    body: JSON.stringify({ blocked: !blocked })
  });
  await store.refreshAll();
}

async function createBackup() {
  if(!store.wsConnected || transition.value)return;
  const original=scopeKey.value;
  const res=await store.api('/api/data/backup',{method:'POST'});
  if(original!==scopeKey.value)return;
  await store.refreshBackups();
  ElMessage.success(`已创建本机备份 · ${res.file}`);
}

async function restoreBackup(fileName: string) {
  if(!canRestore.value)return;
  const match=store.snapshot.battleId,scope=scopeKey.value;
  const ok=await ElMessageBox.confirm('将用「'+fileName+'」替换本机存档，之后新增的记录可能丢失。恢复后重新备战，观众需重新入国。','确认恢复备份',
    {confirmButtonText:'替换本机存档',cancelButtonText:'取消',type:'warning'}).then(()=>true,()=>false);
  if(!ok||!canRestore.value||match!==store.snapshot?.battleId||scope!==scopeKey.value||!store.backups.includes(fileName))return;
  const res = await store.api('/api/data/restore', {
    method: 'POST',
    body: JSON.stringify({ fileName, expectedBattleId: match })
  });
  ElMessage.success('已恢复本月同一来源的备份，请重新核对战局。');
  await store.refreshAll();
}

async function sendInteraction(kind: 'comment' | 'gift' | 'like', override?: string) {
  const v = selectedMockViewer.value;
  if (kind==='comment' && override===undefined && commandBlock.value)return;
  if (!v || !canAct.value || (kind === 'gift' && (!selectedRule.value || needsNation.value))) return;
  const payload: Record<string, unknown> = { userId: v.uid, nickname: v.nickname, expectedBattleId: store.snapshot?.battleId };
  if (kind === 'comment') Object.assign(payload, { content: override ?? mockForm.content, clientDevice: v.device });
  else if (kind === 'gift') Object.assign(payload, { giftName: mockForm.giftName, count: mockForm.giftCount });
  else payload.count = mockForm.likeCount;
  interactionBusy.value = true;
  try {
    const result = await store.api('/api/mock/' + kind, { method: 'POST', body: JSON.stringify(payload) });
    await store.refreshAdapters().catch(()=>{});
    if (!result.accepted) {
      if (result.reason==='live_match_active') protectedMatch.value=String(payload.expectedBattleId);
      if(result.cheerRecorded)ElMessage.info(receipt(result.reason));
      else ElMessage.warning(eventReason[result.reason] || '未能处理，请核对当前演练状态。');
      return;
    }
    if (payload.expectedBattleId!==store.snapshot?.battleId) return ElMessage.info('已切换战局，刚才的操作只影响上一局');
    await refreshPlayers();
    if(result.reason==='already_joined'){ElMessage.info(eventReason.already_joined);return;}
    const person = store.players.find(p => p.uid === v.uid);
    const scope = person?.joinedCurrentMatch && onField(person.nationId) ? nationNames[person.nationId] : '未入国';
    const what=kind==='gift'?displayGift(String(payload.giftName)):kind==='comment'?'指令':'点赞';
    ElMessage.success(v.nickname+' · '+scope+' · '+what+'已收到');
  } finally { interactionBusy.value = false; }
}
const sendMockComment = (content?: string) => sendInteraction('comment', content);
const sendMockGift = () => sendInteraction('gift');
const sendMockLike = () => sendInteraction('like');

const canBurst = computed(()=>!drillLock.value && !interactionBusy.value);
async function sendMockBurst() {
  if (!canBurst.value) return;
  const match = store.snapshot.battleId;
  const before=fieldKey.value;
  const confirmed = await ElMessageBox.confirm('将为'+fieldNations.value.map(n=>n.name).join('、')+'共加入 ' + mockForm.burstCount + ' 名观众' +
    (mockForm.includeGifts ? '，并发送模拟礼物' : '，不带礼物') + '。只会计入演练战绩，是否继续？', '确认批量演练',
    { confirmButtonText: '确认开始', cancelButtonText: '取消', type: 'warning' }).then(() => true, () => false);
  if (!confirmed || !canBurst.value || match!==store.snapshot.battleId) return;
  if(before!==fieldKey.value)return ElMessage.warning('对阵已变动，请重新核对演练人数。');
  interactionBusy.value = true;
  try {
  const result = await store.api('/api/mock/burst', {
    method: 'POST',
    body: JSON.stringify({
      expectedBattleId: match, viewerCount: mockForm.burstCount,
      includeGifts: mockForm.includeGifts,
      includeDiplomacy: store.snapshot?.mode==='DiplomacyWar' && mockForm.includeDiplomacy
    })
  });
  await store.refreshAdapters().catch(()=>{});
  const status='加入 '+result.joined+' 人 · 礼物 '+result.gifts+' 次 · 跳过 '+result.skipped+' 人';
  if(result.reason==='live_match_active') protectedMatch.value=match;
  if(result.reason) ElMessage.warning((eventReason[result.reason] || '演练已停止')+' · '+status);
  else ElMessage.success(status);
  await refreshPlayers();
  } finally { interactionBusy.value = false; }
}

onMounted(() => {
  store.connectWs();
  window.addEventListener('focus',refreshOnFocus);
});
onUnmounted(()=>{store.disconnect();window.removeEventListener('focus',refreshOnFocus);});
</script>

<template>
  <div class="workbench">
    <header class="fenghuo-header">
      <div class="brand-title">
        <span class="brand-badge">四境烽火 · 中控台</span>
        <strong style="font-size: 16px;">{{ modeLabels[store.snapshot?.mode] ?? '正在读取战局' }}</strong>
        <el-tag :type="store.wsConnected ? 'success' : 'danger'" size="small">
          {{ store.wsConnected ? '中控已连接' : '中控重连中' }}
        </el-tag>
        <button class="source-link" :class="{ ready: store.wsConnected && liveConnected && roomNumber && !roomUnconfirmed }"
                @click="activeTab='adapters'" title="查看弹幕服务和抖音房间号">{{ captureLabel }} ›</button>
      </div>
      <button class="desk-source" type="button" :class="{real:source.live}" @click="activeTab=source.drill?'mock':'adapters'">
        {{ !store.wsConnected ? '等待重连' : source.drill ? '本机演练' : source.live ? '直播互动' : feed.waiting ? '等待弹幕服务' : '待接收互动' }}
      </button>
    </header>

    <main style="padding: 18px 20px; max-width: 1480px; margin: 0 auto;">
      <div class="scope-line" role="status">
        <span>{{ sourceNote }}</span>
        <button type="button" @click="activeTab='leaderboards'">{{ source.scope }}功勋 · {{ period }} ›</button>
      </div>
      <FieldLedger :waiting="!!waitingForPlayers" :sync-lost="syncLost" :time="formattedTime" :phase="phaseLabels[store.snapshot?.phase] || '等待战局'" :fighting="inBattle" :flag-seconds="flagSecondsLeft" />

      <el-tabs v-model="activeTab" type="border-card">
        <!-- 1. 战局与阵营总控 -->
        <el-tab-pane label="战局与阵营" name="match">
          <div class="desk-steps">
            <button type="button" class="step-link" @click="activeTab='adapters'">
              <b>核对直播间　›</b>
              <span>{{ roomStep }}</span>
            </button>
            <div><b>观众免费参战</b><span>发送旗上的国号选边（{{ joinWords || '等待读取' }}）。点赞为本国蓄战鼓。</span></div>
            <div><b>{{ store.snapshot?.settled?'本局已结束':inBattle && !syncLost && store.wsConnected?'调兵指令':'本局提示' }}</b><span>{{ battleHint }}</span></div>
          </div>
          <details class="quick-guide">
            <summary>观众怎么玩 · 查看本局指令和礼物效果</summary>
            <p>先发旗上的国号选阵营，再发军令调兵。{{ marchOrders }}。发「冲锋」或「防守」，入国后每人每轮首次最多加 4 点战鼓。</p>
            <p>每局先发国号免费参战。选国前的点赞、发令和礼物只计助威，不会代选阵营。选国后才可发动本国战术。</p>
            <p>入国后才可触发本国加成和主将绝技。备战或暂停时可以存招，其他礼物仅助威。未到再次使用时间、没有合适目标时也会致谢。军令发出后以战场结果为准。</p>
            <div class="gift-guide" v-if="liveRuleNames.length">
              <div v-for="r in liveRuleNames" :key="r.id">
                <strong>{{ displayGift(r.giftName) }}</strong><span>{{ giftEffect(r) }}</span>
                <small v-if="isTimed(r)" class="timed-desc">先入国 · 重复触发只刷新时间</small>
                <small v-if="marshalArt(r)" class="timed-desc">本国共享 · 存招不限，命中才扣，换场保留</small>
                <small v-if="r.unitType==='General' || r.unitType==='Cavalry'">一次连送只派一队，按行军路线决定人数</small>
                <small v-if="isSiege && r.unitType==='Archer'">云津关 · {{ wallHint(r) }}</small>
                <small v-if="r.triggerBroadcast===false">已关闭礼物横幅</small>
                <small v-if="r.cooldownSeconds">再次触发需等 {{ r.cooldownSeconds }} 秒</small>
              </div>
            </div>
            <p v-else>当前没有启用的礼物。可在「礼物与设置」中查看并启用。</p>
            <details v-if="liveRuleNames.some(marshalArt)" class="minor-guide">
              <summary>主将绝技 · 如何存招和选择招式</summary>
              <MarshalArts />
            </details>
          </details>
          <div class="panel-card">
            <div class="office-heading"><h3>本局操作</h3>
              <span v-if="store.snapshot?.settled">本局已结算。请在下方选择玩法，开启新一局。</span>
              <span v-else-if="waitingForPlayers">第一位观众免费选国后才会开战或开始备战倒计时。</span>
              <span v-else-if="store.snapshot?.phase==='Preparing'">点「立即开战」可跳过剩余备战时间，保留已入国的观众。</span>
              <span v-else-if="store.snapshot?.phase==='Paused'">暂停中仍可存招。点「继续本局」恢复原阶段。</span>
              <span v-else>暂停会保留战局。胜负由战况决定。</span>
            </div>
            <div v-if="!store.snapshot?.settled" class="desk-row">
              <el-button type="success" :disabled="deskBusy || !store.wsConnected || !canFight" @click="matchAction('force-fight')">立即开战</el-button>
              <el-select v-model="settleForm.pauseReason" style="width: 202px;" :disabled="deskBusy || !store.wsConnected || store.snapshot?.phase==='Paused'">
                <el-option value="主播战术解说暂停" label="暂停原因 · 主播解说" />
                <el-option value="外交拉票中场暂停" label="暂停原因 · 商议结盟" />
                <el-option value="直播间活动暂停" label="暂停原因 · 直播间活动" />
              </el-select>
              <el-button type="warning" :disabled="deskBusy || !store.wsConnected || (!inBattle && store.snapshot?.phase !== 'Preparing')" @click="matchAction('pause')">暂停本局</el-button>
              <el-button type="primary" :disabled="deskBusy || !store.wsConnected || store.snapshot?.phase !== 'Paused'" @click="matchAction('resume')">继续本局</el-button>
              <template v-if="store.snapshot?.mode==='DiplomacyWar'">
                <el-button type="warning" plain :disabled="deskBusy || !store.wsConnected || !inBattle || freeNations.length<2 || store.snapshot?.diplomacy?.votingOpen" @click="matchAction('open-voting')">
                  {{ freeNations.length<2?'四国均已结盟':store.snapshot?.diplomacy?.votingOpen?'结盟投票中':'开启结盟投票' }}
                </el-button>
              </template>
              <el-button type="danger" plain v-if="canEnd" :disabled="deskBusy || !store.wsConnected"
                @click="matchAction('settle')">提前结束演练</el-button>
            </div>
            <p class="field-note" v-if="!canOpen && store.wsConnected && store.snapshot && store.adapters && !transition">直播对局进行中，请等本局自然结束后再开新局。</p>
            <p class="field-note" v-else-if="store.config && (choicesDirty || !desired)">请先在「礼物与设置」完成下局设置。</p>
            <p v-if="themeDirty" class="field-note draft-tip">本局国号或攻守尚未套用。开新局前请在下方套用或撤销，下一局的编组可单独选择。</p>
            <div class="office-heading next-round"><h3>另开新局</h3><span>下局交战 {{ nextDuration }} · {{ currentDifficulty?.name ?? "待选难度" }}<template v-if="nextSiege"> · 守方常规兵额 {{ nextTroopBoost }}</template>。观众需重新入国，仅本局的官职会失效。</span>
              <el-button text size="small" @click="activeTab='config'">调整下局时长与强度 ›</el-button>
            </div>
            <div class="desk-row">
              <span class="next-mode-label">下局玩法</span>
              <el-select v-model="startForm.mode" style="width: 245px;" aria-label="新局玩法" :disabled="openingMatch">
                <el-option v-for="(label, val) in modeLabels" :key="val" :label="label" :value="val" />
              </el-select>
              <DuelPair v-if="startForm.mode==='DuelSiege'" :attacker="startForm.duelAttacker" :defender="startForm.duelDefender"
                :names="nationNames" :disabled="openingMatch" @change="nextPair" />
              <el-select v-if="startForm.mode === 'ThreeSiegeOne'" v-model="startForm.threeSiegeDefender" :disabled="openingMatch" aria-label="单独防守国" style="width: 170px;">
                <el-option v-for="(label, val) in nationNames" :key="val" :label="'守方 · ' + label" :value="val" />
              </el-select>
              <el-select v-if="startForm.mode === 'OneSiegeThree'" v-model="startForm.oneSiegeAttacker" :disabled="openingMatch" style="width: 170px;" aria-label="单独进攻国">
                <el-option v-for="(label, val) in nationNames" :key="val" :label="'攻方 · ' + label" :value="val" />
              </el-select>
              <span v-if="store.config" class="field-note">{{ store.config.prepDurationSeconds?'备战 '+store.config.prepDurationSeconds+' 秒':'直接开战' }}</span>
              <el-checkbox v-if="startForm.mode === 'DualAlliance'" v-model="startForm.rotateSides" :disabled="openingMatch">对调攻守</el-checkbox>
              <span v-if="startForm.mode === 'DualAlliance'" class="field-note">下局进攻方为{{ startForm.rotateSides ? nationNames.Yan+'、'+nationNames.Zhao : nationNames.Qi+'、'+nationNames.Chu }}</span>
              <el-button type="danger" plain :loading="openingMatch" :disabled="deskBusy || !canOpen || !store.wsConnected || !store.config || settingsBusy || choicesDirty || themeDirty || !desired" @click="startMatch">开启新一局</el-button>
            </div>
          </div>

          <!-- 仅使用预设国号；备战时可调整攻守。 -->
          <div class="panel-card">
            <h3 style="margin-top: 0;">本局国号与攻守</h3>
            <div style="display: flex; gap: 12px; flex-wrap: wrap; align-items: center;">
              <el-select v-model="nationThemePreset" aria-label="本局国号" :disabled="deskBusy || !store.wsConnected || store.snapshot?.settled" placeholder="保留当前国号" style="width: 286px;" size="small">
                <el-option value="warring_states" label="经典战国 · 齐 / 楚 / 燕 / 赵" />
                <el-option value="three_kingdoms" label="三国群雄 · 魏 / 蜀 / 吴 / 群雄" />
                <el-option value="four_guardians" label="四象神军 · 青龙 / 朱雀 / 玄武 / 白虎" />
              </el-select>
              <DuelPair v-if="canEditSides && isDuel" :attacker="draftAttacker" :defender="draftDefender"
                :names="proposedNames" :occupied="occupied" :disabled="deskBusy || !store.wsConnected" @change="currentPair" />
              <template v-else-if="canEditSides">
                <el-select v-for="(label,nid) in proposedNames" :key="nid" v-model="nationSideForm[nid]" :disabled="deskBusy || !store.wsConnected" style="width: 145px;" size="small">
                  <el-option value="Attacker" :label="label + '：进攻方'" />
                  <el-option value="Defender" :label="label + '：防守方'" />
                </el-select>
              </template>
              <el-button type="primary" size="small" :loading="nationBusy" :disabled="deskBusy || !themeDirty||!store.wsConnected"
                @click="applyNationPreset">{{ canEditSides?'套用阵营设置':'更新国号' }}</el-button>
              <el-button v-if="themeDirty" size="small" :disabled="deskBusy" @click="resetNationDraft">撤销阵营改动</el-button>
            </div>
            <p v-if="store.snapshot?.settled" class="field-note">本局结果已确定，国号保留不变。先在上方选择下一局攻守，开局后即可切换国号。</p>
            <p v-else class="field-note">{{ canEditSides?(isDuel?'备战时可互换攻守。已有人入国或仍有存招的国家必须留在本局。':coalitionRules[store.snapshot.mode]+'。') :
              isSiege?'仅备战时可换边。当前修改国号将保留攻守双方。':'本玩法各国独立，不分攻守。' }}
              <span v-if="themeDirty" class="draft-tip">预览中，点「{{ canEditSides?'套用阵营设置':'更新国号' }}」才会更改。</span> 当前入国口令为 {{ joinWords }}。</p>
            <p v-if="legacyWords && !store.snapshot?.settled" class="field-note">沿用旧存档国号。请按旗上的简称入国，{{ legacyWords }}。</p>
          </div>

          <div class="panel-card" v-if="store.snapshot && isSiege">
            <h3 style="margin-top: 0;">攻城进度</h3>
            <p class="field-note">
              青岚渡 → 云津关 → 三印台 → 王旗台。清完关外守军才撞门。渡口和三营各须独占 4 秒并耗尽耐久。<br>
              三营全破后进军王旗台。{{ palaceGuide }}守方兵力耗尽且没有在途援军，攻方连续守台 7 秒即可拔旗。<br>
              <b>守方反击</b>　{{ isDuel?'两国攻城四关均等援 45 秒。':'多国攻城前三关等援 90 秒，王旗台等援 45 秒。' }}双方在本关交手后，守方仍有兵将，所有攻国兵力耗尽且没有援军在途，开始等援。任一攻国派兵即可打断，等援期满仍无援军则守方获胜。<br>
              本国兵尽且没有在途援军时可发令免费整军，云津关关外守方除外。据点状态随战场变化自动更新。
            </p>
            <el-table :data="store.snapshot.strongholds" size="small" border>
              <el-table-column prop="name" label="据点" width="160" />
              <el-table-column prop="stageOrder" label="阶段" width="65" />
              <el-table-column label="现场" min-width="154"><template #default="{ row }">
                {{ objectiveStatus(row) }}
                <div v-if="inBattle && row.status==='Active' && !row.awaitingMarch" class="camp-reading">
                  <template v-if="!store.wsConnected || !store.snapshot.fieldReady || syncLost || (row.id==='wangqitai' && !store.fieldReport)">等待战场同步</template>
                  <template v-else-if="row.id==='yunjinguan'">{{ row.awaitingClearance ? '关外有守军' : '仅撞木可破门' }}</template>
                  <template v-else-if="row.id==='wangqitai'">
                    台内攻 {{ row.attackersPresent || 0 }} · 守 {{ row.defendersPresent || 0 }}
                    <div v-if="flagSecondsLeft !== null"><b>插旗还需 {{ flagSecondsLeft }} 秒</b></div>
                  </template>
                  <template v-else>攻 {{ row.attackersPresent || 0 }} · 守 {{ row.defendersPresent || 0 }}
                    <b v-if="row.waitingForContact"> · 暂缓占领</b>
                    <b v-else-if="row.attackersPresent && !row.defendersPresent"> · 独占 {{row.occupationSeconds || 0}}/4 秒</b>
                  </template>
                </div>
              </template></el-table-column>
              <el-table-column label="当前耐久 / 援防" min-width="240">
                <template #default="{ row }">
                  <el-progress :percentage="Math.min(100, Math.max(0, Math.round(((row.currentHp ?? 0) / Math.max(1, row.maxHp ?? 1)) * 100)))" :status="row.status === 'Breached' ? 'exception' : undefined" />
                  <span style="font-size: 12px; color: #8b949e;">{{ row.currentHp ?? "—" }} / {{ row.maxHp ?? "—" }}（援防 {{ row.shield ?? 0 }}，减伤 {{ Math.round((row.defenseReduction ?? 0) * 100) }}%）</span>
                </template>
              </el-table-column>
            </el-table>
          </div>
          <div v-else-if="store.snapshot" class="panel-card objective">
            <h3>三营归属与积分</h3>
            <p class="field-note">每轮重新争夺三营，每营 25 分。势均力敌时该营无人得分。令1 中军大营 · 令2 左营 · 令3 右营。</p>
            <template v-if="store.snapshot.mode === 'DiplomacyWar'">
              <p class="field-note">每国同时只能有一个盟友，双方互投后共同争营。<template v-if="freeNations.length>=2">投票时，{{ freeNations[0]?.name }}观众可发「盟{{ freeNations[1]?.word }}」，{{ freeNations[1]?.name }}观众可发「盟{{ freeNations[0]?.word }}」。</template><template v-else>待现有盟约到期后可再投票。</template></p>
              <div v-if="alliances.length" class="desk-row" aria-label="当前盟约">
                <el-tag v-for="a in alliances" :key="a.nationA+a.nationB" type="success">{{ nationNames[a.nationA] }}与{{ nationNames[a.nationB] }}已结盟</el-tag>
              </div>
            </template>
            <div class="claims">
              <div v-for="p in store.snapshot.strongholds" :key="p.id">
                <span>{{ p.name }}</span>
                <strong>{{ nationNames[p.ownerNation] || '争夺中' }}</strong>
              </div>
            </div>
            <div class="seal-scores">
              <span v-for="n in store.snapshot.nations" :key="n.id" :style="{borderLeftColor:n.primaryColor}">{{ n.name }}　{{ n.sealScore }} 分</span>
            </div>
          </div>
        </el-tab-pane>

        <!-- 2. 直播采集 -->
        <el-tab-pane label="弹幕服务" name="adapters">
          <DyHubCapture />
          <section class="panel-card thanks">
            <div class="office-heading">
              <h3>本局助威</h3><span>仅显示本局署名和处理结果。发出军令后，以实际战况为准。</span>
            </div>
            <div class="count-strip">
              <span>共收到 <b>{{ store.snapshot?.cheerTotal ?? 0 }}</b> 份助威</span>
              <span>点赞 {{ store.snapshot?.cheerLikes ?? 0 }}</span>
              <span>弹幕 {{ store.snapshot?.cheerComments ?? 0 }}</span>
              <span>礼物 {{ store.snapshot?.cheerGifts ?? 0 }}</span>
            </div>
            <div v-if="recentCheers.length" class="receipt-log">
              <div v-for="(log,index) in recentCheers" :key="log.sequence || index">
                <time>{{ showClock(log.timestamp) }}</time><span>{{ log.kind }}</span>
                <b>{{ log.nickname }}</b><span>{{ log.reason }}</span>
              </div>
            </div>
            <p class="field-note" v-else>{{ source.drill?'本局为演练。可在「本机演练」试发互动。':'尚未收到助威，请在上方核对房间和弹幕服务。' }}</p>
          </section>
        </el-tab-pane>

        <!-- 3. 竖屏直播与 3D 镜头控制 -->
        <el-tab-pane label="直播镜头" name="camera">
          <div class="panel-card">
            <h3 style="margin-top: 0;">手机直播 · 3:4 竖屏镜头</h3>
            <el-form label-width="150px" style="max-width: 760px;" :disabled="cameraBusy || !store.wsConnected || !store.snapshot?.camera">
              <el-form-item label="观众端画面比例">
                <strong>推荐竖屏 3:4</strong>　直播画布建议 1080 × 1440。下方 15% 留给评论，右侧留给互动按钮。
              </el-form-item>
              <el-form-item label="战场窗口快捷键">
                <div>点击战场窗口后，按 F9 打开中控，按 M 静音或恢复声音，按 F5 轮换机位。<details class="minor-guide"><summary>开播前预览战斗和礼物效果</summary>先断开弹幕服务并停止重试。仅在无人入国、没有收到过直播或演练互动的备战局可用。若已有互动，等下一局空场时再预览。按 F8 连播 11 种默认礼物，主将上场后可看绝技。F6 轮播玩法，F7 预览当前玩法，也可能触发绝技。按住 Shift 加数字 1 至 9 或 0 单看原 10 种，9 为刀枪加速，0 为全军强击。演武不计战绩。开播前请先结束演武，有人入国或接通弹幕服务时也会自动结束。</details></div>
              </el-form-item>
              <el-form-item label="镜头角度">
                <el-radio-group :model-value="cameraForm.cameraPreset" @change="updateCamera({cameraPreset:$event})">
                  <el-radio-button value="overview">战场纵深全景</el-radio-button>
                  <el-radio-button value="stronghold">聚焦交战城关</el-radio-button>
                  <el-radio-button value="follow">低空跟随冲锋</el-radio-button>
                  <el-radio-button value="closeup">城门/营地特写</el-radio-button>
                </el-radio-group>
              </el-form-item>
              <el-form-item label="全景缩放">
                <el-radio-group :model-value="cameraForm.overviewZoom" :disabled="cameraForm.cameraPreset !== 'overview'" @change="updateCamera({overviewZoom:$event})">
                  <el-radio-button :value="1">1.00× 广角</el-radio-button>
                  <el-radio-button :value="0">手机默认 1.18×</el-radio-button>
                  <el-radio-button :value="1.28">1.28× 近景</el-radio-button>
                </el-radio-group>
                <el-button style="margin-left: 10px" @click="restoreView">恢复自动全景</el-button>
                <div class="field-note">在战场上拖动旋转、滚轮缩放，按 R 或中键恢复自动机位。调画质不会重置手动视角。</div>
              </el-form-item>
              <el-form-item label="指定聚焦据点">
                <el-select :model-value="cameraForm.focusStrongholdId" style="width: 260px;" @change="updateCamera({focusStrongholdId:$event==='auto'?null:$event})">
                  <el-option value="auto" label="自动聚焦当前交战据点" />
                  <el-option v-for="sh in (store.snapshot?.strongholds ?? [])" :key="sh.id" :value="sh.id" :label="sh.name" />
                </el-select>
                <div class="field-note">可指定镜头优先看的据点。未到达或已失守的据点仍使用自动机位。</div>
              </el-form-item>
              <el-form-item label="画面和特效">
                <el-select :model-value="cameraForm.qualityLevel" style="width: 170px; margin-right: 12px;" @change="updateCamera({qualityLevel:$event})">
                  <el-option label="画质 · 极高" value="high" />
                  <el-option label="画质 · 均衡" value="medium" />
                  <el-option label="画质 · 流畅推流" value="low" />
                </el-select>
                <el-select :model-value="cameraForm.vfxLevel" style="width: 170px;" @change="updateCamera({vfxLevel:$event})">
                  <el-option label="特效 · 全开" value="high" />
                  <el-option label="特效 · 适中" value="medium" />
                  <el-option label="特效 · 精简" value="low" />
                </el-select>
              </el-form-item>
              <el-form-item label="显示遮挡参考线">
                <el-switch :model-value="cameraForm.showSafeZones" @change="updateCamera({showSafeZones:$event})" />
                <span style="margin-left: 10px; font-size: 12px; color: #8b949e;">开启后在手机竖屏上标出底部 15% 评论区与右侧点赞按钮避让框</span>
              </el-form-item>
            </el-form>
          </div>
        </el-tab-pane>

        <el-tab-pane label="功勋榜" name="leaderboards">
          <section class="panel-card">
            <div class="office-heading"><h3>{{ source.scope }}功勋</h3><span>{{ period }}</span></div>
            <p class="field-note" v-if="transition">上月的战局还在收尾。本局不计入本月功勋，结束后请开启新局。</p>
            <p class="field-note" v-else>本局结束后计入本月功勋，月末到期。直播与演练分开记录。功勋等级不增加战斗属性。</p>
            <el-radio-group v-model="rankSubTab" aria-label="选择功勋范围">
              <el-radio-button value="match">本局观众</el-radio-button>
              <el-radio-button value="month">本月观众</el-radio-button>
              <el-radio-button value="nationHist">本月各国观众</el-radio-button>
              <el-radio-button value="nationContrib">本月各国战绩</el-radio-button>
            </el-radio-group>
            <p class="field-note" v-if="!ledger || !store.wsConnected">正在读取本期功勋…</p>
            <el-table v-else-if="rankSubTab==='match' || rankSubTab==='month'" :key="scopeKey+rankSubTab" class="merit-list"
              :data="rankSubTab==='match'?(ledger.currentMatchTop ?? []).filter((p:any)=>onField(p.nationId)):(ledger.seasonTop ?? [])"
              size="small" empty-text="暂时没有功勋记录">
              <el-table-column prop="rank" label="名次" width="72"/>
              <el-table-column prop="nickname" label="观众" min-width="150"/>
              <el-table-column label="所属国" width="100"><template #default="{row}">{{ nationNames[row.nationId] || '未入国' }}</template></el-table-column>
              <el-table-column prop="merit" :label="rankSubTab==='match'?'本局功勋':'本月功勋'" width="125"/>
            </el-table>
            <div v-else-if="rankSubTab==='nationHist'" class="nation-boards">
              <article v-for="(label,nid) in nationNames" :key="scopeKey+nid">
                <h4>{{ label }}</h4>
                <el-table :data="ledger.nationHistoricalTop?.[nid] ?? []" size="small" empty-text="本月尚无记录">
                  <el-table-column prop="rank" label="名次" width="65"/>
                  <el-table-column prop="nickname" label="观众"/>
                  <el-table-column prop="merit" label="本月功勋" width="110"/>
                </el-table>
              </article>
            </div>
            <el-table v-else :data="ledger.nationContributions ?? []" size="small" class="merit-list" empty-text="尚无本月战绩">
              <el-table-column prop="rank" label="名次" width="72"/>
              <el-table-column prop="nationName" label="国家"/>
              <el-table-column prop="totalMerit" label="本月功勋" min-width="108"/>
              <el-table-column prop="wins" label="胜场" width="80"/>
              <el-table-column prop="losses" label="负场" width="80"/>
            </el-table>
          </section>
        </el-tab-pane>

        <el-tab-pane label="观众与官职" name="players">
          <OfficeDialog :key="scopeKey" ref="officeDialog" :refresh="refreshPlayers" />
          <div class="panel-card">
            <div class="office-heading">
              <h3>观众名册</h3>
              <span>{{ source.scope }}名册 · {{ period }}。在观众所在行点「任免」，可授职、调整任期或卸任。官职只用于称号与播报。</span>
            </div>
            <div class="office-row">
              <el-input v-model="playerFilter.query" clearable placeholder="搜索昵称" aria-label="搜索昵称" style="width:190px" size="small" />
              <span>筛选国家：</span>
              <el-select v-model="playerFilter.nation" style="width: 130px;" size="small">
                <el-option value="ALL" label="全部参战国" />
                <el-option v-for="n in fieldNations" :key="n.id" :label="n.name" :value="n.id" />
                <el-option v-if="hasInactiveRoster" value="REST" label="未出战旧名册" />
              </el-select>
              <span>状态筛选：</span>
              <el-select v-model="playerFilter.status" style="width: 140px;" size="small">
                <el-option value="ALL" label="全部观众" />
                <el-option value="OFFICER" label="现任官员" />
                <el-option value="ACTIVE" label="本局已参战" />
                <el-option value="IDLE" label="本局未参战" />
                <el-option value="BLOCKED" label="已屏蔽" />
              </el-select>
              <el-button size="small" @click="refreshPlayers">刷新名册（共 {{ filteredPlayers.length }} 人）</el-button>
            </div>
            <p v-if="hasInactiveRoster" class="field-note">{{ playerFilter.nation==='REST'?'这些观众的原属国本局未出战。原有官职卸任后，观众可自行选国。':'找不到上局观众？在国家筛选中选「未出战旧名册」，可核对官职与卸任。' }}</p>
            <el-table :data="filteredPlayers" row-key="uid" size="small" border max-height="600" empty-text="没有符合条件的观众">
              <el-table-column label="昵称 · 本局状态" width="148">
                <template #default="{ row }">
                  <div style="overflow-wrap:anywhere">{{ row.nickname }}</div>
                  <span :style="{color: row.isBlocked ? '#f18d78' : row.joinedCurrentMatch ? '#86dcb1' : '#a4afbe'}">
                    {{ row.isBlocked ? '已屏蔽' : row.joinedCurrentMatch ? '已参战' : '未参战' }}
                  </span>
                </template>
              </el-table-column>
              <el-table-column label="所属阵营" width="115">
                <template #default="{ row }">{{ nationNames[row.nationId] || '未入国' }}</template>
              </el-table-column>
              <el-table-column prop="rankTitle" label="功勋等级" width="94" />
              <el-table-column label="现任官职 · 任期" min-width="165">
                <template #default="{ row }"><span :class="{ 'office-current': row.officeTitle }">{{ officeLabel(row) }}</span></template>
              </el-table-column>
              <el-table-column prop="matchMerit" label="本局" width="80" />
              <el-table-column prop="seasonMerit" label="本月" width="80" />
              <el-table-column label="快捷操作" width="180" fixed="right">
                <template #default="{ row }">
                  <el-button size="small" type="warning" :aria-label="'任免 · '+row.nickname+' · '+nationNames[row.nationId]"
                    :disabled="!store.wsConnected || ((row.isBlocked || !onField(row.nationId)) && !row.officeTitle)" @click="officeDialog?.open(row)">{{ onField(row.nationId)?'任免':'卸任' }}</el-button>
                  <el-button size="small" :type="row.isBlocked ? 'success' : 'danger'" plain
                    :aria-label="(row.isBlocked ? '解封' : '屏蔽')+' · '+row.nickname+' · '+nationNames[row.nationId]"
                    :disabled="!store.wsConnected" @click="toggleBlock(row)">
                    {{ row.isBlocked ? '解封' : '屏蔽' }}
                  </el-button>
                </template>
              </el-table-column>
            </el-table>
          </div>
        </el-tab-pane>

        <el-tab-pane label="礼物与设置" name="config">
          <section class="panel-card choices">
            <div class="office-heading"><h3>下局设置</h3><span>本局交战 {{ lockedDuration }}。保存的设置从新局生效。</span></div>
            <div class="choice-line">
              <label>交战时长
                <el-select v-model="choices.duration" :disabled="settingsBusy || !store.wsConnected" aria-label="交战时长">
                  <el-option v-for="m in minutes" :key="m" :value="m*60" :label="m+' 分钟'"/>
                </el-select>
              </label>
              <label>备战倒计时
                <el-select v-model="choices.preparation" :disabled="settingsBusy || !store.wsConnected" aria-label="备战倒计时">
                  <el-option v-for="n in prep" :key="n" :value="n" :label="n?n+' 秒':'直接开战'"/>
                </el-select>
              </label>
              <span>首位观众入国后开始倒计时。选择「直接开战」时，首位观众入国即开战。</span>
            </div>
            <h4>攻防难度</h4>
            <div class="difficulty-grid" role="group" aria-label="下局攻防难度">
              <button v-for="d in presets" :key="d.id" :aria-pressed="choices.difficulty===d.id"
                :disabled="settingsBusy || !store.wsConnected" @click="choices.difficulty=d.id">
                <strong>{{ d.name }}</strong><span>{{ d.guide }}</span>
              </button>
            </div>
            <p class="field-note">攻城时，时长与难度共同影响据点耐久，难度还决定守军增幅。四国夺印和合纵连横没有守军增幅，难度越高，同样的额外支援在争营时折算的助力越少。每次评定时，一国在同一营地最多获得相当于一名观众四分之一的额外助力。</p>
            <div class="desk-row">
              <el-button type="primary" :disabled="!store.wsConnected || !choicesDirty || !desired || settingsBusy || ruleBusy" :loading="settingsBusy" @click="saveConfig">保存下局设置</el-button>
              <el-button :disabled="settingsBusy || !store.wsConnected" @click="resetChoices">恢复已保存设置</el-button>
              <span class="field-note">{{ !desired?'请选择列出的时长和难度':choicesDirty?'有修改待保存':'已保存 · '+nextDuration+' · '+currentDifficulty?.name }}</span>
            </div>
          </section>
          <section class="panel-card">
            <div class="office-heading"><h3>礼物与战场表现</h3><span>只核对直播间原名和启停。未启用、已停用或未匹配的礼物只计助威，不触发战术。</span></div>
            <p class="field-note" v-if="!roomNumber || roomUnconfirmed || !liveConnected">暂未确认直播间。可先查看效果与启停状态，接通后根据收到的礼物核对名称。</p>
            <p class="field-note" v-else>直播间 {{ roomNumber }} · 已收到 {{ roomGifts.length }} 种礼物。下拉选择收到的原名，保存后按新设置识别。</p>
            <p class="field-note" v-if="unseenNames.length">暂未匹配的礼物有 {{ unseenNames.join('、') }}。未匹配战术也能助威。</p>
            <div class="gift-table">
              <article v-for="row in giftDraft" :key="row.id" class="gift-row" :class="{disabled:!row.enabled}">
                <span class="gift-part">{{ giftPart(row) }}</span>
                <div>
                  <strong>{{ displayGift(row.giftName) }}</strong><span>{{ giftEffect(row) }}</span>
                  <small v-if="row.cooldownSeconds">再次使用间隔 {{ row.cooldownSeconds }} 秒</small>
                  <small v-if="isTimed(row)">仅本国有效 · 再次触发只刷新时间</small>
                  <small v-if="row.unitType==='Archer'">云津关 · {{ wallHint(row) }}</small>
                  <small v-if="marshalArt(row)">本国共用，存招不限。命中扣招，本局结束后清空。</small>
                </div>
                <el-select v-model="row.giftName" :aria-label="giftPart(row)+'的直播间原名'"
                  :disabled="ruleBusy || !store.wsConnected || !liveConnected || !roomGifts.length || roomUnconfirmed">
                  <el-option v-for="name in giftChoices(row)" :key="name" :value="name" :label="'原名 · '+name"/>
                </el-select>
                <el-switch v-model="row.enabled" :disabled="ruleBusy || !store.wsConnected" :aria-label="'启用'+displayGift(row.giftName)"
                  active-text="启用" inactive-text="停用"/>
              </article>
            </div>
            <div class="desk-row gift-submit" role="status">
              <el-button type="primary" :loading="ruleBusy" :disabled="!store.wsConnected || !draftChanged || !giftDraft.length || settingsBusy || overlappingRules || unnamedRule"
                @click="saveGiftRules">保存礼物设置</el-button>
              <el-button :disabled="ruleBusy" @click="resetGiftDraft">撤销修改</el-button>
              <span>{{ overlappingRules?'同一名称只能对应一种战术':draftChanged?'有修改待保存':'已启用 '+draftCount+' 项' }}</span>
            </div>
            <details class="minor-guide" v-if="giftDraft.some(marshalArt)"><summary>查看三种主将绝技</summary><MarshalArts /></details>
          </section>
        </el-tab-pane>

        <!-- 7. 离线模拟测试台（全下拉选择观众、指令、礼物与规模） -->
        <el-tab-pane label="本机演练" name="mock">
          <div v-if="drillLock" class="action-scope" role="status"><strong>演练暂不可用</strong>{{ drillLock }}
            <el-button v-if="feed.active" size="small" @click="activeTab='adapters'">查看弹幕服务</el-button>
          </div>
          <div class="panel-card">
            <div class="simulation-heading">
              <h3>模拟一名观众</h3>
              <span>仅记入本机演练，不影响直播功勋，不向抖音发送互动，不产生消费。</span>
              <el-button v-if="store.snapshot?.phase === 'Preparing'" size="small" type="success" plain :disabled="deskBusy || !!drillLock || !canFight" @click="matchAction('force-fight')">立即开战</el-button>
              <el-button v-else-if="store.snapshot?.phase === 'Paused'" size="small" :disabled="deskBusy || !!drillLock" @click="matchAction('resume')">继续本局</el-button>
            </div>
            <div class="action-scope">
              <strong>{{ selectedMockViewer?.nickname || '请重选观众' }}</strong>
              <span>{{ liveViewer?.joinedCurrentMatch && onField(liveViewer.nationId) ? nationNames[liveViewer.nationId]+' · 已参战' : '本局尚未入国' }}</span>
              <el-tag :type="inBattle && !syncLost && store.wsConnected ? 'success' : 'warning'">{{ !store.wsConnected?'中控重连中':syncLost?'等待战场同步':phaseLabels[store.snapshot?.phase] || '等待状态' }}</el-tag>
              <span v-if="liveViewer?.isBlocked">该观众已屏蔽，请先解封</span>
              <span v-else-if="idleOffice">原属国未出战。请在「观众与官职」的未出战旧名册卸任，或改选其他演练观众。</span>
              <span v-else-if="store.snapshot?.phase === 'Paused'">暂停期间可以存招，继续本局后才会出招。</span>
              <span v-else-if="store.snapshot?.settled">本局已结算，请先开启新一局</span>
              <span v-else-if="syncLost">请等战场画面同步后再查看演练效果。</span>
              <span v-else-if="!inBattle">{{ liveViewer?.joinedCurrentMatch?'已入国，可提前存招。':'先选国，入国后可提前存招。' }}入国后可点「立即开战」或等待倒计时结束。</span>
              <span v-else-if="!liveViewer?.joinedCurrentMatch">先选国再演练。点赞、发令和礼物需要先免费入国才能触发本国战术。</span>
            </div>
            <div style="display: flex; gap: 10px; flex-wrap: wrap; align-items: center; margin-bottom: 12px;">
              <el-select v-model="mockForm.selectedViewerUid" filterable placeholder="重新选择观众" style="width: 280px;">
                <el-option-group label="预设演练角色">
                  <el-option v-for="v in presetMockViewers" :key="v.uid" :value="v.uid" :label="v.nickname + ' · ' + (v.device === 'mobile' ? '手机观众' : '电脑观众')" />
                </el-option-group>
                <el-option-group v-if="additionalViewers.length > 0" label="批量演练中的角色">
                  <el-option v-for="p in additionalViewers" :key="p.uid" :value="p.uid" :label="`${p.nickname} (${nationNames[p.nationId]})`" />
                </el-option-group>
              </el-select>

              <el-select v-model="mockForm.content" aria-label="演练指令" placeholder="请选择演练指令" style="width: 260px;">
                <el-option-group v-for="grp in commandOptionGroups" :key="grp.label" :label="grp.label">
                  <el-option v-for="opt in grp.options" :key="opt.value" :value="opt.value"
                    :disabled="(opt.value.startsWith('盟') && !canVote) || selectableNations.some(n=>n.word===opt.value && !!joinBlock(n.id))"
                    :label="opt.value.startsWith('令') ? opt.value + ' · '+ commandNames[Number(opt.value.slice(-1))-1] : opt.label" />
                </el-option-group>
              </el-select>

              <el-button type="primary" :disabled="!canAct || !mockForm.content || !!commandBlock" @click="sendMockComment()">{{ commandBlock || '发送所选指令' }}</el-button>
            </div>

            <div style="display: flex; gap: 8px; flex-wrap: wrap; align-items: center; margin-bottom: 14px;">
              <span style="font-size: 12px; color: #8b949e;">点一下即发送</span>
              <el-button v-for="n in selectableNations" :key="n.id" size="small" :disabled="!canAct || !!joinBlock(n.id)" :title="joinBlock(n.id)"
                @click="sendMockComment(n.word)">{{ joinBlock(n.id)==='已入国'?'已入':liveViewer?.joinedCurrentMatch?'转入':'入' }}{{ n.name }}</el-button>
              <el-button size="small" type="success" plain :disabled="!canAct" @click="sendMockComment('令1')">令1 {{ commandNames[0] }}</el-button>
              <el-button size="small" type="success" plain :disabled="!canAct" @click="sendMockComment('令2')">令2 {{ commandNames[1] }}</el-button>
              <el-button size="small" type="success" plain :disabled="!canAct" @click="sendMockComment('令3')">令3 {{ commandNames[2] }}</el-button>
              <template v-if="store.snapshot?.mode==='DiplomacyWar'">
                <el-button v-for="n in voteOptions" :key="n.id" size="small" type="warning" plain
                  :disabled="!canAct || !canVote" @click="sendMockComment('盟'+n.word)">发 盟{{ n.word }}</el-button>
              </template>
            </div>

            <div class="drill-send">
              <el-select v-model="mockForm.giftName" aria-label="模拟礼物名称" placeholder="选择已启用的礼物" style="width: 166px;">
                <el-option v-for="r in liveRuleNames" :key="r.id" :label="displayGift(r.giftName)+(marshalArt(r)?' · 绝技':'')" :value="r.giftName" />
              </el-select>
              <el-select v-model="mockForm.giftCount" aria-label="模拟送礼数量" :disabled="!selectedRule" style="width: 126px;">
                <el-option v-for="n in [1,3,5,10,52]" :key="n" :value="n" :label="n===1?'1 份 · 单发':n+' 份 · 连送'" />
              </el-select>
              <el-button type="warning" :disabled="!selectedRule || !canAct || needsNation" @click="sendMockGift">模拟送礼 ×{{ mockForm.giftCount }}</el-button>
              <small>换礼物或换观众，数量自动回到 1 份</small>
            </div>
            <div class="drill-send drill-likes">
              <el-select v-model="mockForm.likeCount" aria-label="模拟点赞次数" aria-describedby="like-effect" :disabled="!participantReady || interactionBusy" style="width: 244px;">
                <el-option v-for="o in likeOptions" :key="o.count" :value="o.count" :label="o.label"/>
              </el-select>
              <el-button type="success" :disabled="!canAct" @click="sendMockLike">模拟点赞</el-button>
              <small id="like-effect" role="status">{{ likeNote }}</small>
            </div>
            <p v-if="store.snapshot?.mode==='DiplomacyWar'" class="field-note">
              {{ !liveViewer?.joinedCurrentMatch?'先加入一个国家，再参加结盟投票。':!voteOptions.length?'本国已有盟约，请等盟约到期。':canVote?'投票已开放，可向尚未结盟的国家发出盟令。':'交战期间可在「战局与阵营」开启结盟投票。' }}
            </p>
            <p v-if="draftChanged" class="field-note">礼物设置有未保存的修改。此处仍按上次保存的规则执行。</p>
            <div v-if="selectedRule" class="expected" aria-live="polite">
              <strong>{{ displayGift(selectedRule.giftName) }} ×{{ mockForm.giftCount }}</strong>
              <span v-if="drillLock">当前不能模拟送礼。已配置{{ giftEffect(selectedRule) }}。</span>
              <span v-else-if="!selectedMockViewer || liveViewer?.isBlocked || idleOffice">请先选择可以参加演练的观众。</span>
              <span v-else-if="needsNation">请先用这位观众免费发国号入国。{{ marshalArt(selectedRule)?chargePreview(mockForm.giftCount):'交战时可触发'+giftEffect(selectedRule)+'。' }}</span>
              <span v-else-if="marshalArt(selectedRule)">{{ chargePreview(mockForm.giftCount) }}</span>
              <span v-else-if="!inBattle">当前仅助威。交战时有合适目标可触发{{ giftEffect(selectedRule) }}。</span>
              <span v-else-if="isTimed(selectedRule)">{{ giftEffect(selectedRule) }}。请看战场顶部本国的倒计时。</span>
              <span v-else-if="(selectedRule.tier === 'Guard' || selectedRule.unitType === 'ShieldGuard') && (!selectedRule.shieldOrHealValue || !selectedRule.maxHpPercentCap)">当前没有援防效果，只计助威。</span>
              <span v-else-if="selectedRule.tier === 'Guard' || selectedRule.unitType === 'ShieldGuard'">
                攻城守方增加据点援防。攻方与其他玩法为本国兵将减伤 12 秒，最多减伤 12%，再次触发刷新时长。
              </span>
              <span v-else-if="selectedRule.unitType === 'Archer'">普通箭雨由在场弓手对射程内的目标施放，不增派弓手。</span>
              <span v-else-if="squadPreview">{{ squadPreview }}</span>
              <span v-else>{{ giftEffect(selectedRule) }}</span>
              <small v-if="squadPreview && !inBattle">交战时，{{ squadPreview }}</small>
              <small v-if="selectedRule.unitType==='General'">主将出战时鼓舞本国士气，最多 +{{ store.config?.generalMoraleGain ?? 30 }}，满值 100。</small>
              <small v-if="selectedRule.unitType==='Cavalry'">骑兵从己方营地出发，优先迎战敌骑。</small>
              <small v-if="isTimed(selectedRule)" class="timed-desc">只给本国加成，不加兵、不加士气。连送不叠强度，重复触发只刷新时间。</small>
              <small v-if="selectedRule.triggerBroadcast===false">这款礼物的播报横幅已关闭，战斗效果保留。</small>
              <small v-if="selectedRule.cooldownSeconds">同一人再次触发需等 {{ selectedRule.cooldownSeconds }} 秒，期间仅助威。</small>
            </div>
            <p v-if="!selectedRule" class="field-note">{{ liveRuleNames.length?'请选择一项已启用的礼物。':'当前没有启用的礼物，可到「礼物与设置」启用并保存。' }}</p>
            <template v-if="marshalArt(selectedRule)">
              <p class="field-note">本机演练可先选国、存招。交战后再用骑将礼物召将，主将接敌后才会出招。只想看动作，先断开弹幕、停止重试，在空备战局按 F8。本局有过直播或演练互动，就要等下一局。</p>
              <MarshalArts />
            </template>
            <p v-if="isSiege && selectedRule?.unitType === 'Archer' && selectedRule.tier !== 'Guard'" class="field-note">
              云津关 · {{ wallHint(selectedRule) }}。抵达关前执行，城门破后停止。投手倒下可中断尚未出手的投放，其他战场仍为弓兵箭雨。
            </p>
            <p v-if="selectedRule?.unitType === 'Infantry' && selectedRule.tier !== 'Guard'" class="field-note">
              {{ isSiege?'攻方抵达后先消耗据点援防，再扣耐久。守方可增加援防。':'为本国正在争夺的营地助阵。' }}
              援兵分批进场。有援兵在路上时，「已到 / 在途」分别是本国仍在场的增援步兵和排队进场的步兵。全部到场后只显示「在场援兵」。人数合计各批尚存的增援步兵，不含常规兵、骑兵和主将。
            </p>
          </div>

          <div class="panel-card">
            <h3 style="margin-top: 0;">批量加入模拟观众</h3>
            <p class="field-note">观众均分到{{ fieldNations.map(n=>n.name).join('、') || '本局参战国' }}，实际出战兵力有上限。勾选模拟送礼后，每人最多 1 种，每种 1 份，人数足够时覆盖全部已启用礼物。</p>
            <div style="display: flex; gap: 12px; align-items: center; flex-wrap: wrap;">
              <el-select v-model="mockForm.burstCount" style="width: 250px;">
                <el-option v-for="count in [12,40,120,240,500]" :key="count" :value="count" :label="count+' 人'+(fieldNations.length?' · 每国 '+count/fieldNations.length+' 人':'')" />
              </el-select>
              <el-checkbox v-model="mockForm.includeGifts">同时模拟送礼</el-checkbox>
              <el-checkbox v-if="store.snapshot?.mode==='DiplomacyWar'" v-model="mockForm.includeDiplomacy">同时模拟结盟投票</el-checkbox>
              <el-button type="danger" :disabled="!canBurst" :loading="interactionBusy" @click="sendMockBurst">开始批量演练</el-button>
            </div>
          </div>
        </el-tab-pane>

        <!-- 8. 本地备份、导出与恢复 -->
        <el-tab-pane label="备份与导出" name="data">
          <div class="panel-card">
            <h3>{{ source.scope }} · 本机备份</h3>
            <p class="field-note">{{ period }}。只列出本月同一来源、同一房间的备份。战局结束或备战尚无人入国时可恢复，恢复后重新备战。导出仅含本月各国功勋与胜负汇总，不含个人资料。</p>
            <div style="display: flex; flex-wrap: wrap; gap: 12px; margin-bottom: 14px;">
              <el-button type="primary" :disabled="!store.wsConnected || transition" @click="createBackup">创建本机备份</el-button>
              <el-button tag="a" href="/api/data/export/csv" target="_blank">导出本月阵营汇总（CSV）</el-button>
              <el-button tag="a" href="/api/data/export/json" target="_blank">导出本月阵营汇总（JSON）</el-button>
            </div>
            <el-table :data="store.backups.map(f => ({ fileName: f }))" size="small" border>
              <el-table-column prop="fileName" label="备份文件" />
              <el-table-column label="操作" width="150">
                <template #default="{ row }">
                  <el-button size="small" type="danger" plain :disabled="!canRestore" @click="restoreBackup(row.fileName)">恢复此备份</el-button>
                </template>
              </el-table-column>
            </el-table>
          </div>
        </el-tab-pane>
      </el-tabs>
    </main>
  </div>
</template>
