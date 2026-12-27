// Run locally with Node 22.18+. No browser, websocket, service, viewer actions or storage.
import assert from 'node:assert/strict';
import { defaultMatch, nationIds, orderStamp, pairSides, participants, reservedNations, siegeMode, troopBoost, validPair } from '../src/match.ts';
assert.deepEqual(defaultMatch,{mode:'DuelSiege',duelAttacker:'Qi',duelDefender:'Zhao'});
for(const a of nationIds)for(const d of nationIds){
  assert.equal(validPair(a,d),a!==d);
  if(a===d)continue;
  const assignments=pairSides(a,d);
  assert.equal(Object.values(assignments).filter(side=>side==='Neutral').length,2);
  const data={mode:'DuelSiege',nations:[...nationIds].reverse().map(id=>({id,name:id,side:assignments[id],activePlayers:id===d?0:1}))};
  assert.deepEqual(participants(data).map(n=>n.id),[a,d]);
  for(const total of [12,40,120,240,500])assert.equal(total/participants(data).length,total/2);
  data.nations.forEach(n=>n.activePlayers=1);
  data.nations.forEach(n=>n.activePlayers=0);
}
assert.equal(validPair('Chu','Fake'),false);
assert.equal(participants({mode:'DuelSiege',nations:[]}).length,0);
assert.equal(participants({mode:'DuelSiege',nations:nationIds.map(id=>({id,side:'Attacker'}))}).length,0);
for(const mode of ['FourSeals','DiplomacyWar']) {
  const data={mode,nations:nationIds.map(id=>({id,side:'Independent'}))};
  assert.equal(siegeMode(mode),false);
  assert.equal(participants(data).length,4);
}
for(const count of [1,2,3]){
  const mode=count===1?'OneSiegeThree':count===2?'DualAlliance':'ThreeSiegeOne';
  const data={mode,nations:nationIds.map((id,i)=>({id,side:i<count?'Attacker':'Defender',activePlayers:1}))};
  assert.equal(siegeMode(mode),true);
  assert.equal(participants(data).length,4);
  data.nations[0].activePlayers=0;
}
for(const [m,expected] of [[1,'与攻方相同'],[1.25,'+25%'],[1.125,'+12.5%'],[2,'+100%'],[2.1,'待同步'],[undefined,'待同步']])
  assert.equal(troopBoost(m),expected);
console.log('PASS · 12 种攻守组合、六种玩法、人数分组、守军兵额');

import {parse,compileScript} from 'vue/compiler-sfc';
import {createSSRApp,reactive} from 'vue';
import {renderToString} from 'vue/server-renderer';
import {readFileSync} from 'node:fs';
import {createRequire} from 'node:module';
import ts from 'typescript';
import * as match from '../src/match.ts';
const path='src/FieldLedger.vue';
const req=createRequire(import.meta.url);
const parsed=parse(readFileSync(path,'utf-8'),{filename:path});
const source=compileScript(parsed.descriptor,{id:'dry',inlineTemplate:true,templateOptions:{ssr:true}}).content;
const compiled=ts.transpileModule(source,{compilerOptions:{target:ts.ScriptTarget.ES2022,module:ts.ModuleKind.CommonJS}}).outputText;
const model=reactive({wsConnected:true,fieldReport:{nations:{}},snapshot:{battleId:'local',mode:'DuelSiege',counterattackSeconds:13,defenderTroopMultiplier:1.25,
  nations:match.nationIds.map(id=>({id,side:match.pairSides('Yan','Chu')[id],name:id,shortName:id,activePlayers:id==='Qi'?99:3})),fieldReady:true,strongholds:[{id:'wangqitai',status:'Active'}]}});
const exports={};
new Function('require','exports',compiled)(name=>name==='./match'?match:name==='./stores/fenghuo'?{useFenghuoStore:()=>model}:req(name),exports);
const render=async(more={})=>(await renderToString(createSSRApp(exports.default,{waiting:false,fighting:true,syncLost:false,time:'05:50',phase:'王旗台',flagSeconds:3,...more}))).replace(/<[^>]*>/g,'');
const html=await render();
assert.match(html,/守方反击还需 13 秒/);
assert.match(html,/守方常规兵额 \+25%/);
assert.match(html,/观众 6/);
assert.doesNotMatch(html,/Qi|Zhao|NaN/);
model.fieldReport.nations=Object.fromEntries(nationIds.map(id=>[id,{alive:id==='Qi'?80:4,attackPercent:1.5}]));
assert.match(await render(),/场上存活兵将 8/);
assert.doesNotMatch(await render({syncLost:true}),/反击还需/);
assert.doesNotMatch(await render({fighting:false}),/反击还需/);
model.snapshot.counterattackSeconds=0;
assert.match(await render(),/拔旗还需 3 秒/);
assert.match(await render({flagSeconds:null}),/守台 7 秒/);
console.log('PASS · Vue SSR 对阵、战况总数、反击、冻结、拔旗');
model.snapshot.strongholds=[{id:'qinglandu',status:'Active',waitingForContact:true}];
assert.match(await render(),/守军赶赴渡口/);
assert.doesNotMatch(await render(),/存招|已释放/);
model.snapshot.marshalLedger=true;
assert.match(await render(),/存招 —已释放 —/);
model.snapshot.nations.forEach(n=>Object.assign(n,{marshalGranted:n.id==='Yan'?52:n.id==='Chu'?4294967296:99999,marshalConsumed:n.id==='Yan'?2:0}));
for (const phase of ['Preparing','Paused','Fighting','FinalBattle']) {
  model.snapshot.phase=phase;
  const board=await render({fighting:['Fighting','FinalBattle'].includes(phase)});
  assert.match(board,/存招 50已释放 2/);
  assert.match(board,/存招 4,294,967,296已释放 0/);
  assert.doesNotMatch(board,/99,999|NaN/);
}
model.snapshot.settled=true;
assert.match(await render({fighting:false}),/存招已清空/);
assert.doesNotMatch(await render({fighting:false}),/已释放/);
model.snapshot.settled=false;
const large=match.parseBattleJson('{"marshalGranted":9223372036854775807,"marshalConsumed":9007199254740993,"text":"文字 \\"marshalGranted\\":1234567890123456"}');
assert.deepEqual(match.marshalBalance(model.snapshot,large),{stock:9214364837600034814n,used:9007199254740993n});
assert.equal(large.text,'文字 "marshalGranted":1234567890123456');
assert.equal(match.marshalBalance(model.snapshot,{marshalGranted:1,marshalConsumed:2}),null);
for(const n of [1,3,5,10,52,2147483647])assert.ok(match.chargePreview(n).startsWith('本次可为本国存 '+n+' 招'));
assert.match(match.summonPreview({unitType:'General'},52),/1 名主将/);
assert.match(match.summonPreview({unitType:'Cavalry'},52),/1 或 3 骑/);
assert.match(match.summonPreview({unitType:'Infantry',infantryPerGift:3},52),/最多增援 12 人/);
assert.match(match.summonPreview({unitType:'Infantry',infantryPerGift:3},3),/最多增援 9 人/);
assert.equal(match.summonPreview({unitType:'Archer'},52),'');
assert.equal(match.marshalArt({id:'g_marshal_arts',unitType:'MarshalSkill'}),true);
assert.equal(match.marshalArt({id:'g_marshal_arts',unitType:'General'}),false);
assert.equal(match.marshalArt({id:'g_other',unitType:'MarshalSkill'}),false);

