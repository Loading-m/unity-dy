// Runs only in the new CDP target. Do not enable Network: it also delivers headers.
// The page never exports socket URLs, arbitrary page state or text frames.
export function observe(room, expectedInternal, key, maxFrame) {
  const correctPage = () => window === window.top && location.origin === 'https://live.douyin.com'
    && (location.pathname === '/' + room || location.pathname === '/' + room + '/');
  if (!correctPage() || Object.hasOwn(window, key)) return;

  const Original = window.WebSocket;
  const controller = new AbortController();
  const signal = controller.signal;
  let pinned = expectedInternal;
  let active = 0, refused = 0, dropped = 0, queued = 0, pending = 0;
  let lastPoll = Date.now();
  let queue = [];
  let chain = Promise.resolve();

  function receive(event) {
    if (!event.isTrusted || !correctPage() || signal.aborted) return;
    const binary = event.data;
    if (!(binary instanceof Blob || binary instanceof ArrayBuffer)) return;
    const size = binary.size ?? binary.byteLength;
    if (!size || size > maxFrame || queued + size > 2 * maxFrame || pending + queue.length >= 128) {
      dropped++;
      return;
    }
    queued += size;
    pending++;
    // Preserve arrival order even for Blob.arrayBuffer() and bound the outstanding work.
    chain = chain.then(async () => {
      const bytes = new Uint8Array(binary instanceof Blob ? await binary.arrayBuffer() : binary);
      if (signal.aborted || !correctPage()) return;
      let raw = '';
      for (let i = 0; i < bytes.length; i += 16384) {
        raw += String.fromCharCode(...bytes.subarray(i, i + 16384));
      }
      queue.push({ size, data: btoa(raw) });
    }).catch(() => { queued -= size; dropped++; }).finally(() => { pending--; });
  }

  function watch(socket) {
    if (!correctPage() || signal.aborted) return;
    const address = new URL(socket.url);
    if (address.protocol !== 'wss:' || !/^webcast[a-z0-9-]*[.]douyin[.]com$/.test(address.hostname)
        || !/^\/webcast\/im\/push(?:\/v[0-9]+)?\/?$/.test(address.pathname)) return;
    const stream = address.searchParams.get('room_id');
    const web = address.searchParams.get('web_rid');
    if (!/^[1-9][0-9]{0,19}$/.test(stream) || (web && web !== room) || (pinned && pinned !== stream)) {
      refused++;
      return;
    }
    pinned = stream;
    active++;
    socket.addEventListener('message', receive, { signal });
    socket.addEventListener('close', () => { active--; }, { once: true, signal });
  }

  const observed = new Proxy(Original, {
    construct(target, args, ctor) {
      const socket = Reflect.construct(target, args, ctor);
      try { watch(socket); } catch { refused++; }
      return socket;
    }
  });
  function dispose() {
    if (window.WebSocket === observed) window.WebSocket = Original;
    controller.abort();
    queue = [];
    clearInterval(watchdog);
    delete window[key];
  }
  const watchdog = setInterval(() => {
    if (!correctPage() || Date.now() - lastPoll > 30000) dispose();
  }, 5000);
  window.addEventListener('pagehide', dispose, { once: true, signal });
  Object.defineProperty(window, key, {
    configurable: true,
    value(stop) {
      if (stop || !correctPage()) { dispose(); return null; }
      lastPoll = Date.now();
      const frames = queue.map(({ size, data }) => { queued -= size; return data; });
      queue = [];
      const result = { pinned, active, refused, dropped, frames };
      refused = dropped = 0;
      return result;
    }
  });
  window.WebSocket = observed;
}
