"""One topic per discussion thread, 2025–2026, for the monthly topic map on the landing.

    OPENROUTER_API_KEY=... python3 -I thread_topics.py messages.csv OUT_DIR --threads landing-main/data/insight_threads.yaml

A thread is a message that answers nothing, with all the replies under it (the reply tree);
threads of 3+ messages are classified. The model sees the opening message and the first replies,
without authors, links or @mentions. Batches of 8 threads, cached by content.
Writes OUT_DIR/thread-topics.jsonl: root id, month, size, topic id (or "other").
"""
import argparse, collections, concurrent.futures as cf, csv, datetime as dt, hashlib, json, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from topics import ask, clean, load_threads  # noqa: E402

from topics import MODEL  # noqa: E402 – DeepSeek only, one place
BATCH = 8
PROMPT = """Ниже – обсуждения из чата тимлидов: первое сообщение и первые ответы. Для каждого обсуждения выбери одну тему из списка, о которой оно больше всего; если ни одна не подходит – "other".

Темы (id: название):
{threads}

Верни только JSON-массив: [{{"i": <номер>, "topic": "<id>"}}, ...]

Обсуждения:
{items}"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("out"); ap.add_argument("--threads", required=True)
    a = ap.parse_args()
    key = os.environ.get("OPENROUTER_API_KEY") or sys.exit("OPENROUTER_API_KEY is not set")
    taxonomy = load_threads(a.threads)
    tlist = "\n".join(f"{k}: {v}" for k, v in taxonomy.items())
    cache = os.path.join(a.out, "thread-topics-cache"); os.makedirs(cache, exist_ok=True)

    rows = [r for r in csv.DictReader(open(a.csv, encoding="utf-8")) if r["created_at"][:4] in ("2025", "2026")]
    by_id = {r["messageid"]: r for r in rows}
    kids = collections.defaultdict(list)
    for r in rows:
        if r["reply_to_messageid"] in by_id: kids[r["reply_to_messageid"]].append(r)

    def tree(root):  # the root and every reply under it, in time order
        out, stack = [], [root]
        while stack:
            m = stack.pop(); out.append(m); stack.extend(kids[m["messageid"]])
        return sorted(out, key=lambda m: m["created_at"])

    threads = []
    for r in rows:
        if r["reply_to_messageid"] in by_id: continue
        t = tree(r)
        if len(t) >= 3: threads.append(t)
    batches = [threads[i:i + BATCH] for i in range(0, len(threads), BATCH)]
    print(f"{len(threads)} threads of 3+ messages ({sum(map(len, threads))} messages) in {len(batches)} batches", file=sys.stderr)

    def item(n, t):
        head = clean(t[0]["user_message"] or "")[:600]
        replies = "\n".join(f"   – {clean(m['user_message'] or '')[:200]}" for m in t[1:9] if m["user_message"])
        return f"{n}. «{head}»\n{replies}"

    def run(batch):
        items = "\n\n".join(item(n, t) for n, t in enumerate(batch, 1))
        h = hashlib.sha256((items + MODEL + PROMPT + tlist).encode()).hexdigest()[:20]
        path = os.path.join(cache, h + ".json")
        if os.path.exists(path): return batch, json.load(open(path)), 0
        res, usage = ask(key, PROMPT.format(threads=tlist, items=items), want="array", model=MODEL)
        got = {int(x["i"]): x.get("topic") for x in res if isinstance(x, dict) and "i" in x}
        out = [got.get(n) if got.get(n) in taxonomy else "other" for n in range(1, len(batch) + 1)]
        json.dump(out, open(path, "w"))
        return batch, out, usage.get("cost", 0) or 0

    cost, failed, result = 0.0, 0, []
    with cf.ThreadPoolExecutor(int(os.environ.get("WORKERS", "24"))) as ex:
        for fut in cf.as_completed([ex.submit(run, b) for b in batches]):
            try:
                batch, out, c = fut.result(); cost += c
                for t, topic in zip(batch, out):
                    at = dt.datetime.fromisoformat(t[0]["created_at"][:19]) + dt.timedelta(hours=2)
                    result.append({"root": t[0]["messageid"], "month": at.strftime("%Y-%m"), "size": len(t), "topic": topic})
            except Exception as e:  # noqa: BLE001
                failed += 1; print("  ", str(e)[:200], file=sys.stderr)
    with open(os.path.join(a.out, "thread-topics.jsonl"), "w") as f:
        for x in sorted(result, key=lambda x: x["month"]): f.write(json.dumps(x) + "\n")
    print(f"classified {len(result)}/{len(threads)} threads, failed batches {failed}, cost ${cost:.2f}", file=sys.stderr)


if __name__ == "__main__":
    main()
