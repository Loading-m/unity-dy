import { parseArgs } from 'node:util';
import { chromeEndpoint, isRoom, openCdp, watchRoom } from './cdp.mjs';
import { collector, listen } from './relay.mjs';

const usage = '用法  ./Adapters/ChromeRoom/run.sh --room 网页房间号 [--internal-room 内部场次号] [--port 18080|18090] [--no-gifts]\n默认接收礼物。--no-gifts 关闭礼物，旧参数 --gifts 仍可使用。';
export function parseOptions(argv) {
  let args;
  try {
    args = parseArgs({ args: argv, options: {
      room: { type: 'string' }, 'internal-room': { type: 'string' },
      port: { type: 'string', default: '18080' },
      gifts: { type: 'boolean' }, 'no-gifts': { type: 'boolean' },
      help: { type: 'boolean' }
    } }).values;
  } catch { throw new Error(usage); }
  if (args.help) return { help: true };
  const { room, port, 'internal-room': internalRoom } = args;
  if ((args.gifts && args['no-gifts']) || !isRoom(room) || (internalRoom !== undefined && !isRoom(internalRoom)) ||
      !['18080', '18090'].includes(port)) throw new Error(usage);
  return { room, port, internalRoom, gifts: !args['no-gifts'] };
}

async function main() {
  const { room, port, internalRoom, gifts, help } = parseOptions(process.argv.slice(2));
  if (help) { console.log(usage); return; }
  const stop = new AbortController();
  for (const name of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.once(name, () => stop.abort());
  const source = collector(room, gifts);
  const { stats } = source;
  // A port conflict must fail before Chrome is contacted.
  const relay = await listen(Number(port), room, stats);
  let cdp, timer;
  try {
    console.log('本机状态 http://127.0.0.1:' + port + '/health  礼物' + (gifts ? '开启' : '关闭'));
    const endpoint = await chromeEndpoint();
    console.log('等待 Chrome 允许专用观看页，Ctrl+C 停止。');
    cdp = await openCdp(endpoint, stop.signal);
    timer = setInterval(() => {
      relay.publishStatus();
      console.log(JSON.stringify(stats));
    }, 30000);
    await watchRoom(cdp, { room, internalRoom }, stop.signal, batch => {
      const prev = stats.phase;
      source.ingest(batch, relay.publish);
      if (stats.phase !== prev) {
        relay.publishStatus();
        console.log('采集状态 ' + stats.phase);
      }
    });
  } catch (error) {
    if (!stop.signal.aborted) throw error;
  } finally {
    clearInterval(timer);
    cdp?.close();
    await relay.close();
    console.log('本机采集器已停止。');
  }
}

if (import.meta.main) main().catch(error => {
  // Never print debug endpoints, page text, server response bodies or raw errors.
  const safe = /^(用法 |Chrome |找不到 Chrome |无法连接 Chrome|无法创建专用|无法附加|CDP |无法进入指定|观看页|房间标识|直播场次)/;
  console.error(error.code === 'EADDRINUSE' ? '端口已被占用，未接触 Chrome 或停止其他进程。'
    : safe.test(error.message) ? error.message : '启动或采集失败，请检查本机运行环境。');
  process.exitCode = 1;
});
