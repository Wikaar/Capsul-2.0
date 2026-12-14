"""Build a knowledge graph (graph.json) of a C# solution: projects, packages, files, types and their relations."""
import json, os, re, sys, xml.etree.ElementTree as ET
from collections import defaultdict

ROOT = os.path.abspath(sys.argv[1])
OUT = sys.argv[2]

nodes, edges = {}, []
def node(id, **kw):
    nodes.setdefault(id, {"id": id, **kw})
    return id
def edge(s, t, rel, **kw):
    if s != t:
        edges.append({"source": s, "target": t, "relation": rel, **kw})

# ---- projects -------------------------------------------------------------
sln = ET.parse(os.path.join(ROOT, "Capsule.slnx")).getroot()
projects = {}
for p in sln.iter("Project"):
    path = p.get("Path").replace("\\", "/")
    name = os.path.splitext(os.path.basename(path))[0]
    projects[name] = os.path.dirname(path)

for name, pdir in projects.items():
    xml = open(os.path.join(ROOT, pdir, name + ".csproj"), encoding="utf-8-sig").read()
    root = ET.fromstring(xml)
    out = (root.findtext(".//OutputType") or "Library")
    tfm = root.findtext(".//TargetFramework") or "(Directory.Build.props)"
    kind = "test" if pdir.startswith("tests") else "project"
    node("proj:" + name, label=name, type=kind, group=name, path=pdir, output=out, framework=tfm)
    for r in root.iter("ProjectReference"):
        ref = os.path.splitext(os.path.basename(r.get("Include").replace("\\", "/")))[0]
        edge("proj:" + name, "proj:" + ref, "references")
    for r in root.iter("PackageReference"):
        pkg = r.get("Include")
        node("pkg:" + pkg, label=pkg, type="package", group="external", version=r.get("Version"))
        edge("proj:" + name, "pkg:" + pkg, "depends_on", version=r.get("Version"))

# ---- source scanning ------------------------------------------------------
STR = re.compile(r'@?\$?"(?:""|\\.|[^"\\])*"|\'(?:\\.|[^\'\\])\'|//[^\n]*|/\*.*?\*/', re.S)
def blank(src):
    """Replace comments/strings with spaces (keeping offsets) so identifiers in them are ignored."""
    return STR.sub(lambda m: re.sub(r"[^\n]", " ", m.group(0)), src)

DECL = re.compile(
    r"^[ \t]*((?:(?:public|internal|private|protected|sealed|static|abstract|partial|readonly|file|ref|unsafe)\s+)*)"
    r"(class|interface|record\s+struct|record\s+class|record|enum|struct)\s+([A-Za-z_]\w*)"
    r"(?:<[^>{]*>)?(\s*\([^)]*\))?\s*(?::\s*([^{;]+?))?\s*(?:where[^{;]*)?([{;])", re.M | re.S)

def span(code, open_idx):
    depth = 0
    for i in range(open_idx, len(code)):
        if code[i] == "{": depth += 1
        elif code[i] == "}":
            depth -= 1
            if depth == 0: return i + 1
    return len(code)

files = []
for name, pdir in projects.items():
    for dp, dn, fn in os.walk(os.path.join(ROOT, pdir)):
        dn[:] = [d for d in dn if d not in ("bin", "obj")]
        for f in sorted(fn):
            if f.endswith((".cs", ".xaml")):
                files.append((name, os.path.relpath(os.path.join(dp, f), ROOT).replace("\\", "/")))

types = {}           # short name -> [type node ids]
def resolve(name, proj):
    """Pick the type a short name refers to: unique match, else the one in the same project, else None."""
    c = types.get(name, [])
    if len(c) == 1: return c[0]
    same = [t for t in c if nodes[t]["group"] == proj]
    return same[0] if len(same) == 1 else None
type_spans = []      # (type id, file, start, end)
file_code = {}
for proj, rel in files:
    src = open(os.path.join(ROOT, rel), encoding="utf-8-sig").read()
    loc = src.count("\n") + 1
    fid = node("file:" + rel, label=os.path.basename(rel), type="file", group=proj, path=rel, loc=loc)
    edge("proj:" + proj, fid, "contains")
    if not rel.endswith(".cs"):
        file_code[rel] = src
        continue
    code = blank(src)
    file_code[rel] = code
    ns = (re.search(r"^\s*namespace\s+([\w.]+)", code, re.M) or [None, proj])[1]
    for m in DECL.finditer(code):
        mods, kw, tname, ctor, bases, term = m.groups()
        kw = kw.split()[0]
        start = m.start(2)
        end = span(code, m.end() - 1) if term == "{" else m.end()
        line = code.count("\n", 0, start) + 1
        tid = f"type:{ns}.{tname}"
        vis = next((v for v in ("public", "internal", "private", "protected") if v in mods.split()), "internal")
        node(tid, label=tname, type=kw, group=proj, namespace=ns, file=rel, line=line,
             visibility=vis, modifiers=mods.split(), loc=code.count("\n", start, end) + 1)
        types.setdefault(tname, []).append(tid)
        type_spans.append((tid, rel, start, end, bases))
        edge(fid, tid, "defines")