// Read actual setup computations and templates without attaching a DOM, service or interactions.
const alerts=[];
const ui={ElMessage:{info:text=>alerts.push(text),error:text=>alerts.push(text),warning:text=>alerts.push(text),success:text=>alerts.push(text)},ElMessageBox:{}};
const panelCode=(path,inlineTemplate)=>{
  const raw=readFileSync(path,'utf-8');
  const desc=parse(raw.includes('<script')?raw:'<script setup lang="ts">defineOptions({})</script>'+raw,{filename:path}).descriptor;
  const source=compileScript(desc,{id:'sandbox',inlineTemplate,templateOptions:{ssr:true}}).content;
  const out=ts.transpileModule(source,{compilerOptions:{target:ts.ScriptTarget.ES2022,module:ts.ModuleKind.CommonJS}}).outputText;
  const result={};
  new Function('require','exports',out)(name=>{
    if(name==='./match')return match;
    if(name==='./stores/fenghuo')return {useFenghuoStore:()=>model};
    if(name==='element-plus')return ui;
    if(name.endsWith('.vue'))return {};
    return req(name);
  },result);
  return result.default;
};
const arts=await renderToString(createSSRApp(panelCode('src/MarshalArts.vue',true)));
for(const phrase of ['破阵龙枪','横扫千军','回马一枪','最多 3 兵','最多 5 兵','最多 4 兵','存招不设上限','备战、暂停','换场保留','命中才扣 1 招','间隔至少 6 秒','一次只打 1 名敌将','基础威力 3.5 点','不伤战马','受耐受减免','有效命中才扣 1 招'])assert.ok(arts.includes(phrase));
const rules=[
  ['g_beer','大啤酒','Infantry'],['g_heart','小心心','Infantry'],['g_slap','加油鸭','Archer'],
  ['g_lollipop','棒棒糖','Archer'],['g_parachute','Thuglife','Cavalry'],['g_guard','礼花筒','ShieldGuard'],
  ['g_order','热气球','General'],['g_sportscar','跑车','General'],['g_rose','玫瑰','AttackSpeed'],
  ['g_heartstrike','比心','HeavyStrike'],['g_marshal_arts','嘉年华','MarshalSkill']
].map(([id,giftName,unitType])=>({id,giftName,unitType,enabled:true}));
Object.assign(model,{giftRules:rules,players:[],config:{},wsConnected:false,adapters:null});
model.snapshot.phase='Preparing';
model.snapshot.nations.forEach(n=>n.shortName=n.id);
const app=panelCode('src/App.vue',false);
let vm;
await renderToString(createSSRApp({setup(){
  vm=app.setup({}, {expose(){}});
  const form=vm.mockForm;
  form.giftName='嘉年华';
  form.giftCount=52;
  form.giftName='跑车';
  assert.equal(form.giftCount,1);
  form.giftCount=52;
  model.giftRules=[...rules];
  assert.equal(form.giftCount,52);
  form.selectedViewerUid='uid_889';
  assert.equal(form.giftCount,1);
  form.giftCount=10;
  model.snapshot.battleId='next';
  assert.equal(form.giftCount,1);
  form.giftCount=10;
  model.giftRules=model.giftRules.map(r=>r.giftName==='跑车'?{...r,unitType:'Cavalry'}:r);
  assert.equal(form.giftCount,1);
  model.giftRules=rules;
  return ()=>null;
}}));
assert.equal(vm.liveRuleNames.value.length,11);
assert.deepEqual(Object.keys(vm.modeLabels),['DuelSiege','DualAlliance','ThreeSiegeOne','OneSiegeThree','FourSeals','DiplomacyWar']);
assert.equal(vm.joinWords.value,'Yan、Chu');
assert.equal(vm.giftEffect(rules.at(-1)),'主将绝技 · 每份蓄 1 招');
assert.equal(vm.fixedGift(rules.at(-1)),true);
assert.equal(vm.fixedGift(rules[6]),false);
assert.equal(vm.overlappingRules.value,false);
assert.equal(vm.roomGifts.value.length,0);
vm.mockForm.giftName='嘉年华';
assert.equal(vm.needsNation.value,true);
assert.equal(vm.canAct.value,false);
assert.equal(vm.canBurst.value,false);
model.players=[{uid:'uid_889',nationId:'Yan',joinedCurrentMatch:true}];
assert.equal(vm.needsNation.value,false);
assert.equal(vm.joinBlock('Yan'),'已入国');
assert.equal(vm.joinBlock('Chu'),'');
model.snapshot.phase='Fighting';
assert.equal(vm.joinBlock('Chu'),'当前不可换国');
model.config.allowMidMatchNationSwitch=true;
assert.equal(vm.joinBlock('Chu'),'');
model.players[0].officeTitle='大都督';
assert.equal(vm.joinBlock('Chu'),'须先卸任');
model.wsConnected=true;
model.snapshot.liveServiceConnected=true;
model.adapters={roomId:'1234',connectionEpoch:3,providers:[{adapterId:'dyhub',health:{connected:false}}]};
assert.match(vm.captureLabel.value,/请核对房号/);
assert.equal(vm.canAct.value,false);
assert.equal(vm.canBurst.value,false);
Object.assign(model.adapters.providers[0].health,{connected:true,roomId:'1234',connectionEpoch:4});
assert.match(vm.captureLabel.value,/请核对房号/);
model.adapters.connectionEpoch=4;
assert.match(vm.captureLabel.value,/房间 1234/);
console.log('PASS · 演练换国权限、本月任职、接通锁、切换房间时不误报旧房号');
const reserved=vm.giftDraft.value.at(-1);
reserved.giftName='墨镜';
assert.equal(vm.overlappingRules.value,true);
reserved.giftName='主将试用新名';
assert.equal(vm.overlappingRules.value,false);
assert.equal(vm.fixedGift(reserved),true);
assert.equal(vm.giftEffect(reserved),vm.giftEffect(rules.at(-1)));
console.log('PASS · 11 项本机规则、跨场存招、已释放、超 32 位数量、换礼和换观众回到单发、各类增援人数');
const saved={mode:'DuelSiege',marshalLedger:true,nations:[
  {id:'Qi',side:'Defender',activePlayers:0,marshalGranted:'9007199254740993',marshalConsumed:'9007199254740992'},
  {id:'Zhao',side:'Attacker',activePlayers:1,marshalGranted:0,marshalConsumed:0}
]};
assert.deepEqual(reservedNations(saved),['Zhao','Qi']);
saved.nations[0].marshalConsumed='9007199254740993';
assert.deepEqual(reservedNations(saved),['Zhao']);
// Only in-memory snapshots and promise stubs are used below. Deliberately
// avoid any real service, stored identities, room joins or gift operations.
model.snapshot={battleId:'stage',roundNumber:0,phase:'Preparing',mode:'DuelSiege',marshalLedger:true,
  nations:nationIds.map(id=>({id,name:id,shortName:id,side:pairSides('Qi','Zhao')[id],activePlayers:0,marshalGranted:0,marshalConsumed:0}))};
