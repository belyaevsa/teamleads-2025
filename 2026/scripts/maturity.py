"""How the community matured, from the texts: every message of 2025 and 2026 labelled by a model.

    OPENROUTER_API_KEY=... python3 -I maturity.py messages.csv OUT_DIR [--limit N] [--model M]

Each message goes with the start of the message it answers – never with its author; links and
@mentions are stripped. Labels (one call per batch of 40 messages, cached by batch content):
  k  kind:  q question · a advice/answer · o opinion · e own experience · r resource · s small talk · n announcement
  d  depth: 0 reaction · 1 claim without reasons · 2 reasoning (causes, trade-offs, conditions)
            · 3 backed by own experience, data, an example or a source
  t  tone:  n neutral · w support/thanks/help · c disagreement on the merits · h harsh · p jab at a person · x rude
  m  1 if the author changes their mind or admits a mistake
Very short messages (under 12 characters) are labelled by rule as small talk.

Writes OUT_DIR/labels.jsonl (message id -> labels; private: the ids lead back to people) and
prints a monthly summary. aggregate_maturity.py turns the labels into site data.
"""
import argparse, concurrent.futures as cf, csv, hashlib, json, os, re, sys, time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from topics import ask, clean  # noqa: E402

from topics import MODEL  # noqa: E402 – DeepSeek only, one place
BATCH = 40
PROMPT = """Ты размечаешь сообщения профессионального чата тимлидов. Для каждого сообщения дан номер, начало сообщения, на которое оно отвечает (если есть), и текст.

Верни только JSON-массив, по объекту на каждое сообщение, в том же порядке:
[{{"i": <номер>, "k": "<вид>", "d": <глубина>, "t": "<тон>", "m": <0 или 1>}}, ...]

k – вид:
  q – вопрос; a – ответ или совет; o – мнение, позиция; e – случай из своей практики («у нас в команде…», «я пробовал…»);
  r – ссылка или материал с короткой подписью; s – болтовня, шутка, реакция, приветствие; n – объявление, организационное.
d – глубина:
  0 – реплика без содержания («да», «плюс», «ахах»); 1 – утверждение без объяснения;
  2 – рассуждение: причины, условия, компромиссы, «зависит от…»; 3 – опора на свой опыт, цифры, пример или источник.
t – тон:
  n – нейтрально; w – поддержка, благодарность, помощь; c – несогласие по существу, спокойно;
  h – резко, раздраженно, но не про человека; p – выпад в адрес собеседника или группы людей; x – грубость, мат.
  Спор об идеях – это c, а не h: тон h или p ставь только когда есть раздражение или переход на личность.
m – 1, если автор меняет мнение или признает ошибку («согласен, я был не прав», «переубедили»), иначе 0.

Сообщения:
{items}"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv"); ap.add_argument("out")
    ap.add_argument("--limit", type=int, default=0, help="label only a random sample of N messages (a test)")
    ap.add_argument("--workers", type=int, default=16)
    ap.add_argument("--seed", type=int, default=0, help="with --limit: shuffle the sample into other batches (a stability check)")
    a = ap.parse_args()
    key = os.environ.get("OPENROUTER_API_KEY") or sys.exit("OPENROUTER_API_KEY is not set")
    cache = os.path.join(a.out, "maturity-cache"); os.makedirs(cache, exist_ok=True)

    rows = [r for r in csv.DictReader(open(a.csv, encoding="utf-8")) if r["created_at"][:4] in ("2025", "2026")]
    text = {r["messageid"]: clean(r["user_message"] or "") for r in rows}
    if a.limit:
        import random
        random.Random(7).shuffle(rows); rows = rows[:a.limit]
        rows = sorted(rows, key=lambda r: r["created_at"]) if not a.seed else random.Random(a.seed).sample(rows, len(rows))
    labels, todo = {}, []
    for r in rows:
        t = text[r["messageid"]]
        if len(t) < 12:
            labels[r["messageid"]] = {"k": "s", "d": 0, "t": "n", "m": 0, "rule": 1}
        else:
            todo.append(r)
    batches = [todo[i:i + BATCH] for i in range(0, len(todo), BATCH)]
    print(f"{len(rows)} messages: {len(labels)} by rule, {len(todo)} to the model in {len(batches)} batches", file=sys.stderr)

    def item(n, r):
        parent = text.get(r["reply_to_messageid"] or "", "")
        p = f"\n   в ответ на: «{parent[:200]}»" if parent else ""
        return f"{n}.{p}\n   текст: «{text[r['messageid']][:1500]}»"

    def run(batch):
        items = "\n".join(item(n, r) for n, r in enumerate(batch, 1))
        h = hashlib.sha256((items + MODEL + PROMPT).encode()).hexdigest()[:20]
        path = os.path.join(cache, h + ".json")
        if os.path.exists(path):
            return batch, json.load(open(path)), 0.0
        for attempt in range(3):
            try:
                res, usage = ask_list(key, PROMPT.format(items=items))
                got = {int(x["i"]): x for x in res if isinstance(x, dict) and "i" in x}
                if len(got) >= len(batch) * 0.9:
                    out = [got.get(n) for n in range(1, len(batch) + 1)]
                    json.dump(out, open(path, "w"))
                    return batch, out, usage.get("cost", 0) or 0
            except Exception as e:  # noqa: BLE001
                last = str(e)
            else:
                last = "short answer"
            time.sleep(2 * (attempt + 1))
        raise RuntimeError(f"batch failed: {last}")

    cost, failed = 0.0, 0
    with cf.ThreadPoolExecutor(a.workers) as ex:
        for k, fut in enumerate(cf.as_completed([ex.submit(run, b) for b in batches]), 1):
            try:
                batch, out, c = fut.result(); cost += c
                for r, lab in zip(batch, out):
                    if lab: labels[r["messageid"]] = {x: lab.get(x) for x in ("k", "d", "t", "m")}
            except Exception as e:  # noqa: BLE001
                failed += 1; print("  ", str(e)[:200], file=sys.stderr)
            if k % 100 == 0: print(f"  {k}/{len(batches)} batches, ${cost:.2f}", file=sys.stderr)

    # a sample is a check: its file carries the model, so a second model can label the same messages
    name = f"labels-sample-{MODEL.split('/')[-1]}-{a.seed}.jsonl" if a.limit else "labels.jsonl"
    with open(os.path.join(a.out, name), "w") as f:
        for r in rows:
            if r["messageid"] in labels:
                f.write(json.dumps({"id": r["messageid"], "at": r["created_at"][:19], **labels[r["messageid"]]}) + "\n")
    print(f"labelled {len(labels)}/{len(rows)}, failed batches {failed}, cost ${cost:.2f} -> {name}", file=sys.stderr)


def ask_list(key, prompt):
    """topics.ask expects a JSON object; the labels come as an array, so wrap the call."""
    res, usage = ask(key, prompt, want="array", model=MODEL)
    return res, usage


if __name__ == "__main__":
    main()
