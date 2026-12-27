"""Render an offline +1 what-if from the same C# engine as the live receiver."""
from pathlib import Path
import json, sys

def render(folder):
    stock = json.loads((folder / 'inventory.json').read_text(encoding='utf-8'))
    items = json.loads((folder / 'examples.json').read_text(encoding='utf-8'))
    payload = json.dumps(dict(items=items,stamp=stock["stamp"]),ensure_ascii=False).replace('<',r'\u003c')
    return PAGE.replace('__DATA__',payload)

PAGE = """<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<title>寻迹 · 捡到一件怎么算</title><style>
*{box-sizing:border-box}body{margin:0;background:#f3f6f3;color:#193839;font:15px/1.65 'Microsoft YaHei UI',sans-serif}
main{max-width:1050px;margin:auto;padding:38px 24px}header{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;color:#406262;font-size:13px;letter-spacing:.4px}
h1{margin:24px 0 5px;font-size:clamp(25px,4vw,36px)}p{margin:4px 0 16px}button,input,select{font:inherit;color:inherit;border:1px solid #bfd1c9;padding:10px 14px;background:white;border-radius:10px;min-width:0}
button{cursor:pointer;margin:4px 5px 4px 0;padding:6px 13px}button:hover,button[aria-pressed=true]{color:#fff;background:#275856;border-color:#275856}
.grid{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:16px;margin:18px 0 12px}input,select{width:100%}
article{margin:22px 0 15px;border-radius:19px;background:#102e31;color:#f2fcfa;padding:26px 30px}
#name{font-size:21px;font-weight:700}#rule{font-size:clamp(20px,3vw,29px);color:#8cead0;font-weight:700;margin:9px 0}#uses{color:#c1dedb}
section{background:#fff;padding:19px 26px;border-radius:15px;border:1px solid #d7e4df;margin-top:14px;overflow-wrap:anywhere}
h2{font-size:17px;margin:0 0 8px}ul{margin:5px 0;padding-left:19px}li+li{margin-top:6px}a{color:#166658;text-decoration:none}
footer{margin:20px 0;color:#536c69;font-size:13px}label{display:grid;gap:6px;font-size:14px}small{color:#476765}
@media(max-width:600px){main{padding:22px 16px}.grid{grid-template-columns:1fr;gap:7px}section,article{padding:18px}}
</style><main><header><b>寻迹　/　ZERO SIEVERT　1.5.2</b><span id="stamp"></span></header>
<h1>如果现在捡到一件，会怎么提醒？</h1>
<small>本机试算 · 假设随身 +1，仓库不变。未连接游戏，不会移动或出售任何物品。</small>
<div class="grid"><label>搜索物品<input type="search" id="q" placeholder="输入物品名称或 ID，例如 GPS"></label>
<label>选择物品<select id="items"></select></label></div><div id="chips"></div>
<article aria-live="polite"><div id="name"></div><div id="rule"></div><div id="uses"></div></article>
<div id="evidence"></div><footer>当前数量来自上方存档。日常任务按目标总量，后续只为单个目标的最大数量预留。已完成的放置目标不用重新准备。历史配方只看用途，实际消耗请在基地通过 Xunji Pickup 扫描。五类常见贵重品各另留 2 件备用。</footer>
<a href="我的库存去留.html">查看整份库存与仓库页码 →</a></main>
<script>const data=__DATA__, $=id=>document.getElementById(id), bag=$('items');
$('stamp').textContent=data.stamp+' · '+data.items.length+' 个物品';
const catalog=new Map(data.items.map(r=>[r.id,r]));
function group(title,lines){
 if(!lines.length)return;
 const block=document.createElement('section'),h=document.createElement('h2'),list=document.createElement('ul');
 h.textContent=title;block.append(h,list);for(const text of lines){const li=document.createElement('li');li.textContent=text;list.append(li)}
 $('evidence').append(block);
}
function draw(){
 const r=catalog.get(bag.value);$('evidence').replaceChildren();
 const lines=r?r.hint.split('\\n'):['没有匹配的物品','试试其他名称或物品 ID',''];
 ['name','rule','uses'].forEach((k,i)=>$(k).textContent=lines[i]||'');
 for(const b of $('chips').children)b.setAttribute('aria-pressed',b.dataset.id===bag.value?'true':'false');
 if(!r)return;
 group('判断依据',[r.reason]);group('当前任务与跟踪',r.links);
 group('后续或可选用途',r.uses.filter(x=>!x.includes('配方')));
 group('制作参考 · 旧版数量不计入当前缺口',r.uses.filter(x=>x.includes('配方')));
}
function update(id){
 const q=$('q').value.trim().toLowerCase().replaceAll(' ','');bag.replaceChildren();
 for(const r of data.items)if((r.name+r.id).toLowerCase().replaceAll(' ','').includes(q))bag.add(new Option(r.name+'  ·  '+r.id,r.id));
 if(id)bag.value=id;draw();
}
for(const id of ['gps_marker','smartphone','scientific_analyzer','spoon','nw_expedition_manifest','wristwatch']){
 const r=catalog.get(id);if(!r)continue;
 const b=document.createElement('button');b.textContent=r.name;b.dataset.id=id;b.onclick=()=>{$('q').value='';update(id)};$('chips').append(b);
}
$('q').oninput=()=>update();bag.onchange=draw;update('gps_marker');
</script></html>"""

if __name__=='__main__':
    Path(sys.argv[2]).write_text(render(Path(sys.argv[1])),encoding='utf-8')
