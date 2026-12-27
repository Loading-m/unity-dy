// Isolated browser regression against the built HTML only. No running desk or service needed.
// Build first. Requires Playwright via optional PLAYWRIGHT_DIR and optional CHROMIUM_BIN.
import assert from 'node:assert/strict';
import {mkdirSync,readFileSync} from 'node:fs';
import {createRequire} from 'node:module';
const require=createRequire(import.meta.url);
const {chromium}=require(process.env.PLAYWRIGHT_DIR || 'playwright');
const dir='node_modules/.cache/desk';
const build=process.argv.includes('--isolated-build')?dir+'/ui':'dist';
mkdirSync(dir,{recursive:true});
const browser=await chromium.launch({executablePath:process.env.CHROMIUM_BIN||undefined,headless:true,args:['--mute-audio','--disable-background-networking']});
const problems=[];
try {
  const page=await browser.newPage({viewport:{width:1360,height:880},deviceScaleFactor:1,locale:'zh-CN',serviceWorkers:'block'});
  page.setDefaultTimeout(3700);
  page.on('pageerror',e=>problems.push(e.message));
  page.on('console',m=>{if(m.type()==='error') problems.push(m.text());});
  const config={matchDurationSeconds:900,prepDurationSeconds:60,qinglanduHp:1000,yunjinguanHp:1000,
    sanyintaiEachHp:800,wangqitaiHp:3000,defenderTroopMultiplier:1.25};
  const players=[{uid:'row_1',nickname:'示例甲',nationId:'Qi',rankTitle:'新人',seasonMerit:6,matchMerit:0,isBlocked:false,officePermanent:false},
    {uid:'row_2',nickname:'示例乙',nationId:'Zhao',rankTitle:'新人',seasonMerit:4,matchMerit:0,officePermanent:false,isBlocked:false}];
  const adapters={providers:[{adapterId:'dyhub',health:{connected:false}}],liveLocked:false,drillLocked:false};
  const period={periodId:'2026-12',periodLabel:'2026年12月 · 有效至12月31日24时（北京时间）',dataScope:'drill',dataPartition:'private_fixture'};
  const snapshot={...period,battleId:'fixture',mode:'DuelSiege',phase:'Preparing',fieldReady:true,
    strongholds:[{id:'qinglandu',stageOrder:1,status:'Active',name:'青岚渡',currentHp:1000,maxHp:1000}],remainingSeconds:60,
    marshalLedger:true,defenderTroopMultiplier:1.25,nations:['Qi','Chu','Yan','Zhao'].map((id,i)=>({id,name:'齐楚燕赵'[i]+'国',shortName:'齐楚燕赵'[i],
    primaryColor:['#16a394','#ce3b33','#3977da','#e0891a'][i],side:['Attacker','Neutral','Neutral','Defender'][i],activePlayers:0,
    warDrumEnergy:0,marshalGranted:0,marshalConsumed:0,morale:0})),recentCheers:[{sequence:2,kind:'comment',nickname:'示例甲',reason:'nation_inactive',
    timestampMs:20000,units:1,content:'禁止展示的评论内容'}],cheerTotal:1,cheerComments:1,leaderboards:{...period}};
  const rules=[['g_beer','大啤酒','Infantry'],['g_sportscar','跑车','General'],['g_parachute','Thuglife','Cavalry'],
    ['g_marshal_arts','嘉年华','MarshalSkill']].map(([id,giftName,unitType])=>({id,giftName,unitType,enabled:true,infantryPerGift:3,cooldownSeconds:15}));
  const routes={'/api/state':snapshot,'/api/config':config,'/api/players':players,'/api/adapters':adapters,
    '/api/gift-rules':rules,'/api/data/backups':[]};
  await page.addInitScript(()=>{
    class Socket {
      static OPEN=1; static CONNECTING=0;
      constructor(){this.readyState=1;window.testSocket=this;setTimeout(()=>this.onopen?.({}),20);}
      close(){this.readyState=3;}
    }
    window.WebSocket=Socket;
  });
  await page.route('**/*',route=>{
    const req=route.request(),url=new URL(req.url()),path=url.pathname;
    if(url.hostname==='desk.invalid' && req.method()==='GET'){
      if(path==='/admin/' || /^\/admin\/assets\/[\w.-]+\.(css|js)$/.test(path)){
        const file=build+(path==='/admin/'?'/index.html':'/'+path.slice(7));
        return route.fulfill({body:readFileSync(file),contentType:file.endsWith('js')?'application/javascript':file.endsWith('css')?'text/css':'text/html; charset=utf-8'});
      }
      if(Object.hasOwn(routes,path))return route.fulfill({json:routes[path]});
      if(path==='/favicon.ico')return route.fulfill({status:204});
    }
    problems.push('blocked request: '+req.method()+' '+path);
    return route.abort();
  });
  await page.goto('https://desk.invalid/admin/');
  await page.getByText('中控已连接',{exact:true}).waitFor();
  await page.getByText('等待观众选国',{exact:true}).waitFor();
  const body=()=>page.locator('body').innerText();
  const check=async label=>{
    assert.doesNotMatch(await body(),/玩家|游戏|赛季|血条|\bHP\b|BUFF|冷却|连杀|永久|NaN|undefined|null|private_fixture|禁止展示的评论内容|row_[12]/i);
    const scroll=await page.evaluate(()=>document.documentElement.scrollWidth-window.innerWidth);
    if(scroll>1)problems.push(label+' document overflow '+scroll);
    assert.deepEqual(problems,[]);
  };
  const tab=async name=>{await page.locator('#tab-'+name).evaluate(el=>el.click());await page.locator('#pane-'+name).waitFor();await page.waitForTimeout(140);};
  const capture=async file=>page.screenshot({path:dir+'/'+file+'.jpg',quality:83,type:'jpeg',animations:'disabled'});
  const push=async change=>{
    Object.assign(snapshot,change);
    await page.evaluate(payload=>window.testSocket.onmessage({data:JSON.stringify({kind:'snapshot',payload})}),snapshot);
    await page.waitForTimeout(90);
  };
  for(const width of [1360,390]){
    await page.setViewportSize({width,height:880});
    for(const name of ['match','config','adapters','camera','leaderboards','players','mock','data']){
      await tab(name);await check(width+' '+name);
      if(name==='match')assert.equal(await page.getByRole('button',{name:'立即开战',exact:true}).isDisabled(),true);
      if(name==='config'){
        assert.match(await body(),/四国夺印和合纵连横没有守军增幅/);
        assert.match(await body(),/一国在同一营地最多获得相当于一名观众四分之一的额外助力/);
        assert.doesNotMatch(await body(),/难度仅影响攻城/);
        assert.equal(await page.locator('.difficulty-grid [aria-pressed=true]').innerText().then(t=>t.includes('标准')),true);
        await page.locator('.difficulty-grid button').last().evaluate(el=>el.click());
        await push({remainingSeconds:59});
        await page.evaluate(()=>dispatchEvent(new Event('focus')));
        await page.waitForTimeout(80);
        assert.match(await page.locator('.difficulty-grid [aria-pressed=true]').innerText(),/坚守/);
        assert.equal(await page.getByRole('button',{name:'保存下局设置'}).isEnabled(),true);
        await page.getByRole('button',{name:'恢复已保存设置'}).evaluate(el=>el.click());
        assert.equal(await page.locator('.gift-row').count(),rules.length);
      }
      if(name==='players'){
        await page.getByRole('button',{name:/屏蔽 · 示例乙/}).evaluate(el=>el.click());
        const warning=page.locator('.el-message-box:visible');
        await warning.waitFor();
        assert.match(await warning.innerText(),/示例乙/);
        assert.match(await warning.innerText(),/本局功勋不计入月榜/);
        assert.match(await warning.innerText(),/抖音直播间的发言权限不变/);
        await warning.getByRole('button',{name:'取消',exact:true}).click();
        await warning.waitFor({state:'hidden'});
        await page.getByRole('button',{name:/任免 · 示例乙/}).evaluate(el=>el.click());
        const pane=page.getByRole('dialog',{name:'任免官职'});
        await pane.waitFor();
        assert.match(await pane.innerText(),/示例乙/);
        assert.equal(await pane.locator('.jobs button[aria-pressed=true]').count(),0);
        await pane.locator('.jobs button').nth(2).evaluate(el=>el.click());
        players.reverse();
        snapshot.nations[0].activePlayers=1;
        await push({remainingSeconds:58});
        assert.match(await pane.innerText(),/示例乙/);
        assert.doesNotMatch(await pane.innerText(),/名册或战局已更新/);
        assert.match(await pane.innerText(),/确认授予大将军/);
        assert.equal(await pane.locator('.jobs button[aria-pressed=true]').count(),1);
        await pane.getByRole('button',{name:'取消',exact:true}).evaluate(el=>el.click());
        await pane.waitFor({state:'hidden'});
        snapshot.nations[0].activePlayers=0;
        await push({remainingSeconds:60});
      }
      if(name==='adapters'){
        assert.match(await body(),/该国未参战 · 仅助威/);
        const field=page.locator('#dyhub-room');
        await field.fill('8623');
        await push({remainingSeconds:58});
        assert.equal(await field.inputValue(),'8623');
        await field.fill('');
      }
      if(name==='mock'){
        const likes=page.locator('.drill-likes');
        assert.match(await likes.innerText(),/点赞 ×25 · 仅助威/);
        assert.doesNotMatch(await likes.innerText(),/战鼓 (?:最多 )?\+/);
        players.push({uid:'uid_888',nickname:'样例观众',joinedCurrentMatch:true,nationId:'Qi'});
        Object.assign(snapshot.nations[0],{activePlayers:1,warDrumEnergy:98});
        await push({remainingSeconds:58});await page.waitForTimeout(130);
        assert.match(await likes.innerText(),/点赞 ×25 · 战鼓最多 \+2/);
        snapshot.nations[0].warDrumEnergy=100;
        await push({remainingSeconds:57});
        assert.match(await likes.innerText(),/点赞 ×25 · 战鼓已满/);
        await push({liveLocked:true,drillLocked:false});
        assert.ok(await page.getByRole('button',{name:'模拟点赞'}).isDisabled());
        players.pop();
        Object.assign(snapshot.nations[0],{activePlayers:0,warDrumEnergy:0});
        await push({remainingSeconds:60,liveLocked:false});
      }
      if(['match','config','players'].includes(name)){await page.evaluate(()=>scrollTo(0,0));await capture(width+'-'+name);}
    }
  }
  await page.setViewportSize({width:1360,height:880});await tab('match');
  // Only re-render fixtures. Never click a command, appointment or gift submission.
  {
    const countries=snapshot.nations.map(n=>({...n}));
    const themes=[
      [['齐','楚','燕','赵'],['齐国','楚国','燕国','赵国']],
      [['魏','蜀','吴','群雄'],['魏国','蜀国','吴国','群雄']],
      [['青龙','朱雀','玄武','白虎'],['青龙军','朱雀军','玄武军','白虎军']]
    ];
    const names=(theme,open=false)=>countries.map((n,i)=>({...n,shortName:themes[theme][0][i],
      name:themes[theme][1][i],...(open?{side:'Independent',activePlayers:i===0?1:0}:{})}));
    const mock=page.locator('#pane-mock');
    const commands=mock.locator('.el-select').nth(1);
    const gifts=mock.locator('.el-select').nth(2);
    const select=async (box,label)=>{
      await box.locator('.el-select__wrapper').click();
      await page.locator('.el-select-dropdown__item:visible').filter({hasText:label}).first().click();
      await page.waitForTimeout(210);
    };
    await tab('mock');
    await select(commands,/赵 · 加入赵国/);
    for(const [theme,pattern] of [[1,/群雄 · 加入群雄/],[2,/白虎 · 加入白虎军/]]){
      await push({nations:names(theme)});
      assert.match(await commands.innerText(),pattern);
    }
    await tab('players');
    await page.getByRole('button',{name:/任免 · 示例乙 · 白虎军/}).click();
    const office=page.getByRole('dialog',{name:'任免官职'});
    await office.waitFor();
    assert.match(await office.innerText(),/白虎军/);
    assert.equal(await office.locator('.jobs button[aria-pressed=true]').count(),0);
    await office.getByRole('button',{name:'取消',exact:true}).click();
    await office.waitFor({state:'hidden'});
    await tab('match');
    assert.match(await body(),/当前入国口令为 青龙、白虎/);
    await tab('mock');
    const swapped=names(2);swapped[1].side='Defender';swapped[3].side='Neutral';
    await push({nations:swapped});
    assert.ok(await mock.getByRole('button',{name:'请重新选择指令'}).isDisabled());
    await push({nations:names(2)});
    assert.ok(await mock.getByRole('button',{name:'请重新选择指令'}).isDisabled());
    players.push({uid:'uid_888',nickname:'样例观众',joinedCurrentMatch:true,nationId:'Qi'});
    await push({battleId:'vote-fixture',mode:'DiplomacyWar',phase:'Fighting',nations:names(1,true),
      diplomacy:{votingOpen:true,activeAlliances:[]}});
    await select(commands,/盟群雄 · 投票与群雄结盟/);
    await push({nations:names(2,true)});
    assert.match(await commands.innerText(),/盟白虎 · 投票与白虎军结盟/);
    await push({diplomacy:{votingOpen:true,activeAlliances:[{nationA:'Chu',nationB:'Zhao',active:true}]}});
    assert.ok(await mock.getByRole('button',{name:'请重新选择指令'}).isDisabled());
    await select(gifts,/^跑车$/);
    rules[0].giftName='跑车';rules[1].giftName='新战车';
    await tab('match');await tab('mock');
    assert.match(await gifts.innerText(),/新战车/);
    rules[1].enabled=false;
    await tab('match');await tab('mock');
    assert.match(await gifts.innerText(),/选择已启用的礼物/);
    assert.ok(await mock.getByRole('button',{name:/模拟送礼 ×/}).isDisabled());
    rules[0].giftName='大啤酒';rules[1].giftName='跑车';rules[1].enabled=true;
    players.pop();
    await push({battleId:'fixture',nations:countries,mode:'DuelSiege',phase:'Preparing',diplomacy:null});
    await tab('match');
    await check('nation, office, command and gift remapping');
  }
  const control=page.locator('.next-mode-label').locator('..');
  const choose=async (index,pattern)=>{
    await control.locator('.el-select__wrapper').nth(index).click();
    await page.locator('.el-select-dropdown__item:visible').filter({hasText:pattern}).first().click();
    await page.waitForTimeout(240);
  };
  await choose(0,/三国联防/);
  await choose(1,/攻方 · 楚国/);

  {
    const card=page.getByRole('heading',{name:'本局国号与攻守'}).locator('..');
    const preset=card.locator('.el-select').first().locator('.el-select__wrapper');
    const open=page.getByRole('button',{name:'开启新一局',exact:true});
    await preset.click();
    await page.locator('.el-select-dropdown__item:visible').filter({hasText:/四象神军/}).click();
    await push({remainingSeconds:57});
    assert.ok(await open.isDisabled());
    assert.match(await card.innerText(),/四象神军/);
    assert.match(await card.innerText(),/当前入国口令为 齐、赵/);
    await card.getByRole('button',{name:'撤销阵营改动'}).click();
    assert.ok(await open.isEnabled());
    assert.match(await control.innerText(),/攻方 · 楚国/);
    assert.match(await card.innerText(),/经典战国/);
    const saved=snapshot.nations;
    const custom=saved.map(n=>n.id==='Zhao'?{...n,name:'旧守营'}:n);
    await push({nations:custom});
    assert.match(await card.innerText(),/沿用旧存档国号.*旧守营发「赵」/);
    await push({nations:saved});
    await preset.click();
    await page.locator('.el-select-dropdown__item:visible').filter({hasText:/三国群雄/}).click();
    await push({settled:true,phase:'Settlement',winnerSummary:'赵国守土告捷'});
    assert.match(await card.innerText(),/本局结果已确定/);
    assert.match(await card.innerText(),/经典战国/);
    assert.equal(await card.getByRole('combobox',{name:'本局国号'}).isDisabled(),true);
    assert.ok(await card.getByRole('button',{name:'更新国号'}).isDisabled());
    assert.ok(await open.isEnabled());
    assert.match(await control.innerText(),/攻方 · 楚国/);
    await push({settled:false,phase:'Preparing',winnerSummary:null});
    assert.equal(await card.getByRole('combobox',{name:'本局国号'}).isEnabled(),true);
    await check('draft, legacy names and settled labels');
  }
  await push({remainingSeconds:59});
  assert.match(await control.innerText(),/三国联防/);assert.match(await control.innerText(),/攻方 · 楚国/);
  const next=snapshot.nations.map(n=>({...n,side:n.id==='Chu'?'Attacker':'Defender'}));
  await push({battleId:'new-fixture',mode:'OneSiegeThree',nations:next});
  assert.match(await page.locator('.brand-title').innerText(),/三国联防/);
  assert.match(await control.innerText(),/三国联防/);assert.match(await control.innerText(),/攻方 · 楚国/);
  await choose(0,/三国围城/);
  await choose(1,/守方 · 燕国/);
  await push({remainingSeconds:58});
  assert.match(await control.innerText(),/三国围城/);assert.match(await control.innerText(),/守方 · 燕国/);
  await check('snapshot and draft retention');
  Object.assign(adapters,{connectionEpoch:51,roomId:'1122',connectionRequested:true});
  await push({connectionRequested:true});
  await tab('adapters');
  const stop=page.getByRole('button',{name:'停止自动重试',exact:true});
  assert.equal(await stop.isEnabled(),true);
  await page.locator('#dyhub-room').fill('9988');
  await stop.click();
  const confirm=page.locator('.el-message-box');
  assert.match(await confirm.innerText(),/1122/);assert.doesNotMatch(await confirm.innerText(),/9988/);
  await confirm.getByRole('button',{name:'继续接收'}).click();await confirm.waitFor({state:'hidden'});
  await page.locator('#dyhub-room').fill('1122');
  await capture('service-retry');
  await tab('mock');
  assert.equal(await page.getByRole('button',{name:'模拟点赞'}).isDisabled(),true);
  assert.match(await page.locator('#pane-mock').innerText(),/停止自动重试/);
  Object.assign(adapters,{connectionEpoch:52,connectionRequested:false});
  await push({connectionRequested:false,adapterHealth:{adapterId:'dyhub',connected:false,roomId:'1122',connectionEpoch:52}});
  await page.waitForTimeout(120);
  assert.equal(await page.getByRole('button',{name:'模拟点赞'}).isEnabled(),true);
  await push({liveLocked:true});
  assert.equal(await page.getByRole('button',{name:'模拟点赞'}).isDisabled(),true);
  await tab('adapters');
  assert.ok(await page.getByRole('button',{name:'重连原房间',exact:true}).isEnabled());
  assert.ok(await page.getByRole('button',{name:'断开并停止重试',exact:true}).isDisabled());
  await page.locator('#dyhub-room').fill('9988');
  assert.ok(await page.getByRole('button',{name:'连接弹幕服务',exact:true}).isDisabled());
  await page.getByRole('button',{name:'填回原房号',exact:true}).click();
  assert.equal(await page.locator('#dyhub-room').inputValue(),'1122');
  // A comment locks the room but never starts the preparation timer. Leave
  // the host a way out while guarding against a join during confirmation.
  await tab('match');
  const restart=page.getByRole('button',{name:'开启新一局',exact:true});
  assert.ok(await restart.isEnabled());
  assert.ok(await page.getByRole('button',{name:'立即开战',exact:true}).isDisabled());
  await restart.click();
  await confirm.waitFor({state:'visible'});
  snapshot.nations[0].activePlayers=1;
  await push({remainingSeconds:57});
  await confirm.getByRole('button',{name:'确认开新局'}).click();
  await confirm.waitFor({state:'hidden'});
  await page.getByText('当前局已变化，请重新核对。',{exact:true}).waitFor();
  assert.ok(await restart.isDisabled());
  snapshot.nations[0].activePlayers=0;
  for(const phase of ['Fighting','FinalBattle','Paused']){
    await push({phase});assert.ok(await restart.isDisabled());
  }
  await push({phase:'Preparing',remainingSeconds:60});
  assert.ok(await restart.isEnabled());
  await tab('adapters');
  await push({liveLocked:false,drillLocked:true});
  assert.ok(await page.getByRole('button',{name:'重连原房间',exact:true}).isDisabled());
  await check('connection stop and lock');

  console.log('PASS · isolated Chromium, 2 viewport sizes × 8 panels, row-specific office dialog and read-only fixtures');
} catch(e) {console.error(problems.slice(0,5));throw e;} finally {await browser.close();}
