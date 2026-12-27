// Offline only. No Chrome, Douyin, game endpoints or viewer event fixtures.
import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { runInNewContext } from 'node:vm';
import { gzipSync } from 'node:zlib';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { WebSocket, WebSocketServer } from '../DyHub/node_modules/ws/wrapper.mjs';
import { isRoom, localEndpoint, openCdp, watchRoom } from './cdp.mjs';
import { observe } from './observe.mjs';
import { fields, decodeFrame, MAX_FRAME } from './decode.mjs';
import { collector, listen } from './relay.mjs';
import { parseOptions } from './main.mjs';

test('gifts default on, legacy flag stays valid, opt-out is explicit', () => {
  const args = ['--room', '10'];
  for (const [flags, expected] of [[[], true], [['--gifts'], true], [['--no-gifts'], false]]) {
    const { room, gifts } = parseOptions([...args, ...flags]);
    assert.equal(gifts, expected);
    assert.equal(collector(room, gifts).stats.gifts, expected);
  }
  assert.throws(() => parseOptions([...args, '--gifts', '--no-gifts']), /用法/);
});

test('CLI requires a numeric room and restricts listening ports before any I/O', () => {
  const main = fileURLToPath(new URL('./main.mjs', import.meta.url));
  for (const args of [[], ['--room', '../'], ['--room', '10', '--port', '0']]) {
    const res = spawnSync(process.execPath, [main, ...args], { encoding: 'utf8' });
    assert.equal(res.status, 1);
    assert.match(res.stderr, /用法/);
    assert.equal(res.stdout, '');
  }
  for (const id of ['0', '123?x', 'http://', '123/', '10\n', undefined]) assert.ok(!isRoom(id));
});

test('only local Chrome endpoint form is accepted', () => {
  const path = '/devtools/browser/00000000-0000-0000-0000-000000000000';
  assert.equal(localEndpoint('9222\n' + path), 'ws://127.0.0.1:9222' + path);
  for (const s of ['9000\n' + path, '9222\n/devtools/page/1', '9222\n' + path + '?x']) {
    assert.throws(() => localEndpoint(s));
  }
});

test('generic protobuf fields preserve uint64 IDs and skip fixed-width data', () => {
  const bytes = Buffer.from('08ffffffffffffffffff011100000000000000001d0000000022020102', 'hex');
  assert.deepEqual([...fields(bytes)], [[1, 18446744073709551615n], [4, Buffer.from([1, 2])]]);
});

test('invalid, incomplete and oversized packets are rejected', () => {
  for (const hex of ['00', '08ff', '0f', '1208ff', '08ffffffffffffffffff02', '09ff', '0dff']) {
    assert.throws(() => [...fields(Buffer.from(hex, 'hex'))]);
  }
  assert.throws(() => decodeFrame(Buffer.alloc(MAX_FRAME + 1)));
});

// A push envelope with zero messages, never an audience message.
function emptyEnvelope(payload = Buffer.alloc(0)) {
  assert.ok(payload.length < 128);
  return Buffer.concat([Buffer.from([58, 3, 109, 115, 103, 66, payload.length]), payload]);
}

test('plain and gzip empty envelopes, unrelated data and broken gzip', () => {
  for (const payload of [Buffer.alloc(0), gzipSync(Buffer.alloc(0))]) {
    assert.deepEqual(decodeFrame(emptyEnvelope(payload)), { events: [], invalid: 0, giftMessages: 0 });
  }
  assert.equal(decodeFrame(Buffer.from('3a0361636b', 'hex')), null);
  assert.throws(() => decodeFrame(emptyEnvelope(Buffer.from([31, 139]))));
});

function harness(pathname, top = true, expected = '') {
  // No native or network WebSocket in this VM. Check listener registration only.
  class Socket extends EventTarget {
    constructor(url) { super(); this.url = url; }
  }
  const window = Object.assign(new EventTarget(), { WebSocket: Socket });
  window.top = top ? window : {};
  const location = { pathname, origin: 'https://live.douyin.com' };
  runInNewContext('(' + observe.toString() + ')("10", "' + expected + '", "readBatch", 1024)', {
    window, location, URL, AbortController, setInterval: () => 0, clearInterval: () => {}
  });
  return { window, location, Socket };
}

test('observer ignores other pages, embedded contexts and socket paths', () => {
  for (const { window, Socket } of [harness('/11'), harness('/10', false), harness('/100/')]) {
    assert.equal(window.WebSocket, Socket);
    assert.equal(window.readBatch, undefined);
  }
  const { window, Socket } = harness('/10/');
  new window.WebSocket('wss://other.invalid/webcast/im/push/v2/?room_id=20');
  new window.WebSocket('wss://webcast1.douyin.com/unrelated?room_id=20');
  assert.equal(window.readBatch().active, 0);
  window.readBatch(true);
  assert.equal(window.WebSocket, Socket);
});

test('observer pins one stream, rejects a mismatched page ID and disposes on navigation', () => {
  const { window, location, Socket } = harness('/10');
  const prefix = 'wss://webcast1-ws-web-lq.douyin.com/webcast/im/push/v2/?room_id=';
  new window.WebSocket(prefix + '20&web_rid=11');
  new window.WebSocket(prefix + '21');
  new window.WebSocket(prefix + '22');
  const result = window.readBatch();
  assert.equal(result.pinned, '21');
  assert.equal(result.active, 1);
  assert.equal(result.refused, 2);
  assert.equal(result.frames.length, 0);
  location.pathname = '/12';
  assert.equal(window.readBatch(), null);
  assert.equal(window.WebSocket, Socket);
  const locked = harness('/10', true, '23').window;
  new locked.WebSocket(prefix + '21');
  assert.equal(locked.readBatch().active, 0);
  locked.readBatch(true);
});

