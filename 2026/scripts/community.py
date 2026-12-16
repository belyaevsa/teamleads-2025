"""Aggregate community numbers for the 2026 landing: no names, no ids, safe to commit.

    python3 -I 2026/scripts/community.py messages.csv 2026/site/data/year.json \
        --insights landing-main/content/insights --threads landing-main/data/insight_threads.yaml
"""
import argparse, collections, csv, datetime as dt, glob, json, re

SHIFT = dt.timedelta(hours=2)  # stored UTC+3 -> Almaty UTC+5
MONTHS = ["Янв", "Фев", "Мар", "Апр", "Май", "Июн", "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"]
PERIODS = {"Апр–май": ("04", "05"), "Июн–июл": ("06", "07"), "Авг–сен": ("08", "09"), "Окт–ноя": ("10", "11")}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("out")
    ap.add_argument("--insights", required=True); ap.add_argument("--threads", required=True)
    a = ap.parse_args()

    rows = []
    for r in csv.DictReader(open(a.csv, encoding="utf-8")):
        t = dt.datetime.fromisoformat(r["created_at"][:19]) + SHIFT
        rows.append((r["messageid"], t, r["user_tgid"], r["reply_to_messageid"]))
    by_id = {m: u for m, _, u, _ in rows}
    first = {}
    for _, t, u, _ in rows:
        first.setdefault(u, t.strftime("%Y-%m"))

    def stats(year):
        ys = [r for r in rows if r[1].year == year]
        return ys, {u for _, _, u, _ in ys}

    y26, a26 = stats(2026)
    y25, a25 = stats(2025)
    months = []
    auth_by = {}
    for i in range(12):
        key = f"2026-{i + 1:02d}"
        ms = [r for r in y26 if r[1].strftime("%Y-%m") == key]
        if not ms:
            continue
        cnt = collections.Counter(u for _, _, u, _ in ms)
        pairs = {frozenset((u, by_id[p])) for _, _, u, p in ms if p in by_id and by_id[p] != u}
        auth_by[key] = set(cnt)
        months.append({
            "key": key, "label": MONTHS[i], "messages": len(ms), "authors": len(cnt),
            "new_authors": sum(1 for u in cnt if first[u] == key), "reply_pairs": len(pairs),
            "top5_share": round(sum(c for _, c in cnt.most_common(5)) / len(ms), 2),
            "days": len({t.date() for _, t, _, _ in ms}),
        })

    per_user = collections.Counter(u for _, _, u, _ in y26)
    active_months = collections.Counter()
    for k, s in auth_by.items():
        for u in s:
            active_months[u] += 1
    new26 = [u for u in a26 if first[u].startswith("2026")]
    weekday = collections.Counter(t.weekday() for _, t, _, _ in y26)
    hours = collections.Counter(t.hour for _, t, _, _ in y26)
    days = collections.Counter(t.date().isoformat() for _, t, _, _ in y26)

    # Topic drift from the weekly insight pages
    names = dict(re.findall(r'^\s+([a-z-]+):\s+"(.+)"', open(a.threads, encoding="utf-8").read(), re.M))
    drift = []  # a list, not a map: Hugo ranges over maps in key order
    for label, mm in PERIODS.items():
        c = collections.Counter()
        for f in glob.glob(f"{a.insights}/week-2026-*.md"):
            text = open(f, encoding="utf-8").read()
            if re.search(r"^date: 2026-(\d\d)", text, re.M).group(1) in mm:
                for th in re.findall(r"threads: \[(.*?)\]", text):
                    c.update(re.findall(r'"([^"]+)"', th))
        total = sum(c.values()) or 1
        drift.append({"period": label, "topics": [{"id": k, "title": names.get(k, k), "share": round(v / total, 3)} for k, v in c.most_common(5)]})

    out = {
        "data_until": max(t for _, t, _, _ in y26).date().isoformat(),
        "totals": {
            "messages": len(y26), "messages_2025": len(y25), "authors": len(a26), "authors_2025": len(a25),
            "new_authors": len(new26), "stayed_from_2025": len(a25 & a26),
            "every_month": sum(1 for v in active_months.values() if v >= len(auth_by)),
            "regulars_4plus_months": sum(1 for v in active_months.values() if v >= 4),
            "newcomers_4plus_months": sum(1 for u in new26 if active_months[u] >= 4),
            "newcomer_message_share": round(sum(per_user[u] for u in new26) / len(y26), 2),
            "one_message": sum(1 for v in per_user.values() if v == 1),
            "one_month": sum(1 for v in active_months.values() if v == 1),
            "friday_share": round(weekday[4] / len(y26), 2),
            "peak_hour": max(hours, key=hours.get),
        },
        "months": months,
        "weekdays": [weekday[i] for i in range(7)],
        "hours": [hours[i] for i in range(24)],
        "top_days": [{"date": d, "messages": n} for d, n in days.most_common(5)],
        "topic_drift": drift,
    }
    json.dump(out, open(a.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    print(json.dumps(out["totals"], ensure_ascii=False))


if __name__ == "__main__":
    main()
