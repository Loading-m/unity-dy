<script setup lang="ts">
import { computed } from 'vue';
import { useFenghuoStore } from './stores/fenghuo';
import { battleText, recentReport, marshalBalance, participants, siegeMode, troopBoost } from './match';
const props=defineProps<{ waiting:boolean, syncLost:boolean, time:string, phase:string, fighting:boolean, flagSeconds:number|null }>();
const store=useFenghuoStore();
function activeEffect(name:string,bonus:number,seconds:number){
  return bonus>0 && seconds>0 ? name+' +'+Number((bonus*100).toFixed(2))+'% · '+seconds+'秒' : '';
}
const columns=computed(()=>participants(store.snapshot).map((n:any)=>{
  const unit=store.fieldReport?.nations?.[n.id as 'Qi'|'Chu'|'Yan'|'Zhao'];
  // Unity samples morale and the resulting bonus together. Drums are server-owned.
  const spirit=Math.min(100,Math.max(0,Number(unit?.morale ?? n.morale)||0));
  const drum=Math.min(100,Math.max(0,Math.trunc(Number(n.warDrumEnergy)||0)));
  return {
    id:n.id,name:n.shortName || n.name, color:n.primaryColor,side:n.side,
    viewers:n.activePlayers??0,alive:unit?.alive ?? '—',arts:marshalBalance(store.snapshot,n),
    drum, morale:Number(spirit.toFixed(1)), attack:unit?'+'+Number(unit.attackPercent.toFixed(1))+'%':'—',
    ward:n.guardSeconds>0?('减伤 '+ Math.round((n.guardReduction??0)*100)+'% · '+n.guardSeconds+'秒'):'',
    speed:activeEffect('刀枪攻速',n.attackSpeedBonus,n.attackSpeedSeconds),
    strike:activeEffect('命中伤害',n.heavyStrikeBonus,n.heavyStrikeSeconds)
  };
}));
const siege=computed(()=>siegeMode(store.snapshot?.mode));
const duel=computed(()=>store.snapshot?.mode==='DuelSiege');
// The service owns both the grace period and the remaining seconds.
const counter=computed(()=>siege.value && store.snapshot?.fieldReady &&
  !store.snapshot.strongholds?.some((h:any)=>h.status==='Active' && h.awaitingMarch) &&
  props.fighting && !props.waiting && !props.syncLost && store.wsConnected &&
  !store.snapshot?.settled && store.snapshot?.counterattackSeconds>0 ? store.snapshot.counterattackSeconds : 0);
