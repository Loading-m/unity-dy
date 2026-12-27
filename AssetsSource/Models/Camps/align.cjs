// Charpipe preparation. Buffer to a common white frame without any resampling.
const fs=require('node:fs'),path=require('node:path')
const sharp=require(path.join(process.env.HOME,'.local/share/fenghuo/charpipe/node_modules/sharp'))
const d=process.argv[2]
async function run(){
 const names=['front','left','back','right']
 const folder=path.join(d,'Originals')
 fs.mkdirSync(folder,{recursive:true})
 const meta=await Promise.all(names.map(name=>{
   const file=path.join(folder,name+'.png')
   if(!fs.existsSync(file))fs.copyFileSync(path.join(d,name+'.png'),file)
   return sharp(file).metadata()
 }))
 const W=Math.ceil((Math.max(...meta.map(x=>x.width))+32)/16)*16
 const H=Math.ceil((Math.max(...meta.map(x=>x.height))+32)/16)*16
 if(W>4096||H>4096)throw Error('canvas')
 for(const [i,name] of names.entries()){
    const dx=W-meta[i].width,dy=H-meta[i].height
    const left=dx>>1,top=dy>>1
    const src=path.join(folder,name+'.png'),out=path.join(d,name+'.png')
    await sharp(src).extend({left,right:dx-left,top,bottom:dy-top,background:'#ffffff'}).png().toFile(out)
    const decoded=await sharp(out).extract({left,top,width:meta[i].width,height:meta[i].height}).removeAlpha().raw().toBuffer()
    if(!decoded.equals(await sharp(src).removeAlpha().raw().toBuffer()))throw Error('unexpected pixel change')
 }
 console.log('Four inputs',W,H,'original RGB identical')
}
run()