for(const [mode,roles,expected] of [
  ['DuelSiege',['Attacker','Neutral','Neutral','Defender'],'1 人走中门'],
  ['DualAlliance',['Attacker','Attacker','Defender','Defender'],'2 人分走左右门'],
  ['ThreeSiegeOne',['Attacker','Attacker','Attacker','Defender'],'1 人走中门'],
  ['OneSiegeThree',['Attacker','Defender','Defender','Defender'],'3 人各走一门'],
  ['FourSeals',Array(4).fill('Independent'),''],
  ['DiplomacyWar',Array(4).fill('Independent'),'']
]){
  model.snapshot.mode=mode;
  model.snapshot.nations.forEach((n,i)=>{n.side=roles[i];});
  if(expected){
    assert.ok(vm.palaceGuide.value.includes(expected));
    assert.match(vm.palaceGuide.value,/每个守国各出 1 位殿前主将/);
    assert.match(vm.palaceGuide.value,/额外主将只由出将礼物召唤/);
  }else assert.equal(vm.palaceGuide.value,'');
}
model.snapshot.mode='DuelSiege';
model.snapshot.nations.forEach(n=>n.side=pairSides('Qi','Zhao')[n.id]);
model.snapshot.waitingForField=true;
assert.equal(vm.syncLost.value,false);
assert.match(vm.battleHint.value,/第一位观众/);
model.snapshot.phase='Fighting';
model.snapshot.deliveryLedger=true;
assert.equal(vm.syncLost.value,true);
assert.match(vm.battleHint.value,/补派待收援军，存招保留/);
assert.match(vm.battleHint.value,/过期军令和箭雨不会重放/);
model.snapshot.phase='Paused';
assert.equal(vm.syncLost.value,false);
assert.match(vm.battleHint.value,/已暂停/);
model.snapshot.phase='Fighting';
model.snapshot.waitingForField=false;
model.snapshot.strongholds=[{stageOrder:3,status:'Active',id:'test'}];
assert.match(vm.marchOrders.value,/令1 中军大营.*令2 左营.*令3 右营/);
model.snapshot.strongholds[0].stageOrder=4;
assert.match(vm.marchOrders.value,/令1 正面.*令2 左翼.*令3 右翼/);
model.snapshot.recentReports=[
  {eventType:'round_settlement',battleId:'stage',message:'过期轮次'},
  {eventType:'gift_attack',battleId:'other',message:'旧局数字'},
  {eventType:'gift_attack',battleId:'stage',message:'先消耗援防 120，据点耐久 −30'}
];
const news=await render();
assert.match(news,/最近战报.*先消耗援防 120，据点耐久 −30/);
assert.doesNotMatch(news,/过期轮次|旧局数字/);
console.log('PASS · 配置守国数与殿门、在途增援提示、无人和暂停、四关军令、长战报与旧局过滤');

model.adapters.receivedGifts=['大啤酒','待配置样本'];
Object.assign(model.adapters.providers[0].health,{commentChannelOk:true,roomId:'6789',connectionEpoch:5});
assert.doesNotMatch(vm.roomStep.value,/已收到弹幕|1234/);
assert.equal(vm.roomGifts.value.length,0);
model.adapters.roomId='6789';
model.adapters.connectionEpoch=5;
assert.equal(vm.roomStep.value,'已收到弹幕 · 6789');
assert.deepEqual(vm.roomGifts.value,['大啤酒','待配置样本']);
vm.resetGiftDraft();
assert.deepEqual(vm.unseenNames.value,['待配置样本']);
assert.equal(vm.ruleFor('啤酒').id,'g_beer');
assert.equal(vm.ruleFor('墨镜').id,'g_parachute');
const adopted=vm.ruleFor('大啤酒');
adopted.giftName='待配置样本';
assert.equal(vm.unseenNames.value[0],'大啤酒');
assert.equal(model.giftRules[0].giftName,'大啤酒');
vm.resetGiftDraft();
assert.ok(!vm.ruleFor('待配置样本') && !vm.draftChanged.value);

assert.match(vm.giftEffect({...rules[7],giftName:'礼花'}),/赤马主将/);
assert.match(vm.giftEffect({...rules[6],giftName:'跑车'}),/白马主将/);
assert.match(vm.giftEffect({...rules[3],giftName:'改名后'}),/弓手齐射/);
assert.match(vm.giftEffect({...rules[2],giftName:'改名后'}),/火箭齐射/);
console.log('PASS · 切房未确认不报旧弹幕与礼物、别名、未映射礼物、草稿独立与撤销、保留原战术');

const dialog=panelCode('src/OfficeDialog.vue',false);
let office;
await renderToString(createSSRApp({setup(){
  office=dialog.setup({refresh:async()=>{}},{expose(){}});
  return ()=>null;
}}));
const target={uid:'sample1',nickname:'甲',nationId:'Qi',officeTitle:null,officePermanent:false,isBlocked:false};
const occupant={...target,uid:'sample2',nickname:'乙',officeTitle:'元帅'};
model.players=[target,occupant];
office.open(target);
assert.equal(office.allowed.value,false);
assert.deepEqual(office.holders.value.map(r=>[r.job,r.locked]),[['大都督',false],['元帅',true],['大将军',false],['先锋校尉',false]]);
office.title.value='元帅';
assert.equal(office.allowed.value,false);
office.title.value='大将军';
assert.equal(office.allowed.value,true);
model.snapshot.battleId='changed';
assert.equal(office.allowed.value,false);
office.open(target);
office.title.value='大将军';
office.keep.value=true;
let appointment;
model.api=async(path,req)=>{
  const data=JSON.parse(req.body);
  appointment={path,...data};
  model.players[0].officeTitle=data.officeTitle;
  model.players[0].officePermanent=data.permanent;
  return {ok:true,uid:'sample1',changed:true,officeTitle:data.officeTitle,permanent:data.permanent};
};
await office.confirm();
assert.deepEqual(appointment,{path:'/api/players/sample1/office',officeTitle:'大将军',permanent:true,
  expectedNation:'Qi',expectedTitle:'',expectedPermanent:false,expectedBattleId:'changed'});
