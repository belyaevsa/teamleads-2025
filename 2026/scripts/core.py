"""Core members of the community, 2025 vs 2026, from the reply network (same method both years).

    python core.py messages.csv site/data/core.json private-core-people.json

core.json is aggregate and safe to commit. The people file names members: keep it outside the
repo; it is for asking the people involved whether they want to appear on the landing.
Needs networkx (not in the standard library).
"""
import collections, csv, datetime as dt, json, sys
import networkx as nx

SHIFT = dt.timedelta(hours=2)
src, out_agg, out_people = sys.argv[1:4]
rows = []
for r in csv.DictReader(open(src, encoding="utf-8")):
    t = dt.datetime.fromisoformat(r["created_at"][:19]) + SHIFT
    rows.append((r["messageid"], t, r["user_tgid"], r["user_name"], r["reply_to_messageid"]))
author = {m: u for m, _, u, _, _ in rows}
names = {u: n for _, _, u, n, _ in rows}


def year_stats(year):
    ys = [r for r in rows if r[1].year == year]
    msgs = collections.Counter(u for _, _, u, _, _ in ys)
    sent, recv = collections.Counter(), collections.Counter()
    G = nx.Graph()
    for _, _, u, _, p in ys:
        v = author.get(p)
        if v and v != u:
            sent[u] += 1; recv[v] += 1
            w = G.get_edge_data(u, v, {"weight": 0})["weight"]
            G.add_edge(u, v, weight=w + 1)
    total = sum(sent.values())
    inter = collections.Counter()  # interactions touching each person
    for u, v, d in G.edges(data=True):
        inter[u] += d["weight"]; inter[v] += d["weight"]
    top = [u for u, _ in inter.most_common()]
    def share(n):  # share of all reply interactions with at least one of the top n in it
        s = set(top[:n])
        return sum(d["weight"] for u, v, d in G.edges(data=True) if u in s or v in s) / total
    cores = nx.core_number(G)
    kmax = max(cores.values())
    btw = nx.betweenness_centrality(G, k=None, normalized=True)
    deg = dict(G.degree())
    # 50% rule: the smallest group whose interactions cover half of all
    n50 = next(n for n in range(1, len(top) + 1) if share(n) >= 0.5)
    people = []
    for u in top[:15]:
        ratio = recv[u] / max(sent[u], 1)
        role = ("Хаб" if deg[u] == max(deg.values()) else
                "Коннектор" if btw[u] >= sorted(btw.values())[-3] else
                "Влиятель" if ratio >= 1.15 else
                "Усилитель" if ratio <= 0.85 else "Собеседник")
        people.append({"name": names[u], "messages": msgs[u], "replies_sent": sent[u], "replies_received": recv[u],
                       "partners": deg[u], "betweenness": round(btw[u], 3), "kcore": cores[u], "role": role})
    return {
        "messages": len(ys), "authors": len(msgs), "reply_interactions": total, "network_people": G.number_of_nodes(),
        "network_pairs": G.number_of_edges(),
        "top4_share": round(share(4), 3), "top10_share": round(share(10), 3),
        "half_of_interactions_people": n50,
        "kcore_max": kmax, "kcore_size": sum(1 for c in cores.values() if c == kmax),
        "kcore5_size": sum(1 for c in cores.values() if c >= 5),
        "density": round(nx.density(G), 3),
        "avg_partners": round(sum(deg.values()) / len(deg), 1),
    }, people, set(top[:4]), {u for u, c in cores.items() if c == kmax}

s25, p25, top4_25, k25 = year_stats(2025)
s26, p26, top4_26, k26 = year_stats(2026)

# Monthly core: people with 20+ messages in the month, and how many of them were core the month before
monthly, prev = [], set()
for m in range(1, 13):
    key = f"2026-{m:02d}"
    c = collections.Counter(u for _, t, u, _, _ in rows if t.strftime("%Y-%m") == key)
    if not c: continue
    core = {u for u, n in c.items() if n >= 20}
    monthly.append({"key": key, "core": len(core), "kept": len(core & prev), "new": len(core - prev)})
    prev = core

agg = {"2025": s25, "2026": s26, "monthly_core": monthly,
       "top4_kept_from_2025": len(top4_25 & top4_26),
       "kcore_kept_from_2025": len(k25 & k26), "kcore_2025_size": len(k25),
       "roles_2026": dict(collections.Counter(p["role"] for p in p26))}
json.dump(agg, open(out_agg, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
json.dump({"2025": p25, "2026": p26}, open(out_people, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(json.dumps({k: agg[k] for k in agg if k != "monthly_core"}, ensure_ascii=False, indent=1))
print("monthly core:", [(x["key"][5:], x["core"], x["kept"]) for x in monthly])
