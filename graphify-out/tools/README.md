# Regenerating the graph

```bash
python3 graphify-out/tools/extract.py . graphify-out/graph.json
npm i --prefix /tmp/vis vis-network@9.1.9
python3 graphify-out/tools/build_html.py graphify-out/graph.json \
  /tmp/vis/node_modules/vis-network/standalone/umd/vis-network.min.js graphify-out/graph.html
```
