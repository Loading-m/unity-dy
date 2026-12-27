// Node + the project's own Vite. Use only two disposable loopback listeners.
// The production port is removed from the config before the proxy is created.
import assert from 'node:assert/strict';
import {createServer, request} from 'node:http';
import {createHash, randomBytes} from 'node:crypto';
import {mkdirSync, mkdtempSync, readFileSync, rmSync} from 'node:fs';
import {resolve} from 'node:path';
import {createRequire} from 'node:module';
import {createServer as viteServer} from 'vite';
import ts from 'typescript';

const seen=[];
const mock=createServer((req,res)=>{
  seen.push({host:req.headers.host,origin:req.headers.origin,path:req.url,method:req.method});
  res.end('local fixture');
});
mock.on('upgrade',(req,socket)=>{
  seen.push({host:req.headers.host,origin:req.headers.origin,path:req.url,method:'WS'});
  const accept=createHash('sha1').update(req.headers['sec-websocket-key']+'258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
  socket.end('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: '+accept+'\r\n\r\n');
});
mkdirSync('node_modules/.cache',{recursive:true});
const root=mkdtempSync(resolve('node_modules/.cache/desk-proxy-'));
let server;
try{
  await new Promise((ok,fail)=>mock.once('error',fail).listen(0,'127.0.0.1',ok));
  const upstream='127.0.0.1:'+mock.address().port;
  assert.notEqual(mock.address().port,17888);
  const config=readFileSync('vite.config.ts','utf8').replace('127.0.0.1:17888',upstream);
  assert.ok(!config.includes('17888'));
  const javascript=ts.transpileModule(config,{compilerOptions:{target:ts.ScriptTarget.ES2022,module:ts.ModuleKind.CommonJS}}).outputText;
  const result={};
  new Function('require','exports',javascript)(id=>{
    if(id==='vite')return {defineConfig:x=>x};
    if(id==='@vitejs/plugin-vue')return {default:()=>({})};
    throw new Error('Unexpected config import '+id);
  },result);
  const options=result.default.server;
  assert.equal(options.host,'127.0.0.1');assert.equal(options.cors,false);assert.equal(options.strictPort,true);
  for(const item of Object.values(options.proxy))assert.equal(item.target,'http://'+upstream);
  assert.ok(!Object.keys(options.proxy).some(k=>new RegExp(k).test('/ws/game')));
  const reservation=createServer();
  await new Promise((ok,fail)=>reservation.once('error',fail).listen(0,'127.0.0.1',ok));
  const fixturePort=reservation.address().port;
  await new Promise(done=>reservation.close(done));
  assert.notEqual(fixturePort,17888);
  const fixturePage={name:'fixture',configureServer(vite){
    vite.middlewares.use((req,res,next)=>{
      if(req.url!=='/admin/')return next();
      res.setHeader('Content-Type','text/html');
      res.end('<!doctype html><title>Offline fixture</title>');
    });
  }};
  server=await viteServer({root,plugins:[fixturePage],configFile:false,envFile:false,publicDir:false,cacheDir:root+'/cache',
    logLevel:'silent',optimizeDeps:{noDiscovery:true,include:[]},server:{...options,port:fixturePort,hmr:false}});
  await server.listen();
  const port=server.httpServer.address().port;
  assert.equal(port,fixturePort);
  const ask=(method,headers,path=method==='WS'?'/ws/admin':'/api/fixture')=>new Promise((ok,fail)=>{
    const extra=method==='WS'?{Connection:'Upgrade',Upgrade:'websocket','Sec-WebSocket-Version':'13',
      'Sec-WebSocket-Key':randomBytes(16).toString('base64')}:{};
    const req=request({hostname:'127.0.0.1',port,method:method==='WS'?'GET':method,path,agent:false,headers:{...extra,...headers}},
      res=>{res.resume();res.on('end',()=>ok(res.statusCode));});
    req.once('upgrade',(res,socket)=>{socket.destroy();ok(res.statusCode);});
    req.on('error',fail);req.setTimeout(3000,()=>req.destroy(new Error('fixture timeout')));req.end();
  });
  let accepted=0,denied=0;
  for(const name of ['localhost','127.0.0.1']){
    const host=name+':'+port, origin='http://'+host, referer=origin+'/admin/';
    const foreign='http://'+(name==='localhost'?'127.0.0.1':'localhost')+':'+port;
    for(const [method,headers] of [['GET',{host,referer}],['GET',{host,'Sec-Fetch-Site':'same-origin'}],['GET',{host,origin}],
      ['POST',{host,origin,referer}],['PUT',{host,origin}],['WS',{host,origin}]]){
      const count=seen.length;
      assert.equal(await ask(method,headers),method==='WS'?101:200);
      assert.equal(seen.length,count+1);
      assert.deepEqual(seen.at(-1),{host:upstream,origin:'http://'+upstream,path:method==='WS'?'/ws/admin':'/api/fixture',method});
      accepted++;
    }
    for(const [method,headers] of [['GET',{host}],['GET',{host,referer:foreign+'/admin/'}],
      ['GET',{host,origin,'Sec-Fetch-Site':'cross-site'}],['POST',{host,referer}],
      ['POST',{host,origin:foreign}],['POST',{host,origin:'null'}],['PUT',{host,origin,referer:foreign}],
      ['WS',{host}],['WS',{host,origin:foreign}],['WS',{host,origin:'null'}],
      ['GET',{host:name+':5172',origin:'http://'+name+':5172'}]]){
      const count=seen.length;
      assert.ok([403,404].includes(await ask(method,headers)),method);
      assert.equal(seen.length,count);denied++;
    }
  }
  if(process.env.PLAYWRIGHT_DIR){
    const {chromium}=createRequire(import.meta.url)(process.env.PLAYWRIGHT_DIR);
    const browser=await chromium.launch({headless:true,executablePath:process.env.CHROMIUM_BIN||undefined,
      args:['--mute-audio','--disable-background-networking']});
    try{
      for(const name of ['localhost','127.0.0.1']){
        const page=await browser.newPage({serviceWorkers:'block'});
        const local='http://'+name+':'+port;
        await page.goto(local+'/admin/');
        const count=seen.length;
        const status=await page.evaluate(async()=>{
          const read=await fetch('/api/fixture',{headers:{'Content-Type':'application/json'}});
          const write=await fetch('/api/fixture',{method:'PUT',headers:{'Content-Type':'application/json'},body:'{}'});
          const upgrade=await new Promise(resolve=>{
            const ws=new WebSocket('ws://'+location.host+'/ws/admin');
            const timer=setTimeout(()=>{ws.close();resolve(false);},3000);
            ws.onopen=()=>{clearTimeout(timer);ws.close();resolve(true);};
            ws.onerror=()=>{clearTimeout(timer);resolve(false);};
          });
          return [read.status,write.status,upgrade];
        });
        assert.deepEqual(status,[200,200,true]);
        assert.equal(seen.length,count+3);
        assert.ok(seen.slice(count).every(r=>r.host===upstream && r.origin==='http://'+upstream));
        accepted+=3;
        await page.close();
      }
    }finally{await browser.close();}
  }
  console.log('PASS · Vite dev HTTP + WebSocket: '+accepted+' same-origin requests verified, '+denied+' isolated mismatches rejected before the fixture service.');
}finally{
  await server?.close();
  mock.closeAllConnections();await new Promise(done=>mock.close(done));
  rmSync(root,{recursive:true,force:true});
}
