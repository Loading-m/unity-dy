// Run from the repository root:
// node --experimental-vm-modules --test Adapters/DyHub/test/source-gate.test.mjs
//
// Exercise the compiled adapter with its actual entry point. Nothing is
// imported from the operating environment: sockets, timers, process state
// and diagnostics are local to one test. No port, real room or payload.
import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

assert.ok(vm.SourceTextModule, 'Run Node with --experimental-vm-modules');
const source = readFileSync(new URL('../dist/index.js', import.meta.url), 'utf8');
const room = '51012';
const server = 'ws://127.0.0.1:23311/ws/ingest';
const upstream = 'ws://127.0.0.1:23312/ws';
const privateText = 'SYNTHETIC_ONLY_NOT_FOR_LOGS';

async function load(overrides = {}, isMain = true) {
  const sockets = [];
  const logs = [];
  const timeouts = new Map();
  const intervals = new Map();
  let id = 0;
  const record = (...parts) => logs.push(parts.join(' '));

  class Socket extends EventEmitter {
    static OPEN = 1;
    readyState = 0;
    sent = [];

    constructor(url, options) {
      super();
      this.url = url;
      this.headers = options?.headers;
      sockets.push(this);
    }

    open() {
      this.readyState = 1;
      this.emit('open');
    }

    send(raw) {
      assert.equal(this.readyState, 1);
      const packet = JSON.parse(raw);
      assert.equal(packet.type, 'heartbeat', 'Only a control frame may be sent');
      this.sent.push(packet);
    }

    terminate() { this.close(1006); }
    close(code) {
      if (this.readyState === 3) return;
      this.readyState = 3;
      this.emit('close', code);
    }

    reply(statusCode) {
      let destroyed = false;
      this.emit('unexpected-response', {}, {
        statusCode,
        destroy() { destroyed = true; }
      });
      assert.ok(destroyed, 'A refused response must not hold a connection open');
    }

    data(value) {
      this.emit('message', Buffer.from(typeof value === 'string' ? value : JSON.stringify(value)));
    }
  }

  const proc = { env: {
    FENGHUO_ROOM_ID: room, FENGHUO_INGEST_WS: server, DYHUB_WS_URL: upstream,
    ...overrides
  } };
  const context = vm.createContext({
    URL, process: proc,
    console: { log: record, warn: record, error: record },
    setTimeout(fn, delay) { timeouts.set(++id, { fn, delay }); return id; },
    clearTimeout(key) { timeouts.delete(key); },
    setInterval(fn, delay) { intervals.set(++id, { fn, delay }); return id; },
    clearInterval(key) { intervals.delete(key); }
  });
  const adapter = new vm.SourceTextModule(source, {
    context, initializeImportMeta(meta) { meta.main = isMain; }
  });
  // Reject any new import, including network or filesystem helpers, rather
  // than accidentally passing it through to the host's module loader.
  const fakes = new Map([
    ['ws', Socket],
    ['node:crypto', { randomBytes: () => Buffer.from([1, 2, 3]) }]
  ]);
  await adapter.link(async key => {
    assert.ok(fakes.has(key), 'Unexpected adapter dependency: ' + key);
    return new vm.SyntheticModule(['default'], function () {
      this.setExport('default', fakes.get(key));
    }, { context });
  });
  await adapter.evaluate();

  function retry() {
    assert.equal(timeouts.size, 1, 'Only one retry may be pending');
    const [key, { fn, delay }] = timeouts.entries().next().value;
    assert.equal(delay, 3000);
    timeouts.delete(key);
    fn();
  }

  function assertStopped() {
    assert.equal(timeouts.size + intervals.size, 0, 'A timer survived shutdown');
    assert.ok(sockets.every(socket => socket.readyState === 3));
    assert.ok(logs.every(line => !line.includes(privateText)), 'A private value reached the log');
  }

  return { sockets, timeouts, retry, assertStopped, proc };
}

test('importing the translator is inert even with valid launch settings', async () => {
  const run = await load({}, false);
  assert.equal(run.sockets.length, 0);
  run.assertStopped();
});

