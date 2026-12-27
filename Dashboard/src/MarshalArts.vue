<template>
  <div class="marshal-arts">
    <p>先入国，每份为本国存 1 招，存招不设上限。备战、暂停、暂时无将时都能存，换场保留，本局结束清空。</p>
    <p>交战时，主将根据骑乘状态、距离和包围情况选招。王旗台各守国的殿前主将也能用本国存招。有效命中才扣 1 招，同一国两次命中间隔至少 6 秒。</p>
    <ul>
      <li><b>破阵龙枪</b><span>直刺 · 最多 3 兵</span></li>
      <li><b>横扫千军</b><span>扇形横扫 · 最多 5 兵</span></li>
      <li><b>回马一枪</b><span>转身反击 · 最多 4 兵</span></li>
    </ul>
    <p>优先攻击普通兵。附近没有可打的普通兵时可破将，一次只打 1 名敌将。基础威力 3.5 点，受耐受减免，满体力主将能扛住一招。</p>
    <small>绝技不伤战马，不召将、不加士气、不破城。看顶部各国「存招」和「已释放」可核对实际出招次数。</small>
  </div>
</template>
<style scoped>
.marshal-arts{flex-basis:100%;min-width:0;margin:9px 0;padding:11px 14px;background:#191f27;border-left:2px solid #c5995c;border-radius:3px;color:#d3dce6;line-height:1.65;font-size:13px}
.marshal-arts p{margin:0 0 4px}
.marshal-arts ul{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px;list-style:none;padding:0;margin:10px 0}
.marshal-arts li{display:flex;flex-wrap:wrap;gap:1px 10px;align-items:baseline;background:#272d36;padding:7px 11px;border-radius:4px}
.marshal-arts b{color:#edc782;white-space:nowrap}
.marshal-arts span,.marshal-arts small{color:#bfcbd7;font-size:12px}
@media(max-width:720px){.marshal-arts ul{grid-template-columns:1fr;gap:4px}.marshal-arts li{justify-content:space-between}}
</style>
