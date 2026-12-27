"""Build a single local HTML report from an exported InventoryReview snapshot."""
import json
from pathlib import Path
import sys


def prepare(snapshot, items):
    links = {}
    for link in snapshot.get("links") or []:
        links.setdefault(link["itemId"], []).append(link)

    rows = snapshot["rows"]
    snapshot["hasUses"] = any("uses" in row for row in rows)
    for row in rows:
        row["base"] = items.get(row["id"], {}).get("value")
        row["uses"] = row.get("uses") or []
        row["pages"] = row.get("pages") or []
        row["links"] = row.get("links") or []
        row["active"] = links.get(row["id"], [])
        for key in ("text", "location", "caption"):
            row.pop(key, None)
    snapshot.pop("links", None)
    return snapshot


def main():
    source, output = map(Path, sys.argv[1:3])
    if source.resolve() == output.resolve():
        raise ValueError("请选择独立的 HTML 输出文件")
    snapshot = json.loads(source.read_text(encoding="utf-8-sig"))
    catalog = Path(__file__).resolve().parents[2] / "packs/game-center/steam-1782120/field-guide.json"
    items = json.loads(catalog.read_text(encoding="utf-8-sig"))["items"]
    # Use textContent to render all untrusted game strings. No snapshot text enters HTML markup.
    payload = json.dumps(prepare(snapshot, items), ensure_ascii=False, allow_nan=False).replace("<", r"\u003c")
    output.write_text(TEMPLATE.replace("__DATA__", payload), encoding="utf8")