const latestAction=computed(()=>recentReport(store.snapshot));
const fieldTitle=computed(()=>{
  const s=store.snapshot;
  if(!siege.value) return '下次计分还有 '+s.secondsUntilNextRound+' 秒';
  const objectives=(s.strongholds??[]).filter((h:any)=>h.status==='Active');
  if(objectives.some((h:any)=>h.awaitingMarch))return '向下一处行军';
  if(!s.fieldReady || !store.fieldReport)return '等待战场同步 · 据点暂不推进';
  if(objectives.some((h:any)=>h.waitingForContact))return '守军赶赴渡口 · 暂缓占领';
  if(objectives.some((h:any)=>h.awaitingClearance))return '击退关外守军';
  if(objectives.some((h:any)=>h.id==='yunjinguan'))return '云津关 · 撞木破门';
  if(objectives.some((h:any)=>h.id==='wangqitai'))
    return props.flagSeconds!==null?'王旗台 · 拔旗还需 '+props.flagSeconds+' 秒':'王旗台 · 清尽守军后连续守台 7 秒';
  const camps=objectives.filter((h:any)=>h.attackersPresent>0);
  if(!camps.length)return '等待攻方进入据点';
  if(camps.length===1&&camps[0].currentHp===1&&!camps[0].shield)
    return camps[0].name+(camps[0].defendersPresent?' · 清完守军后独占 4 秒':' · 独占 '+(camps[0].occupationSeconds || 0)+'/4 秒');
  if(camps.length===1)return camps[0].name+(camps[0].defendersPresent?' · 交锋中':' · 占领中');
  return '三印台 · '+camps.length+' 营有攻军';
});
const totals=computed(()=>({
  audience:columns.value.reduce((sum:number,v:any)=>sum+v.viewers,0),
  alive:columns.value.length && columns.value.every(v=>Number.isFinite(v.alive))
    ?columns.value.reduce((sum,v)=>sum+Number(v.alive),0):'—'
}));
</script>
<template>
  <section class="ledger" v-if="store.snapshot">
    <div class="summary">
      <div class="clock">
        <i :class="{ waiting:!fighting || syncLost || !store.wsConnected }"></i>
        <strong>{{ !store.wsConnected?'中控重连中':waiting?'等待观众选国':syncLost?'等待战场同步':phase }}</strong>
        <b v-if="!store.snapshot.settled">{{ time }}</b>
        <span v-if="!store.wsConnected">以下是断开前的战况</span>
        <span v-else-if="store.snapshot.settled">存招已清空，下一局需手动开启</span>
        <span v-else-if="waiting">{{ time==='00:00'?'第一位观众入国后开战':'第一位观众入国后开始倒计时' }}</span>
        <span v-else-if="syncLost" class="sync-note" role="status">战场画面未同步，计时已停。<wbr>请打开战场窗口，重新同步后自动继续。</span>
        <span v-else-if="counter" class="counter">守方反击还需 {{ counter }} 秒 · 任一攻国来援可打断</span>
        <span v-else-if="fighting">{{ fieldTitle }}</span>
      </div>
      <div class="totals">
        <span v-if="siege" class="locked" title="本局已锁定。满员时按权重分配，礼物增援不加倍。">守方常规兵额 {{ troopBoost(store.snapshot.defenderTroopMultiplier) }}</span>
        <span>本局入国观众 <b>{{ totals.audience }}</b></span>
        <span>场上存活兵将 <b>{{ totals.alive }}</b></span>
        <span v-if="!store.fieldReport && !syncLost && store.wsConnected" class="dim">兵力待同步</span>
      </div>
    </div>
    <div class="countries" :class="{duel}">
      <div v-for="n in columns" :key="n.id" class="country" :style="{'--army':n.color}">
        <div class="standard"><b>{{ n.name }}</b><small v-if="n.side==='Defender'||n.side==='Attacker'">{{ n.side==='Defender'?'守方':'攻方' }}</small></div>
        <div class="numbers">
          <div class="figures"><span title="本局已加入该国的观众，每人只算一次">观众 <b>{{ n.viewers }}</b></span>
            <span title="战场上已经到场且仍然存活的兵将">余兵 <b>{{ n.alive }}</b></span>
          </div>
          <div class="bonus" title="士气越高，场上兵将的攻击加成越高"><span>士气 {{ n.morale }}</span><span>攻击 {{ n.attack }}</span></div>
          <div class="bar" title="士气"><div :style="{width:n.morale+'%'}"></div></div>
          <div class="drum" title="先免费入国，再点赞或发送冲锋、防守为本国战鼓蓄力。上限 100">
            <span>战鼓 <b>{{ n.drum }}</b>/100</span>
            <div class="bar"><div :style="{width:n.drum+'%'}"></div></div>
          </div>
          <div v-if="store.snapshot.marshalLedger && !store.snapshot.settled" class="arts" :class="{armed:n.arts?.stock}"
               title="本国主将共享。交战中命中才扣 1 招，落空或中断不扣。">
            <span>存招 <b>{{ n.arts?.stock.toLocaleString('zh-CN') ?? '—' }}</b></span>
            <span>已释放 <b>{{ n.arts?.used.toLocaleString('zh-CN') ?? '—' }}</b></span>
          </div>
          <div v-if="n.ward || n.speed || n.strike" class="army-effects">
            <small v-if="n.ward" class="protection">{{ n.ward }}</small>
            <small v-if="n.speed" title="本国刀枪步兵攻速与剩余时长">{{ n.speed }}</small>
            <small v-if="n.strike" class="hit-bonus" title="本国普通兵器和箭矢的命中伤害与剩余时长">{{ n.strike }}</small>
          </div>
        </div>
      </div>
    </div>
    <div class="dispatch">
      <span>{{ store.snapshot.settled?'结算':waiting?'备战':'最近战报' }}</span>
      <span>{{ store.snapshot.settled ? (battleText(store.snapshot.winnerSummary) || '战局已结束') :
        waiting?'观众发弹幕选国，任选一个口令即可　'+columns.map((n:any)=>n.name).join('、') :
        fighting && siege ? latestAction || '攻方进入据点交战，清空守军后可驻守占领。' :
        (!fighting ? latestAction : battleText(store.snapshot.lastRound?.summary)) || '等待交锋' }}</span>
    </div>
  </section>
