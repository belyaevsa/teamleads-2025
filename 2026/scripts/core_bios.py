"""Hover cards for the named core on the landing: one sentence about each person plus facts.

    OPENROUTER_API_KEY=... python3 -I core_bios.py messages.csv private-core-map.json \
        site/data/core_people.json --threads landing-main/data/insight_threads.yaml --cache core-bios-cache

Runs after network_view.py (which writes core_people.json and the private map). Adds to each person:
  bio    – one sentence, third person, present tense (no gendered forms), from their own messages
           of 2025–2026; no life facts, employers or other people's names (checked in code too)
  since  – the month of their first message, «в чате с марта 2025»
  topics – up to two topic titles from the community taxonomy
Answers are cached per person; someone already described keeps the answer (--refresh to redo).
"""
import argparse, collections, concurrent.futures as cf, csv, datetime as dt, hashlib, json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from topics import LIFE_FACTS, MODEL, ask, clean, load_threads, sample  # noqa: E402

PROMPT = """Ниже – сообщения одного участника профессионального чата тимлидов «Тимлид не кодит» за 2025–2026 годы, через «---».
Этот человек – в ядре сообщества, его имя будет на странице итогов года рядом с короткой подписью.

Темы чата (id: название):
{threads}

Ответь только JSON без пояснений:
{{"bio": "<одно предложение>", "topics": ["<id>", "<id>"]}}

Правила для bio:
- одно предложение по-русски, до 120 символов, о том, что человек приносит в разговор: о чем пишет и с какой позиции;
- в третьем лице и в настоящем времени, начиная с глагола: «Пишет…», «Разбирает…», «Спорит…», «Приносит…»; никаких глаголов прошедшего времени и слов с окончаниями рода («писал», «делилась», «готов», «опытная»);
- без имен людей и компаний, без должностей и работодателя, без фактов о жизни: поиск работы, увольнение, переезд, здоровье, деньги, семья;
- уважительно и конкретно, без оценок личности, лести и иронии; только тире «–».
topics – одна или две темы из списка, о которых человек писал больше всего.

Сообщения:
{messages}"""
MONTHS = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября",
          "ноября", "декабря"]
# A safety net for the prompt: the sentence starts with a verb, so a past form there gives the gender away
# («Писал…», «Делилась…»); plus the usual gendered adjectives anywhere.
def gendered(bio):
    first = re.split(r"[\s,]", bio, maxsplit=1)[0].lower()
    return bool(re.search(r"(?:л|ла|ло|лся|лась)$", first)) or bool(
        re.search(r"\b(?:готов|готова|опытн\w+|уверен|уверена|рад|рада)\b", bio, re.I))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("map"); ap.add_argument("people")
    ap.add_argument("--threads", required=True); ap.add_argument("--cache", required=True)
    ap.add_argument("--refresh", action="store_true")
    a = ap.parse_args()
    key = os.environ.get("OPENROUTER_API_KEY") or sys.exit("OPENROUTER_API_KEY is not set")
    threads = load_threads(a.threads)
    tlist = "\n".join(f"{k}: {v}" for k, v in threads.items())
    os.makedirs(a.cache, exist_ok=True)

    alias = json.load(open(a.map, encoding="utf-8"))
    people = json.load(open(a.people, encoding="utf-8"))
    want = {alias[p["id"]]["tgid"] for p in people if p["id"] in alias}
    msgs, first = collections.defaultdict(list), {}
    for r in csv.DictReader(open(a.csv, encoding="utf-8")):
        u = r["user_tgid"]
        if u not in want: continue
        t = dt.datetime.fromisoformat(r["created_at"][:19]) + dt.timedelta(hours=2)
        first[u] = min(first.get(u, t), t)
        if r["user_message"]: msgs[u].append(clean(r["user_message"]))

    def run(u):
        s = sample(msgs[u])
        who = hashlib.sha256(u.encode()).hexdigest()[:16]
        h = hashlib.sha256(("\n".join(s) + MODEL + PROMPT).encode()).hexdigest()[:16]
        path = os.path.join(a.cache, f"{who}-{h}.json")
        if not a.refresh and not os.path.exists(path):
            known = [f for f in os.listdir(a.cache) if f.startswith(who + "-")]
            if known: path = os.path.join(a.cache, max(known, key=lambda f: os.path.getmtime(os.path.join(a.cache, f))))
        if os.path.exists(path):
            return u, json.load(open(path))
        for _ in range(3):
            res, _usage = ask(key, PROMPT.format(threads=tlist, messages="\n---\n".join(s)))
            bio = (res.get("bio") or "").replace("—", "–").replace("ё", "е").replace("Ё", "Е").strip().rstrip(".")
            if 20 <= len(bio) <= 160 and not LIFE_FACTS.search(bio) and not gendered(bio):
                break
        else:
            raise ValueError(f"no usable bio: {res}")
        out = {"bio": bio, "topics": [t for t in res.get("topics") or [] if t in threads][:2], "model": MODEL}
        json.dump(out, open(path, "w"), ensure_ascii=False)
        return u, out

    by_tg = {}
    with cf.ThreadPoolExecutor(6) as ex:
        for fut in cf.as_completed([ex.submit(run, u) for u in want if msgs[u]]):
            try:
                u, out = fut.result(); by_tg[u] = out
            except Exception as e:  # noqa: BLE001
                print("  failed:", str(e)[:200], file=sys.stderr)
    for p in people:
        u = alias.get(p["id"], {}).get("tgid")
        if u in first:
            f = first[u]; p["since"] = f"в чате с {MONTHS[f.month - 1]} {f.year}"
        if u in by_tg:
            p["bio"] = by_tg[u]["bio"]
            p["topics"] = [threads[t] for t in by_tg[u]["topics"]]
    json.dump(people, open(a.people, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    print(f"bios {sum('bio' in p for p in people)}/{len(people)}", file=sys.stderr)


if __name__ == "__main__":
    main()
