'use strict';
const $ = id => document.getElementById(id);
const api = window.chrome.webview;
const send = (action, data={}) => api.postMessage({action,...data});
const escapeHtml = v => String(v).replace(/[&<>"']/g,ch => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[ch]));
const icons = {
  batch:'M8 5h13M8 12h13M8 19h13M3 5h.1M3 12h.1M3 19h.1',
  copy:'M9 9h11v12H9z M15 6V3H4v12h2',
  play:'M6 4l13 8-13 8z',pause:'M8 5v14M16 5v14',
  help:'M22 12a10 10 0 1 0-20 0 10 10 0 1 0 20 0M9 9a3 3 0 1 1 4 3c-1 .5-1 1-1 2m0 3v.1',
  search:'M18 10a7.5 7.5 0 1 0-15 0 7.5 7.5 0 1 0 15 0m-2 6 5 5',
  clear:'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',
  settings:'M3 7h9m5 0h4M3 17h4m5 0h9M17 7a2.5 2.5 0 1 0-5 0 2.5 2.5 0 0 0 5 0m-5 10a2.5 2.5 0 1 0-5 0 2.5 2.5 0 0 0 5 0',
  down:'M6 9l6 6 6-6',swap:'M4 8h16l-4-4m4 12H4l4 4',close:'M6 6l12 12M18 6 6 18',
  terminal:'M4 5l7 7-7 7m9-1h7',check:'M4 12l5 5L20 6',
  shield:'M12 2l8 3v6q0 7-8 11-8-4-8-11V5z M8.5 11.5l2.5 2.5 5-5',
  diff:'M4 7h4c4 0 4 10 8 10h4m-3-3 3 3-3 3M4 17h4c2 0 2-1 3-3m2-4c1-2 2-3 3-3h4m-3-3 3 3-3 3',
  bulb:'M9 17c0-3-4-4-4-9a7 7 0 0 1 14 0c0 5-4 6-4 9zM10 21h4',
  tray:'M3 13l4-9h10l4 9v7H3zM3 13h6l1 3h4l1-3h6',
  wave:'M2 12h5l3-8 4 16 3-8h5'
};
function icon(name,size=17){return '<svg width="'+size+'" height="'+size+'" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="'+icons[name]+'"/></svg>'}
for(const i of document.querySelectorAll('[data-icon]')) i.innerHTML=icon(i.dataset.icon);
const groups={all:'全部',route:'地址',query:'查询参数',headers:'请求头',body:'正文'};
const kinds={mod:'修改',minus:'缺失',plus:'新增',same:'一致'};
const fresh = () => ({list:[],a:null,b:null,follow:true});
const sessions = {real:fresh(), demo:fresh()};
let mode='demo', tab='all', address='', reply, timer, redraw, first=true;
const session = () => sessions[mode];
function toast(msg){
  $('toast').textContent=msg;
  $('toast').classList.add('show');
  clearTimeout(timer);
  timer=setTimeout(()=>$('toast').classList.remove('show'),2200);
}
function copy(text,notice='已复制到剪贴板'){send('copy',{text,notice})}
function show(title,html){
  $('heading').textContent=title;
  $('content').innerHTML=html;
  $('dialog').showModal();
  $('dialog').scrollTop=0;
}
function finish(){$('dialog').close()}
function badge(side){return '<span class="badge '+side+'">'+side.toUpperCase()+'</span>'}
function method(r){
  const name=r.method.toLowerCase();
  return '<span class="method '+(['get','put','delete'].includes(name)?name:'')+'">'+escapeHtml(r.method)+'</span>';
}
function pathLine(r){
  return '<div class="line">'+method(r)+'<span class="path mono" dir="ltr" title="'+escapeHtml(r.path)+'">'+escapeHtml(r.path)+'</span></div>';
}
// 同一基准的差异数只计算一次，切换基准或模式时自动失效。
const cache=new WeakMap();
function countFor(r){
  const a=session().a,strict=$('strict').checked;
  if(!a||a===r)return -1;
  let hit=cache.get(r);
  if(!hit||hit.a!==a||hit.strict!==strict){
    hit={a,strict,n:compare({a,b:r},strict).filter(x=>x.kind!=='same').length};
    cache.set(r,hit);
  }
  return hit.n;
}
function score(r){
  const n=countFor(r);
  return n<0?'':'<span class="score '+(n?'warn':'')+'">'+(n?n+' 处':'一致')+'</span>';
}
function rowButton(r){
  const side=r===session().a?'a':r===session().b?'b':'';
  return '<button class="record '+side+'" data-id="'+r.id+'">'+pathLine(r)+'<div class="line">'+icon('terminal',14)+'<strong>'+escapeHtml(r.client)+'</strong><div class="spacer"></div>'+score(r)+'<span class="mono">'+r.time+'</span>'+(side?badge(side):'')+'</div></button>';
}
function slot(side,r){
  return '<button class="slot '+side+'" id="slot'+side+'"><div class="cap">'+badge(side)+'<b>'+(side==='a'?'基准':'对照')+'</b>'+
    (r?'<strong>'+escapeHtml(r.client)+'</strong><div class="spacer"></div><span class="id">#'+String(r.id).padStart(2,'0')+' · '+r.time+'</span>':'<div class="spacer"></div>')+icon('down',15)+'</div>'+
    (r?pathLine(r):'<div class="line">等待第'+(side==='a'?'一':'二')+'条请求…</div>')+'</button>';
}
function empty(title,sub,action='',name='tray'){
  return '<div class="empty">'+icon(name,32)+'<h3>'+title+'</h3>'+sub+action+'</div>';
}
function setMode(next){
  mode=next; tab='all'; $('search').value=''; $('timeline').scrollTop=0;
  render();
}
function choose(side,r){
  const s=session(), other=side==='a'?'b':'a';
  if(!r || s[side]===r)return;
  if(!s.list.includes(r))return;
  if(s[other]===r){
    if(!s[side])return;
    s[other]=s[side];
  }
  s[side]=r;
  s.follow=s.b===s.list.at(-1)||!s.b;
  tab='all';render();
}
function picker(side){
  const list=session().list;
  show(side==='a'?'选择基准 A':'选择对照 B',list.slice().reverse().map(rowButton).join('')||'还没有收到请求。');
  for(const btn of $('content').querySelectorAll('[data-id]'))btn.onclick=()=>{
    choose(side,list.find(x=>x.id===Number(btn.dataset.id)));finish();
  };
}
function timeline(){
  const term=$('search').value.trim().toLowerCase();
  const list=session().list.slice().reverse().filter(x=>[x.method,x.client,x.path,x.time].join(' ').toLowerCase().includes(term));
  $('timeline').innerHTML=list.map(rowButton).join('')||empty(term?'没有匹配的记录':'等待请求',term?'试试其他关键词':'复制顶部地址，向本机发送请求');
  $('count').textContent=session().list.length;
}
function compare(s,strict){
  if(!s.a||!s.b)return [];
  const rows=new Map();
  for(const side of ['a','b']){
    const seen=new Map();
    for(const f of s[side].fields){
      if(f.noise&&!strict)continue;
      const base=JSON.stringify([f.group,f.key]), index=seen.get(base)||0;
      seen.set(base,index+1);
      const id=base+':'+index;
      if(!rows.has(id))rows.set(id,{group:f.group,key:f.key});
      rows.get(id)[side]=f;
    }
  }
  return [...rows.values()].map(r=>({...r,kind:!r.a?'plus':!r.b?'minus':r.a.stamp===r.b.stamp?'same':'mod'}));
}
function mark(r,side){
  const f=r[side],other=r[side==='a'?'b':'a'];
  if(!f)return '<span class="absent">未发送</span>';
  const val=f.value===''?'〈空值〉':f.value;
  if(r.kind==='same')return '<span>'+escapeHtml(val)+'</span>';
  const a=Array.from(val), b=Array.from(other?.value??'');
  let start=0,end=0;
  while(start<Math.min(a.length,b.length)&&a[start]===b[start])start++;
  while(end<Math.min(a.length,b.length)-start&&a.at(-end-1)===b.at(-end-1))end++;
  if(start+end===a.length){start=0;end=0}
  const render=arr=>escapeHtml(arr.join(''));
  return '<span>'+render(a.slice(0,start))+'<mark>'+render(a.slice(start,a.length-end))+'</mark>'+render(a.slice(a.length-end))+'</span>';
}
function drawRow(r){
  return '<div class="row '+r.kind+'"><div class="field"><small>'+groups[r.group]+'</small>'+escapeHtml(r.key)+'</div>'+
    '<div class="v">'+mark(r,'a')+'</div><div class="v new">'+mark(r,'b')+'</div><div><span class="state">'+kinds[r.kind]+'</span></div></div>';
}
function advice(diff){
  if(diff.some(r=>r.group==='query'&&[r.a,r.b].some(f=>f?.value.includes('+'))))
    return '<b>编码提示</b>　表单式解析会把 + 读成空格。要保留加号，请发送 %2B。';
  if(diff.some(r=>r.key==='参数次序'))return '参数顺序有变化。请检查同名参数的位置，以及签名对顺序的要求。';
  if(diff.some(r=>r.group==='body'&&r.a&&r.b&&/^"/.test(r.a.value)!==/^"/.test(r.b.value)))
    return '检查 JSON 字段类型。带双引号的值是字符串，和数字、布尔值不同。';
  if(diff.some(r=>r.key.includes('authorization')))return '认证头已掩码。不同编号代表实际发送的值不同，请核对环境与认证继承。';
  return $('strict').checked?'严格模式包含传输头、multipart 边界和原始正文字节。':'已忽略客户端、常见传输头、multipart 边界和正文排版。勾选严格模式可一并核对。';
}
function results(){
  const s=session(),ready=s.a&&s.b,strict=$('strict').checked;
  const rows=compare(s,strict),diff=rows.filter(r=>r.kind!=='same');
  const total=diff.length;
  const title=!ready?(s.a?'再发一条请求':'准备接收请求'):total?'发现 '+total+' 处差异':'对比项全部一致';
  const desc=!ready?'首条请求自动设为基准 A，之后的请求与它对比。':'已比对 '+rows.length+' 项，'+(rows.length-total)+' 项一致';
  const metrics=['mod','minus','plus'].map(k=>'<span class="'+k+'"><em></em>'+kinds[k]+'<b>'+diff.filter(r=>r.kind===k).length+'</b></span>').join('');
  $('verdict').innerHTML='<div class="summary '+(!ready?'wait':total?'':'good')+'"><div class="symbol">'+icon(!ready?'wave':total?'diff':'check',24)+'</div><div><h2>'+title+'</h2><p>'+desc+'</p></div><div class="spacer"></div><div class="metrics">'+(ready?metrics:'')+'</div></div>';
  $('tabs').innerHTML=Object.entries(groups).map(([k,v])=>{
    const count=diff.filter(x=>k==='all'||k===x.group).length;
    return '<button data-tab="'+k+'" class="'+(tab===k?'active':'')+'">'+v+(count?'<span class="num">'+count+'</span>':'')+'</button>'
  }).join('');
  const visible=($('diffOnly').checked?diff:rows).filter(x=>tab==='all'||tab===x.group);
  const head='<div class="row head"><div>字段</div><div>'+badge('a')+'基准值</div><div>'+badge('b')+'对照值</div><div>变化</div></div>';
  const table=$('table');
  if(!ready){
    table.innerHTML=empty(s.a?'等待对照请求 B':'将前置 URL 换成顶部地址','保留原来的路径和参数，在两个客户端分别发送一次。','<button id="guide">复制两条测试命令</button>','wave');
    $('guide').onclick=copyExamples;
  }else if(!visible.length){
    const hasRows=rows.some(x=>tab==='all'||x.group===tab);
    table.innerHTML=empty(hasRows?'这一组没有差异':'这一组没有字段',hasRows?'可以查看双方发送的相同值。':'切换到其他分组查看。',hasRows?'<button id="seeAll">显示一致项</button>':'','check');
    if(hasRows)$('seeAll').onclick=()=>{$('diffOnly').checked=false;results()};
  }else table.innerHTML=head+visible.map(drawRow).join('');
  table.scrollTop=0;
  $('hint').innerHTML=icon('bulb',17)+'<span>'+(ready?advice(diff):'可用任意路径。请使用测试数据，避免发送真实凭据。')+'</span>';
  $('report').disabled=$('batch').disabled=!ready;
}
function render(){
  const s=session();
  $('tag').hidden=mode==='real';
  $('demo').classList.toggle('active',mode==='demo');
  $('real').classList.toggle('active',mode==='real');
  $('real').textContent='实时捕获'+(sessions.real.list.length?' · '+sessions.real.list.length:'');
  $('clear').disabled=mode==='demo'||!s.list.length;
  $('asidefoot').innerHTML=icon('shield',17)+'<span>'+(mode==='demo'?(first?'收到首条请求后自动切换':'示例数据 · 点击实时捕获返回'):'仅本机 · 退出即清空 · 最多 100 条')+'</span>';
  $('follow').checked=s.follow;$('follow').parentElement.hidden=mode==='demo';
  $('pair').innerHTML=slot('a',s.a)+'<button id="swap" title="交换基准与对照">'+icon('swap',18)+'</button>'+slot('b',s.b);
  $('slota').onclick=()=>picker('a');$('slotb').onclick=()=>picker('b');
  $('swap').disabled=!s.b;$('swap').onclick=()=>choose('a',s.b);
  timeline();results();
}
function configure(){
  $('live').textContent=reply.paused?'已暂停':'监听中';
  $('live').classList.toggle('paused',reply.paused);
  $('pause').innerHTML=icon(reply.paused?'play':'pause');
  $('pause').title=reply.paused?'恢复捕获':'暂停捕获，仍返回模拟响应';
  $('settings').innerHTML=icon('settings')+'模拟响应 · '+reply.status+(reply.delay?' / '+reply.delay+' ms':'');
}
function settings(){
  show('模拟响应','<p>对本机接收的所有路径生效。暂停捕获期间仍会响应。</p><form id="form"><div class="sides"><label>HTTP 状态码<input type="number" id="status" min="200" max="599" required></label><label>延迟（毫秒）<input type="number" min="0" max="30000" id="delay" required></label></div><label>JSON 正文<textarea spellcheck="false" class="mono" id="body" rows="5" maxlength="64000"></textarea></label><p>HEAD 请求或 204、205、304 响应会省略正文。</p><div id="error" class="error"></div><div class="actions"><button type="button" id="reset">恢复默认值</button><button class="primary">应用设置</button></div></form>');
  const fill=r=>{$('status').value=r.status;$('delay').value=r.delay;$('body').value=r.body};
  fill(reply);$('reset').onclick=()=>fill({status:200,delay:0,body:'{"ok":true}'});
  $('form').onsubmit=e=>{
    e.preventDefault();
    const body=$('body').value, status=+$('status').value;
    if(body.trim())try{JSON.parse(body)}catch{$('error').textContent='正文需要是有效的 JSON，或留空。';return}
    send('configure',{reply:{status,delay:+$('delay').value,body:body.trim()?body:'',paused:reply.paused}});
    finish();toast('模拟响应已更新');
  }
}
function copyExamples(){
  copy(['C%2B%2B','C++'].map(x=>'curl.exe -g "'+address+'/api/search?tag='+x+'"').join('\r\n'),'已复制两条命令，可粘贴到 PowerShell');
}
function help(){
  show('第一次使用对拍','<h3>① 把前置 URL 指向这里</h3><code>'+escapeHtml(address)+'</code><p>在临时测试环境中保留原路径，先用 ApixPress 发送，再运行生成的 cURL、PowerShell 或 C# 示例。仅支持本机 HTTP/1.x，每条正文上限 8 MiB。</p><h3>② 第一条固定，后面逐条比</h3><p>单击左侧记录设为 B，按住 Shift 单击设为 A，或从上方卡片选择。打开「跟随最新」可连续复测。严格模式会额外核对常见传输头与正文原始字节。</p><h3>③ 带走差异</h3><p>复制报告只包含差异字段名与变化类型。路径、字段名和未识别的敏感值可能含隐私，请使用测试数据。请求仅在内存中保留，退出即清空。</p><div class="actions"><button id="commands">复制两条测试命令</button><button id="ok" class="primary">知道了</button></div>');
  $('commands').onclick=()=>{finish();copyExamples()};$('ok').onclick=finish;
}
function safeKey(key){
  return key.replace(/[\x00-\x1f\x60\u202a-\u202e\u2066-\u2069]/g,' ');
}
function batch(){
  const s=session(),a=s.a,strict=$('strict').checked;
  const all=s.list.filter(r=>r!==a).map(r=>({r,n:countFor(r)}));
  const same=all.filter(x=>!x.n).length;
  const summary='基准 #'+a.id+' · '+(strict?'严格':'常规')+'模式 · '+all.length+' 条对照中 '+same+' 条一致，'+(all.length-same)+' 条有差异';
  const lines=['## 对拍 · 批量对比'+(mode==='demo'?'（示例）':''),'',summary,''];
  for(const {r,n} of all){
    lines.push('- #'+r.id+' '+r.time+' · '+(n?n+' 处差异':'一致'));
    if(n)for(const row of compare({a,b:r},strict)){
      if(row.kind!=='same')lines.push('  - '+kinds[row.kind]+' · '+groups[row.group]+' · `'+safeKey(row.key)+'`');
    }
  }
  show('批量对比','<h3>'+summary+'</h3><p>按差异数排序，点击记录查看详情。报告只列变化类型和字段名。</p><div id="batchList">'+all.sort((x,y)=>y.n-x.n).map(x=>rowButton(x.r)).join('')+'</div><div class="actions"><button id="batchCopy" class="primary">'+icon('copy')+'复制批量报告</button></div>');
  $('batchCopy').onclick=()=>{finish();copy(lines.join('\r\n'),'已复制 '+all.length+' 条对比结果')};
  for(const btn of $('batchList').querySelectorAll('button'))btn.onclick=()=>{
    const r=all.find(x=>x.r.id===+btn.dataset.id).r;
    finish();
    if(s!==session()||!s.list.includes(r)){toast('记录已更新，请重新选择');return}
    s.b=r;s.follow=false;tab='all';render();
  };
}
function report(){
  const s=session(),strict=$('strict').checked,rows=compare(s,strict),diff=rows.filter(x=>x.kind!=='same');
  const lines=['## 对拍 · 请求差异'+(mode==='demo'?'（示例）':''),'',
    '基准 A #'+s.a.id+' → 对照 B #'+s.b.id+' · '+(strict?'严格':'常规')+'模式 · '+rows.length+' 项中 '+diff.length+' 处差异',''];
  for(const r of diff)lines.push('- '+kinds[r.kind]+' · '+groups[r.group]+' · `'+safeKey(r.key)+'`');
  lines.push('','仅列字段名，未附字段值。');
  copy(lines.join('\r\n'),'已复制 Markdown 报告，未包含字段值');
}
$('timeline').onclick=e=>{
  const btn=e.target.closest('[data-id]');
  if(!btn)return;
  const item=session().list.find(x=>x.id===+btn.dataset.id);
  choose(e.shiftKey?'a':'b',item);
};
$('follow').onchange=()=>{
  const s=session();s.follow=$('follow').checked;
  if(s.follow)s.b=s.list.findLast(r=>r!==s.a)||null;
  render();
};
$('tabs').onclick=e=>{const btn=e.target.closest('button');if(btn){tab=btn.dataset.tab;results()}};
$('search').oninput=timeline;
$('real').onclick=()=>setMode('real');$('demo').onclick=()=>setMode('demo');
$('address').onclick=()=>copy(address,'已复制本机接收地址');
$('diffOnly').onchange=results;$('strict').onchange=()=>{timeline();results()};
$('report').onclick=report;$('batch').onclick=batch;
$('pause').onclick=()=>send('pause');
$('settings').onclick=settings;$('help').onclick=help;$('help').innerHTML=icon('help',20);
$('close').onclick=finish;$('close').innerHTML=icon('close');
$('clear').innerHTML=icon('clear');
$('clear').onclick=()=>{
  show('清空捕获记录？','<p>本次捕获的请求和基准将从内存移除，无法恢复。模拟响应设置保持不变。</p><div class="actions"><button id="cancel">取消</button><button id="confirm" class="primary">清空记录</button></div>');
  $('cancel').onclick=finish;
  $('confirm').onclick=()=>{send('clear');finish()};
};
document.addEventListener('keydown',e=>{
  if($('dialog').open)return;
  if(e.key==='F1'){e.preventDefault();help()}
  if(e.key==='/'&&document.activeElement!==$('search')){e.preventDefault();$('search').focus()}
  if(e.key==='Escape'){$('search').value='';$('search').blur();timeline()}
});
api.addEventListener('message',({data:m})=>{
  if(m.cleared){cancelAnimationFrame(redraw);sessions.real=fresh();first=true;setMode('real');return}
  if(m.toast)toast(m.toast);
  if(m.reply){reply=m.reply;configure()}
  if(m.address){
    address=m.address;
    $('address').innerHTML=escapeHtml(address)+icon('copy',16);
    const d=sessions.demo;
    d.list=m.demos.map((r,i)=>({...r,id:i+1}));
    d.a=d.list[0];d.b=d.list.at(-1);
    render();
  }
  if(m.record){
    const s=sessions.real, r={...m.record,id:m.id};
    s.list.push(r);
    if(!s.a)s.a=r;
    else if(s.follow||!s.b)s.b=r;
    while(s.list.length>100 || (s.list.length>3&&s.list.reduce((n,item)=>n+item.fields.length,0)>20000))
      s.list.splice(s.list.findIndex(x=>x!==s.a&&x!==s.b),1);
    if(first){first=false;if($('dialog').open&&$('content').querySelector('.record'))finish();setMode('real');return}
    cancelAnimationFrame(redraw);
    redraw=requestAnimationFrame(()=>{
      if(mode==='real'&&(s.follow||s.b===r)){render();$('timeline').scrollTop=0}
      else{
        $('real').textContent='实时捕获 · '+s.list.length;
        if(mode==='real')timeline();
      }
    });
  }
});
send('ready');
