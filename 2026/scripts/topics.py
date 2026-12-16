"""LLM topic pass for «Итоги 2026»: each author's top 3 topics and one line about them.

Sends ONLY the author's own 2026 messages to OpenRouter: no names, ids or @logins,
URLs stripped. Results are cached per author in --cache, so reruns only pay for new people.

    OPENROUTER_API_KEY=... python3 -I 2026/scripts/topics.py messages.csv recaps.json \
        --threads landing-main/data/insight_threads.yaml --cache topics-cache [--limit 20]

Merges the results into recaps.json (users[*].topics) in place.
"""
import argparse, datetime as dt, concurrent.futures as cf, csv, hashlib, json, os, re, sys, time, urllib.request

MODEL = "deepseek/deepseek-v4.1-flash-1214"  # DeepSeek only (decided 16 Dec)
MAX_CHARS = 60_000          # ~20k tokens of one person's messages
MIN_MESSAGES, MIN_CHARS = 3, 150

PROMPT = """Ниже – сообщения одного участника профессионального чата тимлидов «Тимлид не кодит» за 2026 год, в хронологическом порядке, через «---».

Определи три темы, о которых этот человек писал больше и содержательнее всего, строго из списка (id: название):
{threads}

Ответь только JSON без пояснений:
{{"top": [{{"id": "<id>", "share": <доля среди трех, сумма 1.0>}}, ...3 штуки], "line": "<одна фраза>", "quotes": ["<цитата>", "<цитата>"]}}

Правила для line:
- обращение на «ты», по-русски, до 140 символов, тепло и конкретно, без лести;
- о чем человек говорил и с какой позиции, своими словами для этого человека; не копируй примеры ниже и не начинай с «Твоя территория» или «Твоя тема»;
- без указания рода: никаких глаголов прошедшего времени и прилагательных с окончаниями рода («спорил», «делилась», «готов»); пиши в настоящем времени («ты споришь», «ты приносишь») или через существительные;
- только темы и позиция в спорах; никаких фактов о жизни человека: поиск работы или заказов, фриланс, увольнение, переезд, работодатель, здоровье, деньги, семья;
- никаких имен других людей и компаний;
- никаких оценок личности и иронии; только тире «–», не «—».
Правила для quotes – две цитаты из сообщений этого человека, по которым его узнают в чате:
- дословно, символ в символ, как в сообщении: можно взять одно сообщение целиком или законченное предложение из него, ничего не сокращая внутри;
- от 40 до 160 символов; мысль понятна без контекста; про работу, команды, управление, технологии;
- это мнение или вывод из опыта, например про то, как вести людей, принимать решения, работать с ИИ; не организационные реплики (где встретиться, кто придет, приветствия, «спасибо»), не шутки без мысли;
- начинается с начала предложения;
- без имен людей и компаний, без ссылок, без мата и грубых слов («тупой», «бред» и т.п.), без фактов о жизни (поиск работы, увольнение, переезд, здоровье, деньги, семья);
- не о своей компании и ее делах («мы в компании делаем…», «у нас в банке…»), без жалоб на коллег и работодателя: цитату увидят чужие люди;
- две разные мысли; если подходящей нет – верни меньше или пустой список.
Если сообщений слишком мало для трех тем, верни одну или две.

Сообщения:
{messages}"""


def load_threads(path):
    threads = {}
    for line in open(path, encoding="utf-8"):
        m = re.match(r'\s+([a-z-]+):\s+"(.+)"', line)
        if m:
            threads[m.group(1)] = m.group(2)
    return threads


def clean(text):
    text = re.sub(r"https?://\S+", "[ссылка]", text)
    return re.sub(r"@\w+", "@…", text).strip()


def sample(msgs):
    msgs = [m for m in msgs if len(m) >= 20] or msgs
    if sum(len(m) for m in msgs) <= MAX_CHARS:
        return msgs
    # Even spread over the year: take every k-th message, longer ones first within a step.
    k = sum(len(m) for m in msgs) / MAX_CHARS
    out, budget, i = [], MAX_CHARS, 0.0
    while int(i) < len(msgs) and budget > 0:
        window = msgs[int(i):int(i + k) or int(i) + 1]
        best = max(window, key=len)[:2000]
        out.append(best)
        budget -= len(best)
        i += k
    return out


