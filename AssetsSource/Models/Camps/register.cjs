// Offline Charpipe input calibration. Uniform scale to the same height and
// floor. No cropping, anisotropic scaling, material or silhouette edits.
const fs = require('node:fs'), path = require('node:path')
const sharp = require(path.join(process.env.HOME,'.local/share/fenghuo/charpipe/node_modules/sharp'))
const dir=process.argv[2], names=['front','left','back','right']
async function measure(src) {
 const {data,info:{width:w,height:h}} = await sharp(src).flatten({background:'#fff'}).toColourspace('srgb').raw().toBuffer({resolveWithObject:true})
 const corners=[0,w-1,w*(h-1),w*h-1]
 const bg=[0,1,2].map(c=>Math.round(corners.reduce((s,i)=>s+data[3*i+c],0)/4))
 const rows=new Uint32Array(h)
 for(let i=0;i<w*h;i++){
  const j=3*i
  if(Math.max(...bg.map((b,c)=>Math.abs(data[j+c]-b)))>=42)rows[Math.floor(i/w)]++
 }
 const top=rows.findIndex(n=>n>w*.005), bottom=rows.findLastIndex(n=>n>w*.005)
 if(top<1||bottom>=h-1||bottom-top<h*.52)throw Error('Unreliable subject dimensions')
 return {w,h,top,bottom,height:bottom+1-top}
}
async function run(){
 const all=await Promise.all(names.map(n=>measure(path.join(dir,'Originals',n+'.png'))))
 const height=Math.min(...all.map(m=>m.height)), width=Math.ceil((32+Math.max(...all.map(m=>m.w)))/16)*16
 const reg=[]
 for(const [i,n] of names.entries()){
  const src=path.join(dir,'Originals',n+'.png'), input=all[i], scale=height/input.height
  const buf=scale===1?fs.readFileSync(src):await sharp(src).resize({width:Math.round(input.w*scale)}).png().toBuffer()
  reg.push({source:n,input,scale,buf,metric:await measure(buf)})
 }
 const floor=16+Math.max(...reg.map(r=>r.metric.bottom))
 const H=Math.ceil((floor+16+Math.max(...reg.map(r=>r.metric.h-r.metric.bottom)))/16)*16
 if(width>4096||H>4096)throw Error('oversize')
 for(const r of reg){
  const left=(width-r.metric.w)>>1, top=floor-r.metric.bottom
  const out=path.join(dir,r.source+'.png')
  const pad={left,right:width-r.metric.w-left,top,bottom:H-r.metric.h-top,background:'#fff'}
  await sharp(r.buf).extend(pad).png().toFile(out)
  delete r.buf;r.pad=pad;r.out=await measure(out)
  console.log(r.source,'uniform',r.scale.toFixed(4),r.out)
  if(r.out.bottom!==floor||Math.abs(r.out.height-height)>2)throw Error('Registration error')
 }
 fs.writeFileSync(path.join(dir,'registration.json'),JSON.stringify(reg,null,2)+'\n')
}
run().catch(e=>{console.error(e);process.exitCode=1})