assert.equal(office.visible.value,false);
office.open(model.players[0]);
assert.equal(office.identical.value,true);
office.dismiss.value=true;
await office.confirm();
assert.equal(appointment.officeTitle,null);
assert.equal(appointment.expectedTitle,'大将军');
assert.equal(appointment.permanent,false);
office.open(model.players[0]);
office.title.value='大都督';
model.api=async()=>{throw new Error('该职已有现任');};
await office.confirm();
assert.equal(office.visible.value,true);
assert.equal(office.failure.value,'该职已有现任');
assert.equal(office.submitting.value,false);
const absent={...target,nationId:'Yan',officeTitle:'元帅'};
model.players=[absent];
office.open(absent);
assert.equal(office.inactive.value,true);
assert.equal(office.dismiss.value,true);
office.dismiss.value=false;
assert.equal(office.allowed.value,false);
console.log('PASS · 人事弹窗空选、独占、授予、卸任、退回、切局和局外国家限制');

// Only predefined packs can leave the page. Every combination recreates exactly seven fields.
const proposedKeys=['matchDurationSeconds','prepDurationSeconds','defenderTroopMultiplier','qinglanduHp','yunjinguanHp','sanyintaiEachHp','wangqitaiHp'].sort();
for(const m of [10,15,25,45,90]) for(const prep of [0,30,45,60,120]){
  for(const [id,factor,guard] of [['light',.5,1.1],['normal',1,1.25],['hold',3,1.5]]){
    const pack=match.settingsPayload(m*60,prep,id);
    assert.deepEqual(Object.keys(pack).sort(),proposedKeys);
    assert.equal(pack.matchDurationSeconds,m*60);
    assert.equal(pack.prepDurationSeconds,prep);
    assert.equal(pack.defenderTroopMultiplier,guard);
    assert.deepEqual([pack.qinglanduHp,pack.yunjinguanHp,pack.sanyintaiEachHp,pack.wangqitaiHp],[1000,1000,800,3000].map(n=>n*factor));
    assert.equal(match.difficulty(pack).id,id);
    assert.equal(match.difficulty({...pack,wangqitaiHp:pack.wangqitaiHp+1}),undefined);
  }
}
for(const pack of [[599,60,'normal'],[600,-1,'normal'],[600,22,'normal'],[600,60,'custom'],[600,60,null]])assert.equal(match.settingsPayload(...pack),null);
console.log('PASS · 75 种固定组合与 7 个字段，拒绝越界时长、自定义难度和四关混搭');

const liveScope={dataScope:'live',dataPartition:'room-a',periodId:'2026-12'};
const drillScope={dataScope:'drill',dataPartition:'local',periodId:'2026-12'};
const prepState={...liveScope,battleId:'scope',phase:'Preparing',nations:[{activePlayers:0}]};
for(const diff of [{dataPartition:'room-b'},{periodId:'2027-01'},{periodTransition:true},drillScope]){
  assert.notEqual(match.periodKey(liveScope),match.periodKey({...liveScope,...diff}));
}
assert.equal(match.periodKey(liveScope),match.periodKey({leaderboards:liveScope}));
assert.equal(match.roomState(prepState,{}).canOpen,true);
assert.equal(match.roomState(prepState,{liveLocked:true}).canOpen,true);
for(const patch of [{liveLocked:true},{liveParticipation:true},{connectionRequested:true}]){
  const current={...prepState,...patch};
  assert.equal(match.roomState(current,{}).canOpen,true);
  assert.equal(match.roomState(current,{}).canEnd,false);
  for(const nations of [[{activePlayers:0},{activePlayers:1}],[],undefined,[{}],[null]]){
    assert.equal(match.roomState({...current,nations},{}).canOpen,false);
  }
  for(const phase of ['Fighting','FinalBattle','Paused']){
    assert.equal(match.roomState({...current,phase},{}).canOpen,false);
  }
}
assert.equal(match.roomState({...prepState,phase:'Fighting'},{}).canOpen,false);
assert.equal(match.roomState({...prepState,phase:'Paused'},{}).canOpen,false);
assert.equal(match.roomState({...prepState,settled:true},{liveLocked:true}).canOpen,true);
assert.equal(match.roomState({...prepState,...drillScope},{drillLocked:true}).canEnd,true);
assert.equal(match.roomState({...prepState,...drillScope,liveServiceConnected:true},{drillLocked:true}).canEnd,false);
assert.equal(match.roomState({...prepState,...drillScope},{drillLocked:true,liveLocked:true}).canEnd,false);
assert.equal(match.roomState(prepState,{drillLocked:true}).canEnd,false);
const ack=match.cheers({recentCheers:[{kind:'unknown',content:'do not show'},...['gift','comment','like'].map((kind,i)=>({
  kind,nickname:'甲',sequence:i,reason:['order','stored','nation_required'][i],units:23,content:'do not show',timestampMs:i
}))]});
assert.deepEqual(ack.map(c=>c.kind),['点赞','弹幕','礼物']);
assert.match(ack[0].reason,/仅助威/);assert.match(ack[1].reason,/命中才扣招/);assert.match(ack[2].reason,/以战场结果为准/);
assert.doesNotMatch(JSON.stringify(ack),/do not show|units|content/);
assert.equal(match.cheers({recentCheers:Array.from({length:18},(_,i)=>({kind:'comment',sequence:i}))}).length,16);
assert.equal(match.parseBattleJson('{"cheerTotal":9223372036854775807}').cheerTotal,'9223372036854775807');
for(const reason of ['gift_requires_nation','nation_inactive','gift_disabled','gift_unmapped','match_settled','paused','preparing','cooldown','no_target','unavailable'])
  assert.match(match.receipt(reason),/仅助威/);
assert.equal(match.recentReport({battleId:'a',recentReports:[
  {battleId:'x',eventType:'office',message:'其他局'},{battleId:'a',eventType:'comment',message:'原话'},
  {battleId:'a',eventType:'gift_attack',message:'游戏'},{battleId:'a',eventType:'round_settlement',message:'短轮小结'},
  {battleId:'a',eventType:'office',message:'已卸任'}]}),'已卸任');
console.log('PASS · 同月切房、演练分账、直播锁、助威回执、评论隔离、过期战报过滤');