TEMPLATE = r"""<!doctype html>
<html lang="zh-CN"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="referrer" content="no-referrer">
<title>寻迹 · 零希沃特 | 库存去留</title>
<style>
*{box-sizing:border-box}
body{margin:0;background:#f3f5f2;color:#172a2b;font:15px/1.6 'Microsoft YaHei UI',sans-serif}
main{width:min(1160px,95vw);margin:26px auto;overflow-wrap:anywhere}
header{padding:28px 32px;border-radius:18px;background:#152d30;color:white}
h1{margin:4px 0;font-size:30px}h2{font-size:19px;margin:0 0 10px}
small{font-size:13px}strong,th{font-weight:600}header small{color:#a5e5c7;letter-spacing:.1em}
#numbers{display:flex;gap:12px 32px;flex-wrap:wrap;padding-top:15px}
#numbers span{white-space:nowrap}b{color:#adf6cd;font-size:23px}
article,section{min-width:0;margin-top:16px;background:white;border-radius:14px;border:1px solid #dae3df;padding:18px 22px}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:14px}
p{margin:4px 0}.mute,small,summary{color:#506865}#picks{color:#146449}
input,select,button{padding:10px 13px;border-radius:8px;border:1px solid #bed0c9;font:inherit;background:white;color:#173c3d;min-width:0}
select{width:142px}input{flex:1;min-width:170px}label{white-space:nowrap}
button{cursor:pointer;padding:5px 10px;background:#f8faf8;font-size:14px}
button:hover,button[aria-pressed=true]{background:#e2f4eb;border-color:#87b7a3;color:#104d3e}
button:focus-visible,summary:focus-visible,input:focus-visible,select:focus-visible{outline:2px solid #247b68;outline-offset:2px}
#controls,#shortcuts{display:flex;gap:10px;align-items:center;flex-wrap:wrap}#shortcuts{margin-bottom:12px}
#count{font-size:14px;color:#506865}#empty{padding:26px 10px;text-align:center;color:#506865}
.list{overflow:auto}table{border-collapse:collapse;width:100%;text-align:left;min-width:780px;margin-top:12px}
th,td{padding:11px 8px;vertical-align:top;border-bottom:1px solid #e2ebe6}
th{background:#f2f6f3;white-space:nowrap}td:nth-child(1){width:18%}td:nth-child(2){width:11%}
td:nth-child(3){width:10%}td:nth-child(4){width:9%}td:nth-child(5){width:14%}
td small{display:block;overflow-wrap:anywhere}
mark{background:#e4f6eb;color:#126240;padding:3px 6px;border-radius:5px;white-space:nowrap}
mark.lock{color:#944912;background:#fff0db}mark.wait{color:#5e6263;background:#edf0f0}
details{margin-top:6px}summary{cursor:pointer;color:#166450;font-size:14px;font-weight:600}
.evidence{padding:6px 10px;margin-top:6px;border-left:3px solid #91bba8;background:#f4f8f6;font-size:14px}
.evidence.old{border-color:#ddbc84;background:#fcf8f0}.old strong{color:#855014}
.evidence small{margin-top:2px}.quota{margin-top:6px;color:#295951}
#plan{color:#835725}a{color:#1a6956}footer{padding:18px 8px}
@media(max-width:820px){
 .grid{display:block}article,section,header{padding:14px}#numbers{gap:8px 14px}h1{font-size:24px}
 main{margin:12px auto}#controls{gap:8px}#controls input{order:-1;flex:1 0 100%;width:100%;min-width:0}
 select{flex:1 0 40%;width:auto;padding:8px}#shortcuts{gap:6px}#count{flex-basis:100%}
 .list{overflow:visible}table,tbody{display:block;min-width:0;width:100%}
 thead{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}
 tr{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px;border-top:1px solid #d9e4df;padding:16px 0}
 tr td:nth-child(n){width:auto;border:0;padding:0;min-width:0}
 td:nth-child(1){grid-column:1/3;font-weight:600}td:nth-child(1) small{font-weight:400}
 td:nth-child(5){grid-column:3;grid-row:1;text-align:right}
 td:nth-child(6){grid-column:1/-1}td:nth-child(6) small{font-size:13px}
 td[data-label]::before{display:block;content:attr(data-label);color:#506865;font-size:12px}
 mark{white-space:normal}summary{padding:4px 0}
}
</style></head><body><main>
<header><small>寻迹　/　ZERO SIEVERT　　1.5.2</small><h1>这一批，哪些能卖？</h1>
<div id="stamp"></div><div id="numbers"></div></header>
<div class="grid">
<article><h2>可先检查的仓库余量</h2><p id="picks"></p><p id="value"></p>
<small>出售建议只用仓库数量。对列出的物品，每种另留 2 件备用。基础价值供估算，成交价以商人为准。</small></article>
<article><h2>当前需求与跟踪计划</h2><p id="keep"></p><p id="plan"></p>
<small>这里列出有当前需求且建议整批保留的仓库物品。数字是库存量，任务目标和制作所需量请看下表。</small></article>
</div>
<section aria-label="库存清单">
<div id="shortcuts" aria-label="用途筛选"></div>
<div id="controls"><select id="filter" aria-label="建议分类">
<option>全部</option><option>可先卖</option><option>当前需求</option><option>涉及任务</option>
<option>后续任务</option><option>制作配方</option><option>跟踪旧配方</option>
<option>随身</option><option>已装备</option><option>建议留</option><option>保护</option><option>待核对</option>
</select>
<input id="q" placeholder="搜索物品、任务、制作产物或 ID" aria-label="搜索">
<select id="page" aria-label="按仓库页"><option value="">全部页</option></select>
<span id="count" aria-live="polite"></span></div>
<p><small id="explain"></small></p>
<div class="list"><table><thead><tr><th>游戏物品</th><th>随身 / 装备</th><th>仓库数量</th><th>仓库页</th><th>建议</th><th>需求、用途与依据</th></tr></thead>
<tbody id="stock"></tbody></table>
<div id="empty" hidden>没有符合条件的物品。可试试清空搜索或切换到全部仓库页。</div></div></section>
<article><h2>活动任务与读取范围</h2><p id="quests"></p>
<small id="scope"></small>
<small>清单也可能包含当前需要但尚未持有的物品。未识别到需求时，请先核对游戏内的任务和制作标记。寻迹不执行出售。</small>
</article>
<footer>核对资料　<a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3835821003">Venom 旧版道具表（1.4.13）</a>　·　<a href="https://www.zero-sievert.wiki/items/zero-sievert-items">社区物品攻略</a>　·　<a href="https://steamdb.info/patchnotes/27653889/">本机构建</a>　·　<a href="仓库去留一图流.html">一图流</a></footer>
</main>
<script>
const doc = __DATA__, rows = doc.rows, $ = id => document.getElementById(id);
const txt = (id, value) => $(id).textContent = value;
function node(tag, value = "", cls = "") {
  const el = document.createElement(tag);
  el.textContent = value;
  if (cls) el.className = cls;
  return el;
}
const hasTasks = doc.access?.tasks !== false;
const isFuture = use => ["后续可用", "可能后续", "阵营分支"].includes(use.type);
const isOld = use => /配方/.test(use.type) && /旧|历史/.test(use.type);
const isRecipe = use => use.type === "可制作" || /配方/.test(use.type);
const isCurrent = row => row.links.length > 0 || row.active.length > 0;
const sale = rows.filter(row => row.sell > 0);
const total = fn => sale.reduce((result, row) => result + fn(row), 0);
const filters = {
  "全部": () => true,
  "可先卖": r => r.sell > 0,
  "当前需求": isCurrent,
  "涉及任务": r => r.active.length ? r.active.some(x => x.kind !== "craft") : r.links.some(x => !x.includes("制作一批用")),
  "后续任务": r => r.uses.some(isFuture),
  "制作配方": r => r.uses.some(isRecipe) || r.active.some(x => x.kind === "craft") || r.links.some(x => x.includes("制作一批用")),
  "跟踪旧配方": r => r.uses.some(x => x.type === "跟踪·旧配方"),
  "随身": r => r.bag > 0,
  "已装备": r => r.equipped > 0
};
const filterRow = (r, f) => filters[f] ? filters[f](r) : r.advice === f;
const normalize = str => str.toLowerCase().replace(/\s+/g, "").replace(/制弹机/g,"弹药");
const useTerms = u => [u.type,u.target,u.name,u.note,u.brief,u.detail,u.source].join(" ");
const terms = new Map(rows.map(r => [r, normalize([
  r.name, r.id, r.advice, r.reason, ...r.links, ...r.uses.map(useTerms),
  ...r.active.flatMap(x => [x.target,x.targetId,x.note,x.source])
].join(" "))]));
txt("stamp", doc.stamp + "　·　本机只读快照，重新导出后可查看新数据");
for (const [num, label] of [
    [rows.filter(r=>r.stash>0 || r.bag>0 || r.equipped>0).length, "种已读持有物品"],
    [doc.pages ?? "—", "页仓库"],
    [hasTasks ? doc.quests.length : "—", "个已识别任务"],
    [total(r=>r.sell), "件待确认出售"]]) {
  const span = node("span"); span.append(node("b", num), " " + label); $("numbers").append(span);
}
txt("picks", sale.map(r=>r.name+" 卖 "+r.sell+" 留 "+(r.stash-r.sell)).join("　") || "当前没有足够依据建议出售。");
if (sale.length && sale.every(r=>Number.isFinite(r.base))) {
  txt("value","合计基础价值 "+total(r=>r.base*r.sell).toLocaleString("zh-CN")+"。");
}
const keep = rows.filter(r=>isCurrent(r) && r.stash>0 && !r.sell).map(r=>r.name+" ×"+r.stash);
txt("keep",keep.slice(0,7).join("、")+(keep.length>7?" 等 "+keep.length+" 种":"") || "没有可列出的整批保留项。");
txt("plan",hasTasks ? "已跟踪　"+(doc.plans.join("、") || "未识别到制作计划") : "本次未读取任务与跟踪计划。");
txt("quests", hasTasks ? doc.quests.join("、") || "未识别到活动任务" : "本次未读取任务。");
txt("explain", !hasTasks ? "本次未读取任务与计划，无法据此确认可售余量。" :
    doc.hasUses ? "当前需求按已识别任务目标和每项跟踪制作一批计算。后续预留取单项最高数量，分支不累加。旧配方仅供核对，不计入当前需求。" :
    "这份早期快照没有后续任务与配方明细。任务目标按总量显示，进度计数不能代替交付记录。");
txt("scope", (/存档/.test(doc.source) ?
   "随身取自游戏上次保存的 pre_raid 记录，包含快捷栏，装备单列。容器内物品和未保存的局内变化未计入。" :
   "数量对应本次读取时间，未读取的字段用问号表示。")+
   "任务计数不代表已交付数量。跟踪计划名本身无法确认材料数量。请在游戏内核对配方和分支条件。");
for (let i=1;i<=doc.pages;i++) $("page").add(new Option("第 "+i+" 页",i));
for (const f of ["全部","当前需求",...(doc.hasUses ? ["后续任务","制作配方","跟踪旧配方"] : [])]) {
  const btn=node("button",f+"　"+rows.filter(filters[f]).length);
  btn.type="button";btn.dataset.filter=f;
  btn.addEventListener("click",()=>{$("filter").value=f;refresh()});
  $("shortcuts").append(btn);
}
function sourceLine(block, source) {
  if (!source) return;
  const el=node("small");
  if (/^https:\/\/[^\s]+$/i.test(source)) {
    try {
      const url=new URL(source);
      const a=node("a","查看来源 · "+url.hostname);
      a.href=url.href;a.target="_blank";a.rel="noopener noreferrer";el.append(a);
    } catch { el.textContent=source; }
  } else el.textContent=source;
  block.append(el);
}
function showEvidence(td,r,q,f) {
  const future=r.uses.filter(isFuture),craft=r.uses.filter(isRecipe);
  const active=r.active.length || r.links.length;
  if (!active && !r.uses.length) return;
  const group=node("details"), labels=[];
  if(active) labels.push("当前 "+active);
  if(future.length) labels.push("后续 "+future.length);
  if(craft.length) labels.push("配方参考 "+craft.length);
  const summary=node("summary",labels.join("　")+"　·　查看依据");
  group.append(summary);
  for(let i=0;i<Math.max(r.active.length,r.links.length);i++) {
    const link=r.active[i], block=node("div","","evidence");
    const kind=link?.kind==="craft" || r.links[i]?.includes("制作一批用") ? "跟踪制作" : "当前任务";
    block.append(node("strong",kind),node("div",r.links[i] || link?.target || "数量待核"));
    sourceLine(block,link?.source);group.append(block);
  }
  const matches=u=>q && normalize(useTerms(u)).includes(q);
  const score=u=>matches(u)?0:(f==="后续任务"&&isFuture(u) || f==="制作配方"&&isRecipe(u) ||
    f==="跟踪旧配方"&&u.type==="跟踪·旧配方")?1:2;
  for(const use of [...r.uses].sort((a,b)=>score(a)-score(b))) {
    const block=node("div","","evidence"+(isOld(use)?" old":""));
    block.append(node("strong",use.brief || use.type+" · "+use.name+(use.count>0?" ×"+use.count:"（数量待核）")));
    if(use.note)block.append(node("div",use.note));
    else if(use.detail && use.detail!==use.brief)block.append(node("div",use.detail));
    sourceLine(block,use.source);group.append(block);
  }
  if(q && (r.uses.some(matches) || r.links.some(x=>normalize(x).includes(q)))) group.open=true;
  td.append(group);
}
function refresh() {
  const q=normalize($("q").value), f=$("filter").value, page=+$("page").value;
  const tbody=$("stock");tbody.replaceChildren();
  for (const btn of $("shortcuts").children) btn.setAttribute("aria-pressed",String(btn.dataset.filter===f));
  const visible=rows.filter(r=>filterRow(r,f) && (!page || r.pages.includes(page)) && terms.get(r).includes(q));
  txt("count",visible.length+" 条");$("empty").hidden=visible.length!==0;
  for(const r of visible) {
    const tr=tbody.insertRow();
    function cell(value,sub="",label="") {
      const td=tr.insertCell();td.textContent=value;
      if (sub) td.append(node("small",sub));
      if (label) td.dataset.label=label;
      return td;
    }
    cell(r.name,r.id);
    cell((r.bag??"?")+" / "+(r.equipped??"?"),r.quick?"含快捷栏 "+r.quick:"","随身 / 装备");
    cell(r.stash??"?","","仓库数量");cell(r.pages.join("、") || "—","","仓库页");
    const advice=cell("");
    advice.append(node("mark",r.advice+(r.sell?" "+r.sell:""),r.sell?"":r.advice==="待核对"?"wait":"lock"));
    if(r.currentNeed>0) advice.append(node("small","当前需 "+r.currentNeed,"quota"));
    if(r.futureReserve>0) advice.append(node("small","后续预留 "+r.futureReserve,"quota"));
    showEvidence(cell(r.reason),r,q,f);
  }
}
for(const id of ["q","filter","page"]) $(id).addEventListener("input",refresh);
refresh();
</script></body></html>"""


if __name__ == "__main__":
    main()
