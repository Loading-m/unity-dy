// Read only. Use the locked upstream Sharp dependency. No API or image generation.
const { createRequire } = require('node:module')
const { createHash } = require('node:crypto')
const fs = require('node:fs/promises')
const path = require('node:path')
const [, , home, dir] = process.argv
const sharp = createRequire(path.resolve(home, 'package.json'))('sharp')
const hash = x => createHash('sha256').update(x).digest('hex')
const names = ['front', 'left', 'back', 'right']

async function inspect(view) {
  const file = path.resolve(dir, view + '.png')
  const raw = await fs.readFile(file)
  const img = sharp(raw, {limitInputPixels: 32e6})
  const meta = await img.metadata()
  if (meta.format !== 'png' || meta.pages > 1) throw Error('Expected a still PNG: ' + file)
  const {data, info:{width:w,height:h}} = await img.flatten({background:'#fff'}).toColourspace('srgb').raw().toBuffer({resolveWithObject:true})
  const corners = [0, w-1, w*(h-1), w*h-1]
  const bg = [0,1,2].map(c=>Math.round(corners.reduce((sum,i)=>sum+data[3*i+c],0)/4))
  let pixels = 0, edge = 0
  const rows = new Uint32Array(h)
  for(let i=0; i<w*h; i++){
    const j=3*i
    if(Math.max(Math.abs(data[j]-bg[0]),Math.abs(data[j+1]-bg[1]),Math.abs(data[j+2]-bg[2]))<42) continue
    pixels++
    rows[Math.floor(i/w)]++
    if(i<w || i>=w*(h-1) || i%w===0 || i%w===w-1) edge++
  }
  const start = rows.findIndex(n=>n>w*.005)
  const end = rows.findLastIndex(n=>n>w*.005)
  if (pixels<w*h*.01 || end<=start) throw Error('Blank or very low contrast: ' + file)
  return { view, width:w, height:h, sha256:hash(raw), rgb:hash(data), subjectHeight:(end-start+1)/h, edge }
}

// The existing art set is four different fronts plus independent weapons.
// Compare decoded pixels as well as filenames, so renaming a PNG cannot turn
// an existing front into a side view. Novel content still needs visual review.
async function rejectMislabelledSources(results) {
  const originals = path.resolve(__dirname, '../../AssetsSource/TripoReady')
  const files = await fs.readdir(originals).catch(err => {
    if (err.code === 'ENOENT') return []
    throw err
  })
  for(const name of files.filter(f=>/^0[1-8]_.*\.png$/i.test(f))) {
    const weapon = /^0[5-8]_/.test(name)
    const pixels = await sharp(path.join(originals,name), {limitInputPixels:32e6})
      .flatten({background:'#fff'}).toColourspace('srgb').raw().toBuffer()
    const original = hash(pixels)
    const found = results.find(r=>r.rgb===original)
    if(found && (weapon || found.view!=='front'))
      throw Error(found.view+'.png matches '+name+' ('+(weapon?'independent weapon':'known front view')+'). Use four views of the same character.')
  }
}

async function main(){
  const missing = []
  for(const name of names) {
    try { await fs.access(path.resolve(dir,name+'.png')) }
    catch { missing.push(name+'.png') }
  }
  if(missing.length) throw Error('Missing or unreadable: ' + missing.join(', '))
  const results = []
  for(const name of names) results.push(await inspect(name))
  if(new Set(results.map(x=>x.rgb)).size!==4) throw Error('Duplicate body view. Four distinct directions are needed.')
  if(new Set(results.map(x=>x.width+'x'+x.height)).size!==1) throw Error('Different canvas sizes. Align the four views.')
  await rejectMislabelledSources(results)
  const heights=results.map(x=>x.subjectHeight)
  const warnings=[]
  if(Math.max(...heights)-Math.min(...heights)>.05) warnings.push('Review character scale across views.')
  if(results.some(x=>x.edge>0)) warnings.push('Check borders for cropping or background detail.')
  console.log(JSON.stringify({views:results.map(({rgb,...rest})=>rest),warnings,identityAndPose:'pending',manualReview:'Check same character, orientation, hands, joints, hair, costume and pose.'},null,2))
}
main().catch(err=>{console.error(err.message);process.exitCode=1})
