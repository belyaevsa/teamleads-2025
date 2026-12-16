"""Per-user recap payloads for «Итоги 2026».

Input: a CSV export of the community chat (see 2026/plan/year-in-review-2026.md), columns
messageid, created_at, user_tgid, user_login, user_name, reply_to_messageid, user_message.
created_at is stored in UTC+3; Almaty is UTC+5, so every time is shifted by +2 hours.

Output: one JSON object keyed by user_tgid. Keep it out of the repo: it holds member data.

    python3 -I 2026/scripts/recaps.py messages.csv recaps.json [--insights landing-main/content/insights]
"""
import argparse, collections, csv, datetime as dt, glob, json, re, statistics

YEAR = "2026"
SHIFT = dt.timedelta(hours=2)  # stored UTC+3 -> Almaty UTC+5
MONTHS_RU = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля",
             "августа", "сентября", "октября", "ноября", "декабря"]
WEEKDAYS_RU = ["понедельник", "вторник", "среду", "четверг", "пятницу", "субботу", "воскресенье"]


def load(path):
    rows = []
    for r in csv.DictReader(open(path, encoding="utf-8")):
        t = dt.datetime.fromisoformat(r["created_at"][:19]) + SHIFT
        rows.append({"id": r["messageid"], "t": t, "u": r["user_tgid"], "name": r["user_name"],
                     "reply": r["reply_to_messageid"] or None, "text": r["user_message"] or ""})
    return rows


def first_name(full):
    return (full or "").split()[0] if full else ""


def longest_streak(days):
    best = cur = 0
    prev = None
    for d in sorted(days):
        cur = cur + 1 if prev and (d - prev).days == 1 else 1
        best, prev = max(best, cur), d
    return best


def rhythm(hours, weekdays):
    h = max(range(24), key=lambda x: hours[x])
    wd = max(range(7), key=lambda x: weekdays[x])
    total = sum(hours.values())
    night = sum(hours[x] for x in (22, 23, 0, 1, 2, 3, 4, 5)) / total
    morning = sum(hours[x] for x in (6, 7, 8, 9)) / total
    weekend = (weekdays[5] + weekdays[6]) / total
    if night >= 0.25:
        label = "пишешь после полуночи"
    elif morning >= 0.25:
        label = "начинаешь день с чата"
    elif weekend >= 0.25:
        label = "пишешь в выходные"
    elif wd == 4:
        label = "споришь по пятницам"
    else:
        label = "держишь рабочий ритм"
    return {"peak_hour": h, "peak_weekday": WEEKDAYS_RU[wd], "label": label,
            "hours": [hours[x] for x in range(24)], "weekdays": [weekdays[x] for x in range(7)]}


def insight_refs(folder):
    """messageId -> list of (week date, topic title) from the weekly insight pages."""
    refs = collections.defaultdict(list)
    if not folder:
        return refs
    for f in sorted(glob.glob(f"{folder}/week-*.md")):
        text = open(f, encoding="utf-8").read()
        date = re.search(r"^date: (\S+)", text, re.M).group(1)
        for title, mid in re.findall(r'- title: "(.*?)"\n\s+messageId: (\d+)', text):
            refs[mid].append({"week": date, "title": title})
    return refs


def percentile(values, v):
    return sum(1 for x in values if x <= v) / len(values)


