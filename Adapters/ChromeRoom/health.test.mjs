// Control messages only. No Chrome, production database, fixed ports or viewer events.
import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { WebSocket, WebSocketServer } from '../DyHub/node_modules/ws/wrapper.mjs';
import { collector, listen } from './relay.mjs';

async function until(read, label) {
  const start = Date.now();
  while (Date.now() - start < 7000) {
    const value = await read();
    if (value) return value;
    await delay(40);
  }
  assert.fail('timeout: ' + label);
}

function noInteraction(h) {
  assert.equal(h.commentChannelOk, false);
  assert.equal(h.likeChannelOk, false);
  assert.equal(h.giftChannelOk, false);
  assert.equal(h.lastFrameAtMs, 0);
  assert.equal(h.eventsReceived, 0);
}

async function runChild(t, file, args, env) {
  const cwd = mkdtempSync(join(tmpdir(), 'fh-status-'));
  // Do not inherit a selected room, live endpoint, proxy, Kestrel binding
  // or startup hook from the operator's shell.
  const child = spawn(file, args, { cwd, env: {
    PATH: process.env.PATH, SystemRoot: process.env.SystemRoot, DOTNET_ROOT: process.env.DOTNET_ROOT,
    HOME: cwd, USERPROFILE: cwd, TMPDIR: cwd, TMP: cwd, TEMP: cwd, NO_PROXY: '*',
    ...env, FENGHUO_DATA_DIR: cwd
  } });
  let output = '';
  child.stdout.on('data', text => { output += text; });
  child.stderr.on('data', text => { output += text; });
  t.after(async () => {
    if (child.exitCode === null && !child.signalCode) {
      const done = once(child, 'exit');
      child.kill('SIGTERM');
      await done;
    }
    rmSync(cwd, { recursive: true, force: true });
  });
  await once(child, 'spawn');
  return { cwd, output: () => output };
}

async function upstream(t) {
  const source = collector('10');
  source.ingest({ active: 0, pinned: '', frames: [], refused: 0, dropped: 0 }, assert.fail);
  const relay = await listen(0, '10', source.stats);
  t.after(() => relay.close());
  return { relay, stats: source.stats, url: 'ws://127.0.0.1:' + relay.port + '/ws' };
}

async function exerciseStatus({ relay, stats }, read) {
  const waitFor = async text => until(async () => {
    const h = await read();
    if (h?.message.includes(text)) return h;
  }, text);
  let h = await waitFor('等待直播间连接');
  assert.equal(h.connected, true);
  assert.equal(h.loggedIn, false);
  noInteraction(h);
  stats.phase = 'receiving';
  relay.publishStatus();
  h = await waitFor('收到推送，等待互动');
  assert.equal(h.loggedIn, false);
  assert.match(h.message, /礼物待验证/);
  noInteraction(h);
  // Only an explicit login signal may confirm login. A capability is not a received gift.
  relay.publish({ roomId: '10', type: '__hello' });
  relay.publish({ roomId: '10', type: 'room_status', data: { loggedIn: true, giftChannelOk: true } });
  h = await waitFor('已确认登录');
  assert.equal(h.loggedIn, true);
  noInteraction(h);
  stats.phase = 'quiet';
  relay.publishStatus();
  h = await waitFor('直播推送中断');
  assert.equal(h.loggedIn, false);
  noInteraction(h);
  stats.gifts = false;
  stats.phase = 'waiting-push';
  relay.publishStatus();
  h = await waitFor('礼物已关闭');
  assert.equal(h.connected, true);
  noInteraction(h);
}

test('Node adapter reports independent transport, login and channel evidence', async t => {
  const source = await upstream(t);
  const sink = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await once(sink, 'listening');
  t.after(() => { for (const ws of sink.clients) ws.terminate(); sink.close(); });
  let health;
  let business = 0;
  sink.on('connection', ws => ws.on('message', raw => {
    const e = JSON.parse(raw);
    if (e.type === 'heartbeat') health = e.health;
    else business++;
  }));
  await runChild(t, process.execPath, [resolve(import.meta.dirname, '../DyHub/dist/index.js')], {
    DYHUB_WS_URL: source.url, FENGHUO_ROOM_ID: '10',
    FENGHUO_INGEST_WS: 'ws://127.0.0.1:' + sink.address().port + '/ws/ingest'
  });
  await exerciseStatus(source, () => health);
  assert.equal(business, 0);
});

