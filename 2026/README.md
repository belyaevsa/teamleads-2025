# Итоги 2026 – 2026.teamleads.kz

The community's year in review plus personal recaps ("Твой 2026") opened through Padavan.
Design and decisions: [plan/year-in-review-2026.md](plan/year-in-review-2026.md).

```
2026/
├── plan/                 design, decisions, schedule
├── scripts/
│   ├── run.sh            full recompute: export → stats → topics → community numbers
│   ├── recaps.py         per-user stats, archetypes, people, threads (member data – never commit output)
│   ├── topics.py         LLM pass: top 3 topics + one line per author (OpenRouter, cached)
│   ├── community.py      aggregate numbers for the landing → site/data/year.json (safe to commit)
│   ├── upload.sh         PUT recaps.json to /api/admin/recaps/2026
│   ├── core.py           core members, 2025 vs 2026 → site/data/core.json (+ a private named list)
│   ├── network_view.py   reply network for the landing → site/static/data/network.json (anonymous)
│   │                     + site/data/core_people.json (names of the dense core, both years)
│   ├── maturity.py       every message of 2025–2026 labelled by DeepSeek (kind, depth, tone) → $OUT/labels.jsonl (private)
│   ├── thread_topics.py  one topic per discussion thread → $OUT/thread-topics.jsonl (private)
│   ├── aggregate_maturity.py  monthly/yearly shares only → site/data/maturity.json («Как мы взрослели»)
│   ├── core_avatars.py   core avatars → site/static/img/core/ (Telegram photo, else 2025 avatar, else initials)
│   ├── images/           imagegen prompts (generate.sh) and install + preview cards (install.py)
│   └── dev/devserver.py  local preview with a fake recap API
├── site/                 Hugo, no npm: story page, /me/ (Mini App), /r/ (shared cards)
│   ├── data/             year.json (generated), story.yaml (copy), archetypes.yaml
│   ├── static/img/       scenes, archetype emblems, og cards – made with imagegen, style "teamleads2026"
│   └── infra/            nginx config for the subdomain
└── events-reports/
```

## Recompute and publish

Everything runs on this machine: the export (read-only psql), the recaps and the upload. Member data
never goes through GitHub; only the aggregate site data is committed.

```bash
OUT=~/recap-2026 PY=<venv>/bin/python 2026/scripts/run.sh   # export + all steps; known people reuse cached answers
OUT=~/recap-2026 2026/scripts/upload.sh                      # shows counts, asks, uploads (key from backend/backend.env)
git add 2026/site/data 2026/site/static && git commit        # landing numbers; a push to master deploys the site
```

To drop a quote, put it as a line in `$OUT/quotes-hide.txt` (copied from `quotes-review.md`), rerun step 3 of
run.sh (or the whole script) and upload again: it stays out on every later recompute.

Re-uploading keeps each member's share link and public cards, skips anyone who sent
`/itogi off`, and drops people no longer in the file. Purge at the end of January:
`curl -X DELETE -H "X-Api-Key: …" https://2026.teamleads.kz/api/admin/recaps/2026`.

## Preview locally

```bash
cd 2026/site && hugo --minify
python3 -I ../scripts/dev/devserver.py public ~/recap-2026/recaps.json 8426 --tokens ~/recap-2026/tokens.tsv
# tokens.tsv: one random login token per person (no Telegram ids in URLs, same as production)
open "http://127.0.0.1:8426/me/#t=<token>"            # the story
open "http://127.0.0.1:8426/me/#t=<token>&at=3"       # start at card 3
open "http://127.0.0.1:8426/me/#t=<token>&grid"       # the "all cards" grid
open "http://127.0.0.1:8426/me/#t=<token>&end"        # the end screen
open "http://127.0.0.1:8426/me/#t=<token>&png=topics" # that card's story PNG
```

Screenshots with headless Edge: leave out `--disable-gpu`, or animation frames don't run and
slides are captured mid-fade.

## Rules the data follows

- Time is Almaty (UTC+5): the chats DB stores UTC+3, scripts add 2 hours.
- Bots and anonymous questions are not counted; anonymous questions are never linked to anyone.
- Cards never shame small numbers: under 10 messages there is no "voice" card, under 20 no rhythm or
  role; light voices get «Точный выстрел», «Новый голос» or «Тихий голос».
- The "people" card names other members, so it is shown on /me only and cannot be made public
  (enforced in the backend, not only in the page).
- Texts about a person never use gendered forms (no past tense: «ты споришь», not «ты спорил»).
- Quotes on the voice and topics cards are the person's own words, verbatim (checked in code, not
  trusted to the model), without links, names, mentions or life facts. They travel with a card only
  when its owner shares it.
- The landing names only the dense core (max k-core of each year), sorted by name, without counts.
  To leave someone out, list their Telegram id in a file outside the repo and rerun with
  CORE_HIDE=<that file>; their dot stays on the map, without a name.

## One-time setup before launch

1. DNS A record `2026.teamleads.kz` → 77.243.80.137 (ps-enter). The nginx config lives in edu-platform,
   `infra/nginx/2026.teamleads.kz.conf` (synced by `infra/ansible/nginx-sync.yml`); its header lists the
   first-time steps: `certbot certonly --nginx`, the `/opt/2026.teamleads.kz` folder for the runner, the sync.
2. Backend env: `RECAP_SITE_URL=https://2026.teamleads.kz`; deploy the backend (migration `Recaps` applies on start).
3. BotFather: set the Mini App domain for @temlead_helper_bot to 2026.teamleads.kz.
4. Recompute, upload, test with five members, then announce.
