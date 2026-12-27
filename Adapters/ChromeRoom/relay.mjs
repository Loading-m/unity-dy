import { createServer } from 'node:http';
import { once } from 'node:events';
import { WebSocket, WebSocketServer } from '../DyHub/node_modules/ws/wrapper.mjs';
import { decodeFrame, MAX_FRAME } from './decode.mjs';

export function collector(room, gifts = true) {
  const seen = new Set();
  const stats = {
    phase: 'waiting-browser', gifts, frames: 0, pushFrames: 0, invalid: 0, refused: 0,
    dropped: 0, duplicates: 0, events: 0, notDelivered: 0, lastPushMs: 0,
    chatEvents: 0, likeEvents: 0, giftMessages: 0, giftEvents: 0, giftDuplicates: 0
  };
  let stream = '';
  return {
    stats,
    ingest(batch, publish) {
      stats.refused += batch.refused;
      stats.dropped += batch.dropped;
      if (stats.phase === 'waiting-socket' && batch.active) stats.lastPushMs = 0;
      if (!stream) stream = batch.pinned;
      if (stream !== batch.pinned) throw new Error('直播场次已变化，请重新确认目标房间');
      for (const raw of batch.frames) {
        stats.frames++;
        let decoded;
        try {
          if (typeof raw !== 'string' || raw.length > Math.ceil(MAX_FRAME / 3) * 4) throw new RangeError();
          decoded = decodeFrame(Buffer.from(raw, 'base64'), { room, internalRoom: stream, gifts });
        } catch {
          stats.invalid++;
          continue;
        }
        if (!decoded) continue;
        stats.pushFrames++;
        stats.lastPushMs = Date.now();
        stats.invalid += decoded.invalid;
        stats.giftMessages += decoded.giftMessages;
        for (const event of decoded.events) {
          if (seen.has(event.id)) {
            stats.duplicates++;
            if (event.type === 'gift') stats.giftDuplicates++;
            continue;
          }
          seen.add(event.id);
          if (seen.size > 8192) seen.delete(seen.values().next().value);
          stats.events++;
          if (event.type === 'gift') stats.giftEvents++;
          else if (event.type === 'chat') stats.chatEvents++;
          else if (event.type === 'like') stats.likeEvents++;
          if (!publish(event)) stats.notDelivered++;
        }
      }
      stats.phase = !batch.active ? 'waiting-socket' : !stats.lastPushMs ? 'waiting-push'
        : Date.now() - stats.lastPushMs > 90000 ? 'quiet' : 'receiving';
    }
  };
}

// Source-only WS. No HTTP controls, remote binds, event injection or history.
export async function listen(port, room, stats) {
  const sockets = new WebSocketServer({ noServer: true, perMessageDeflate: false, maxPayload: 1024 });
  // Older clients count every JSON object as an audience event. Status is opt-in.
  const statusClients = new WeakSet();
  function sendStatus(ws) {
    if (ws.readyState !== WebSocket.OPEN || !statusClients.has(ws)) return;
    const phase = stats.phase;
    const status = phase === 'receiving' ? 'live' : phase === 'quiet' ? 'error' : 'connecting';
    ws.send(JSON.stringify({ type: 'roomStatus', roomId: room, platform: 'douyin',
      data: { phase, status, giftsEnabled: stats.gifts } }));
  }
  const allowed = req => !req.headers.origin && req.headers.host === '127.0.0.1:' + req.socket.localPort;
  const server = createServer((req, res) => {
    if (!allowed(req) || req.method !== 'GET' || req.url !== '/health') {
      res.writeHead(404).end();
      return;
    }
    res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    res.end(JSON.stringify({ ...stats, clients: sockets.clients.size }));
  });
  server.on('upgrade', (req, socket, head) => {
    socket.on('error', () => socket.destroy());
    if (!allowed(req) || (req.url !== '/ws' && req.url !== '/ws?roomId=' + room) ||
        sockets.clients.size >= 4) {
      socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n');
      return;
    }
    if (stats.phase === 'waiting-browser') {
      socket.end('HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n');
      return;
    }
    sockets.handleUpgrade(req, socket, head, ws => {
      ws.on('error', () => ws.terminate());
      ws.on('message', () => ws.close(1008, 'output only'));
      if (req.headers['x-fenghuo-room-status'] === '1') {
        statusClients.add(ws);
        sendStatus(ws);
      }
    });
  });
  server.listen(port, '127.0.0.1');
  await once(server, 'listening');
  return {
    port: server.address().port,
    publishStatus() {
      for (const ws of sockets.clients) sendStatus(ws);
    },
    publish(event) {
      if (event.roomId !== room) return false;
      let sent = false;
      for (const ws of sockets.clients) {
        if (ws.readyState !== WebSocket.OPEN) continue;
        if (ws.bufferedAmount > 1024 * 1024) { ws.terminate(); continue; }
        ws.send(JSON.stringify(event));
        sent = true;
      }
      return sent;
    },
    async close() {
      for (const ws of sockets.clients) ws.terminate();
      sockets.close();
      const closed = once(server, 'close');
      server.close();
      server.closeAllConnections();
      await closed;
    }
  };
}