const binary = process.env.FENGHUO_TEST_SERVER;
async function isolatedService(t, env = {}) {
  const proc = await runChild(t, resolve(binary), [], { ...env, FENGHUO_PORT: '0' });
  const base = await until(() => proc.output().match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1], 'test server');
  const get = async path => {
    const res = await fetch(base + path, { redirect: 'error' });
    assert.equal(res.status, 200, path);
    return res.json();
  };
  const post = async (action, body, status = 200) => {
    const res = await fetch(base + '/api/adapters/' + action, {
      method: 'POST', redirect: 'error', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body)
    });
    assert.equal(res.status, status, action);
    const reply = await res.json();
    assert.equal(reply.ok, status === 200);
    return reply;
  };
  async function account(scope) {
    const state = await get('/api/health');
    assert.equal(state.status, 'ok');
    assert.equal(state.dataScope, scope);
    assert.equal(state.periodTransition, false);
    assert.match(state.periodId, /^\d{4}-(0[1-9]|1[0-2])$/);
    const [year, month] = state.periodId.split('-').map(Number);
    assert.equal(state.periodEndsAtMs, Date.UTC(year, month, 1, -8));
    assert.match(state.periodLabel, /北京时间/);
    assert.match(state.dataPartition, scope === 'drill' ? /^drill$/ : /^live-[A-F0-9]{24}$/);
    assert.equal(state.dbPath, join(proc.cwd, 'fenghuo-' + state.periodId + '-' + state.dataPartition + '.db'));
    assert.ok(existsSync(state.dbPath));
    assert.ok(!existsSync(join(proc.cwd, 'fenghuo.db')));
    return state;
  }
  return { base, get, post, account };
}

// Exercise the actual HTTP upgrade. Do not send any business frame.
function converter(base, roomId) {
  return new WebSocket(base.replace('http:', 'ws:') + '/ws/ingest', {
    handshakeTimeout: 2000, headers: { 'X-Fenghuo-Room': roomId }
  });
}

async function refusedConverter(base, roomId) {
  const socket = converter(base, roomId);
  const status = await new Promise((resolve, reject) => {
    socket.once('error', reject);
    socket.once('open', () => { resolve(101); socket.terminate(); });
    socket.once('unexpected-response', (_request, response) => {
      resolve(response.statusCode);
      socket.terminate();
      response.destroy();
    });
  });
  assert.equal(status, 409);
}