for (const [name, env] of [
  ['room not selected', { FENGHUO_ROOM_ID: undefined }],
  ['placeholder', { FENGHUO_ROOM_ID: 'local_room' }],
  ['leading zero', { FENGHUO_ROOM_ID: '010' }],
  ['out of range', { FENGHUO_ROOM_ID: '18446744073709551616' }],
  ['bad epoch', { FENGHUO_EPOCH: '-3' }],
  ['wrong room query', { DYHUB_WS_URL: upstream + '?roomId=51111' }],
  ['remote collector', { DYHUB_WS_URL: 'ws://example.invalid/ws' }],
  ['remote server', { FENGHUO_INGEST_WS: 'ws://example.invalid/ws/ingest' }],
  ['credentials', { DYHUB_WS_URL: 'ws://' + privateText + '@127.0.0.1:3830/ws' }],
  ['query with content', { FENGHUO_INGEST_WS: server + '?message=' + privateText }],
  ['wrong route', { FENGHUO_INGEST_WS: 'ws://127.0.0.1:23311/ws/admin' }],
  ['opaque endpoint', { DYHUB_WS_URL: 'ws+unix:///fake-collector' }]
]) {
  test(name + ' allocates zero sockets', async () => {
    const run = await load(env);
    assert.equal(run.proc.exitCode, 2);
    assert.equal(run.sockets.length, 0);
    run.assertStopped();
  });
}

for (const status of [302, 403, 409]) {
  test('ingest HTTP ' + status + ' prevents any upstream and stops the adapter', async () => {
    const run = await load();
    assert.equal(run.sockets.length, 1);
    const [first] = run.sockets;
    assert.equal(first.url, server);
    assert.equal(first.headers['X-Fenghuo-Room'], room);
    first.reply(status);
    assert.equal(run.sockets.length, 1);
    run.assertStopped();
  });
}

test('a transient local outage retries only the service before any collection', async () => {
  const run = await load();
  run.sockets[0].reply(503);
  run.retry();
  assert.deepEqual(run.sockets.map(s => s.url), [server, server]);
  run.sockets[1].emit('error', new Error(privateText));
  run.sockets[1].terminate();
  run.retry();
  assert.deepEqual(run.sockets.map(s => s.url), [server, server, server]);
  run.sockets[2].reply(409);
  run.assertStopped();
});

test('permission first, selected-room status only, then no stale callbacks', async () => {
  const selected = upstream + '?roomId=' + room;
  const run = await load({ DYHUB_WS_URL: selected });
  const [service] = run.sockets;
  service.open();
  assert.equal(service.sent.length, 1);
  assert.equal(service.sent[0].health.connected, false);
  assert.equal(service.sent[0].roomId, room);
  const collector = run.sockets[1];
  assert.equal(collector.headers['X-Fenghuo-Room-Status'], '1');
  collector.open();
  assert.equal(service.sent[1].health.connected, true);
  const status = { type: 'roomStatus', data: { loggedIn: true, phase: 'receiving' } };
  collector.data(status);
  collector.data({ ...status, roomId: '9998' });
  collector.data({ ...status, roomId: room, platform: 'other' });
  collector.data('invalid-' + privateText);
  assert.equal(service.sent.length, 2);
  collector.data({ ...status, roomId: room, platform: 'douyin' });
  assert.equal(service.sent.length, 3);
  assert.equal(service.sent.at(-1).health.loggedIn, true);
  assert.equal(service.sent.at(-1).health.eventsReceived, 0);

  service.close(1006);
  assert.equal(collector.readyState, 3);
  run.retry();
  collector.emit('error', new Error(privateText));
  collector.emit('close', 1006);
  collector.data({ ...status, roomId: room });
  assert.equal(service.sent.length, 3);
  assert.deepEqual(run.sockets.map(s => s.url), [server, selected, server]);
  run.sockets.at(-1).reply(409);
  run.assertStopped();
});

test('intentional disconnect cancels pending upstream retry', async () => {
  const run = await load();
  const [service] = run.sockets;
  service.open();
  const collector = run.sockets[1];
  collector.open();
  collector.terminate();
  assert.equal(run.timeouts.size, 1);
  assert.equal(service.sent.at(-1).health.connected, false);
  service.close(1008);
  run.assertStopped();
  assert.equal(run.sockets.length, 2);
});

test('fresh epoch on recovery, service loss interrupts an in-flight handshake', async () => {
  const run = await load();
  const [service] = run.sockets;
  service.open();
  const collector = run.sockets[1];
  collector.open();
  collector.terminate();
  run.retry();
  assert.equal(run.sockets.length, 3);
  const second = run.sockets[2];
  second.open();
  assert.equal(service.sent.at(-1).connectionEpoch, 2);
  assert.equal(service.sent.at(-1).health.loggedIn, false);
  second.terminate();
  run.retry();
  const third = run.sockets[3];
  assert.equal(third.readyState, 0);
  service.close(1000);
  third.emit('open');
  third.emit('error', new Error(privateText));
  third.emit('close', 1006);
  run.assertStopped();
});
