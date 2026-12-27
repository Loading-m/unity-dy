<script setup lang="ts">
import { computed, ref } from 'vue';
import { ElMessage } from 'element-plus';
import { useFenghuoStore } from './stores/fenghuo';
import { participants, periodKey, periodText } from './match';

const props = defineProps<{ refresh: () => Promise<void> }>();
const store = useFenghuoStore();
type Person = { uid:string; nationId:string; nickname:string; officeTitle?:string | null;
  officePermanent:boolean; isBlocked:boolean };
const jobs = ['大都督','元帅','大将军','先锋校尉'];
const target = ref<Person>();
const visible = ref(false);
const submitting = ref(false);
const title = ref('');
const keep = ref(false);
const dismiss = ref(false);
const failure = ref('');
const battleId = ref('');
const capturedPeriod=ref('');
const rollover=computed(()=>!!(store.snapshot?.periodTransition ?? store.snapshot?.leaderboards?.periodTransition));
const country = computed(() => store.snapshot?.nations?.find((n:any)=>n.id===target.value?.nationId)?.name || '原属国');
const label = (name?:string | null, lasting=false) => name ? name+' · '+(lasting?'至本月底':'仅本局') : '暂无官职';
const current = computed(() => store.players.find(p => p.uid === target.value?.uid));
const inactive = computed(()=>!participants(store.snapshot).some(n=>n.id===target.value?.nationId));
const wasInactive=ref(false);
const stale = computed(()=> periodKey(store.snapshot)!==capturedPeriod.value || !current.value || !target.value || battleId.value !== store.snapshot?.battleId ||
  inactive.value!==wasInactive.value ||
  ['nationId','officeTitle','officePermanent','isBlocked'].some(key=> current.value[key] !== target.value?.[key as keyof Person]));
const holders = computed(() => jobs.map((job,index) => {
  const holder=index < 2 && store.players.find(p=>p.nationId===target.value?.nationId &&
    p.officeTitle===job && p.uid!==target.value?.uid);
  const locked=!!holder && target.value?.officeTitle!==job;
  return { job,locked, note: locked?'现任 '+holder.nickname : index<2?'本国一席':'可任多人' };
}));
const selectedTaken=computed(()=>holders.value.some(h=>h.job===title.value && h.locked));
const identical=computed(()=>!!target.value?.officeTitle && title.value===target.value.officeTitle &&
  keep.value===target.value.officePermanent);
const allowed=computed(()=>store.wsConnected && !stale.value && !submitting.value &&
  (dismiss.value ? !!target.value?.officeTitle :
    !(rollover.value && keep.value) && !inactive.value && !!title.value && !identical.value && !selectedTaken.value && !target.value?.isBlocked));
const action=computed(()=>dismiss.value?'确认卸任':!title.value?'请选择官职':identical.value?'任职未变':
  target.value?.officeTitle===title.value?'确认变更任期':'确认授予'+title.value);

function open(row:Person) {
  if(submitting.value) return;
  // Keep the person and original assignment fixed through sorting and live refreshes.
  target.value={...row};
  battleId.value=store.snapshot?.battleId;
  capturedPeriod.value=periodKey(store.snapshot);
  title.value=row.officeTitle || '';
  keep.value=!!row.officePermanent;
  wasInactive.value=inactive.value;
  dismiss.value=(inactive.value || !!row.isBlocked) && !!row.officeTitle;
  failure.value='';
  visible.value=true;
}
defineExpose({ open });