</template>
<style scoped>
.ledger{--gold:#edc782;--hair:#34383d;background:#12191f;color:#f5f1e7;margin-bottom:15px;border:1px solid var(--hair);border-radius:8px;font:14px/1.4 "PingFang SC","Microsoft YaHei",sans-serif;font-variant-numeric:tabular-nums;overflow:hidden}
.summary,.clock,.totals,.country,.dispatch,.figures,.bonus{display:flex;align-items:center}
.summary,.clock,.totals{gap:14px;flex-wrap:wrap}
.summary{justify-content:space-between;padding:10px 16px;color:#a7b1bc}
.sync-note{font-size:13px;color:#f5cc88;line-height:1.65;text-wrap:pretty}
.locked{font-size:13px;color:#a4e2dc}.counter{color:#ffce98;font-weight:600;text-wrap:balance}
.countries.duel{grid-template-columns:repeat(2,minmax(0,1fr))}
@media(min-width:960px){
  .duel .country{gap:18px;padding:11px 20px}
  .duel .numbers{display:grid;grid-template-columns:1fr 1fr;gap:4px 24px;align-items:center}
  .duel .figures{grid-row:1/4;gap:5px 12px;justify-content:space-around}
  .duel .figures b{display:block;margin:0;font-size:24px}
  .duel .arts,.duel .army-effects{grid-column:1/-1;margin-top:0}
  .duel .arts{justify-content:start;gap:6px 22px}
}
@media(max-width:720px){.clock .sync-note{flex-basis:100%}}
.clock strong{font-size:16px;color:#e5dfcf}.clock i{width:8px;height:8px;background:#65d3a4;box-shadow:0 0 10px #64d3a466;border-radius:50%;margin-right:-5px}.clock i.waiting{background:#e4bd7b;box-shadow:none}
.clock b{font-size:20px;color:var(--gold)}.totals b{color:white;font-size:17px;margin-left:6px}.countries{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));border-top:1px solid var(--hair);border-bottom:1px solid var(--hair)}
.country{border-left:1px solid var(--hair);gap:14px;padding:8px 16px;background:linear-gradient(105deg,color-mix(in srgb,var(--army) 17%,transparent),transparent 82%)}
.country:first-child{border-left:none}.standard{flex-shrink:0;display:grid;justify-items:center;gap:2px}
.standard b{display:grid;place-items:center;background:linear-gradient(160deg,var(--army),color-mix(in srgb,var(--army) 49%,#12191f));font:700 24px/1.36 "Songti SC","STSong",serif;min-width:34px;padding:3px 3px 7px;clip-path:polygon(0 0,100% 0,100% 100%,50% 86%,0 100%)}
.standard small{color:#bdb8ac;font-size:11px}.numbers{flex:1}.figures,.bonus{gap:12px;justify-content:space-between;flex-wrap:wrap}
.figures span,.bonus,.dim,.dispatch{font-size:13px;color:#afbac3}.figures b{font-size:20px;font-weight:600;color:#faf9f5;margin-left:5px}
.figures span:last-child b,.protection{color:var(--gold)}.bonus{margin:0 0 3px}.bar{height:3px;background:#ffffff15}.bar div{height:100%;background:var(--gold);transition:width .32s}.protection{display:inline-block;margin-top:4px}.dispatch{padding:8px 16px;gap:12px;line-height:1.5}.dispatch span:first-child{letter-spacing:2px;color:var(--gold);flex:none}.dispatch span:nth-child(2){min-width:0;overflow-wrap:anywhere}
.drum{display:flex;align-items:center;gap:8px;margin-top:4px;color:#a6bfc3;font-size:12px;line-height:15px;white-space:nowrap}
.drum b{color:#a4e2dc;font-weight:600}.drum .bar{flex:1}.drum .bar div{background:#74c5be}
.arts{display:flex;align-items:baseline;justify-content:space-between;flex-wrap:wrap;gap:0 8px;margin-top:5px;border-top:1px solid #ffffff16;padding-top:4px;font-size:12px;color:#bbc7d0}
.arts span{min-width:0;overflow-wrap:anywhere}.arts b{font-weight:600;font-size:14px;color:#e0e8ec}.arts.armed span:first-child,.arts.armed span:first-child b{color:#f8ce86}
.dispatch details{font-size:12px;margin-left:auto;color:#acb8c5;flex-shrink:0;max-width:45%;overflow-wrap:anywhere}.dispatch summary{cursor:pointer}
.numbers{min-width:0}
.army-effects{display:flex;flex-wrap:wrap;gap:2px 9px;margin-top:6px;color:#a3dbd2}
.army-effects small{margin:0;font-size:12px;line-height:1.5;text-wrap:balance}
.army-effects .hit-bonus{color:#ffc298}
@media(max-width:1010px){.country{padding:7px 10px;gap:9px}.clock,.totals{gap:9px}.figures b{font-size:17px}.standard b{font-size:20px;min-width:30px}.figures,.bonus{gap:5px}}
@media(max-width:840px){.countries{grid-template-columns:repeat(2,minmax(0,1fr))}.dispatch{flex-wrap:wrap}.summary{gap:6px}}
@media(max-width:490px){.clock,.totals{gap:6px 10px}.summary,.dispatch{padding:9px 11px}.country{display:grid;grid-template-columns:minmax(0,1fr);align-content:start;gap:6px}.standard{display:flex;gap:7px}.standard b{font-size:15px;line-height:1.18;min-width:22px;padding:4px 5px 6px}.figures span,.bonus{font-size:12px}.figures b{font-size:15px;margin-left:3px}.figures span{white-space:nowrap}.drum{font-size:11px}.dispatch{gap:5px 10px}.dispatch details{max-width:100%}.army-effects small{font-size:11px}}
</style>
