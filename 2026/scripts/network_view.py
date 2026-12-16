"""Anonymous reply network for the landing's core section: 2025 and 2026, safe to commit.

No names, no Telegram ids, no exact counts: each person gets a random id (the same in both
years, so the toggle can animate growth), a size bucket 1–5, a core flag (max k-core of the
year) and a precomputed position. Edge weights are bucketed too.

The dense core is named on the landing: core_people.json lists its members of both years
(display name, years, the same random id, sorted by name, no counts). The private map links
those ids to Telegram ids for core_avatars.py; keep it outside the repo.

    python network_view.py messages.csv site/static/data/network.json \
        site/data/core_people.json private-core-map.json     (needs networkx)
"""
import collections, csv, json, math, os, random, secrets, sys
import networkx as nx

src, out, out_people, out_map = sys.argv[1:5]
rows = list(csv.DictReader(open(src, encoding="utf-8")))
author = {r["messageid"]: r["user_tgid"] for r in rows}
names = {r["user_tgid"]: " ".join(r["user_name"].split()) for r in rows}  # latest display name wins
logins = {r["user_tgid"]: r["user_login"] for r in rows if r["user_login"]}
alias = collections.defaultdict(lambda: secrets.token_hex(4))


def graph(year):
    G = nx.Graph(); msgs = collections.Counter()
    for r in rows:
        if not r["created_at"].startswith(year): continue
        u = r["user_tgid"]; msgs[u] += 1
        v = author.get(r["reply_to_messageid"])
        if v and v != u:
            G.add_edge(u, v, weight=G.get_edge_data(u, v, {"weight": 0})["weight"] + 1)
    return G, msgs


def bucket(n, edges):
    return next(i for i, e in enumerate(edges, 1) if n <= e) if n <= edges[-1] else len(edges) + 1


G25, m25 = graph("2025"); G26, m26 = graph("2026")
pos25 = nx.spring_layout(G25, weight="weight", seed=7, k=0.35, iterations=200)
init = {u: pos25.get(u, (random.uniform(-1, 1), random.uniform(-1, 1))) for u in G26}
pos26 = nx.spring_layout(G26, weight="weight", seed=7, k=0.35, iterations=120, pos=init)
data, core_years = {}, collections.defaultdict(list)
for year, G, msgs, pos in (("2025", G25, m25, pos25), ("2026", G26, m26, pos26)):
    core = nx.core_number(G); kmax = max(core.values())
    for u in G:
        if core[u] == kmax: core_years[u].append(int(year))
    nodes = [{"id": alias[u], "s": bucket(msgs[u], [9, 49, 199, 999]), "core": core[u] == kmax,
              "x": round(float(pos[u][0]), 3), "y": round(float(pos[u][1]), 3)} for u in G]
    random.shuffle(nodes)  # file order says nothing about activity
    edges = [[alias[u], alias[v], bucket(d["weight"], [2, 9, 49])] for u, v, d in G.edges(data=True)]
    random.shuffle(edges)
    data[year] = {"nodes": nodes, "edges": edges, "kcore": kmax}
json.dump(data, open(out, "w"), separators=(",", ":"))
# CORE_HIDE=<file with Telegram ids, one per line>: people who asked not to be named on the landing
hide = set(open(os.environ["CORE_HIDE"]).read().split()) if os.environ.get("CORE_HIDE") else set()
core_years = {u: ys for u, ys in core_years.items() if u not in hide}
people = sorted(({"id": alias[u], "name": names[u], "years": ys} for u, ys in core_years.items()),
                key=lambda p: p["name"].casefold())
json.dump(people, open(out_people, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
json.dump({alias[u]: {"tgid": u, "login": logins.get(u, ""), "name": names[u]} for u in core_years},
          open(out_map, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("core people:", len(people), "both years:", sum(len(p["years"]) == 2 for p in people))
print({y: (len(d["nodes"]), len(d["edges"]), sum(n["core"] for n in d["nodes"])) for y, d in data.items()})