def ask(key, prompt, want="object", model=None):
    body = json.dumps({"model": model or MODEL, "temperature": 0.2, "max_tokens": 8000, "reasoning": {"effort": "low"},
                       "messages": [{"role": "user", "content": prompt}]}).encode()
    req = urllib.request.Request("https://openrouter.ai/api/v1/chat/completions", data=body,
                                 headers={"Authorization": f"Bearer {key}", "Content-Type": "application/json",
                                          "X-Title": "teamleads recap"})
    for attempt in range(4):
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                data = json.load(r)
            choice = data["choices"][0]
            text = choice["message"].get("content")
            if not text:
                raise ValueError(f"empty content, finish_reason={choice.get('finish_reason')}")
            pattern = r"\[.*\]" if want == "array" else r"\{.*\}"
            return json.loads(re.search(pattern, text, re.S).group(0)), data.get("usage", {})
        except Exception as e:  # noqa: BLE001 – retry anything, report the last one
            err = e
            time.sleep(2 ** attempt)
    raise RuntimeError(f"OpenRouter failed: {err}")


# Life facts the line must not carry, checked in code as well as asked in the prompt.
LIFE_FACTS = re.compile(r"за границ|за предел|за рубеж|переезд|релокац|уволь|увольн|ищешь работу|поиск работы|"
                        r"ваканси|заказ|фриланс|зарплат[уеы] (?:у|в) тебя|здоровь|семь[яеи]", re.I)
BAD_QUOTE = re.compile(r"\[ссылка\]|@…|https?://", re.I)


def norm(s):
    return " ".join(s.replace("ё", "е").replace("Ё", "Е").split())


def pick_quotes(res, originals):
    """Keep only quotes that are verbatim in one of the person's messages; attach that message's date."""
    out = []
    for q in res.get("quotes") or []:
        q = norm(str(q)).strip("«»\"' ")
        if not 40 <= len(q) <= 180 or BAD_QUOTE.search(q):
            continue
        src = next((m for m in originals if q in norm(m["text"])), None)
        if src and all(o["text"] != q for o in out):
            out.append({"text": q.replace("—", "–"), "date": src["date"]})
    return out[:2]


