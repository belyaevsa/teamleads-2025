# Design review – decisions (15 Dec 2026)

Two rounds with DeepSeek (`deepseek/deepseek-v4.1-flash-1214`) on the landing and the personal
recap; full answers in [design-review-deepseek.md](design-review-deepseek.md). This file is what
we took, what we changed, and what we turned down.

## Adopted

| Area | Decision |
|---|---|
| Archetypes | The archetype name ("Ветеран", "Спрашивающий" …) is an **internal key**. People see a present-tense, gender-neutral title: С нами с первого года · Соединяешь людей · Задаешь вопросы · Приносишь находки · Пишешь редко и глубоко · Отвечаешь по делу · Входишь и остаешься · Держишь разговор · Попадаешь в тему · Подаешь голос · Читаешь и вступаешь. Same in the OG title and the preview images. |
| Rhythm labels | пишешь после полуночи · начинаешь день с чата · пишешь в выходные · споришь по пятницам · держишь рабочий ритм |
| Card order | Cover merges with the archetype (name + title + text) → voice → rhythm → topics → thread → people (private) → trace → community → **summary poster last**, then an end screen. Empty cards are skipped; light voices never see a count. |
| Leaderboard | The "top-10%" bracket is gone from the cards. |
| Story viewer | Progress segments (transform: scaleX, one rAF loop), duration = clamp(6 s, 10 s, 5 s + 0.18 s per word + 0.8 s for a chart); tap left 30 % / right 70 %; hold > 250 ms pauses; horizontal swipe commits at 28 % width or 0.4 px/ms with edge resistance; swipe down closes to the grid; keys ← → Space Esc; pauses when the tab is hidden. |
| Controls | Public switch and "Картинка" live in a **rail outside the slide**, so they never land in a PNG. Switch copy: "Только для тебя" / "Открыта по ссылке"; turning it on says "имя и роль видны в превью", off says the link stops working. People card: lock, no switch, no image. Public cards get a gold dot on their progress segment. |
| Grid and end | "All cards" grid with "Открыто X из N", per-card switches, tap to open the story at that card. End screen: poster, save, share, all cards, watch again; no loop, no confetti. |
| Telegram | ready, expand, header/background color, disableVerticalSwipes (7.7+), BackButton returns to the grid, haptics on card change / toggle / error, viewport from viewportStableHeight. Saving an image in the webview shows it for long-press (blob downloads don't work there). |
| Motion | Transform and opacity only; slide enter 220 ms, rows stagger 40 ms, count-ups 700 ms, archetype stamp scale .96 → 1, bars grow. Reduced motion: no auto-advance (Назад / Далее buttons), no count-ups, no transitions. |
| Landing | Count-ups, reveals, interactive metric switcher on the year chart, scrollspy, sticky mobile CTA, interactive topic drift, the anonymous core network – built in the landing pass. |
| Privacy copy | "не попадает в ссылки и картинки" instead of "never leaves"; a screenshot can't be prevented, so we don't promise it. |

## Changed from the suggestion

- DeepSeek's titles had «ё» and some awkward ones ("Не пропадаешь с 2025", "Читаешь и остаешься" for someone who does write); we rewrote them.
- Its first replacements ("Ты был в чате") broke the no-gender rule; pointed out, accepted.

## Turned down

- "Static Hugo can't enforce per-card privacy": we have a backend (random 12-char card ids, server-side public flag, hashed login tokens). Withdrawn by DeepSeek.
- A redacted public version of the people card: the card simply can't be made public.

## Ids (owner's requirement)

Every id that leaves the server is random and carries no user id or metric: card ids (12 chars), the share id (10), login tokens (32 random bytes, only their SHA-256 stored). The local preview server follows the same rule.