test('desk nation payloads and saved gift names round-trip on an empty local server', { skip: !binary }, async t => {
  const { base, get } = await isolatedService(t);
  const put = async (path, data, status=200) => {
    const result = await fetch(base+path, {
      method: 'PUT', redirect: 'error', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(data)
    });
    const reply = await result.json();
    assert.equal(result.status, status, path + ' ' + JSON.stringify(reply).slice(0,160));
    return reply;
  };
  const { battleId:expectedBattleId }=await get('/api/state');
  const sides = { Qi:'Defender', Chu:'Neutral', Yan:'Neutral', Zhao:'Attacker' };
  const names = { Qi:'齐国', Chu:'楚国', Yan:'燕国', Zhao:'赵国' };
  const formations=[
    names,
    { Qi:'魏国', Chu:'蜀国', Yan:'吴国', Zhao:'群雄' },
    { Qi:'青龙军', Chu:'朱雀军', Yan:'玄武军', Zhao:'白虎军' }
  ];
  for(const next of formations){
    await put('/api/nations', { expectedBattleId, sides, names:next });
    const current=await get('/api/state');
    for(const n of current.nations) {
      assert.equal(n.name,next[n.id]);
      assert.equal(n.side,sides[n.id]);
    }
  }
  const prior=await get('/api/state');
  const switchBack={ ...sides, Qi:'Attacker', Zhao:'Defender' };
  for(const invalid of [{}, {Qi:'齐国'}, {...names,Chu:'吴国'}, {...names,Qi:'民间名号'}])
    await put('/api/nations', {expectedBattleId, sides:switchBack, names:invalid},400);
  await put('/api/nations',{names, sides:switchBack, expectedBattleId:'old'},409);
  await put('/api/nations',{names, sides:switchBack},409);
  assert.deepEqual((await get('/api/state')).nations,prior.nations);
  await put('/api/nations',{expectedBattleId, names:null, sides:switchBack});
  const after=await get('/api/state');
  assert.ok(after.nations.every(n=>n.side===switchBack[n.id] && n.name===formations[2][n.id]));
  const {revision,rules}=await get('/api/gift-rules?versioned=true');
  const payload=rules.map(({id,giftName,enabled})=>({id,giftName,enabled}));
  const path='/api/gift-rules?expectedRevision='+encodeURIComponent(revision);
  const unknown=structuredClone(payload);
  unknown[0].giftName='本房没有记录';
  await put(path,unknown,400);
  assert.equal((await get('/api/gift-rules?versioned=true')).revision,revision);
  payload[0].enabled=!payload[0].enabled;
  await put(path,payload);
  await put(path,payload,409);
  const saved=await get('/api/gift-rules');
  assert.equal(saved.find(r=>r.id===payload[0].id).enabled,payload[0].enabled);
  assert.equal((await get('/api/state')).cheerTotal,0);
});

test('isolated .NET room selection, scoped monthly records and stale disconnect', { skip: !binary }, async t => {
  const source = await upstream(t); // Room 10 only.
  let standalone;
  t.after(() => standalone?.terminate());
  const { base, get, post, account } = await isolatedService(t, { FENGHUO_ROOM_ID: '11' });
  const read = () => get('/api/adapters');
  const local = await account('drill');
  const initial = await read();
  assert.equal(initial.roomId, '11');
  assert.equal(initial.connectionRequested, true);
  assert.equal(initial.drillLocked, false);
  assert.equal(initial.liveLocked, false);
  assert.equal(initial.giftBands, null);
  assert.ok(!Object.hasOwn(initial, 'anchorId'));
  assert.deepEqual(initial.receivedGifts, []);
  const stamp = { expectedBattleId: local.battleId, expectedConnectionEpoch: initial.connectionEpoch };
  // Mere selection and a mismatched handshake must not unlock live records.
  await refusedConverter(base, '10');
  await account('drill');
  standalone = converter(base, '11');
  await once(standalone, 'open');
  const previous = await account('live');
  const before = await get('/api/state');
  assert.equal(before.liveServiceConnected, true);
  assert.equal(before.liveLocked, false);
  assert.equal(before.liveParticipation, false);
  await post('switch', { ...stamp, adapterId: 'dyhub', roomId: '10', endpointUrl: source.url + '?roomId=11' }, 400);
  assert.equal((await read()).connectionEpoch, initial.connectionEpoch);
  await post('switch', { ...stamp, adapterId: 'dyhub', roomId: '10', endpointUrl: source.url + '?roomId=10' });
  await until(async () => (await read()).providers[0].health.connected, 'same-room control source');
  await until(() => standalone.readyState === WebSocket.CLOSED, 'old converter released');
  await refusedConverter(base, '10'); // the direct connection owns this room
  const switched = await read();
  assert.equal(switched.roomId, '10');
  assert.equal(switched.connectionRequested, true);
  assert.ok(switched.connectionEpoch > initial.connectionEpoch);
  assert.equal(switched.providers[0].health.roomId, '10');
  assert.equal(switched.providers[0].health.connectionEpoch, switched.connectionEpoch);
  assert.equal(switched.giftBands, null);
  assert.deepEqual(switched.receivedGifts, []);
  noInteraction(switched.providers[0].health);
  const connected = await account('live');
  assert.equal(connected.battleId, local.battleId);
  assert.notEqual(connected.dataPartition, previous.dataPartition);
  const stale = await post('disconnect', { ...stamp, roomId: '11' }, 409);
  assert.equal(stale.reason, 'source_changed');
  assert.equal((await read()).providers[0].health.connected, true);
  await post('disconnect', { ...stamp, roomId: '10', expectedConnectionEpoch: switched.connectionEpoch });
  const stopped = await read();
  assert.equal(stopped.roomId, '10');
  assert.equal(stopped.connectionRequested, false);
  assert.equal(stopped.providers[0].health.connected, false);
  assert.equal(stopped.liveLocked, false);
  assert.equal(stopped.drillLocked, false);
  await refusedConverter(base, '10');
  await account('drill');
  assert.deepEqual(await get('/api/players'), []);
});

