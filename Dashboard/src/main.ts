import { createApp } from 'vue';
import { createPinia } from 'pinia';
import ElementPlus, { ElMessage } from 'element-plus';
import 'element-plus/dist/index.css';
import 'element-plus/theme-chalk/dark/css-vars.css';
import './style.css';
import App from './App.vue';

// Previous local builds cached the selected role. Never reuse it.
try { for (const old of ['fh_token','fh_role']) localStorage.removeItem(old); } catch { /* Storage can be disabled. */ }
const app = createApp(App);
app.use(createPinia());
app.use(ElementPlus);
app.config.errorHandler = (error) => {
  console.error(error);
  ElMessage.error(error instanceof Error && /[一-龥]/.test(error.message)
    ? error.message : '本机服务暂时不可用，请检查连接后再试');
};
app.mount('#app');