# nesting: a type whose span sits inside another type's span
parent = {}
for tid, rel, s, e, _ in type_spans:
    best = None
    for oid, orel, os_, oe, _ in type_spans:
        if orel == rel and oid != tid and os_ <= s and e <= oe:
            if best is None or os_ > best[1]: best = (oid, os_)
    if best:
        parent[tid] = best[0]
        nodes[tid]["nested_in"] = best[0]
        edge(best[0], tid, "nests")

IDENT = re.compile(r"\b([A-Z]\w*)\b")
for tid, rel, s, e, bases in type_spans:
    if bases:
        for i, b in enumerate(re.split(r",(?![^<]*>)", bases)):
            b = re.sub(r"<.*", "", b.strip()).split(".")[-1]
            rb = resolve(b, nodes[tid]["group"])
            if rb:
                edge(tid, rb, "implements" if nodes[rb]["type"] == "interface" else "inherits")
            elif b:
                ext = node("ext:" + b, label=b, type="external_type", group="external")
                edge(tid, ext, "inherits" if i == 0 and not b.startswith("I") else "implements")
    body = file_code[rel][s:e]
    # remove nested type bodies so references are attributed to the innermost type
    for oid, orel, os_, oe, _ in type_spans:
        if orel == rel and parent.get(oid) == tid:
            body = body[: os_ - s] + " " * (oe - os_) + body[oe - s:]
    counts = defaultdict(int)
    for m in IDENT.finditer(body):
        r = resolve(m.group(1), nodes[tid]["group"])
        if r: counts[r] += 1
    declared = {r for r in (e2["target"] for e2 in edges if e2["source"] == tid and e2["relation"] in ("inherits", "implements"))}
    for tgt, c in counts.items():
        if tgt != tid and tgt not in declared and parent.get(tgt) != tid:
            edge(tid, tgt, "uses", weight=c)

# test program and XAML: file-level references to types
for proj, rel in files:
    is_test = nodes["proj:" + proj]["type"] == "test"
    if rel.endswith(".xaml") or is_test:
        code = file_code[rel]
        own = {t for t, r, *_ in type_spans if r == rel}
        hits = defaultdict(int)
        for m in IDENT.finditer(code):
            r = resolve(m.group(1), proj)
            if r: hits[r] += 1
        src_id = "file:" + rel
        if rel.endswith(".xaml"):
            cb = [t for t, r, *_ in type_spans if r == rel + ".cs" and t not in parent]
            if cb: src_id = cb[0]  # attribute XAML markup references to its code-behind class
        for t, c in hits.items():
            if t not in own and t != src_id:
                edge(src_id, t, "tests" if is_test else "uses", weight=c, **({"via": "xaml"} if rel.endswith(".xaml") else {}))
        if rel.endswith(".xaml"):
            cb = rel + ".cs"
            if "file:" + cb in nodes: edge("file:" + rel, "file:" + cb, "code_behind")

# externals: processes / HTTP endpoints mentioned in source (raw text incl. strings)
EXTERNALS = {
    "Codex CLI (app-server)": r'"codex(\.cmd|\.exe)?"|app-server',
    "Gemini CLI": r'"gemini(\.cmd|\.exe)?"',
    "Gemini Live API": r"generativelanguage\.googleapis\.com|BidiGenerateContent",
    "Fish Audio API": r"api\.fish\.audio",
    "nvidia-smi": r"nvidia-smi\.exe",
    "OpenAI-compatible /chat/completions": r"chat/completions",
    "Windows DPAPI": r"ProtectedData|CryptProtectData",
}
for proj, rel in files:
    raw = open(os.path.join(ROOT, rel), encoding="utf-8-sig").read()
    for label, pat in EXTERNALS.items():
        if re.search(pat, raw):
            sid = node("svc:" + label, label=label, type="external_service", group="external")
            owners = [t for t, r, *_ in type_spans if r == rel and t not in parent]
            for t, r, s, e, _ in type_spans:
                if r == rel and t not in parent and re.search(pat, raw[s:e]):
                    edge(t, sid, "calls")
                    break
            else:
                edge("file:" + rel, sid, "calls")

# dedupe edges
seen, uniq = set(), []
for e in edges:
    k = (e["source"], e["target"], e["relation"])
    if k not in seen and e["target"] in nodes and e["source"] in nodes:
        seen.add(k); uniq.append(e)

deg = defaultdict(int)
for e in uniq:
    deg[e["source"]] += 1; deg[e["target"]] += 1
for n in nodes.values(): n["degree"] = deg[n["id"]]

json.dump({"generated_from": "Capsule.slnx", "nodes": list(nodes.values()), "edges": uniq},
          open(OUT, "w"), indent=2, ensure_ascii=False)
print(len(nodes), "nodes", len(uniq), "edges")