test('empty packets never publish, stream changes fail closed', () => {
  const source = collector('10');
  const batch = { pinned: '20', active: 1, refused: 0, dropped: 0,
    frames: [emptyEnvelope().toString('base64'), 'AA=='] };
  source.ingest(batch, () => assert.fail('unexpected publish'));
  assert.equal(source.stats.pushFrames, 1);
  assert.equal(source.stats.invalid, 1);
  assert.equal(source.stats.events, 0);
  for (const key of ['chatEvents', 'likeEvents', 'giftMessages', 'giftEvents', 'giftDuplicates'])
    assert.equal(source.stats[key], 0);
  assert.equal(source.stats.gifts, true);
  assert.throws(() => source.ingest({ ...batch, pinned: '21' }, () => {}));
});

test('CDP transport only addresses a freshly created target and detaches on stop', async t => {
  const server = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await once(server, 'listening');
  const stop = new AbortController();
  const calls = [];
  server.on('connection', ws => ws.on('message', raw => {
    const cmd = JSON.parse(raw);
    calls.push(cmd);
    const result = {
      'Target.createTarget': { targetId: 'created' },
      'Target.attachToTarget': { sessionId: 'only' },
      'Page.addScriptToEvaluateOnNewDocument': { identifier: 'observer' },
      'Runtime.evaluate': { result: { value: { pinned: '', active: 0, frames: [], dropped: 0, refused: 0 } } }
    }[cmd.method] ?? {};
    ws.send(JSON.stringify({ id: cmd.id, sessionId: cmd.sessionId, result }));
  }));
  t.after(() => { for (const client of server.clients) client.terminate(); server.close(); });
  const cdp = await openCdp('ws://127.0.0.1:' + server.address().port, stop.signal);
  t.after(() => cdp.close());
  await assert.rejects(watchRoom(cdp, { room: '10' }, stop.signal, () => stop.abort()), { name: 'AbortError' });
  assert.deepEqual(calls.map(cmd => cmd.method), [
    'Target.createTarget', 'Target.attachToTarget', 'Page.enable', 'Page.addScriptToEvaluateOnNewDocument',
    'Page.navigate', 'Runtime.evaluate', 'Page.removeScriptToEvaluateOnNewDocument',
    'Runtime.evaluate', 'Target.detachFromTarget'
  ]);
  assert.equal(calls[0].params.url, 'about:blank');
  assert.equal(calls[1].params.targetId, 'created');
  assert.equal(calls[4].params.url, 'https://live.douyin.com/10');
  for (const cmd of calls.slice(2, -1)) assert.equal(cmd.sessionId, 'only');
  assert.equal(calls.at(-1).params.sessionId, 'only');
});

test('a mismatched internal room never reaches the collector and the session detaches', async () => {
  const calls = [];
  const cdp = { async call(method) {
    calls.push(method);
    if (method === 'Target.createTarget') return { targetId: 'owned' };
    if (method === 'Target.attachToTarget') return { sessionId: 'only' };
    if (method === 'Page.addScriptToEvaluateOnNewDocument') return { identifier: 'new' };
    if (method === 'Runtime.evaluate') return { result: {
      value: { pinned: '22', active: 1, frames: [], dropped: 0, refused: 0 }
    } };
    return {};
  } };
  await assert.rejects(watchRoom(cdp, { room: '10', internalRoom: '21' },
    new AbortController().signal, () => assert.fail('wrong room')), /房间标识/);
  assert.ok(calls.includes('Page.removeScriptToEvaluateOnNewDocument'));
  assert.equal(calls.at(-1), 'Target.detachFromTarget');
});

test('CDP disconnect rejects outstanding calls without retrying or listing tabs', async t => {
  const server = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await once(server, 'listening');
  const methods = [];
  server.on('connection', ws => ws.on('message', raw => {
    methods.push(JSON.parse(raw).method);
    ws.close();
  }));
  t.after(() => server.close());
  const signal = new AbortController().signal;
  const cdp = await openCdp('ws://127.0.0.1:' + server.address().port, signal);
  await assert.rejects(watchRoom(cdp, { room: '10' }, signal, () => {}), /调试连接已关闭/);
  assert.deepEqual(methods, ['Target.createTarget']);
});

test('loopback relay: host, origin, room, readiness, port conflict, clean shutdown', async t => {
  const { stats } = collector('10');
  const relay = await listen(0, '10', stats);
  let closed = false;
  t.after(async () => { if (!closed) await relay.close(); });
  const address = '127.0.0.1:' + relay.port;
  const health = 'http://' + address + '/health';
  const connect = (suffix = '/ws', options) => new WebSocket('ws://' + address + suffix, options);
  await assert.rejects(listen(relay.port, '10', stats), { code: 'EADDRINUSE' });
  const initial = await (await fetch(health)).json();
  assert.equal(initial.phase, 'waiting-browser');
  assert.equal(initial.gifts, true);
  assert.equal((await fetch(health, { headers: { Origin: 'https://other.invalid' } })).status, 404);
  await assert.rejects(once(connect(), 'open'), /503/);
  stats.phase = 'waiting-socket';
  await assert.rejects(once(connect('/ws?roomId=11'), 'open'), /403/);
  await assert.rejects(once(connect('/ws', { origin: 'https://other.invalid' }), 'open'), /403/);
  await assert.rejects(once(connect('/ws', { headers: { Host: 'other.invalid' } }), 'open'), /403/);
  const ws = connect();
  await once(ws, 'open');
  assert.equal((await (await fetch(health)).json()).clients, 1);
  const disconnected = once(ws, 'close');
  await relay.close();
  closed = true;
  await disconnected;
  const again = await listen(relay.port, '10', stats);
  await again.close();
});
