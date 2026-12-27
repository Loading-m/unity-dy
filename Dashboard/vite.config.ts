import { defineConfig, type ProxyOptions } from 'vite';
import vue from '@vitejs/plugin-vue';

const service = 'http://127.0.0.1:17888';

// Check the original browser request before translating either header. The
// service deliberately accepts a single origin on its own loopback port.
const deskOnly: NonNullable<ProxyOptions['bypass']> = (req, res) => {
  const { host, origin, referer } = req.headers;
  const site = req.headers['sec-fetch-site'];
  const { remoteAddress, localPort } = req.socket;
  if (!localPort || !remoteAddress || !['127.0.0.1', '::1', '::ffff:127.0.0.1'].includes(remoteAddress)) return false;
  if (host !== '127.0.0.1:' + localPort && host !== 'localhost:' + localPort && host !== '[::1]:' + localPort) return false;
  const local = 'http://' + host;
  if (site !== undefined && site !== 'same-origin') return false;
  if (origin !== undefined && origin !== local) return false;
  if (referer !== undefined) {
    try { if (new URL(referer).origin !== local) return false; }
    catch { return false; }
  }
  // Same-origin reads often omit Origin. Require a browser same-origin signal
  // in that case. Mutations and WebSocket upgrades must have an exact Origin.
  if (!origin && (!res || (req.method !== 'GET' && req.method !== 'HEAD') || (!site && !referer))) return false;
};
const proxy: ProxyOptions = {
  target: service,
  changeOrigin: true,
  headers: { origin: service },
  bypass: deskOnly
};

export default defineConfig({
  base: '/admin/',
  plugins: [vue()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    strictPort: true,
    cors: false,
    proxy: {
      '^/api(?:/|[?]|$)': proxy,
      '^/ws/admin(?:[?]|$)': { ...proxy, ws: true }
    }
  },
  // A static build preview has no reason to control the live desk.
  preview: { proxy: {} }
});