async function confirm() {
  const row=target.value;
  if(!allowed.value || !row) return;
  const officeTitle=dismiss.value?null:title.value;
  const permanent=!!officeTitle && keep.value;
  submitting.value=true;
  failure.value='';
  try{
    const result=await store.api('/api/players/'+encodeURIComponent(row.uid)+'/office',{
      method:'POST',body: JSON.stringify({officeTitle,permanent,expectedNation:row.nationId,
        expectedTitle:row.officeTitle || '',expectedPermanent:!!row.officePermanent,expectedBattleId:battleId.value})
    });
    if(!result.ok || result.uid!==row.uid || result.officeTitle!==officeTitle || result.permanent!==permanent)
      throw new Error('尚未确认任免结果，请刷新名册核对');
    await props.refresh();
    const updated=current.value;
    if(periodKey(store.snapshot)!==capturedPeriod.value || battleId.value!==store.snapshot?.battleId || !updated || (updated.officeTitle || null)!==officeTitle || !!updated.officePermanent!==permanent)
      throw new Error('名册已发生变化，请核对最新职务');
    visible.value=false;
    if(!result.changed) ElMessage.info('任职未变');
    else ElMessage.success(row.nickname + (officeTitle?' 已任 '+label(officeTitle,permanent):' 已卸任'+row.officeTitle));
  }catch(e){
    failure.value=e instanceof Error && e.message!=='Failed to fetch'?e.message:'服务未连接，尚未确认任免结果';
    await props.refresh().catch(()=>{});
  }finally{ submitting.value=false; }
}
</script>
<template>
  <el-dialog v-model="visible" title="任免官职" width="min(550px, 94vw)" align-center append-to-body
    destroy-on-close :close-on-click-modal="false" :close-on-press-escape="!submitting" :show-close="!submitting">
    <div v-if="target" class="appointment">
      <header><div><b>{{ target.nickname }}</b><small>{{ country }}</small></div>
        <div><small>当前任职</small><strong>{{ label(target.officeTitle,target.officePermanent) }}</strong></div>
      </header>
      <small>大都督、元帅每国各一席。若已有现任，请先在对方名下卸任。</small>
      <p v-if="stale" role="alert">名册或战局已更新，请关闭窗口，在该观众所在行重新点「任免」。</p>
      <p v-else-if="!store.wsConnected" role="alert">中控台连接中断，重连后再确认。</p>
      <p v-else-if="target.isBlocked" role="alert">该观众已屏蔽，仅可卸任。</p>
      <p v-else-if="inactive">原属国本局未出战。卸任后观众可自行选择参战国。</p>
      <div v-if="!target.isBlocked && !inactive" class="jobs" aria-label="选择官职">
        <button v-for="item in holders" type="button" :key="item.job" :aria-pressed="!dismiss && title===item.job"
          :title="item.note" :disabled="submitting || stale || item.locked" @click="dismiss=false;title=item.job;failure=''">
          <b>{{ item.job }}</b><small>{{ item.note }}</small>
        </button>
      </div>
      <div v-if="!target.isBlocked && !inactive" class="term">
        <span>任期</span>
        <el-radio-group v-model="keep" aria-label="任期" :disabled="submitting || stale || !title || dismiss">
          <el-radio-button :value="false">仅本局</el-radio-button>
          <el-radio-button :value="true" :disabled="rollover">至本月底</el-radio-button>
        </el-radio-group>
        <el-button v-if="target.officeTitle" :disabled="submitting || stale" text type="danger"
          @click="dismiss=!dismiss;failure=''">{{ dismiss?'取消卸任':'卸任现职' }}</el-button>
      </div>
      <div class="review" aria-live="polite" :class="{remove:dismiss}">
        <template v-if="dismiss">将卸去 {{ target.nickname }} 的{{ target.officeTitle }}职务</template>
        <template v-else-if="!title">请选择要授予的官职</template>
        <template v-else-if="identical">已任此职，可改任期或选择其他官职</template>
        <template v-else>{{ target.nickname }}　{{ target.officeTitle || '无官职' }} → {{ label(title, keep) }}</template>
      </div>
      <small>「仅本局」在新局开始时失效。「至本月底」可留任到本月底。转国前须先卸任。</small>
      <small v-if="rollover">上月战局正在收尾，不能延长到本月。</small>
      <small v-else>{{ periodText(store.snapshot) }}</small>
      <small>官职用于战场上称号和播报。授职不会派骑将、增加士气或授予直播间管理权限。</small>
      <p v-if="failure" role="alert">{{ failure }}</p>
    </div>
    <template #footer>
      <el-button :disabled="submitting" @click="visible=false">取消</el-button>
      <el-button :type="dismiss?'danger':'warning'" :loading="submitting" :disabled="!allowed"
        @click="confirm">{{ action }}</el-button>
    </template>
  </el-dialog>
</template>
<style scoped>
.appointment{overflow-wrap:anywhere;line-height:1.5;max-height:64vh;overflow:auto}
header,.term{display:flex;gap:12px;align-items:center;justify-content:space-between;flex-wrap:wrap}
header{border-bottom:1px solid #384450;padding:0 0 15px}
header b{font-size:19px;color:#f2f5f7}
header strong{color:#ffdc97}
header div:last-child{text-align:right}
small{display:block;font-size:12px;color:#aebbc8;margin-top:3px}
details{font-size:12px;color:#adbfcf;margin-top:4px}summary{cursor:pointer}
.jobs{display:grid;grid-template-columns:1fr 1fr;gap:10px;margin:16px 0}
.jobs button{border-radius:7px;text-align:left;border:1px solid #405064;padding:9px 14px;background:#1d2630;color:#f2f6f9;cursor:pointer;font-size:15px;min-width:0;overflow-wrap:anywhere}
.jobs button:not(:disabled):hover{border-color:#ffe0a1}
.jobs button[aria-pressed=true]{background:#382d20;border-color:#e8b45d;color:#ffdb98}
.jobs button:disabled{cursor:not-allowed;background:#181f27;color:#93a0ae}
.term{justify-content:flex-start;--el-color-primary:#97651e}
.term .el-button{margin-left:auto}
.review{border-radius:5px;padding:11px 12px;margin:14px 0 7px;background:#182f2c;color:#a2e8c9}
.review.remove,p{color:#ffb3a6;background:#382220}
p{padding:9px;margin:10px 0 0}
</style>