// API spies below are local promises. Never send a desk operation to any host.
const orders=[];
let conclude;
ui.ElMessageBox.confirm=()=>new Promise(resolve=>conclude=resolve);
model.refreshAll=async()=>{};
model.api=async(path,req)=>orders.push({path,body:JSON.parse(req.body)});
model.snapshot={...prepState};model.adapters={liveLocked:true,providers:[{adapterId:'dyhub',health:{connected:false}}]};
await vm.matchAction('settle');await vm.matchAction('force-fight');await vm.matchAction('tick-round');
assert.deepEqual(orders,[]);
model.snapshot={...prepState,...drillScope,phase:'Fighting'};model.adapters.drillLocked=true;model.adapters.liveLocked=false;
const pending=vm.matchAction('settle');
assert.equal(vm.deskBusy.value,true);
await vm.matchAction('pause');model.snapshot.battleId='new';conclude();await pending;
assert.deepEqual(orders,[]);assert.equal(vm.deskBusy.value,false);
const end=vm.matchAction('settle');conclude();await end;
assert.deepEqual(orders,[{path:'/api/match/settle',body:{expectedBattleId:'new'}}]);
assert.deepEqual(orderStamp({battleId:'new',roundNumber:1}),{expectedBattleId:'new'});
assert.equal(orderStamp({battleId:' '}),null);
model.api=async()=>{throw new Error('服务断开');};
await assert.rejects(vm.matchAction('pause'),/服务断开/);
assert.equal(vm.deskBusy.value,false);
console.log('PASS · 真人局禁提前结束、无人禁提前开战、演练仅带战局标识、并发与失败复位');

const cleanConfig=match.settingsPayload(900,60,'normal');
model.config={...cleanConfig,mockOnlyNotForRequest:45};vm.resetChoices();vm.choices.difficulty='light';
let configWritten;
model.api=async(path,req)=>{
  assert.equal(path,'/api/config');
  if(!req)return model.config;
  assert.equal(req.method,'PUT');configWritten=JSON.parse(req.body);
  return {...configWritten,extraServerOnly:true};
};
await vm.saveConfig();
assert.deepEqual(configWritten,match.settingsPayload(900,60,'light'));
assert.equal(vm.choicesDirty.value,false);
configWritten=null;vm.choices.preparation=45;
model.api=async(path,req)=>{assert.equal(req,undefined);return cleanConfig;};
await vm.saveConfig();assert.equal(configWritten,null);assert.match(alerts.at(-1),/其他页面/);
vm.resetChoices();
const protectedRules=rules.map((r,i)=>({...r,infantryPerGift:i+1,cooldownSeconds:i}));
const patch=match.giftPatch(protectedRules,rules);
assert.equal(patch.length,11);
assert.ok(patch.every(r=>Object.keys(r).join(' ')==='id giftName enabled'));
for(const invalid of [protectedRules.slice(1),[...protectedRules,protectedRules[0]],
  protectedRules.map((r,i)=>i?r:{...r,giftName:'  '}),
  protectedRules.map((r,i)=>i?r:{...r,giftName:'THUGLIFE'}),
  protectedRules.map((r,i)=>i?r:{...r,enabled:'true'}),
  protectedRules.map((r,i)=>i?r:{...r,id:'extra'})])assert.equal(match.giftPatch(invalid,rules),null);
model.giftRules=structuredClone(protectedRules);
vm.resetGiftDraft();vm.giftDraft.value[0].enabled=false;vm.giftDraft.value[0].infantryPerGift=999;
let persisted;
model.api=async(path,req)=>{
  if(path==='/api/gift-rules?versioned=true')return {revision:'sample 1',rules:protectedRules};
  assert.equal(path,'/api/gift-rules?expectedRevision=sample%201');assert.equal(req.method,'PUT');
  persisted=JSON.parse(req.body);
  return protectedRules.map((r,i)=>({...r,...persisted[i]}));
};
await vm.saveGiftRules();
assert.ok(persisted.every(r=>Object.keys(r).join(' ')==='id giftName enabled'));
assert.equal(model.giftRules[0].enabled,false);assert.equal(model.giftRules[0].infantryPerGift,1);
assert.equal(vm.draftChanged.value,false);
vm.giftDraft.value[0].giftName='来源不明';
let calls=0;model.api=async(path,req)=>{calls++;assert.equal(req,undefined);return {revision:'2',rules:model.giftRules};};
await vm.saveGiftRules();assert.equal(calls,1);assert.match(alerts.at(-1),/直播间/);
console.log('PASS · 设置提交字段、另一页先修改保护、礼物仅名称和启停、未收到的原名拒绝保存');

model.snapshot={...prepState,mode:'DuelSiege',nations:nationIds.map(id=>({id,name:id,side:pairSides('Qi','Zhao')[id]}))};
model.players=[{...target}];office.open(model.players[0]);
office.title.value='大将军';office.keep.value=true;assert.equal(office.allowed.value,true);
model.snapshot.dataPartition='second';assert.equal(office.allowed.value,false);
model.snapshot.periodTransition=true;office.open(model.players[0]);office.title.value='元帅';office.keep.value=true;
assert.equal(office.allowed.value,false);office.keep.value=false;assert.equal(office.allowed.value,true);
model.snapshot.periodTransition=false;
const block=vm.toggleBlock(model.players[0]);model.snapshot.periodId='2027-01';conclude();await block;assert.equal(calls,1);
model.api=async(path,req)=>{assert.equal(path,'/api/players/sample1/block');assert.deepEqual(JSON.parse(req.body),{blocked:true});calls++;};
const allowedBlock=vm.toggleBlock(model.players[0]);conclude();await allowedBlock;assert.equal(calls,2);
console.log('PASS · 任免与屏蔽切房过期、跨月不可续聘、保留既有功勋');

