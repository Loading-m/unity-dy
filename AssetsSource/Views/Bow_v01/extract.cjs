// Split the original turnaround into four unscaled PNGs. No generation or upload.
const path = require('node:path')
const {createRequire}=require('node:module')
const {readFileSync}=require('node:fs')
const root=process.env.FENGHUO_CHARPIPE_HOME||path.join(require('node:os').homedir(),'.local/share/fenghuo/charpipe')
const sharp=createRequire(path.join(root,'package.json'))('sharp')
const sheet=readFileSync(path.join(__dirname,'turnaround.png'))
const regions={front:40,left:501,back:985,right:1466}
async function main(){
 const meta=await sharp(sheet).metadata()
 if(meta.width!==2002||meta.height!==786)throw Error('Unexpected sheet dimensions.')
 for(const [name,left] of Object.entries(regions)){
  const dest=path.join(__dirname,name+'.png'), crop={left,top:0,width:500,height:786}
  let actual=await sharp(sheet).extract(crop).png().toBuffer()
  let original=await sharp(sheet).extract(crop).raw().toBuffer()
  let decoded=await sharp(actual).raw().toBuffer()
  if(!decoded.equals(original))throw Error(name+' failed lossless texel check')
  if(process.argv.includes('--write')){
   require('node:fs').writeFileSync(dest,actual,{flag:'wx'})
  }else if(!decoded.equals(await sharp(dest).raw().toBuffer()))throw Error(dest+' pixel mismatch')
  console.log(name,'500×786, source x='+left, 'pixel match')
 }
}
main().catch(e=>{console.error(e);process.exitCode=1})
