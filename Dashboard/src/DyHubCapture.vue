<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { ElMessage, ElMessageBox } from 'element-plus';
import { captureState, roomState } from './match';
import { useFenghuoStore } from './stores/fenghuo';

interface Report {
  connected: boolean;
  roomId?: string;
  message?: string;
  connectionEpoch?: number;
  lastFrameAtMs?: number;
  commentChannelOk?: boolean;
  likeChannelOk?: boolean;
  giftChannelOk?: boolean;
}

const store = useFenghuoStore();
const input = ref('');
const port = ref('18080');
const configuredPort = computed(() => {
  const p=String(store.adapters?.port ?? '');
  return p==='18080' || p==='18090' ? p : '';
});
watch(configuredPort,(selected,previous)=>{
  if(selected && (!previous || port.value===previous))port.value=selected;
},{immediate:true});
const busy = ref<'connect' | 'refresh' | 'disconnect' | ''>('');
const fromLink = ref(false);

// Keep the decimal string intact. The receiver uses UInt64.TryParse to enable filtering.
function validRoom(text: unknown): text is string {
  return typeof text === 'string' && /^[1-9][0-9]{0,19}$/.test(text)
    && (text.length < 20 || text <= '18446744073709551615');
}
function editRoom(value: string) {
  const text = value?.trim() ?? '';
  const link = /^(?:https?:\/\/)?live\.douyin\.com\/([0-9]+)\/?(?:[?#].*)?$/i.exec(text);
  input.value = link?.[1] ?? text;
  fromLink.value = !!link;
}

const configured = computed(() => {
  const room = store.adapters?.roomId;
  return validRoom(room) ? room : '';
});
watch(configured, (room, previous) => {
  if (!input.value || input.value === previous) editRoom(room);
}, { immediate: true });

const provider = computed(() => store.adapters?.providers?.find((p: { adapterId: string }) => p.adapterId === 'dyhub'));
const ready = computed(() => store.wsConnected && !!provider.value);
const health = computed<Report | undefined>(() => ready.value ? provider.value?.health : undefined);
const feed=computed(()=>captureState(store.snapshot,store.adapters));
const upstreamOnly = computed(() => feed.value.upstreamOnly);
const connected = computed(() => ready.value && feed.value.connected);
const stale = computed(()=>feed.value.stale);
const channels = computed(() => {
  const h = health.value;
  if (!connected.value || upstreamOnly.value || !h || stale.value) return '';
  return [h.commentChannelOk && '弹幕', h.likeChannelOk && '点赞', h.giftChannelOk && '礼物'].filter(Boolean).join('、');
});
const lastTime = computed(() => {
  const stamp = health.value?.lastFrameAtMs;
  return stamp && connected.value && !upstreamOnly.value && !stale.value
    ? new Date(stamp).toLocaleTimeString('zh-CN', { hour12: false }) : '';
});
const source=computed(()=>roomState(store.snapshot,store.adapters));
const switchingLocked = computed(()=>source.value.live && input.value!==configured.value);
const status = computed(() => {
  if (!store.wsConnected) return '中控正在重连，暂时无法确认直播间状态。';
  if (source.value.drill) return '本局只接收演练。请在「战局与阵营」开启新局后再连接直播间。';
  if (switchingLocked.value) return source.value.canOpen
    ? '本局只接收原房间。换房请先断开弹幕，到「战局与阵营」另开新局。'
    : '本局已有观众参战，只能重连原房间。换房请等本局结束再开新局。';
  if (!provider.value) return '正在读取弹幕服务设置。';
  if (stale.value) return '连接信息已变，请刷新状态，再与直播间网址核对房间号。';
  if(feed.value.stopped && configured.value)return source.value.live
    ? '已断开并停止自动重试。房号保留，本局只能重连这个房间。换房或演练前请另开新局。'
    : '已断开并停止自动重试。房号保留，可重新连接，也可在未接收真实互动的新局演练。';
  if(feed.value.waiting)return source.value.live
    ? '正在等待原房间接通。可停止自动重试，本局仍限原直播间。'
    : '正在等待接通。若要改用演练，请先点「停止自动重试」。';
  if (upstreamOnly.value) return '已有外部弹幕服务接入。请核对其直播间和下方互动记录，避免重复连接。';
  if (!configured.value && connected.value) return '已接通，但没有指定房间。请先核对直播间，再填写房间号。';
  if (!connected.value) {
    const retrying = health.value?.message?.includes('重连');
    if (!configured.value) return retrying
      ? '弹幕服务正在重连，请先核对房间号。'
      : '还没有指定直播间。仅做本机演练时可跳过这一步。';
    return retrying
      ? '正在自动重连。请确认专用观看页还在播放，弹幕服务和中控使用同一端口。'
      : '房间号已设置，服务尚未接通。请先按下方步骤启动本机弹幕服务。';
  }
  const msg=health.value?.message || '';
  if (/停止|异常|中断/.test(msg)) return '直播画面可能已中断，请检查专用观看页能否正常播放。';
  const room=channels.value?'已收到互动，请在下方核对本局助威。':'服务已接通，尚未收到互动。请核对观看页和房间号。';
  return room + (msg.includes('礼物已关闭')?'本次未开启礼物接收。':msg.includes('未登录')?'请在浏览器确认已登录抖音。':'');
});
const canConnect = computed(() => ready.value && !!store.snapshot?.battleId && !stale.value && !source.value.drill && !switchingLocked.value && !busy.value && validRoom(input.value));
const buttonLabel=computed(()=>!feed.value.active ? (configured.value && input.value===configured.value?'重连原房间':'连接弹幕服务')
  :configured.value===input.value?'重新连接弹幕服务':'按新房号重连');
const stopLabel=computed(()=>feed.value.waiting?'停止自动重试':'断开并停止重试');
const stopAvailable=computed(()=>ready.value && !stale.value && !!store.snapshot?.battleId && !!configured.value &&
  Number.isSafeInteger(store.adapters?.connectionEpoch) && store.adapters?.connectionRequested===true && feed.value.requested);
const canStop=computed(()=>stopAvailable.value && !busy.value);

async function stopCapture() {
  if(!canStop.value)return;
  // Bind to the active provider, never to a room number still being typed.
  const stamp={expectedBattleId:store.snapshot.battleId,
    expectedConnectionEpoch:store.adapters.connectionEpoch,roomId:configured.value};
  const title=stopLabel.value;
  busy.value='disconnect';
  try {
    const ok=await ElMessageBox.confirm('将停止接收房间 '+stamp.roomId+' 的互动，并停止自动重试。房间号会保留，不会关闭直播间。已有真实互动的战局仍限原房间。',title,
      {confirmButtonText:title,cancelButtonText:'继续接收',type:'warning'}).then(()=>true,()=>false);
    if(!ok)return;
    if(!stopAvailable.value || stamp.expectedBattleId!==store.snapshot?.battleId ||
      stamp.expectedConnectionEpoch!==store.adapters?.connectionEpoch || stamp.roomId!==configured.value) {
      ElMessage.info('房间或战局有变化，未执行断开。请重新核对。');return;
    }
    const result=await store.api('/api/adapters/disconnect',{method:'POST',body:JSON.stringify(stamp)});
    if(result?.ok!==true)throw new Error('暂时无法确认断开，请刷新状态核对。');
    try {await refreshSource();}
    catch {ElMessage.warning('已提交断开请求，请点「刷新状态」核对。');return;}
    if(!feed.value.stopped || configured.value!==stamp.roomId || stamp.expectedBattleId!==store.snapshot?.battleId)
      return ElMessage.warning('连接状态已变，请核对当前房间。');
    ElMessage.success('房间 '+stamp.roomId+' 已断开，已停止自动重试。');
  } catch(error) {
    await store.refreshAdapters().catch(()=>{});
    ElMessage.error(error instanceof Error && /[一-龥]/.test(error.message)?error.message:'无法确认是否断开，请刷新状态核对。');
  } finally {busy.value='';}
}

async function refreshSource() {
  await store.refreshAdapters();
  if(typeof store.snapshot?.connectionRequested==='boolean' &&
      store.snapshot.connectionRequested!==store.adapters?.connectionRequested)await store.refreshAll();
}
async function refresh() {
  if (busy.value) return;
  busy.value = 'refresh';
  try { await refreshSource(); }
  catch { ElMessage.error('暂时无法读取弹幕服务状态，请稍后再试'); }
  finally { busy.value = ''; }
}

async function connect() {
  if (!canConnect.value) return;
  const roomId = input.value;
  const origin=configured.value, match=store.snapshot?.battleId, epoch=store.adapters?.connectionEpoch;
  const endpointUrl = 'ws://127.0.0.1:' + port.value + '/ws';
  busy.value = 'connect';
  try {
    if (feed.value.active) {
      try {
        await ElMessageBox.confirm(
          (upstreamOnly.value?'请先停止外部接入，避免重复收到互动。将连接房间 ':'将断开当前连接，改为接收房间 ') + roomId + ' 的互动。请先确认专用观看页是同一直播间。重连期间可能漏收互动。',
          '确认重新连接弹幕服务', { confirmButtonText: '重新连接', cancelButtonText: '取消', type: 'warning' }
        );
      } catch { return; }
    }
    if(stale.value || epoch!==store.adapters?.connectionEpoch || origin!==configured.value || roomId!==input.value || match!==store.snapshot?.battleId || switchingLocked.value || source.value.drill){
      ElMessage.info('直播间或当前战局已变，请重新核对。');return;
    }
    if (!ready.value) { ElMessage.warning('本机服务正在重连，请稍后再试'); return; }
    await store.api('/api/adapters/switch', {
      method: 'POST',
      body: JSON.stringify({ adapterId:'dyhub', roomId, endpointUrl, expectedBattleId:match, expectedConnectionEpoch:epoch })
    });
    // The API starts a background WS loop. Its HTTP result is not connection evidence.
    try { await refreshSource(); }
    catch { ElMessage.warning('已提交连接请求，请点「刷新状态」核对'); return; }
    ElMessage.info('正在连接房间 ' + roomId + '，请查看下方互动记录');
  } catch (error) {
    await store.refreshAdapters().catch(()=>{});
    ElMessage.error(error instanceof Error && /[一-龥]/.test(error.message) ? error.message : '连接请求未完成，请检查本机服务。');
  } finally { busy.value = ''; }
}
</script>

<template>
  <section class="panel-card capture" aria-labelledby="capture-heading">
    <header>
      <h3 id="capture-heading">弹幕服务 <span>抖音直播间</span></h3>
      <el-button text :loading="busy === 'refresh'" :disabled="!store.wsConnected || !!busy" @click="refresh">
        刷新状态
      </el-button>
    </header>

    <dl aria-live="polite">
      <div>
        <dt>本机中控</dt>
        <dd :class="store.wsConnected ? 'good' : 'warn'">{{ store.wsConnected ? '实时同步' : '重连中' }}</dd>
      </div>
      <div>
        <dt>弹幕服务{{ configuredPort && !upstreamOnly ? ' · '+configuredPort : '' }}</dt>
        <dd :class="connected ? 'good' : 'warn'">{{ !ready || stale ? '待确认' : connected ? '已接通' : feed.waiting ? '等待接通' : feed.stopped && configured ? '已断开' : '未连接' }}</dd>
      </div>
      <div>
        <dt>{{ (!ready || feed.stopped) && configured ? '保留的房间号' : '指定房间号' }}</dt>
        <dd :class="{ warn: !configured || stale }">{{ configured || (ready ? '未填写' : '待确认') }}</dd>
      </div>
      <div>
        <dt>本次收到的互动{{ lastTime ? ' · ' + lastTime : '' }}</dt>
        <dd :class="{ good: !!channels && !!configured }">
          {{ !ready || stale ? '待确认' : !connected ? '尚未接通' : upstreamOnly ? '请核对下方记录' : channels || '等待互动' }}
        </dd>
      </div>
    </dl>
    <p class="feedback" role="status">{{ status }}</p>

    <ol class="steps">
      <li>在 Chrome 打开自己的直播间，确认网页可以正常播放。</li>
      <li>把地址栏中的完整链接粘贴到下方，启动本机弹幕服务。</li>
      <li>点连接后核对房号。下方出现本局直播助威记录，才表示战场收到了直播间互动。</li>
    </ol>
    <form @submit.prevent="connect">
      <div>
        <label for="dyhub-room">抖音网页房间号或直播链接</label>
        <el-input id="dyhub-room" :model-value="input" @update:model-value="editRoom"
          autocomplete="off" placeholder="输入数字或粘贴 live.douyin.com 链接" clearable
          :disabled="!!busy" :aria-invalid="!!input && !validRoom(input)" aria-describedby="room-guide" />
      </div>
      <div>
        <label for="dyhub-port">连接端口（通常选默认）</label>
        <el-select id="dyhub-port" v-model="port" :disabled="!!busy">
          <el-option label="18080 · 本机默认" value="18080" />
          <el-option label="18090 · 本机备用" value="18090" />
        </el-select>
      </div>
      <div class="connection-actions">
        <el-button type="primary" native-type="submit" :loading="busy === 'connect'" :disabled="!canConnect">{{ buttonLabel }}</el-button>
        <el-button type="danger" plain native-type="button" :loading="busy === 'disconnect'" :disabled="!canStop"
            @click="stopCapture">{{ stopLabel }}</el-button>
      </div>
    </form>
    <p id="room-guide" class="guide">
      <el-button text v-if="switchingLocked && configured" :disabled="!!busy" @click="editRoom(configured)">填回原房号</el-button>
      <span v-if="input && !validRoom(input)" class="warn">请输入有效数字或完整的抖音网页直播链接，短链接请先在浏览器中展开。</span>
      <span v-else-if="input && input !== configured" class="warn">{{ fromLink ? '已提取' : '待应用' }}房间号 {{ input }}，尚未切换。</span>
      <span v-else>填写 <code>live.douyin.com/</code> 后的数字，链接只提取房间号。</span>
      重启后请重新核对。
    </p>

    <p class="note">新局收到真实互动后只接收本房间。换房前先开启新局，当前房间仍可重连。中控不会替你开播、切换观看页或向直播间发消息。</p>
    <details>
      <summary>首次使用或连接失败 · 如何启动和停止弹幕服务</summary>
      <ol>
        <li>使用随项目提供的工具时，先打开 Chrome，在浏览器内登录抖音并打开本人有权接入的直播间。已运行其他转发程序时请勿重复启动。</li>
        <li>在 Mac 的「终端」输入 <code>cd </code>，加一个空格，拖入含有 <code>Adapters</code> 的项目文件夹后回车。再执行下方命令。</li>
      </ol>
      <code v-if="validRoom(input)" class="command">./Adapters/ChromeRoom/run.sh --room {{ input }} --port {{ port }}</code>
      <p v-else class="warn">填写网页房间号后，这里会显示对应的本机启动命令。</p>
      <p>工具需要 Chrome 允许本机调试（9222）。核实授权提示来自本次启动后，再确认授权。保留终端和新打开的专用观看页，必要时在该页点播放。</p>
      <p>核对专用观看页的房号，再点「连接弹幕服务」。默认同时接收弹幕、点赞和礼物。只接收弹幕及点赞时，可在启动命令末尾加 <code> --no-gifts</code>。</p>
      <p>结束时，先在本页点「断开并停止重试」或「停止自动重试」，再在启动工具的终端按 <kbd>Control + C</kbd>。等程序退出后关闭专用观看页。</p>
    </details>
  </section>
</template>

<style scoped>
.capture { --muted: #aab6c5; color: #e6edf3; }
header { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
h3, dd, p { margin: 0; }
h3 { color: #ffda94; font-size: 17px; }
h3 span { font-size: 13px; margin-left: 5px; color: var(--muted); }
dl {
  display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); margin: 14px 0 10px;
  background: #10151c; border: 1px solid #303945; border-radius: 8px;
}
dl div { padding: 13px 16px; }
dl div + div { border-left: 1px solid #303945; }
dt, .guide, details { color: var(--muted); font-size: 13px; line-height: 1.65; }
dd { margin-top: 4px; font-size: 17px; font-weight: 600; overflow-wrap: anywhere; font-variant-numeric: tabular-nums; }
.good { color: #65d5ac; }
.warn { color: #ffcd83; }
.feedback { color: #cad5e1; font-size: 14px; overflow-wrap: anywhere; line-height: 1.6; }
.connection-actions{display:flex;flex-wrap:wrap;gap:8px}
form {
  display: grid; grid-template-columns: minmax(240px, 1fr) minmax(186px, .45fr) auto; gap: 12px;
  align-items: end; margin: 18px 0 6px;
}
label { display: block; font-size: 14px; margin-bottom: 8px; font-weight: 500; }
.note { padding: 12px 0; font-size: 13px; color: #e4ccab; line-height: 1.7; }
details { border-top: 1px solid #303945; padding-top: 10px; }
summary { cursor: pointer; color: #b9cee6; }
ol { padding-left: 20px; margin: 8px 0; }
.steps,details {font-size:14px;line-height:1.75;color:#c3d0db}
.steps{background:#101a20;padding:10px 16px 10px 36px;border-radius:6px}
.steps li::marker{color:#e9c488;font-weight:600}
details p { margin-top: 7px; }
.command { display: block; padding: 10px; background: #0b0e14; border-radius: 6px; overflow-wrap: anywhere; user-select: all; }
@media (max-width: 1020px) {
  dl { grid-template-columns: 1fr 1fr; }
  dl div:nth-child(odd) { border-left: none; }
  dl div:nth-child(n+3) { border-top: 1px solid #303945; }
  form { grid-template-columns: 1fr; }
}
@media (max-width: 550px) {
  dl div { padding: 10px; }
  dd { font-size: 14px; }
}
</style>
