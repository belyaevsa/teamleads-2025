# Итоги 2026 – design

Year-in-review landing (2026.teamleads.kz) plus personal recaps ("Твой 2026") opened through Padavan.

Data: `chats.messages`, chat `-1002424547330`, humans only, exported 15 Dec 2026 (December is half a month). Topics: the `threads` field of the 31 weekly insight pages (Apr–Nov).

## 1. How the community evolved

| | 2025 | 2026 (to 15 Dec) |
|---|---|---|
| Messages | 28,189 | 44,214 (+57%) |
| People who wrote | 141 | 200 (+42%) |
| New voices | 141 | 134 |
| 2025 voices still writing | – | 66 of 141 (47%) |
| People ever in a monthly top-5 | 10 | 14 |

Monthly (messages / authors / distinct reply pairs / top-5 share of messages):

| Month | Msgs | Authors | Pairs | Top-5 |
|---|---|---|---|---|
| Jan | 3,679 | 39 | 115 | 77% |
| Feb | 4,187 | 38 | 113 | 70% |
| Mar | 3,751 | 52 | 135 | 76% |
| Apr | 4,343 | 55 | 214 | 63% |
| May | 6,385 | 54 | 223 | 60% |
| Jun | 4,108 | 52 | 203 | 56% |
| Jul | 4,516 | 52 | 152 | 72% |
| Aug | 3,864 | 52 | 141 | 74% |
| Sep | 1,833 | 43 | 100 | 69% |
| Oct | 3,097 | 50 | 126 | 76% |
| Nov | 2,526 | 49 | 107 | 73% |
| Dec* | 1,925 | 42 | 91 | 78% |

### The year in four acts