def validate(res, threads):
    top = [t for t in res.get("top", []) if t.get("id") in threads][:3]
    line = (res.get("line") or "").replace("—", "–").replace("ё", "е").replace("Ё", "Е").strip().rstrip(".")
    if not top or not line or len(line) > 200:
        raise ValueError(f"bad answer: {res}")
    total = sum(float(t.get("share", 0)) for t in top) or 1
    return {"top": [{"id": t["id"], "title": threads[t["id"]], "share": round(float(t.get("share", 0)) / total, 2)}
                    for t in top], "line": line, "model": MODEL}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("recaps")
    ap.add_argument("--threads", required=True); ap.add_argument("--cache", required=True)
    ap.add_argument("--refresh", action="store_true", help="ask again for people whose messages changed")
    ap.add_argument("--hide", help="quotes never to show, one per line (kept outside the repo)")
    ap.add_argument("--prune", action="store_true", help="delete cached answers for older messages, prompts or models")
    ap.add_argument("--limit", type=int, default=0); ap.add_argument("--workers", type=int, default=6)
    a = ap.parse_args()
    key = os.environ["OPENROUTER_API_KEY"]
    threads = load_threads(a.threads)
    tlist = "\n".join(f"{k}: {v}" for k, v in threads.items())
    os.makedirs(a.cache, exist_ok=True)

    by_user, originals = {}, {}
    for r in csv.DictReader(open(a.csv, encoding="utf-8")):
        if r["created_at"].startswith("2026") and r["user_message"]:
            by_user.setdefault(r["user_tgid"], []).append(clean(r["user_message"]))
            originals.setdefault(r["user_tgid"], []).append(
                {"text": clean(r["user_message"]), "date": (dt.datetime.fromisoformat(r["created_at"][:19]) + dt.timedelta(hours=2)).date().isoformat()})
    recaps = json.load(open(a.recaps, encoding="utf-8"))
    todo = [u for u in recaps["users"]
            if len(by_user.get(u, [])) >= MIN_MESSAGES and sum(map(len, by_user.get(u, []))) >= MIN_CHARS]
    todo.sort(key=lambda u: -len(by_user[u]))
    if a.limit:  # a spread sample: heavy, middle and light authors
        step = max(1, len(todo) // a.limit)
        todo = todo[::step][:a.limit]

    def run(u):
        msgs = sample(by_user[u])
        h = hashlib.sha256(("\n".join(msgs) + MODEL + PROMPT).encode()).hexdigest()[:16]
        who = hashlib.sha256(u.encode()).hexdigest()[:16]
        path = os.path.join(a.cache, f"{who}-{h}.json")
        if not a.refresh and not os.path.exists(path):
            # Someone we already know keeps their answer even after new messages (decided 16 Dec):
            # the newest answer of the current model wins, and only new people cost a call.
            known = sorted((f for f in os.listdir(a.cache) if f.startswith(who + "-")),
                           key=lambda f: os.path.getmtime(os.path.join(a.cache, f)), reverse=True)
            for f in known:
                c = json.load(open(os.path.join(a.cache, f)))
                if c.get("model") == MODEL and "quotes" in c:
                    path = os.path.join(a.cache, f); break
        current.add(os.path.basename(path))
        if os.path.exists(path):
            cached = json.load(open(path))
            if cached.get("empty") or not LIFE_FACTS.search(cached["line"]):
                return u, cached, {}
        for attempt in range(3):  # a line about someone's life is asked again, not published
            res, usage = ask(key, PROMPT.format(threads=tlist, messages="\n---\n".join(msgs)))
            if not [t for t in res.get("top") or [] if t.get("id") in threads]:
                # Nothing on the list: no topics card for this person, and that is an answer, not an error.
                out = {"empty": True, "model": MODEL, "quotes": []}
                json.dump(out, open(path, "w"), ensure_ascii=False)
                return u, out, usage
            out = validate(res, threads)
            if not LIFE_FACTS.search(out["line"]): break
        else:
            raise ValueError("line keeps naming life facts")
        out["quotes"] = pick_quotes(res, originals[u])
        json.dump(out, open(path, "w"), ensure_ascii=False)
        return u, out, usage

    done, cost, failed, n_quotes, current = 0, 0.0, [], 0, set()
    hidden = {norm(l) for l in open(a.hide, encoding="utf-8") if l.strip() and not l.startswith("#")} if a.hide and os.path.exists(a.hide) else set()
    with cf.ThreadPoolExecutor(a.workers) as ex:
        for fut in cf.as_completed([ex.submit(run, u) for u in todo]):
            try:
                u, out, usage = fut.result()
            except Exception as e:  # noqa: BLE001
                failed.append(str(e)[:200]); continue
            quotes = [q for q in out.pop("quotes", []) if norm(q["text"]) not in hidden]
            recaps["users"][u]["topics"] = None if out.get("empty") else out
            # One quote on the voice card, one on the topics card: both are the person's own words.
            voice = recaps["users"][u].get("voice") or {}
            voice.pop("said", None)  # a rerun with fewer quotes must not keep an old one
            if quotes and recaps["users"][u].get("voice"): voice["said"] = quotes[0]
            if len(quotes) > 1: out["said"] = quotes[1]
            n_quotes += len(quotes)
            cost += usage.get("cost", 0) or 0
            done += 1
    json.dump(recaps, open(a.recaps, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    if a.prune and not failed and not a.limit:  # only after a complete run, or a live answer could go
        old = [f for f in os.listdir(a.cache) if f.endswith(".json") and f not in current]
        for f in old: os.remove(os.path.join(a.cache, f))
        print(f"pruned {len(old)} outdated cached answers", file=sys.stderr)
    print(f"done {done}/{len(todo)}, cost ${cost:.2f} (cached answers are free), failed {len(failed)}, "
          f"verbatim quotes {n_quotes}", file=sys.stderr)
    for f in failed[:5]:
        print("  ", f, file=sys.stderr)


if __name__ == "__main__":
    main()
