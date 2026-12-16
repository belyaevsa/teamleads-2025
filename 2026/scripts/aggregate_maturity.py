"""Monthly and yearly maturity numbers for the landing, from the private labels – aggregates only.

    python3 -I aggregate_maturity.py messages.csv OUT_DIR site/data/maturity.json \
        --threads landing-main/data/insight_threads.yaml

Reads OUT_DIR/labels.jsonl (maturity.py) and OUT_DIR/thread-topics.jsonl (thread_topics.py).
Every number is a share or a rate over a month or a year; no message, id or person goes out.
Time is Almaty (UTC+5), like the rest of the site.
"""
import argparse, collections, csv, datetime as dt, json, os, statistics, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from topics import load_threads  # noqa: E402

SHIFT = dt.timedelta(hours=2)
DAY = dt.timedelta(hours=24)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("out"); ap.add_argument("site")
    ap.add_argument("--threads", required=True)
    a = ap.parse_args()
    taxonomy = load_threads(a.threads)

    rows = {}
    for r in csv.DictReader(open(a.csv, encoding="utf-8")):
        if r["created_at"][:4] not in ("2025", "2026"): continue
        rows[r["messageid"]] = {"t": dt.datetime.fromisoformat(r["created_at"][:19]) + SHIFT,
                                "u": r["user_tgid"], "p": r["reply_to_messageid"] or None}
    labels = {x["id"]: x for x in map(json.loads, open(os.path.join(a.out, "labels.jsonl")))}

    first_reply = {}  # message -> time of the first reply by someone else
    for mid, r in rows.items():
        p = rows.get(r["p"])
        if p and p["u"] != r["u"]:
            first_reply[r["p"]] = min(first_reply.get(r["p"], r["t"]), r["t"])
    first_msg = {}
    for mid, r in sorted(rows.items(), key=lambda kv: kv[1]["t"]):
        first_msg.setdefault(r["u"], mid)
    first_ids = set(first_msg.values())

    def stats(ids):
        ids = [i for i in ids if i in labels]
        n = len(ids)
        if not n: return None
        L = [labels[i] for i in ids]
        share = lambda f: round(sum(1 for x in L if f(x)) / n, 4)
        per_k = lambda f: round(1000 * sum(1 for x in L if f(x)) / n, 1)
        qs = [i for i in ids if labels[i]["k"] == "q"]
        answered = [i for i in qs if i in first_reply and first_reply[i] - rows[i]["t"] <= DAY]
        waits = [(first_reply[i] - rows[i]["t"]).total_seconds() / 60 for i in answered]
        newc = [i for i in ids if i in first_ids]
        newc_ok = [i for i in newc if i in first_reply and first_reply[i] - rows[i]["t"] <= DAY]
        askers = {rows[i]["u"] for i in qs}
        helpers = {rows[i]["u"] for i in ids if labels[i]["k"] in ("a", "e")}
        return {
            "messages": n,
            "reasoned": share(lambda x: (x["d"] or 0) >= 2),      # reasoning or backed by experience/data
            "grounded": share(lambda x: x["d"] == 3),              # backed by own experience, data, example
            "experience": share(lambda x: x["k"] == "e"),
            "questions": share(lambda x: x["k"] == "q"),
            "smalltalk": share(lambda x: x["k"] == "s"),
            "answered_24h": round(len(answered) / len(qs), 3) if qs else None,
            "median_wait_min": round(statistics.median(waits)) if waits else None,
            "newcomers": len(newc),
            "newcomers_answered": round(len(newc_ok) / len(newc), 3) if newc else None,
            "helpers": len(helpers), "askers": len(askers),
            "per_1000": {"disagree": per_k(lambda x: x["t"] == "c"), "support": per_k(lambda x: x["t"] == "w"),
                         "harsh": per_k(lambda x: x["t"] == "h"), "jab": per_k(lambda x: x["t"] == "p"),
                         "swear": per_k(lambda x: x["t"] == "x"), "mind_change": per_k(lambda x: x.get("m") == 1)},
        }

    by_month, by_year = collections.defaultdict(list), collections.defaultdict(list)
    for mid, r in rows.items():
        by_month[r["t"].strftime("%Y-%m")].append(mid); by_year[str(r["t"].year)].append(mid)

    # topics: messages in classified threads, by the month the thread started
    tt = [json.loads(l) for l in open(os.path.join(a.out, "thread-topics.jsonl"))]
    topic_months = collections.defaultdict(collections.Counter)
    for x in tt:
        topic_months[x["month"]][x["topic"]] += x["size"]
    topics = []
    for m in sorted(topic_months):
        c = topic_months[m]; tot = sum(c.values())
        topics.append({"month": m, "threads_messages": tot,
                       "shares": {k: round(v / tot, 3) for k, v in c.most_common() if k != "other"}})

    # by year, and the AI topics together (a group of the taxonomy, not a topic of its own)
    AI = {"ai-future-of-dev", "model-quality", "model-economics", "agent-workflow", "ai-code-verification",
          "context-for-agents", "evals-and-research", "learning-with-ai", "ai-trust", "ai-industry", "dev-diary"}
    ty = collections.defaultdict(collections.Counter)
    for x in tt: ty[x["month"][:4]][x["topic"]] += x["size"]
    topics_years = {y: {k: round(v / sum(c.values()), 4) for k, v in c.most_common() if k != "other"} for y, c in ty.items()}
    ai_group = {y: round(sum(v for k, v in t.items() if k in AI), 4) for y, t in topics_years.items()}

    out = {"months": [{"month": m, **stats(by_month[m])} for m in sorted(by_month) if stats(by_month[m])],
           "years": {y: stats(ids) for y, ids in sorted(by_year.items())},
           "topics": topics, "topic_names": taxonomy, "topics_years": topics_years, "ai_group": ai_group, "ai_topics": sorted(AI),
           "coverage": {"labelled": len(labels), "messages": len(rows),
                        "thread_messages": sum(x["size"] for x in tt)}}
    json.dump(out, open(a.site, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for y, s in out["years"].items():
        print(y, json.dumps(s, ensure_ascii=False))


if __name__ == "__main__":
    main()