test('isolated .NET provider, admin snapshot and reconnect', { skip: !binary }, async t => {
  const source = await upstream(t);
  // End the long-lived HTTP upgrade before asking Kestrel to drain requests.
  let admin;
  t.after(() => admin?.terminate());
  const { base, get, post, account } = await isolatedService(t);
  const lobby = await account('drill');
  const inactive = await get('/api/adapters');
  assert.equal(inactive.roomId, 'local_room');
  assert.equal(inactive.connectionRequested, false);
  assert.equal(inactive.providers[0].health.connected, false);
  assert.equal(inactive.giftBands, null);
  await refusedConverter(base, '10');
  admin = new WebSocket(base.replace('http:', 'ws:') + '/ws/admin');
  let snapshot, logs = 0;
  admin.on('message', raw => {
    const e = JSON.parse(raw);
    if (e.kind === 'snapshot') snapshot = e.payload.adapterHealth;
    if (e.kind === 'event_log') logs++;
  });
  await once(admin, 'open');
  async function connect(url) {
    const before = await get('/api/adapters');
    await post('switch', { adapterId: 'dyhub', roomId: '10', endpointUrl: url,
      expectedBattleId: lobby.battleId, expectedConnectionEpoch: before.connectionEpoch });
  }
  await connect(source.url);
  const read = async () => (await get('/api/adapters')).providers[0].health;
  await exerciseStatus(source, read);
  const live = await account('live');
  await until(() => snapshot?.message.includes('礼物已关闭'), 'updated WS snapshot');
  noInteraction(snapshot);
  assert.equal(logs, 0);

  const plain = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await once(plain, 'listening');
  t.after(() => { for (const ws of plain.clients) ws.terminate(); plain.close(); });
  const first = once(plain, 'connection');
  await connect('ws://127.0.0.1:' + plain.address().port + '/ws');
  const [ws] = await first;
  await until(async () => (await read()).connected, 'handshake');
  const initial = await read();
  assert.equal(initial.loggedIn, false);
  noInteraction(initial);
  ws.send(JSON.stringify({ type: 'roomStatus', roomId: '10', data: { loggedIn: true } }));
  await until(async () => (await read()).loggedIn, 'login');
  ws.close(1000);
  await until(async () => !(await read()).connected, 'clean close');
  assert.equal((await read()).loggedIn, false);
  await until(async () => (await read()).connected, 'reconnected');
  const again = await read();
  assert.equal(again.loggedIn, false);
  noInteraction(again);
  const reconnected = await account('live');
  if (reconnected.periodId === live.periodId) assert.equal(reconnected.dbPath, live.dbPath);
  const active = await get('/api/state');
  assert.equal(active.connectionRequested, true);
  assert.equal(active.liveServiceConnected, true);
  assert.equal(active.liveLocked, false);
  assert.equal(active.drillLocked, false);
  assert.equal(active.liveParticipation, false);
  const current = await get('/api/adapters');
  await post('disconnect', { roomId: '10', expectedBattleId: active.battleId,
    expectedConnectionEpoch: current.connectionEpoch });
  await until(() => !plain.clients.size, 'source released');
  await account('drill');
  assert.equal(logs, 0);
  assert.deepEqual(await get('/api/players'), []);
});