// Exercise actual Pinia cache invalidation with an in-memory socket and delayed GETs.
const {createPinia,setActivePinia}=req('pinia');
setActivePinia(createPinia());
const storeCode=readFileSync('src/stores/fenghuo.ts','utf8').replace('import.meta.env.VITE_API_BASE',"''");
const storeExports={};
const storeJs=ts.transpileModule(storeCode,{compilerOptions:{target:ts.ScriptTarget.ES2022,module:ts.ModuleKind.CommonJS}}).outputText;
new Function('require','exports',storeJs)(name=>name==='../match'?match:req(name),storeExports);
const initialGlobals={fetch:globalThis.fetch,location:globalThis.location,WebSocket:globalThis.WebSocket,window:globalThis.window};
const readPaths=[];
let socket;
class StubSocket{
  static OPEN=1;
  static CONNECTING=0;
  constructor(url){assert.equal(url,'ws://desk.invalid/ws/admin');this.readyState=1;socket=this;}
  close(){this.readyState=3;}
  emit(kind,payload){this.onmessage({data:JSON.stringify({kind,payload,timestamp:Date.now()})});}
}
Object.assign(globalThis,{WebSocket:StubSocket,location:{protocol:'http:',host:'desk.invalid'},window:{setTimeout,clearTimeout}});
let demoState={...prepState,roundNumber:1,leaderboards:liveScope};
const resolvers={};
let postpone=false;
const fixtures={
  '/api/state':()=>demoState,
  '/api/gift-rules':()=>rules,
  '/api/config':()=>cleanConfig,
  '/api/players':()=>[{nickname:demoState.dataPartition}],
  '/api/data/backups':()=>[demoState.periodId+demoState.dataPartition],
  '/api/adapters':()=>({providers:[],liveLocked:demoState.dataScope==='live',drillLocked:demoState.dataScope==='drill'})
};
globalThis.fetch=async(url,opts)=>{
  assert.equal(opts.method,undefined);assert.equal(opts.cache,'no-store');
  assert.equal(opts.headers.Authorization,undefined);
  assert.ok(Object.hasOwn(fixtures,url));
  const reply=structuredClone(fixtures[url]());
  readPaths.push(url);
  if(postpone)await new Promise(resolve=>{resolvers[url]=resolve;});
  return {ok:true,json:async()=>reply,text:async()=>JSON.stringify(reply)};
};
const flush=()=>new Promise(resolve=>setImmediate(resolve));
try {
  const store=storeExports.useFenghuoStore();
  store.connectWs();socket.onopen();await flush();
  assert.equal(store.wsConnected,true);
  assert.equal(store.players[0].nickname,'room-a');
  assert.deepEqual(store.backups,['2026-12room-a']);
  assert.equal(store.adapters.liveLocked,true);
  const liveSample={battleId:'scope',roundNumber:1,nations:Object.fromEntries(nationIds.map(id=>[id,{alive:4,attackPercent:3,morale:9}]))};
  socket.emit('field_report',liveSample);assert.equal(store.fieldReport.nations.Qi.alive,4);
  postpone=true;
  const held=Promise.all([store.refreshPlayers(),store.refreshBackups(),store.refreshAdapters()]);
  postpone=false;
  const swap=async change=>{
    demoState={...demoState,...change,leaderboards:{...demoState.leaderboards,...change}};
    socket.emit('snapshot',demoState);
    assert.equal(store.fieldReport,null);assert.deepEqual(store.players,[]);assert.deepEqual(store.backups,[]);
    assert.equal(store.adapters,null);
    await flush();
    assert.equal(store.players[0].nickname,demoState.dataPartition);
    assert.deepEqual(store.backups,[demoState.periodId+demoState.dataPartition]);
  };
  await swap({dataPartition:'room-b'});
  await swap({periodId:'2027-01'});
  await swap({...drillScope,periodId:'2027-01'});
  for(const done of Object.values(resolvers))done();await held;
  assert.equal(store.players[0].nickname,'local');assert.deepEqual(store.backups,['2027-01local']);
  assert.equal(store.adapters.drillLocked,true);
  socket.emit('event_log',{kind:'comment',content:'do not retain',newRoomGift:false});
  assert.doesNotMatch(JSON.stringify(store.$state),/do not retain/);
  const count=readPaths.filter(p=>p==='/api/adapters').length;
  socket.emit('event_log',{newRoomGift:true});await flush();
  assert.equal(readPaths.filter(p=>p==='/api/adapters').length,count+1);
  store.disconnect();assert.equal(store.wsConnected,false);
}finally{Object.assign(globalThis,initialGlobals);}
console.log('PASS · Pinia 同月切房、跨月、来源切换、旧响应晚到、直播事件不缓存、断线与禁缓存');

const capturePanel=panelCode('src/DyHubCapture.vue',false);
model.snapshot={battleId:'current',...liveScope,phase:'Fighting'};
model.adapters={roomId:'707',liveLocked:true,drillLocked:false,providers:[{adapterId:'dyhub',health:{connected:true,roomId:'707'}}]};
let receiver;
await renderToString(createSSRApp({setup(){
  receiver=capturePanel.setup({}, {expose(){}});
  return ()=>null;
}}));
assert.equal(receiver.canConnect.value,true);
receiver.editRoom('https://live.douyin.com/898?check');assert.equal(receiver.input.value,'898');
assert.equal(receiver.canConnect.value,false);
model.snapshot.settled=true;assert.equal(receiver.canConnect.value,false);
model.adapters.liveLocked=false;model.adapters.drillLocked=true;
assert.equal(receiver.canConnect.value,false);
receiver.editRoom('707');assert.equal(receiver.canConnect.value,false);
model.adapters.drillLocked=false;assert.equal(receiver.canConnect.value,true);
receiver.editRoom('898');
const swapAtPrompt=receiver.connect();
model.adapters.liveLocked=true;conclude();await swapAtPrompt;assert.equal(calls,2);
console.log('PASS · 换房仅限新局未收到互动时，结战后仍需另开新局，原房可重连，确认期间改锁已拦截');

