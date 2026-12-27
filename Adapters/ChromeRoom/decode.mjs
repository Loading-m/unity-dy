// Wire field numbers: https://github.com/ymstar/dyhub/blob/main/src/proto/douyin.proto.ts
// Only select fields needed by Fenghuo. Unknown fields stay as slices or are skipped.
import { gunzipSync } from 'node:zlib';

export const MAX_FRAME = 2 * 1024 * 1024;
const MAX_INFLATED = 8 * 1024 * 1024;
const utf8 = new TextDecoder('utf-8', { fatal: true });

function requireValid(ok) {
  if (!ok) throw new RangeError('invalid wire data');
}

// uint64 IDs must never pass through Number. Reject partial or overflowing varints.
export function* fields(bytes) {
  let pos = 0;
  function readVarint() {
    let value = 0n;
    for (let i = 0; i < 10; i++) {
      const b = bytes[pos++];
      requireValid(b !== undefined && (i < 9 || b <= 1));
      value |= BigInt(b & 127) << BigInt(i * 7);
      if (b < 128) return value;
    }
    throw new RangeError('bad varint');
  }
  let count = 0;
  while (pos < bytes.length) {
    const key = readVarint();
    requireValid(++count <= 16384 && key >= 8n && key <= 0xffffffffn);
    const id = Number(key >> 3n);
    const wire = Number(key & 7n);
    if (wire === 0) {
      yield [id, readVarint()];
    } else if (wire === 2) {
      const size = Number(readVarint());
      requireValid(size <= bytes.length - pos);
      const start = pos;
      pos += size;
      yield [id, bytes.subarray(start, pos)];
    } else {
      requireValid(wire === 1 || wire === 5);
      pos += wire === 1 ? 8 : 4;
      requireValid(pos <= bytes.length);
    }
  }
}

function record(bytes) {
  requireValid(Buffer.isBuffer(bytes));
  return new Map(fields(bytes));
}
function str(value, limit = 256) {
  if (value === undefined) return '';
  requireValid(Buffer.isBuffer(value) && value.length <= limit);
  return utf8.decode(value);
}
function numericId(value) {
  return typeof value === 'bigint' && value > 0n ? String(value) : '';
}
function count(value, fallback = 1) {
  if (value === undefined || value === 0n) return fallback;
  requireValid(typeof value === 'bigint' && value > 0n && value <= 2147483647n);
  return Number(value);
}

function translate(envelope, method, { room, internalRoom, gifts = true }, now) {
  const gift = method === 'WebcastGiftMessage';
  const like = method === 'WebcastLikeMessage';
  if (method !== 'WebcastChatMessage' && !like && !(gift && gifts)) return;
  const body = record(envelope.get(2));
  const common = record(body.get(1));
  // web_rid belongs to the page. Common.roomId belongs to the current stream.
  if (!internalRoom || numericId(common.get(3)) !== internalRoom) return;
  const id = numericId(envelope.get(3)) || numericId(common.get(2));
  const sender = record(body.get(gift ? 7 : like ? 5 : 2));
  const uid = numericId(sender.get(1)) || str(sender.get(1029), 20);
  if (!id || !/^[1-9][0-9]{0,19}$/.test(uid)) return;
  const user = { id: uid, nickname: str(sender.get(3), 512) };
  const created = common.get(4);
  const ts = typeof created === 'bigint' && created > 0n && created < 100000000000000n
    ? Number(created) * (created < 100000000000n ? 1000 : 1) : now;
  const base = { id, roomId: room, platform: 'douyin', ts, timestamp: ts, receivedAt: now, rawMethod: method, user };
  if (like) {
    const n = count(body.get(2), 0);
    if (n) return { ...base, type: 'like', data: { count: n } };
    return;
  }
  if (!gift) {
    const content = str(body.get(3), 8192);
    if (content.trim()) return { ...base, type: 'chat', data: { content } };
    return;
  }
  const item = record(body.get(15));
  const giftName = str(item.get(16));
  const giftId = numericId(body.get(2)) || numericId(item.get(5));
  const groupId = numericId(body.get(11));
  const comboCount = count(body.get(6), 0);
  const repeatCount = count(body.get(5), comboCount || 1);
  const repeatEnd = Boolean(body.get(9));
  // GiftStruct.combo is a capability, not proof of an active combo. A
  // standalone unit is safe without a group, but progress and tails are not.
  if (!giftId || !giftName.trim() || (!groupId && (repeatCount > 1 || comboCount > 1 || repeatEnd))) return;
  const diamondCount = count(item.get(12), 0);
  return { ...base, type: 'gift', data: {
    giftId, giftName, groupId, repeatCount, comboCount, repeatEnd,
    combo: Boolean(item.get(10)), sendType: count(body.get(17), 0),
    diamondCount, diamondValue: diamondCount, groupCount: count(body.get(4))
  } };
}

export function decodeFrame(bytes, options) {
  requireValid(Buffer.isBuffer(bytes) && bytes.length <= MAX_FRAME);
  const frame = record(bytes);
  const kind = str(frame.get(7), 32);
  if (kind !== 'msg' && kind !== 'push') return null;
  let payload = frame.get(8);
  requireValid(Buffer.isBuffer(payload));
  // Detect gzip on the wire, including when the hint is in a repeated header.
  if (payload[0] === 0x1f && payload[1] === 0x8b) {
    payload = gunzipSync(payload, { maxOutputLength: MAX_INFLATED });
  }
  const events = [];
  const now = Date.now();
  let invalid = 0;
  let giftMessages = 0;
  let total = 0;
  for (const [field, message] of fields(payload)) {
    if (field !== 1) continue;
    requireValid(++total <= 4096);
    try {
      const envelope = record(message);
      const method = str(envelope.get(1));
      if (method === 'WebcastGiftMessage') giftMessages++;
      const event = translate(envelope, method, options, now);
      if (event) events.push(event);
    } catch {
      invalid++;
    }
  }
  return { events, invalid, giftMessages };
}