1. **Winter (Jan–Feb) – carrying the December momentum.** 3.7–4.2k messages a month after the record December 2025, but by the same ~38 people; the top 5 write three quarters of everything.
2. **Spring (Mar–Jun) – opening up.** The weekly meetups start on 5 March, the site gets weekly insights and articles in May. The circle widens to 52–55 voices a month (it stays there for the rest of the year), reply pairs nearly double (115 → 223), and the top-5 share falls to 56% – the most distributed conversation the chat has had. May sets the all-time record: 6,385 messages; 12–13 May (salaries, "full full stack", GitHub migration) are the two busiest days of the year.
3. **Summer (Jul–Aug) – building infrastructure.** Backend, Padavan, anonymous questions, paste, the shell and the tamagotchi. Volume holds at ~4–4.5k, but the conversation re-concentrates (top 5 back to 72–74%) and reply pairs fall. The last weekly meetup is on 22 July.
4. **Autumn (Sep–Dec) – depth instead of volume.** September is the quietest month since August 2025 (1,833), with longer messages (avg 117 chars, the year's high) on AI-in-SDLC economics. October–November recover to 2.5–3k; topics move to grades, careers, architecture. Meetups return on 5 November.

### Topic drift (share of insight threads)

- **Apr–May:** AI industry, models and limits, KZ market, careers – AI as news.
- **Jun–Jul:** people management, hiring, juniors, product.
- **Aug–Sep:** product, community, verifying AI code, agent workflows – AI as craft.
- **Oct–Nov:** people management (9%), architecture, growth, grades, careers – the human questions come back.

Headline: **AI went from news to a working tool, and the chat came back to people.**

### Health signals (for the honest page, and for 2027 planning)

- **Newcomers don't stick.** 134 new voices, but only 23 were active in 4+ months, and newcomers wrote 11% of 2026 messages. Since June, almost no new author is still writing three months later.
- **A long tail.** 67 people wrote exactly one message; 109 were active in only one month. 9 people wrote in every month.
- **The core widened, then narrowed.** Spring showed the chat can run with 60% top-5 share; by December one person writes 37% of messages (the highest since January 2025).
- **Meetups correlate with the healthy months.** The weekly series (Mar–Jul) matches the widest circle and densest reply network; the pause (Aug–Oct) matches the dip. Correlation, not proof – summer and the September holidays overlap.
- **Rhythm:** a working-hours chat. Friday is the busiest day (22% of messages), weekends are quiet.

## 2. Landing structure

The 2025 site was an analytics report (sentiment, network, topics across many pages). For 2026: one long story page, the community as the protagonist, the personal recap as the reason to come back and share.

1. **Hero.** "2026: год, когда чат стал сообществом." Three numbers: 44 тыс. сообщений · 200 голосов · 18 встреч. CTA: «Получить свой итог» (opens Padavan).
2. **The year in four acts** (the chart above, with marks: first meetup, Padavan, last summer meetup, return). One screen per act: what happened, a quote, the top thread, a link to the insight or article.
3. **How the conversation changed.** Topic river Apr → Nov; "AI from news to craft, people come back."
4. **Who we are.** The onion: 9 people every month, ~45 regulars, 134 new voices, 66 who stayed from 2025. No leaderboard of names beyond people who agree to appear (opt-in heroes, like 2025's profiles).
5. **What we built together.** 18 meetups, 16 articles, 31 weekly insight issues, Padavan features (anon questions, paste, voice paste, search, dilemmas, weekly question), the shell and the games. Counts for the bot come from the backend DB.
6. **Best of the year.** Top 10 threads, quotes of the year, the dilemma results, the question of the year (community vote via Padavan in late December).
7. **Honest numbers.** Newcomer retention, concentration, the autumn dip – and what we'll do about it. This is the page that builds trust; most community recaps skip it.
8. **2027.** Plans that follow from page 7 (newcomer onboarding, meetups all year, rotating hosts) and a CTA.

## 3. Personal recap ("Твой 2026")

### Flow

1. The user sends `/itogi` to Padavan in a private chat (also a button in the chat on launch day).
2. The bot answers with a **Telegram Mini App** button. The page validates `initData` (signed by Telegram with the bot token) on the backend – no token in URLs, no login. Fallback for desktop: a signed, expiring link (HMAC over `user_tgid` + year + expiry).
3. The backend checks chat membership (`getChatMember`) and returns the precomputed recap JSON.
4. The page shows a vertical card stack (swipe). Each card has "Поделиться".

### Data pipeline

- A batch script in `2026/scripts/` (like 2025) reads `chats` read-only, computes one JSON per user, and writes a file.
- The file is loaded into a backend table `Recaps(year, user_tgid, payload jsonb, share_id, public_cards, created_at)` through an admin endpoint. The backend never connects to `chats`.
- Recompute once after 31 December; launch early January (or 25 December with "данные по 20 декабря" printed on the cards).

### Cards

Every card works for everyone, including people with 1–5 messages. Nothing that shames a low number ("you wrote only 3") – small numbers get a different card, not a smaller number.

1. **Обложка.** Name, "в сообществе с <месяц год>", year.
2. **Твой голос.** Messages, active days, longest streak; a bracket instead of a rank ("в топ-10% голосов"). Under 10 messages: "Каждый пятый голос в чате – такой, как твой: редкий и по делу".
3. **Твой ритм.** Hour and weekday profile → a label ("пятничный спорщик", "ночная смена", "утренний кофе с чатом").
4. **Твои темы.** Top 3 topics, mapped onto the insight `threads` taxonomy (embeddings already in `messages.embedding`, or an LLM pass over each user's messages).
5. **Твои люди.** The 3 people you talked with most (reply pairs both ways). First names only; anyone can opt out of appearing on other people's cards.
6. **Твой тред.** The message of yours that got the most replies, with a link to it in the chat.
7. **Твой след.** Mentioned or quoted in weekly insights N times, meetups spoken at, articles that came out of your thread, anonymous questions answered (count only).
8. **Твой архетип.** One of ~8, from simple rules: Хаб (many reply pairs), Спрашивающий (questions that started threads), Эксперт (replies that got replies), Связной (talks across groups), Библиотекарь (links), Мудрец (few, long messages), Новичок года (joined 2026, stayed), Ветеран (all 24 months).
9. **Ты и сообщество.** "Ты один из 200 голосов 2026"; for 2025 members, the change vs last year.
10. **Итог.** One collage card – the one people will share.

**Readers who never wrote** (most of the ~400 members): a short version – the community recap, "ты с нами с <date>" if `events` has the join, and a nudge: "в 2027 – твой первый вопрос? Можно анонимно через Падавана".

### Sharing

- Story format 1080×1920 PNG, rendered on the client, with OG images 1200×630 for links.
- A shared link `/r/<share_id>` shows **only the cards the user marked public**, nothing else. Default: none public.
- No message texts of other people on any card.

### Privacy

Padavan publicly promises it stores no names or ids for anonymous questions. The recap is a different feature, and it must say so on the bot's `/start` text and on the page:

- computed from the public chat that every member already sees;
- anonymous questions are never linked to anyone (the anon table has no author, so this holds by construction);
- `/itogi off` – hide me from other people's "Твои люди" and delete my recap;
- precomputed payloads are deleted at the end of January.

## 4. Decisions (15 Dec 2026)

1. **Launch on 25 December or earlier**, with data up to the recompute date printed on the cards ("данные по 22 декабря"). One more recompute on 1 January updates the numbers in place; share links stay valid.
2. **"Твои люди" is opt-out**: everyone can appear on other people's cards; `/itogi off` removes them. Opt-in still applies to named heroes on the landing.
3. **Topics per user: an LLM pass.** It sends members' messages to a provider (OpenRouter, already used for voice paste), so the page and the bot's `/start` text say so. Only the user's own messages, no names or ids in the prompt; output is the user's top 3 threads from the insight taxonomy plus one line of description.
4. **Separate domain: 2026.teamleads.kz**, a static Hugo site like 2025. The Mini App page lives there and calls the existing backend at teamleads.kz/api.

## 5. Schedule (10 days)

| Dates | Work |
|---|---|
| 15–17 Dec | `2026/scripts/recaps.py`: per-user stats, archetypes, "твои люди", top thread; community numbers for the landing |
| 16–18 Dec | LLM topic pass for ~200 authors; spot-check 20 by hand |
| 17–20 Dec | Backend: `Recaps` table, admin upload, `/api/recap` with `initData` check, `/r/<share_id>`, `/itogi` and `/itogi off` in Padavan |
| 17–21 Dec | Site 2026.teamleads.kz: story page, card stack, PNG export, OG images |
| 21–22 Dec | Texts in Stanislav's voice; DNS + TLS for the subdomain; Mini App registered with BotFather |
| 22 Dec | Final recompute, upload, test with 5 members (heavy, light, never wrote, 2025-only, newcomer) |
| 23 Dec | Soft launch to the test group; fix |
| **24–25 Dec** | **Launch post in the chat and the channel** |
| 1 Jan | Recompute with the full year |

## 6. Status (15 Dec 2026)

Built, not committed, not deployed:

- **Pipeline** (`2026/scripts/`): export, per-user stats, LLM topics for all 109 authors with 3+ messages ($1.86 incl. the sample), community numbers. See `2026/README.md`.
- **Backend**: `Recaps`/`RecapCommunities`/`RecapOptOuts` tables (migration `Recaps`), admin upload and purge, `/api/recap/me` (Mini App initData or signed link), share toggles, `/api/recap/shared/{id}`, OG preview page, `/itogi`, `/itogi off|on`, `/start itogi` deep link. 365 tests pass. "people" can never be shared.
- **Site** (`2026/site/`): story page with build-time SVG charts, four acts, topic drift, honest numbers, 2027; `/me/` card stack with per-card public toggles, story PNG export, Telegram link sharing; `/r/` shared view. 19 illustrations + 12 OG cards in one paper-cut style.
- **Infra**: `deploy-2026.yml` (like 2025), nginx config with `/api/` proxy and `/r/<id>` previews.

Left before launch: copy through the voice model (`site/data/story.yaml`, `archetypes.yaml`), DNS + TLS, backend env (`RECAP_SITE_URL`) and deploy, BotFather Mini App domain, final recompute and upload, test with 5 members.

### Update (15 Dec, evening)

- Design review with DeepSeek: decisions in [design-review.md](design-review.md). Archetype names are internal keys; people see gender-neutral titles («Задаешь вопросы»), also in previews.
- Ids: every id in a URL is random (12-char card ids, 10-char share id, 32-byte login tokens stored hashed); each card is shareable on its own link.
- Recap is a story viewer: content-timed auto-advance, swipe, tap zones, hold to pause, grid for public switches, end-screen poster.
- Landing: interactive year chart (4 metrics), scrollspy, interactive topic drift, sticky mobile CTA, count-ups and reveals, and a new «Ядро сообщества» section with an anonymous 2025 ⇄ 2026 network.
- Core members (same method both years): densest core 18 → 23 (13 stayed), wider circle 53 → 73, 2 people in half of all replies in both years. Named list for consent: `$OUT/core-people.json`, never in the repo.

## Update (16 Dec)

- Named core on the landing: dense core of 2025 and 2026 (28 people, 13 in both), by name, no counts,
  avatars from Telegram / the 2025 set / initials. Opt-out: CORE_HIDE.
- Quotes: one verbatim message on the voice card, one on the topics card (185 for 109 people), checked
  in code against the person's own messages. Review list: ~/recap-2026/quotes-review.md (private).
- Topics model is now deepseek/deepseek-v4.1-flash-1214 (about $0.001 a person). Known people keep
  their cached answer even after new messages; only new people cost a call (--refresh to redo).
- Private data lives in ~/recap-2026 (messages, recaps, topics cache, core lists): delete with the
  January purge.
- Readers (no messages in the chat) get their own story: «Ты с нами», «Кто здесь», «Чем поможем»,
  «Под рукой» (the browser terminal: simulator, sudoku, salaries, templates), «Наш 2026», «Первый шаг».
- /itogi in the community chat answers with a button into the private chat; the personal link is
  only ever sent in private.
- Share previews: card-specific description, sized og:image, twitter tags, noindex + X-Robots-Tag.
- Favicon set in the 2026 palette.
