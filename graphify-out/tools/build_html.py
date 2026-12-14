"""Render graph.json into a self-contained interactive graph.html (vis-network inlined)."""
import json, sys
graph_path, vis_path, out_path = sys.argv[1:4]
data = json.load(open(graph_path))
vis = open(vis_path).read()

HTML = r"""<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Capsule 2.0 — code graph</title>
<style>
:root{--bg:#0e1116;--panel:#161b22;--line:#2a313c;--fg:#e6edf3;--mute:#8b949e;--accent:#58a6ff}
*{box-sizing:border-box}html,body{margin:0;height:100%;background:var(--bg);color:var(--fg);font:13px/1.45 system-ui,-apple-system,Segoe UI,sans-serif}
#app{display:grid;grid-template-columns:300px 1fr 320px;grid-template-rows:100vh;height:100vh;overflow:hidden}
aside,#net{min-height:0;height:100vh}
aside{background:var(--panel);border-right:1px solid var(--line);overflow:auto;padding:14px}
aside.right{border-right:0;border-left:1px solid var(--line)}
h1{font-size:15px;margin:0 0 2px}h2{font-size:11px;text-transform:uppercase;letter-spacing:.06em;color:var(--mute);margin:16px 0 6px}
.sub{color:var(--mute);font-size:12px}
input[type=search]{width:100%;padding:7px 9px;border-radius:6px;border:1px solid var(--line);background:var(--bg);color:var(--fg)}
label.row{display:flex;align-items:center;gap:7px;padding:2px 0;cursor:pointer;user-select:none}
.sw{width:10px;height:10px;border-radius:50%;flex:none}.cnt{margin-left:auto;color:var(--mute);font-variant-numeric:tabular-nums}
button{background:var(--bg);color:var(--fg);border:1px solid var(--line);border-radius:6px;padding:5px 9px;cursor:pointer;font:inherit}
button:hover{border-color:var(--accent)}.btns{display:flex;flex-wrap:wrap;gap:6px}
#net{width:100%;height:100%}
.kv{display:grid;grid-template-columns:90px 1fr;gap:3px 8px;font-size:12px}.kv div:nth-child(odd){color:var(--mute)}
ul.nb{list-style:none;padding:0;margin:0}ul.nb li{padding:3px 0;border-bottom:1px solid var(--line);cursor:pointer}
ul.nb li:hover{color:var(--accent)}.rel{color:var(--mute);font-size:11px;margin-right:4px}
code{font-family:ui-monospace,Consolas,monospace;font-size:12px}
</style></head><body>
<div id="app">
<aside>
  <h1>Capsule 2.0 code graph</h1>
  <div class="sub" id="stats"></div>
  <h2>Search</h2><input type="search" id="q" placeholder="Type, file or project…">
  <h2>View</h2>
  <div class="btns">
    <button data-preset="projects">Projects only</button>
    <button data-preset="types">Types</button>
    <button data-preset="all">Everything</button>
    <button id="fit">Fit</button>
    <button id="phys">Pause layout</button>
  </div>
  <h2>Node kinds</h2><div id="kinds"></div>
  <h2>Relations</h2><div id="rels"></div>
  <h2>Projects</h2><div id="groups"></div>
</aside>
<div id="net"></div>
<aside class="right" id="info"><h2>Details</h2><div class="sub">Click a node to see what it is and what it connects to. Double-click to focus on its neighbourhood.</div></aside>
</div>
<script>__VIS__</script>
<script>
const DATA = __DATA__;
const PALETTE = ["#58a6ff","#3fb950","#d29922","#f778ba","#a371f7","#39c5cf","#ff7b72","#e3b341","#7ee787","#79c0ff"];
const groups = [...new Set(DATA.nodes.map(n=>n.group))].filter(g=>g!=="external").sort();
const gColor = Object.fromEntries(groups.map((g,i)=>[g,PALETTE[i%PALETTE.length]])); gColor.external="#8b949e";
const SHAPE = {project:"box",test:"box",package:"hexagon",external_service:"diamond",external_type:"triangle",file:"square",
  class:"dot",record:"dot",struct:"dot",enum:"dot",interface:"star"};
const REL_STYLE = {references:{color:"#58a6ff",width:3},depends_on:{color:"#8b949e",dashes:true},contains:{color:"#30363d"},
  defines:{color:"#30363d"},implements:{color:"#a371f7",dashes:[6,4]},inherits:{color:"#a371f7"},uses:{color:"#6e7681"},
  tests:{color:"#3fb950",dashes:[2,4]},calls:{color:"#ff7b72"},nests:{color:"#30363d",dashes:[2,2]},code_behind:{color:"#30363d"}};
const kinds = [...new Set(DATA.nodes.map(n=>n.type))], rels=[...new Set(DATA.edges.map(e=>e.relation))];
const on = {kinds:new Set(["class","record","struct","enum","interface","external_service"]), rels:new Set(["implements","inherits","uses","tests","calls"]), groups:new Set([...groups,"external"])};

const byId = Object.fromEntries(DATA.nodes.map(n=>[n.id,n]));
const nodes = new vis.DataSet(DATA.nodes.map(n=>({id:n.id,label:n.label,shape:SHAPE[n.type]||"dot",
  size: n.type==="project"||n.type==="test"?undefined: 6+Math.sqrt(n.degree||1)*3.2,
  color:{background:gColor[n.group]||"#8b949e",border:gColor[n.group]||"#8b949e",highlight:{background:"#fff",border:"#fff"}},
  font:{color: (n.type==="project"||n.type==="test")?"#0e1116":"#e6edf3",size:(n.type==="project"||n.type==="test")?15:12},
  title:`${n.label} — ${n.type}${n.path||n.file?"\n"+(n.path||n.file):""}`})));
const edges = new vis.DataSet(DATA.edges.map((e,i)=>({id:i,from:e.source,to:e.target,relation:e.relation,arrows:"to",
  title:e.relation+(e.weight?` ×${e.weight}`:""),...REL_STYLE[e.relation],color:{color:(REL_STYLE[e.relation]||{}).color||"#6e7681",opacity:.75}})));

let focus=null, query="";
const nodeView = new vis.DataView(nodes,{filter:n=>{const d=byId[n.id];
  if(focus && !focus.has(n.id)) return false;
  if(!on.kinds.has(d.type)||!on.groups.has(d.group)) return false;
  if(query && !(d.label+" "+(d.path||d.file||"")+" "+d.group).toLowerCase().includes(query)) return false; return true;}});
const edgeView = new vis.DataView(edges,{filter:e=>on.rels.has(e.relation)});
const net = new vis.Network(document.getElementById("net"),{nodes:nodeView,edges:edgeView},{
  physics:{solver:"forceAtlas2Based",forceAtlas2Based:{gravitationalConstant:-60,springLength:90,avoidOverlap:.4},stabilization:{iterations:300}},
  interaction:{hover:true,tooltipDelay:120},edges:{smooth:{type:"continuous"},arrows:{to:{scaleFactor:.5}}},nodes:{borderWidth:1}});

function refresh(){nodeView.refresh();edgeView.refresh();document.getElementById("stats").textContent=`${nodeView.length} of ${DATA.nodes.length} nodes · ${DATA.edges.length} edges`;}
function boxes(el,items,set,colorOf,countOf){el.innerHTML="";items.forEach(k=>{const l=document.createElement("label");l.className="row";
  l.innerHTML=`<input type="checkbox" ${set.has(k)?"checked":""}><span class="sw" style="background:${colorOf(k)}"></span>${k}<span class="cnt">${countOf(k)}</span>`;
  l.querySelector("input").onchange=ev=>{ev.target.checked?set.add(k):set.delete(k);refresh();};el.appendChild(l);});}
const cnt=(arr,f)=>k=>arr.filter(x=>f(x)===k).length;
function drawBoxes(){
  boxes(document.getElementById("kinds"),kinds,on.kinds,()=>"#8b949e",cnt(DATA.nodes,n=>n.type));
  boxes(document.getElementById("rels"),rels,on.rels,r=>(REL_STYLE[r]||{}).color||"#6e7681",cnt(DATA.edges,e=>e.relation));
  boxes(document.getElementById("groups"),[...groups,"external"],on.groups,g=>gColor[g],cnt(DATA.nodes,n=>n.group));}
drawBoxes();
const PRESETS={projects:{kinds:["project","test","package"],rels:["references","depends_on"]},
  types:{kinds:["class","record","struct","enum","interface","external_service"],rels:["implements","inherits","uses","tests","calls"]},
  all:{kinds,rels}};
document.querySelectorAll("[data-preset]").forEach(b=>b.onclick=()=>{const p=PRESETS[b.dataset.preset];on.kinds=new Set(p.kinds);on.rels=new Set(p.rels);focus=null;drawBoxes();refresh();net.stabilize(200);});
net.on("stabilized",()=>net.fit({animation:{duration:400}}));
document.getElementById("q").oninput=e=>{query=e.target.value.trim().toLowerCase();refresh();};
document.getElementById("fit").onclick=()=>{focus=null;refresh();net.fit();};
let phys=true;document.getElementById("phys").onclick=e=>{phys=!phys;net.setOptions({physics:{enabled:phys}});e.target.textContent=phys?"Pause layout":"Resume layout";};

const esc=s=>String(s).replace(/[&<>"]/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]));
function show(id){const n=byId[id];if(!n)return;
  const outs=DATA.edges.filter(e=>e.source===id), ins=DATA.edges.filter(e=>e.target===id);
  const kv=Object.entries(n).filter(([k])=>!["id","label"].includes(k)).map(([k,v])=>`<div>${esc(k)}</div><div><code>${esc(Array.isArray(v)?v.join(" "):v)}</code></div>`).join("");
  const li=(arr,key)=>arr.map(e=>`<li data-id="${esc(e[key])}"><span class="rel">${e.relation}${e.weight?" ×"+e.weight:""}</span>${esc(byId[e[key]].label)}</li>`).join("")||"<li class=sub>none</li>";
  document.getElementById("info").innerHTML=`<h1>${esc(n.label)}</h1><div class="sub">${esc(n.type)} · ${esc(n.group)}</div>
   <h2>Properties</h2><div class="kv">${kv}</div><h2>Outgoing (${outs.length})</h2><ul class="nb">${li(outs,"target")}</ul>
   <h2>Incoming (${ins.length})</h2><ul class="nb">${li(ins,"source")}</ul>`;
  document.querySelectorAll("#info li[data-id]").forEach(l=>l.onclick=()=>{const t=l.dataset.id;show(t);if(nodeView.get(t)){net.selectNodes([t]);net.focus(t,{scale:1.1,animation:true});}});}
net.on("click",p=>{if(p.nodes.length)show(p.nodes[0]);});
net.on("doubleClick",p=>{if(!p.nodes.length)return;const id=p.nodes[0];focus=new Set([id]);
  DATA.edges.forEach(e=>{if(e.source===id)focus.add(e.target);if(e.target===id)focus.add(e.source);});refresh();net.fit({animation:true});});
refresh();
</script></body></html>"""
open(out_path, "w").write(HTML.replace("__VIS__", vis).replace("__DATA__", json.dumps(data, ensure_ascii=False).replace("</", "<\\/")))
print("wrote", out_path)
