using System;

namespace QuickDrop
{
    public static class WebPortalHtml
    {
        public static string Build(string hostName, int port)
        {
            string safeHost = (hostName ?? "Windows PC")
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;");

            return @"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1"">
<title>快传 QuickDrop · 网页直传 (" + safeHost + @")</title>
<style>
:root{--bg:#f3f6fb;--card:#ffffff;--pri:#2563eb;--pri-h:#1d4ed8;--txt:#111827;--sub:#6b7280;--bdr:#e5e7eb;--ok:#059669;}
*{box-sizing:border-box;margin:0;padding:0;font-family:'Microsoft YaHei UI','PingFang SC',system-ui,sans-serif;}
body{background:var(--bg);color:var(--txt);padding:20px;line-height:1.5;}
.wrap{max-width:880px;margin:0 auto;}
.top{background:linear-gradient(135deg,#1e40af,#2563eb);color:#fff;border-radius:16px;padding:20px 24px;display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:14px;box-shadow:0 10px 25px rgba(37,99,235,.18);margin-bottom:18px;}
.top h1{font-size:20px;font-weight:700;display:flex;align-items:center;gap:8px;}
.top p{font-size:13px;opacity:.9;margin-top:4px;}
.dl-app{background:#fff;color:#1e40af;text-decoration:none;padding:10px 16px;border-radius:10px;font-weight:700;font-size:13px;box-shadow:0 4px 12px rgba(0,0,0,.1);transition:.15s;white-space:nowrap;}
.dl-app:hover{transform:translateY(-1px);background:#eff6ff;}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:16px;}
@media(max-width:720px){.grid{grid-template-columns:1fr;}}
.card{background:var(--card);border:1px solid var(--bdr);border-radius:14px;padding:18px;box-shadow:0 2px 8px rgba(15,23,42,.04);}
.card.full{grid-column:1/-1;}
.card h2{font-size:15px;font-weight:700;margin-bottom:12px;display:flex;align-items:center;justify-content:space-between;}
.drop{border:2px dashed #93c5fd;background:#eff6ff;border-radius:12px;padding:26px 16px;text-align:center;transition:.2s;cursor:pointer;}
.drop.over{border-color:var(--pri);background:#dbeafe;}
.drop p{color:#1e40af;font-weight:600;font-size:14px;margin-bottom:12px;}
.btns{display:flex;gap:10px;justify-content:center;flex-wrap:wrap;}
button,.btn{background:var(--pri);color:#fff;border:none;padding:8px 15px;border-radius:8px;font-size:13px;font-weight:600;cursor:pointer;transition:.15s;}
button:hover{background:var(--pri-h);}
button.sec{background:#e0e7ff;color:#1e40af;}
button.sec:hover{background:#c7d2fe;}
textarea{width:100%;height:78px;border:1px solid var(--bdr);border-radius:10px;padding:10px;font-size:13px;resize:vertical;outline:none;}
textarea:focus{border-color:var(--pri);}
.q-item,.s-item{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:10px 12px;border:1px solid var(--bdr);border-radius:10px;margin-top:8px;font-size:13px;}
.bar-bg{height:6px;background:#e5e7eb;border-radius:4px;overflow:hidden;margin-top:6px;}
.bar{height:100%;background:var(--pri);width:0%;transition:width .1s;}
.muted{color:var(--sub);font-size:12px;}
.ok{color:var(--ok);font-weight:600;}
a.dl-link{background:#ecfdf5;color:#047857;text-decoration:none;padding:6px 12px;border-radius:8px;font-weight:600;font-size:12px;white-space:nowrap;}
a.dl-link:hover{background:#d1fae5;}
</style>
</head>
<body>
<div class=""wrap"">
  <div class=""top"">
    <div>
      <h1>⚡ 快传 QuickDrop · 局域网直传</h1>
      <p>已连接至电脑：<strong>" + safeHost + @"</strong>（局域网满速传输，不限文件大小）</p>
    </div>
    <a class=""dl-app"" href=""/download-app"">⬇ 下载 Windows 桌面端 (.exe)</a>
  </div>

  <div class=""grid"">
    <div class=""card full"">
      <h2>📤 发送文件 / 文件夹到「" + safeHost + @"」</h2>
      <div id=""dropZone"" class=""drop"">
        <p>将文件拖拽到此处，或点击下方按钮选择</p>
        <div class=""btns"">
          <button type=""button"" onclick=""document.getElementById('fileIn').click()"">📄 选择文件</button>
          <button type=""button"" class=""sec"" onclick=""document.getElementById('dirIn').click()"">📁 选择整个文件夹</button>
        </div>
        <input id=""fileIn"" type=""file"" multiple style=""display:none"" onchange=""enqueueFiles(this.files)"">
        <input id=""dirIn"" type=""file"" webkitdirectory directory multiple style=""display:none"" onchange=""enqueueFiles(this.files)"">
      </div>
      <div id=""uploadList""></div>
    </div>

    <div class=""card"">
      <h2>📥 从「" + safeHost + @"」下载共享文件 <button class=""sec"" style=""padding:4px 10px;font-size:12px"" onclick=""loadShared()"">刷新</button></h2>
      <div id=""sharedFiles""><p class=""muted"">正在加载共享列表...</p></div>
    </div>

    <div class=""card"">
      <h2>📋 双向文字 / 剪贴板快传</h2>
      <textarea id=""txtIn"" placeholder=""在此粘贴文字、链接或命令，一键发送到对方电脑...""></textarea>
      <div style=""margin-top:8px;display:flex;justify-content:space-between;align-items:center;"">
        <span id=""txtTip"" class=""muted""></span>
        <button type=""button"" onclick=""sendText()"">发送文字</button>
      </div>
      <div id=""sharedTexts"" style=""margin-top:10px""></div>
    </div>
  </div>
</div>

<script>
const queue = [];
let uploading = false;

const dz = document.getElementById('dropZone');
dz.addEventListener('dragover', e => { e.preventDefault(); dz.classList.add('over'); });
dz.addEventListener('dragleave', () => dz.classList.remove('over'));
dz.addEventListener('drop', e => {
  e.preventDefault();
  dz.classList.remove('over');
  if (e.dataTransfer && e.dataTransfer.files) enqueueFiles(e.dataTransfer.files);
});

function fmtSize(b){
  if(b<1024)return b+' B';
  if(b<1048576)return (b/1024).toFixed(1)+' KB';
  if(b<1073741824)return (b/1048576).toFixed(2)+' MB';
  return (b/1073741824).toFixed(2)+' GB';
}

function enqueueFiles(files){
  if(!files || !files.length) return;
  const list = document.getElementById('uploadList');
  for(let i=0;i<files.length;i++){
    const f = files[i];
    const rel = f.webkitRelativePath || f.name;
    const row = document.createElement('div');
    row.className = 'q-item';
    row.style.display = 'block';
    row.innerHTML = '<div style=""display:flex;justify-content:space-between;gap:8px""><strong style=""word-break:break-all""></strong><span class=""muted st"">排队中</span></div><div class=""bar-bg""><div class=""bar""></div></div>';
    row.querySelector('strong').textContent = rel + ' (' + fmtSize(f.size) + ')';
    list.prepend(row);
    queue.push({file:f, rel:rel, row:row});
  }
  processQueue();
}

function processQueue(){
  if(uploading || queue.length===0) return;
  uploading = true;
  const item = queue.shift();
  const st = item.row.querySelector('.st');
  const bar = item.row.querySelector('.bar');
  const xhr = new XMLHttpRequest();
  let lastT = performance.now(), lastB = 0;

  const url = '/api/upload?name=' + encodeURIComponent(item.file.name) +
              '&rel=' + encodeURIComponent(item.rel) +
              '&sender=' + encodeURIComponent('网页端浏览器');
  xhr.open('PUT', url, true);
  xhr.upload.onprogress = e => {
    if(e.lengthComputable){
      const pct = ((e.loaded / e.total)*100).toFixed(1);
      bar.style.width = pct + '%';
      const now = performance.now();
      if(now - lastT > 200){
        const spd = (e.loaded - lastB) / ((now - lastT)/1000);
        st.textContent = pct + '% · ' + fmtSize(spd) + '/s';
        lastT = now; lastB = e.loaded;
      }
    }
  };
  xhr.onload = () => {
    if(xhr.status === 200){
      bar.style.width = '100%';
      bar.style.background = '#059669';
      st.className = 'ok st';
      st.textContent = '✓ 已送达';
    } else {
      st.textContent = '发送失败';
    }
    uploading = false;
    processQueue();
  };
  xhr.onerror = () => {
    st.textContent = '网络中断';
    uploading = false;
    processQueue();
  };
  xhr.send(item.file);
}

async function sendText(){
  const el = document.getElementById('txtIn');
  const tip = document.getElementById('txtTip');
  const v = el.value.trim();
  if(!v) return;
  try{
    const r = await fetch('/api/text?sender=' + encodeURIComponent('网页端浏览器'), {method:'POST', body:v});
    if(r.ok){
      el.value = '';
      tip.textContent = '✓ 已发送到电脑';
      loadShared();
      setTimeout(()=>tip.textContent='', 2500);
    }
  }catch(e){ tip.textContent = '发送失败'; }
}

async function loadShared(){
  try{
    const r = await fetch('/api/shared');
    const d = await r.json();
    const fBox = document.getElementById('sharedFiles');
    if(!d.files || !d.files.length){
      fBox.innerHTML = '<p class=""muted"">电脑端暂未添加网页共享文件（可在电脑端左侧「网页共享」拖入文件）</p>';
    } else {
      fBox.innerHTML = '';
      d.files.forEach(f => {
        const div = document.createElement('div');
        div.className = 's-item';
        const left = document.createElement('div');
        left.style.wordBreak = 'break-all';
        left.innerHTML = '<strong></strong> <span class=""muted""></span>';
        left.querySelector('strong').textContent = f.name;
        left.querySelector('span').textContent = '(' + f.sizeText + ')';
        const a = document.createElement('a');
        a.className = 'dl-link';
        a.href = '/api/download/' + encodeURIComponent(f.id);
        a.textContent = '⬇ 下载';
        div.appendChild(left);
        div.appendChild(a);
        fBox.appendChild(div);
      });
    }
    const tBox = document.getElementById('sharedTexts');
    tBox.innerHTML = '';
    if(d.texts && d.texts.length){
      d.texts.slice(0,5).forEach(t => {
        const div = document.createElement('div');
        div.className = 's-item';
        const span = document.createElement('span');
        span.style.wordBreak = 'break-all';
        span.textContent = '[' + t.time + '] ' + (t.text.length > 80 ? t.text.slice(0,80)+'...' : t.text);
        const btn = document.createElement('button');
        btn.className = 'sec';
        btn.style.padding = '4px 10px';
        btn.style.fontSize = '12px';
        btn.textContent = '复制';
        btn.onclick = () => {
          navigator.clipboard && navigator.clipboard.writeText(t.text);
          btn.textContent = '已复制';
          setTimeout(()=>btn.textContent='复制', 1500);
        };
        div.appendChild(span);
        div.appendChild(btn);
        tBox.appendChild(div);
      });
    }
  }catch(e){}
}
loadShared();
setInterval(loadShared, 3000);
</script>
</body>
</html>";
        }
    }
}
