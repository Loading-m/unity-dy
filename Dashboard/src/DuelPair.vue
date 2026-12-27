<script setup lang="ts">
import { nationIds } from './match';
const props=defineProps<{
  attacker:string; defender:string; names:Record<string,string>;
  disabled:boolean; occupied?:string[];
}>();
const emit=defineEmits<{change:[attacker:string,defender:string]}>();
function locked(id:string){return props.disabled || props.occupied?.includes(id);}
</script>

<template>
  <div class="duel-pair">
    <label class="offense">攻方
      <el-select :model-value="attacker" aria-label="进攻国" :disabled="locked(attacker)" @change="emit('change',$event,defender)">
        <el-option v-for="id in nationIds.filter(k=>k!==defender)" :key="id" :value="id" :label="names[id]" />
      </el-select>
    </label>
    <el-button :disabled="disabled" @click="emit('change',defender,attacker)">互换攻守</el-button>
    <label class="defense">守方
      <el-select :model-value="defender" aria-label="防守国" :disabled="locked(defender)" @change="emit('change',attacker,$event)">
        <el-option v-for="id in nationIds.filter(k=>k!==attacker)" :key="id" :value="id" :label="names[id]" />
      </el-select>
    </label>
  </div>
</template>

<style scoped>
.duel-pair{display:grid;grid-template-columns:minmax(0,168px) auto minmax(0,168px);justify-content:start;align-items:end;gap:10px;margin:10px 0}
.duel-pair label{display:grid;gap:5px;font-size:13px;font-weight:600;min-width:0}
.duel-pair .el-select{width:100%}
.duel-pair button{padding:8px 12px}
.offense{color:#f5b784}.defense{color:#91ddca}
@media (max-width:540px){
  .duel-pair{gap:6px;grid-template-columns:minmax(0,1fr) auto minmax(0,1fr)}
  .duel-pair button{padding:6px;font-size:12px}
  .duel-pair :deep(.el-select__wrapper){padding-inline:7px}
}
</style>