def build(rows, refs):
    by_id = {r["id"]: r for r in rows}
    first_seen = {}
    for r in rows:
        first_seen.setdefault(r["u"], r["t"])
    year = [r for r in rows if r["t"].strftime("%Y") == YEAR]
    prev_year = collections.Counter(r["u"] for r in rows if r["t"].year == int(YEAR) - 1)
    names = {}
    for r in year:
        names[r["u"]] = r["name"]

    msgs = collections.defaultdict(list)
    for r in year:
        msgs[r["u"]].append(r)

    replies_to = collections.Counter()           # message id -> direct replies from others
    partners = collections.defaultdict(collections.Counter)
    for r in year:
        p = by_id.get(r["reply"])
        if p and p["u"] != r["u"]:
            replies_to[p["id"]] += 1
            partners[r["u"]][p["u"]] += 1
            partners[p["u"]][r["u"]] += 1

    # Thread size: every message below this one in its reply tree, by anyone else.
    # Telegram discussions are reply chains, so direct replies undercount them.
    tree = collections.Counter()
    for r in sorted(year, key=lambda r: r["t"], reverse=True):
        p = by_id.get(r["reply"])
        if p:
            tree[p["id"]] += 1 + tree[r["id"]]

    counts = {u: len(m) for u, m in msgs.items()}
    all_counts = list(counts.values())
    all_months = sorted({r["t"].strftime("%Y-%m") for r in rows})
    n_partners = {u: len(partners[u]) for u in msgs}

    out = {}
    for u, ms in msgs.items():
        days = {m["t"].date() for m in ms}
        months = {m["t"].strftime("%Y-%m") for m in ms}
        hours = collections.Counter(m["t"].hour for m in ms)
        weekdays = collections.Counter(m["t"].weekday() for m in ms)
        lengths = [len(m["text"]) for m in ms]
        links = sum(1 for m in ms if "http" in m["text"])
        questions = [m for m in ms if m["text"].strip().endswith("?")]
        sparked = sum(1 for m in questions if replies_to[m["id"]] >= 3)
        answered = sum(1 for m in ms if m["reply"] and replies_to[m["id"]] >= 1)
        top = max(ms, key=lambda m: (tree[m["id"]], len(m["text"])))
        people = [{"name": first_name(names.get(p, "")), "user_tgid": p, "exchanges": c}
                  for p, c in partners[u].most_common(3)]
        mentions = [dict(ref, message_id=m["id"]) for m in ms for ref in refs.get(m["id"], [])]
        active_all = len({r["t"].strftime("%Y-%m") for r in rows if r["u"] == u})

        n = len(ms)
        pct = percentile(all_counts, n)
        # Regulars (20+ messages) get a role; light voices get a card about their
        # one moment, never about how little they wrote.
        if n >= 20:
            traits = {
                "Ветеран": active_all >= len(all_months) - 4,
                "Хаб": percentile(list(n_partners.values()), n_partners[u]) >= 0.9 and n >= 50,
                "Спрашивающий": sparked >= 5,
                "Библиотекарь": links >= 10 and links / n >= 0.15,
                "Мудрец": statistics.mean(lengths) >= 180,
                "Эксперт": answered >= 20 and answered / n >= 0.15,
                "Новичок года": first_seen[u].strftime("%Y") == YEAR and len(months) >= 3,
            }
            archetype = next((k for k, v in traits.items() if v), "Собеседник")
        elif tree[top["id"]] >= 5:
            archetype = "Точный выстрел"      # few messages, one started a real thread
        elif first_seen[u].strftime("%Y") == YEAR:
            archetype = "Новый голос"
        else:
            archetype = "Тихий голос"

        out[u] = {
            "name": names[u],
            "first_name": first_name(names[u]),
            "member_since": f"{MONTHS_RU[first_seen[u].month - 1]} {first_seen[u].year}",
            "voice": {
                "messages": n,
                "active_days": len(days),
                "active_months": len(months),
                "longest_streak_days": longest_streak(days),
                "bracket": ("топ-5%" if pct >= 0.95 else "топ-10%" if pct >= 0.9 else
                            "топ-25%" if pct >= 0.75 else "топ-50%" if pct >= 0.5 else None),
                "light": n < 10,
            },
            "rhythm": rhythm(hours, weekdays) if n >= 20 else None,
            "people": people,
            "top_thread": {"message_id": top["id"], "replies": replies_to[top["id"]], "thread_size": tree[top["id"]],
                           "date": top["t"].date().isoformat(), "excerpt": top["text"][:200]},
            "trace": {"insight_mentions": mentions},
            "archetype": archetype,
            "vs_last_year": {"messages_2025": prev_year.get(u, 0)},
            "topics": None,  # filled by the LLM pass
        }
    community = {"messages": len(year), "authors": len(msgs),
                 "new_authors": sum(1 for u in msgs if first_seen[u].strftime("%Y") == YEAR),
                 "data_until": max(r["t"] for r in year).date().isoformat()}
    return {"community": community, "users": out}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv")
    ap.add_argument("out")
    ap.add_argument("--insights", default=None)
    a = ap.parse_args()
    data = build(load(a.csv), insight_refs(a.insights))
    json.dump(data, open(a.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)
    arche = collections.Counter(u["archetype"] for u in data["users"].values())
    print(data["community"])
    print("archetypes:", arche.most_common())


if __name__ == "__main__":
    main()