for(const path of ['src/App.vue','src/OfficeDialog.vue','src/FieldLedger.vue','src/MarshalArts.vue','src/DyHubCapture.vue','src/DuelPair.vue']){
  const template=parse(readFileSync(path,'utf8'),{filename:path}).descriptor.template.content;
  assert.doesNotMatch(template,/玩家|游戏|赛季|血条|连杀|\bHP\b|\bBUFF\b|冷却|永久|TOP\s*1|原评论|赠送给|切换身份|重置功勋|指定胜方|立即计分|el-input-number/);
}
const page=readFileSync('src/App.vue','utf8');
assert.doesNotMatch(page,/winningNations|winnerPreset|\/tick-round|resetMerit|changeNation|closeSeason|\/auth|\/merge-hp|\/season\//);
for(const text of ['本机演练','本月各国战绩','先免费入国','本月阵营汇总','未启用、已停用或未匹配的礼物只计助威','结束演练不判胜负'])assert.ok(page.includes(text),text);
console.log('PASS · 主播界面词语、受限操作、当月与助威说明');

const joined={nationId:'Qi',joinedCurrentMatch:true};
const likes={mode:'DuelSiege',nations:nationIds.map(id=>({id,name:id,side:pairSides('Qi','Zhao')[id],warDrumEnergy:0}))};
for(const phase of ['Preparing','Fighting','FinalBattle','Paused']){
  likes.phase=phase;
  for(const [energy,amount,expected] of [[0,10,10],[0,25,25],[0,50,50],[23,100,50],[96,25,4],[99,10,1],[100,25,0]]){
    likes.nations[0].warDrumEnergy=energy;
    const state=match.likePreview(likes,joined,amount);
    assert.equal(state.label,'点赞 ×'+amount+' · '+(expected?'战鼓最多 +'+expected:'战鼓已满'));
    assert.equal(match.likePreview(likes,{...joined,joinedCurrentMatch:false},amount).label,'点赞 ×'+amount+' · 仅助威');
  }
}
assert.match(match.likePreview(likes,undefined,25).label,/仅助威/);
assert.match(match.likePreview(likes,{...joined,nationId:'Yan'},25).label,/仅助威/);
assert.match(match.likePreview({...likes,settled:true},joined,25).label,/仅助威/);
assert.match(match.likePreview(likes,joined,25,false).label,/暂不可用/);
assert.match(match.likePreview(likes,{...joined,isBlocked:true},25).label,/暂不可用/);
assert.equal(match.roomState({...prepState,liveLocked:true},{liveLocked:false}).live,true);
assert.equal(match.roomState({...prepState,liveLocked:true},{liveLocked:false}).canOpen,true);
assert.equal(match.roomState({...prepState,liveLocked:false},{liveLocked:true}).live,false);
assert.equal(match.roomState({...prepState,liveLocked:false},{liveLocked:true}).canOpen,true);
assert.equal(match.roomState({...prepState,...drillScope,drillLocked:true},{drillLocked:false}).canEnd,true);
assert.equal(match.roomState({...prepState,...drillScope,drillLocked:false},{drillLocked:true}).canEnd,false);
console.log('PASS · 未入国仅助威、各阶段战鼓余量与上限、满鼓说明、快照锁优先于旧的连接信息');

for(const mode of Object.keys(match.modeLabels)){
  for(const special of nationIds){
    const names=nationIds.map(id=>({id,side:
      mode==='DuelSiege'?pairSides('Zhao','Chu')[id]:
      mode==='ThreeSiegeOne'?(id===special?'Defender':'Attacker'):
      mode==='OneSiegeThree'?(id===special?'Attacker':'Defender'):
      mode==='DualAlliance'?(['Yan','Zhao'].includes(id)?'Attacker':'Defender'):'Independent'}));
    const next=match.nextMatchOptions({mode,nations:names.reverse()});
    assert.equal(next.mode,mode);
    if(mode==='OneSiegeThree')assert.equal(next.oneSiegeAttacker,special);
    if(mode==='ThreeSiegeOne')assert.equal(next.threeSiegeDefender,special);
    if(mode==='DuelSiege')assert.deepEqual([next.duelAttacker,next.duelDefender],['Zhao','Chu']);
    if(mode==='DualAlliance')assert.equal(next.rotateSides,true);
  }
}
assert.equal(match.nextMatchOptions(null).mode,'DuelSiege');
assert.ok(page.includes('「已到 / 在途」')&&page.includes('「在场援兵」')&&!page.includes('「待发」'));
console.log('PASS · 六模式新局保留实际玩法与攻守国、增援显示文案匹配战场');

model.snapshot={...prepState,phase:'Preparing',battleId:'room-sample',liveLocked:false,drillLocked:false};
model.adapters={roomId:'707',liveLocked:false,drillLocked:false,connectionRequested:true,connectionEpoch:6,
  providers:[{adapterId:'dyhub',health:{roomId:'707',connectionEpoch:6,connected:false}}]};
assert.equal(receiver.canStop.value,true);
assert.equal(receiver.stopLabel.value,'停止自动重试');
assert.match(vm.drillLock.value,/停止自动重试/);
assert.equal(vm.canBurst.value,false);assert.equal(vm.canAct.value,false);
let refreshCount=0;
model.refreshAdapters=async()=>{refreshCount++;};
const captureCalls=[];
model.api=async(path,req)=>{
  assert.equal(req.method,'POST');
  captureCalls.push({path,body:JSON.parse(req.body)});
  if(path==='/api/adapters/disconnect'){
    model.adapters.connectionEpoch++;
    model.adapters.connectionRequested=false;
  }
  return {ok:true};
};
ui.ElMessageBox.confirm=()=>Promise.reject(new Error('cancelled'));
await receiver.stopCapture();assert.equal(captureCalls.length,0);assert.equal(receiver.busy.value,'');
ui.ElMessageBox.confirm=()=>new Promise(resolve=>conclude=resolve);
for(const patch of [{connectionEpoch:7},{roomId:'805'}]){
  const pendingStop=receiver.stopCapture();Object.assign(model.adapters,patch);
  conclude();await pendingStop;assert.equal(captureCalls.length,0);
}
Object.assign(model.adapters,{roomId:'707',connectionEpoch:8});
receiver.editRoom('878');
const closing=receiver.stopCapture();assert.equal(receiver.canConnect.value,false);
await receiver.stopCapture();conclude();await closing;
assert.deepEqual(captureCalls,[{path:'/api/adapters/disconnect',body:{expectedBattleId:'room-sample',expectedConnectionEpoch:8,roomId:'707'}}]);
assert.equal(refreshCount,1);assert.equal(receiver.canStop.value,false);
assert.equal(receiver.input.value,'878');assert.equal(receiver.configured.value,'707');
assert.equal(vm.drillLock.value,'');
model.snapshot.liveLocked=true;
assert.equal(receiver.canConnect.value,false);assert.ok(vm.drillLock.value);
receiver.editRoom('707');assert.equal(receiver.canConnect.value,true);
await receiver.connect();
assert.deepEqual(captureCalls.at(-1),{path:'/api/adapters/switch',body:{
  roomId:'707',adapterId:'dyhub',expectedBattleId:'room-sample',expectedConnectionEpoch:9,endpointUrl:'ws://127.0.0.1:18080/ws'
}});
model.snapshot.liveLocked=false;model.snapshot.drillLocked=true;
assert.equal(receiver.canConnect.value,false);
await receiver.connect();assert.equal(captureCalls.length,2);
model.snapshot.drillLocked=false;
model.adapters.connectionRequested=true;model.adapters.providers[0].health.connected=true;
assert.equal(receiver.stopLabel.value,'断开并停止重试');
const old=refreshCount;
model.api=async()=>{throw new Error('连接已变化');};
const rejectedStop=receiver.stopCapture();conclude();await rejectedStop;
assert.equal(refreshCount,old+1);assert.equal(receiver.busy.value,'');assert.equal(receiver.canStop.value,true);
model.snapshot.adapterHealth={connectionEpoch:10,connected:false};
assert.equal(receiver.canConnect.value,false);assert.equal(receiver.canStop.value,false);
assert.equal(vm.canBurst.value,false);
console.log('PASS · 停止重试或断开仅绑定原房，取消、变更、并发、冲突、保留房号与直播锁，演练期间不误连');

for(const mode of Object.keys(match.modeLabels)){
  for(const stage of ['qinglandu','yunjinguan','sanyintai','wangqitai']){
    const duel=mode==='DuelSiege';
    model.snapshot={...prepState,mode,phase:stage==='wangqitai'?'FinalBattle':'Fighting',fieldReady:true,counterattackSeconds:9,
      strongholds:[{id:stage,status:'Active'}],nations:nationIds.map(id=>({id,side:duel?pairSides('Qi','Zhao')[id]:'Independent'}))};
    const counterVisible=siegeMode(mode);
    const text=await render();
    assert.equal(text.includes('守方反击还需 9 秒'),counterVisible,mode+' '+stage);
    if(counterVisible){
      assert.match(text,/任一攻国来援可打断/);
      const grace=duel||stage==='wangqitai'?45:90;
      model.snapshot.counterattackSeconds=grace;
      assert.ok((await render()).includes('守方反击还需 '+grace+' 秒'));
      model.snapshot.fieldReady=false;
      assert.doesNotMatch(await render(),/反击还需/);
      model.snapshot.fieldReady=true;
      model.snapshot.strongholds[0].awaitingMarch=true;
      assert.doesNotMatch(await render(),/反击还需/);
      model.snapshot.strongholds[0].awaitingMarch=false;
    }
    assert.doesNotMatch(await render({waiting:true}),/反击还需/);
    assert.doesNotMatch(await render({syncLost:true}),/反击还需/);
    model.snapshot.counterattackSeconds=0;
    assert.doesNotMatch(await render(),/反击还需/);
  }
}
console.log('PASS · 六玩法 × 四关反击范围、来援打断、候战与不同步不误报，主将破将说明');

assert.equal(match.captureState({connectionRequested:true},{connectionRequested:false}).waiting,true);
assert.equal(match.captureState({connectionRequested:false},{connectionRequested:true}).stopped,true);
assert.equal(match.captureState({connectionRequested:true,adapterHealth:{connectionEpoch:9,connected:true}},
  {connectionRequested:false,connectionEpoch:10}).connected,false);
assert.equal(match.captureState({connectionRequested:false,adapterHealth:{connectionEpoch:6}},
  {connectionRequested:true,connectionEpoch:7}).waiting,true);
assert.equal(match.captureState({connectionRequested:true,adapterHealth:{connectionEpoch:7}},
  {connectionRequested:false,connectionEpoch:6}).stale,true);
console.log('PASS · 快照接入意向与房间版本不同步时，旧消息不覆盖本机的断开与重连');

// A valid comment may bind a room without starting the clock. Test the
// dashboard action and its second guard, not just the standalone predicate.
{
  const empty=()=>({...prepState,mode:'DuelSiege',battleId:'only-comment',liveLocked:true,
    drillLocked:false,connectionRequested:false,cheerComments:1,
    nations:nationIds.map(id=>({id,name:id,side:pairSides('Qi','Zhao')[id],activePlayers:0}))});
  model.wsConnected=true;
  model.config={...cleanConfig};vm.resetChoices();
  model.adapters={roomId:'707',connectionEpoch:33,connectionRequested:false,liveLocked:true,
    providers:[{adapterId:'dyhub',health:{roomId:'707',connectionEpoch:33,connected:false}}]};
  model.snapshot=empty();
  Object.assign(vm.startForm,defaultMatch);
  const starts=[];
  model.refreshAll=async()=>{};
  model.api=async(path,options)=>{
    if(path==='/api/config' && !options)return cleanConfig;
    assert.equal(path,'/api/match/start');
    assert.equal(options.method,'POST');
    starts.push(JSON.parse(options.body));return {mode:'DuelSiege'};
  };
  ui.ElMessageBox.confirm=()=>new Promise(resolve=>conclude=resolve);
  // SSR doesn't run a later snapshot watcher. Adopt this isolated new
  // fixture explicitly, then ensure an unapplied theme cannot be lost.
  vm.resetNationDraft();
  assert.equal(vm.themeDirty.value,false);
  vm.nationThemePreset.value='four_guardians';
  assert.equal(vm.themeDirty.value,true);
  await vm.startMatch();
  assert.equal(vm.openingMatch.value,false);
  assert.equal(starts.length,0);
  vm.resetNationDraft();
  assert.equal(vm.themeDirty.value,false);
  assert.equal(vm.canOpen.value,true);
  assert.equal(vm.canEnd.value,false);
  assert.equal(vm.canFight.value,false);
  assert.ok(vm.drillLock.value);
  receiver.editRoom('808');assert.equal(receiver.canConnect.value,false);
  await receiver.connect();assert.equal(starts.length,0);
  receiver.editRoom('707');assert.equal(receiver.canConnect.value,true);
  for(const change of [
    s=>s.nations[0].activePlayers=1,
    s=>s.phase='Fighting',s=>s.phase='FinalBattle',s=>s.phase='Paused',
    s=>s.battleId='another-round',s=>s.dataPartition='another-room'
  ]){
    model.snapshot=empty();
    const ask=vm.startMatch();assert.equal(vm.openingMatch.value,true);
    change(model.snapshot);conclude();await ask;
    assert.equal(starts.length,0);
  }
  model.snapshot=empty();
  const restart=vm.startMatch();conclude();await restart;
  assert.deepEqual(starts,[{...defaultMatch,expectedBattleId:'only-comment'}]);
  assert.ok(vm.drillLock.value);
  assert.equal(vm.canEnd.value,false);
}
console.log('PASS · 仅留言的空备战允许另开新局，原房锁不放开，入国、开战、暂停、换局或换房均阻止旧确认');
// A word remains attached to an action and its stable country or rule. Never
// reinterpret an unavailable vote as enlistment or a retired gift as another.
{
  const menus=[['齐','楚','燕','赵'],['魏','蜀','吴','群雄'],['青龙','朱雀','玄武','白虎']].map(words=>[
    ...['join','ally'].flatMap(kind=>nationIds.map((id,i)=>({key:kind+':'+id,value:(kind==='ally'?'盟':'')+words[i]}))),
    ...['令1','令2','令3','冲锋','防守'].map(value=>({key:value,value}))
  ]);
  for(const before of menus)for(const after of menus)for(const selected of before){
    const target=after.find(entry=>entry.key===selected.key);
    assert.equal(match.carryDeskChoice(selected.value,before,[...after].reverse()),target.value);
    assert.equal(match.carryDeskChoice(selected.value,before,after.filter(entry=>entry!==target)),'');
  }
  assert.equal(match.carryDeskChoice('',undefined,[menus[1][3],menus[1][1]]),'群雄');
  assert.equal(match.carryDeskChoice('',[],menus[2]),'');
  const before=[{key:'g_beer:Infantry',value:'大啤酒'},{key:'g_sportscar:General',value:'跑车'}];
  const renamed=[{key:before[0].key,value:'跑车'},{key:before[1].key,value:'新战车'}];
  assert.equal(match.carryDeskChoice('跑车',before,renamed),'新战车');
  assert.equal(match.carryDeskChoice('跑车',before,renamed.slice(0,1)),'');
}
console.log('PASS · 三套国号与盟令互换，原行动、目标和规则保持，失效清空');
