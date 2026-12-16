# Design review with DeepSeek – raw answers

Model: `deepseek/deepseek-v4.1-flash-1214` via OpenRouter, 15 Dec 2026. Input: the brief below plus 8 screenshots (landing aggregates only, recap cards of a synthetic member). Decisions: [design-review.md](design-review.md). Text as returned, except em-dashes normalized to en-dashes.

## Brief

You are a senior product designer who has shipped "year wrapped" experiences (Spotify Wrapped, Telegram/Instagram stories). Please review the UX and visual design of a year-in-review I am building, be concrete and critical, and disagree with me where you think I am wrong.

CONTEXT
- "Тимлид не кодит" is a Russian-speaking professional community of ~400 tech leads/EMs/CTOs in Kazakhstan, living in one Telegram group chat. 2026: 44k messages, 200 people wrote at least once, 124 of them fewer than 10 messages; most members only read.
- Two surfaces on 2026.teamleads.kz:
  1. A long story landing about the community (screenshots home-0..2): hero, monthly chart, four "seasons" with paper-cut illustrations, topic drift, "who we are", "what we built", "honest numbers" (what didn't work), "2027".
  2. Personal recap: a member sends /itogi to our Telegram bot, it opens a Telegram Mini App with ~10 personal cards (screenshots me-0..3 are the current vertical list, synthetic person "Алия"): cover, voice (message count), rhythm (peak hour), topics (top 3 + one LLM line), people (top 3 conversation partners, private, never shareable), biggest thread, trace (mentions in weekly digests), archetype, community, summary. Each card can be marked public ("по ссылке") and saved as a 1080x1920 story PNG (png.jpg).
- Archetypes: Ветеран, Хаб, Спрашивающий, Библиотекарь, Мудрец, Эксперт, Новичок года, Собеседник, and for light users Точный выстрел / Новый голос / Тихий голос. Readers who never wrote get a community-only version.
- Visual: paper-cut illustration style, night ink #12222B, sky #00AFCA, gold #FEC50C (accents only), coral #D97757; Geologica for display, Inter for text.

CONSTRAINTS I WILL NOT TRADE
- Never shame small numbers (no "you wrote only 3 messages").
- No gendered Russian forms about the person (present tense only: "ты споришь", not "ты спорил").
- Privacy: cards built only from the public group chat; other members' names never leave the private view; every id in a URL is random and carries no user id or metric.
- Launch in 9 days, small team (me + one dev), static Hugo + vanilla JS, no framework.

NEW REQUIREMENTS FROM THE OWNER
1. Cards must be swipeable on mobile and work as stories: auto-advance on a timer, like Telegram/Instagram stories.
2. Add animation to the whole resource (landing and cards).
3. Personal cards get artificial random ids (each card shareable on its own link).

QUESTIONS
A. What is wrong or weak in the current landing and cards? Rank by impact.
B. Story viewer spec: card duration (fixed or by content?), progress bars, tap zones, swipe, hold-to-pause, what happens at the end, how public-toggle and "save image" fit into a story UI without breaking flow, desktop behaviour, Telegram Mini App specifics (back button, haptics, viewport, safe areas).
C. Animation: which moments deserve motion (count-ups, reveals, chart growth, illustration parallax, card transitions), durations/easings, and what to NOT animate. Must respect prefers-reduced-motion and run smoothly on mid-range Android inside the Telegram webview.
D. Card order and narrative arc: is my order right? What should the first and last card be to maximise sharing?
E. Anything in the privacy/sharing model that would make you uncomfortable as a member.
Answer in English, structured by A–E, specific enough to implement.


## Round 1 (answer cut off in B by the provider)

## A. What is wrong / weak, ranked by impact

**Short verdict:** the visual identity is strong and the editorial voice is better than most “year wrapped” pages. But the product is still a **vertical report**, not a story product. The biggest risks are not aesthetic – they are constraint violations, privacy contradictions, and the fact that the screenshots use a heavy-user persona while 124 of 200 writers wrote fewer than 10 messages.

| Rank | Issue | Why it matters | Concrete fix |
|---|---|---|---|
| **1** | **Gendered Russian forms are already in the UI.** “пятничный спорщик”, “Спрашивающий”, “Ветеран”, “Библиотекарь”, “Мудрец”, “Эксперт”, “Новичок года”, “Собеседник”, “Новый голос”, “Тихий голос” are masculine forms about the person. | This violates a non-negotiable constraint. It is not a copy nit; it breaks the promise. | Replace archetype nouns/adjectives with second-person present-tense verbs or neutral phrases: “Задаёшь вопросы”, “Соединяешь людей”, “Держишь контекст”, “Объясняешь”, “Впервые пишешь”, “Пишешь редко”, “Пишешь точно”, “Ты с нами давно”. Replace “пятничный спорщик” with “споришь по пятницам” or “пятничный спор”. Audit every string, including saved PNGs and share previews. |
| **2** | **Privacy model contradicts itself.** The people card says “чужие имена не уходят по ссылке”, but every card has a “Картинка” button and a public toggle. A saved PNG of the people card would contain Marat/Dana/Olzhas. | This is the thing I would be most uncomfortable with as a member. “Never shareable” is false if the user can save an image. | Remove public toggle and save-image from the people card. If you keep save, generate a redacted version with no names and label it “Без имён”. Change copy from “никогда не уходят” to “не попадают в ссылки и картинки по умолчанию; скриншот никто не отменит”. |
| **3** | **The current card layout is not a story layout.** Fixed tall cards, huge dead space at the bottom, and a repeated footer with checkbox + “Картинка” on every card. | In a story viewer, dead space is worse than in a scroll list: the timer runs while the user stares at nothing. The footer will compete with progress bars, tap zones, and safe areas. | Separate **card content** from **viewer chrome**. Render content full-bleed 9:16; put progress bars at top and a single bottom action rail outside the card. Do not put public/save controls inside the card that gets exported. Fill the vertical space or use a shorter content block. |
| **4** | **The default persona is a heavy user, not the median member.** “Алия” has 486 messages, 121 days, top-10%. 124 of 200 writers wrote fewer than 10 messages; most members only read. | The first impression for most members will be “this is not for me” or “this is a leaderboard”. Big-number framing can shame light users even without the word “only”. | Design the **light-user variant first**. For <10 messages: no giant count-up, no percentile, no “top-10%”. Lead with “Ты был в чате”, “Твой голос звучит”, “Ты читаешь и включаешься”. For zero messages: community-only version, no “0”. |
| **5** | **First and last cards are not optimized for sharing.** Cover is a title card with name + tenure; archetype is buried at card 8; summary is a list, not a poster. | In stories, the first 2 seconds decide whether someone watches; the last card is what people screenshot. Your most shareable asset – the archetype – arrives too late. | Merge cover + archetype into a hook: “Алия, твой 2026” + “Задаёшь вопросы” + one-line. Make the last card a designed share poster: archetype + 2–3 stats + CTA. See D. |
| **6** | **Landing charts are too small and too decorative.** Main chart has only one value label; the two small charts are tiny; topic drift is four columns side by side; bars are color-only. | On mobile the four-column topic block will be unreadable. Charts without values/axes become wallpaper, not evidence. | Make the main chart tappable with values; show data tables by default on mobile or as a bottom sheet. Convert topic drift to horizontal snap cards or stacked top-3. Add axis/legend and `aria-label`. |
| **7** | **Public/save affordances are ambiguous.** Checkbox “по ссылке” does not say what checked means; “Картинка” is a noun, not an action; no count of public cards. | Users will not understand whether they are publishing or just viewing. This is a privacy-sensitive control; ambiguity is unacceptable. | Use a switch with explicit state: “Только для тебя” / “Открыта по ссылке”. Button: “Сохранить картинку”. Show “Открыто 3 из 10” near the final share button. Default all off. |
| **8** | **Visual repetition.** The same tree illustration appears on cover, archetype, summary, and saved PNG. The saved PNG is mostly empty dark space with a small tree. | The paper-cut style is your strongest asset; repeating one motif makes it feel like a template. The exported story should be a poster, not a card screenshot. | Give cover, archetype, and share poster distinct compositions. The saved 1080×1920 should be full-bleed illustration + name/archetype + 2 stats + site URL, with 96px safe margins. |
| **9** | **Landing CTA can fall below the fold on mobile.** Hero stacks title, subtitle, three stats, CTA, and a small note. | The primary conversion is “Получить свой итог”. If it is below the fold, you lose the only action that matters. | Add a sticky bottom CTA on mobile or repeat the CTA after “Честные цифры” and at the end. Make the note “Откроется Падаван” legible; it is currently low-contrast small print. |
| **10** | **Static Hugo cannot enforce per-card public links or OG previews by itself.** | Random IDs, public toggles, revocation, and link previews need server-side lookup. Client-side “public” is not privacy. | Add a tiny backend/edge function or KV: `id -> {payload, public, owner, revoked}`. If you cannot ship that in 9 days, cut per-card links and ship one public story link. |

**One more disagreement:** you are treating “save image” as a per-card utility. It should be a **share-poster generator**, not a screenshot of the current card. The current `png.jpg` proves the point: it has the right idea but weak composition and no identity.

---

## B. Story viewer spec

### 1. Card duration: content-aware, bounded

Do **not** use a fixed 5s. The cover can be 5.5s; the topics/people/thread cards need 8–10s. Use:

```js
duration = clamp(
  6.0,
  10.0,
  5.0 + 0.18 * wordCount + (hasChart ? 0.8 : 0)
)
```

- Cover/short cards: 6–6.5s.
- Text + chart: 8–9s.
- Summary/share card: 9–10s.
- Do not add time for decorative animation; the timer starts when the card is visible.
- If `prefers-reduced-motion: reduce`, **disable auto-advance by default** and show manual next/prev. Auto-advance is motion, not decoration.

### 2. Progress bars

- One segment per card, top of viewport, inside `contentSafeAreaInset.top`.
- 2–3px height, 6–8px gap, rounded. Past = full, current = filling, future = 20% opacity.
- Animate with `transform: scaleX(progress)` on a fixed-width inner bar, not `width`.
- Use one `requestAnimationFrame` loop. Store `remainingMs` on pause. Do not run multiple timers.
- If a public link opens a single card, show one segment only.

### 3. Tap zones, swipe, hold

- Left **30%** = previous; right **70%** = next. Exclude top progress area and bottom action rail.
- Any tap on an interactive element (`button`, switch, link) must `stopPropagation()` and must not navigate.
- **Hold-to-pause:** on `pointerdown` on the stage, pause immediately. If pointer moves <8px and releases <250ms, treat as tap and navigate. If held longer, stay paused until release, then resume from remaining time.
- **Swipe:** horizontal drag with pointer events. Threshold: `|dx| > 


## Our pushback

Your answer was cut off in B (at the swipe threshold). Before you continue, my responses to A – push back where I am wrong:

1. Gendered forms: partly agree. "Спрашивающий", "Новичок года", "Мудрец", "пятничный спорщик", "Собеседник" do read masculine and I will replace them. But your replacements break the rule too: "Ты был в чате" is past tense masculine. I need archetype titles that are present-tense verb phrases, 2–4 words, second person or genderless, e.g. "Задаешь вопросы". Give me 11 titles, one per archetype: Ветеран (active almost every month since early 2025), Хаб (many distinct reply partners), Спрашивающий (questions that started threads), Библиотекарь (brings links), Мудрец (few long messages), Эксперт (answers that get answered), Новичок года (joined 2026, stayed 3+ months), Собеседник (keeps conversation alive), Точный выстрел (few messages, one started a real thread), Новый голос (first message in 2026), Тихий голос (rarely writes, older member). Also replace the rhythm labels: "ночная смена", "утренний кофе с чатом", "выходные – для чата", "пятничный спорщик", "рабочий ритм".
2. People card: it already has no public toggle and no save button (look again at me-2), and the backend refuses to make it public. I accept your copy point: say "не попадает в ссылки и картинки" instead of "never".
3. Backend: there is one (ASP.NET + Postgres). Each card has a random 12-char id in its own table, public flag checked server-side, OG preview page server-side, login tokens are 32 random bytes stored as SHA-256. So per-card links are not a risk. Drop point 10.
4. Light users: under 10 messages there is already no voice/count card and no percentile; they get "Точный выстрел" / "Новый голос" / "Тихий голос". Agree the review persona was heavy.

Now continue, as concrete as before:
B (from swipe on): swipe thresholds, vertical swipe-down to close, end-of-story screen, where the public switch and "Сохранить картинку" live in the bottom rail and what they do to the timer, desktop (arrows/keys/click zones, how wide), Telegram Mini App specifics (BackButton, HapticFeedback, expand, disableVerticalSwipes, safe-area insets, closing confirmation), and the "all cards" grid for choosing what to make public.
C: animation – which moments, durations, easings, CSS vs JS, what not to animate, reduced motion, budget for mid-range Android webview. Separate lists for the landing and for the story.
D: card order for three personas: heavy (~500+ msgs), light (3–9 msgs), reader (0 msgs, community-only). First and last card for each.
E: privacy/sharing discomfort, briefly.


## Round 2

Accepted corrections: people card already has no public/save, backend is real, light users already have no count/percentile. I was wrong on point 10 – drop it. One pushback: your archetype names are still user-facing masculine nouns/adjectives. Keep “Ветеран”, “Хаб”, “Точный выстрел” etc. as **internal keys only**; never render them in UI, OG titles, PNGs, alt text, or share text.

## Copy fixes you asked for

**11 user-facing titles – present tense, 2–4 words, no gender, no past tense**

| Internal key | User-facing title |
|---|---|
| Ветеран | **Не пропадаешь с 2025** |
| Хаб | **Соединяешь людей** |
| Спрашивающий | **Задаёшь вопросы** |
| Библиотекарь | **Приносишь ссылки** |
| Мудрец | **Пишешь редко и глубоко** |
| Эксперт | **Отвечаешь по делу** |
| Новичок года | **Входишь и остаёшься** |
| Собеседник | **Держишь разговор** |
| Точный выстрел | **Попадаешь в тему** |
| Новый голос | **Подаёшь голос** |
| Тихий голос | **Читаешь и остаёшься** |

**Rhythm labels**

| Old | New |
|---|---|
| ночная смена | **Пишешь после полуночи** |
| утренний кофе с чатом | **Начинаешь с чата** |
| выходные – для чата | **Пишешь в выходные** |
| пятничный спорщик | **Споришь по пятницам** |
| рабочий ритм | **Держишь рабочий ритм** |

Also replace “Ты был в чате” with **“Ты в чате”**. Audit every string: card titles, LLM line, toasts, OG description, saved PNG caption, Telegram share text.

---

## B. Story viewer spec – from swipe onward

### Swipe thresholds

Use pointer events on the stage, not touch events. Set `touch-action: none` on the stage and `overscroll-behavior: contain` on the viewer.

**Horizontal swipe**
- Dead zone: ignore until `|dx| > 10px`.
- Direction lock: after `|dx| > 12px` and `|dx| > |dy| * 1.2`, lock horizontal.
- Commit next/prev if `|dx| > 0.28 * viewportWidth` **or** velocity `> 0.4 px/ms`.
- Otherwise snap back in `180ms`, `cubic-bezier(0.2, 0.8, 0.2, 1)`.
- Edge resistance: at first card swiping right and last card swiping left, translate only `0.3 * dx`.
- Suppress click if total movement `> 10px`.
- Left swipe = next, right swipe = previous.

**Vertical swipe-down to close viewer**
- Dead zone: `|dy| > 12px`; lock vertical when `|dy| > |dx| * 1.2` and `dy > 0`.
- Commit close if `dy > 110px` **or** velocity `> 0.6 px/ms`.
- While dragging: translate stage down by `dy`, fade backdrop `1 - dy / 400`.
- On cancel: snap back `180ms`.
- On commit: close viewer in `120ms`.
- **Important:** swipe-down closes the **story viewer**, not the Mini App. If opened from the grid, return to grid. If it is a single-card public link with no grid, open the end screen with “Закрыть” and “Открыть все карточки” – do not call `WebApp.close()` on a swipe.

**Hold-to-pause** stays as before: `pointerdown` on stage pauses immediately; movement `< 8px` and release `< 250ms` = tap; hold longer = paused until release, then resume from remaining time.

### End-of-story screen

After the last card:
- Stop the timer. Do **not** loop.
- Show the share poster full-bleed: name, archetype title, 2 stats, `2026.teamleads.kz`.
- Actions: “Открыть все карточки”, “Сохранить картинку”, “Поделиться”, “Закрыть”.
- If owner: show “Открыто X из N”.
- If public single-card link: show “Это одна карточка. Открыть весь итог?” and CTA “Открыть свой итог”.
- No confetti, no auto-replay. Tapping next on the last card goes here; swiping left on the last card goes here.

### Bottom rail: public switch and save image

Put both in a **fixed bottom rail outside the card**, not inside the exported card. Height `56px` plus bottom safe area. Solid ink `rgba(18,34,43,0.92)`; avoid `backdrop-filter` on mid-range Android.

Three zones:
1. Left: grid icon “Все карточки”.
2. Center: public switch, only on shareable cards and only for the owner. People card shows a lock icon and “Только для тебя” – no switch, no save.
3. Right: “Сохранить картинку” icon + label on wide screens, icon only on narrow, `44px` hit target.

**Timer behaviour**
- Any `pointerdown` on the rail pauses the timer immediately.
- Public toggle: pause until server responds, then resume after `1.2s`. On success: toast “Ссылка активна”, show copy-link icon. On error: stay paused, show retry.
- Save image: pause until PNG generation finishes, then resume after `1.5s`. If generation takes longer than `2s`, show a small “Готовим картинку…” state.
- Do not pause for hover on desktop; pause only on press/interaction.
- Public cards get a small gold dot on their progress segment. Do not animate the dot.

### “All cards” grid

Primary place to manage public state. Open from rail left icon and end screen.
- Mobile: 2 columns. Desktop: 4 columns.
- Each tile: thumbnail, card title, switch, lock for people card.
- Tapping tile opens story at that index.
- Header: “Открыто X из N”.
- People card tile: lock + “Только для тебя”, no switch, no save.
- If biggest-thread or trace card contains other members’ names, lock those too or show redacted public version.
- Bottom rail switch is a quick toggle for the current card; grid is the audit view. Both call the same server endpoint.

### Desktop behaviour

- Centered 9:16 frame: `width: min(420px, 90vh * 9 / 16)`; height `min(90vh, 747px)`.
- Dimmed background. Close button top-right outside frame.
- Left/right arrows outside frame; hover-visible, always visible on keyboard focus.
- Keyboard: `ArrowLeft` prev, `ArrowRight` next, `Space` pause/resume, `Escape` close viewer, `Enter` activate focused control.
- Click zones inside frame: left 30% prev, right 70% next; exclude progress bar and bottom rail.
- Auto-advance still runs; pause on hover over the bottom rail only, not over the whole card.
- Bottom rail sits below the frame on desktop, not over the card.

### Telegram Mini App specifics

- Init: `Telegram.WebApp.ready()`, `expand()`, `setHeaderColor('#12222B')`, `setBackgroundColor('#12222B')`.
- Viewport: use `WebApp.viewportStableHeight` and CSS `height: var(--tg-viewport-stable-height, 100dvh)`. Never `100vh`. Listen to `viewportChanged`.
- Safe areas: use `WebApp.safeAreaInset` / `WebApp.contentSafeAreaInset` when available, fallback to `env(safe-area-inset-*)`. Progress bars inside top content safe area; bottom rail above bottom content safe area.
- `disableVerticalSwipes()` on viewer open so horizontal swipes and hold-to-pause do not accidentally minimize the Mini App. Re-enable on grid/end if the API supports it; otherwise keep disabled only inside viewer. Feature-detect with `isVersionAtLeast`.
- `BackButton`: show in viewer. On click: if grid exists, return to grid; if single-card link, go to end screen; only call `WebApp.close()` from explicit “Закрыть”.
- `enableClosingConfirmation()` only while viewer is open or a public/save request is in flight. Disable on grid/end. Do not enable globally on the landing.
- Haptics: `selectionChanged()` on card change; `impactOccurred('light')` on tap next/prev; `notificationOccurred('success')` on public toggle on; `notificationOccurred('warning')` on error. Never haptic on progress ticks.
- Save image: use `WebApp.downloadFile` if available; fallback to anchor download; if neither works, show the generated image in a sheet with long-press instructions. Do not use `shareToStory` for private/people cards.
- Feature-detect everything; older Telegram clients must still get manual next/prev and a working download fallback.

---

## C. Animation

### Landing

**Animate**
- Hero title/subtitle: opacity + `translateY(12px)`, `500ms`, `cubic-bezier(0.2, 0.8, 0.2, 1)`, once on load.
- Hero illustration parallax: `6–10px` max, one passive scroll listener, `transform: translate3d`, no continuous loop.
- Hero stats count-up: `900ms`, ease-out, start when visible, `font-variant-numeric: tabular-nums`.
- Monthly chart bars: `scaleY(0 → 1)`, `600ms`, stagger `40ms`, ease-out; labels fade `200ms` after. Use CSS transform on SVG rects or divs, not `height`.
- Seasons illustrations: opacity + `translateY(16px)`, `450ms`; optional `4–6px` parallax. No floating loops.
- Topic drift cards: fade + `translateY(8px)`, `200ms`, stagger `50ms`.
- Section reveals: opacity only, `300ms`, via `IntersectionObserver`.
- CTA press: `120ms` scale `0.98`.

**Do not animate**
- Scroll hijacking, smooth-scroll libraries, infinite loops, animated gradients, blur, large shadows, SVG filters, letter-spacing, chart axes, CTA bouncing, cursor followers.
- Do not animate layout properties (`height`, `top`, `left`, `width`).

### Story

**Animate**
- Card enter: opacity + `translateX(24px)`, `220ms`, `cubic-bezier(0.2, 0.8, 0.2, 1)`.
- Card exit: opacity, `180ms`.
- Progress: JS `requestAnimationFrame`, linear, `transform: scaleX()`. Never CSS animation – pause/resume and card switching need JS control.
- Voice count-up: `700ms`, ease-out, starts `120ms` after card enter; tabular nums.
- Topics/thread rows: stagger `40ms`, `350ms`, opacity + `translateY(8px)`.
- Archetype stamp: scale `0.96 → 1`, `300ms`, ease-out. No confetti.
- Public toggle: `150ms`; save press: `120ms`; toast: `200ms`.

**Do not animate**
- No parallax inside story cards. The timer is already motion; parallax competes with reading.
- No looping backgrounds, no animated paper-cut layers, no confetti, no haptic on progress.
- Do not animate the people card names in a way that suggests they are shareable.
- Do not animate while the user is holding to pause.

### Reduced motion

Use both CSS and JS:
- `@media (prefers-reduced-motion: reduce)` → `animation: none !important; transition-duration: 0.01ms !important;`
- JS `matchMedia('(prefers-reduced-motion: reduce)')`: skip count-ups and set final values; disable parallax; make reveals instant; **disable auto-advance** in story and show manual “Далее” button. Progress bars become static segments, not filling animation.

### Performance budget for mid-range Android Telegram webview

- Target 60fps; max **2 concurrent** transform/opacity animations.
- One `requestAnimationFrame` loop total for story progress/count-ups.
- JS frame budget `< 4ms`; total story JS `< 80KB` gzip.
- Only animate `transform` and `opacity`. No `filter`, `backdrop-filter`, `box-shadow`, `clip-path` animations.
- Use `will-change: transform` only while animating, remove after.
- Inline optimized SVG; lazy-load below-fold images; WebP/AVIF; total story payload `< 2MB`.
- `IntersectionObserver` for reveals; passive scroll listeners; `contain: layout paint`; `content-visibility: auto` for offscreen sections.
- Pause timers and animations on `document.visibilityState === 'hidden'`.

---

## D. Card order and narrative arc

Your current order buries the most shareable asset – the archetype – at card 8. Merge cover + archetype into the first card, and make the last card a designed share poster. Do not keep a standalone archetype card at #8.

| Persona | Order | First card | Last card |
|---|---|---|---|
| **Heavy (~500+ msgs)** | 1 Cover + archetype hook → 2 Voice → 3 Rhythm → 4 Topics → 5 Biggest thread → 6 People (private, locked) → 7 Trace → 8 Community → 9 Share poster | “Алия, твой 2026” + **“Задаёшь вопросы”** + one-line hook | Poster: archetype + 2 stats + `2026.teamleads.kz` + “Открыть все карточки” |
| **Light (3–9 msgs)** | 1 Cover + archetype → 2 “Твой след” (only if a message started a thread) → 3 Topics (only if real) → 4 People (only if real, private) → 5 Trace (only if real) → 6 Community → 7 Share poster. Skip empty cards; never show 0. | “Алия, твой 2026” + **“Попадаешь в тему”** / **“Подаёшь голос”** / **“Читаешь и остаёшься”** + “Ты в чате” | Poster: archetype + one line + community stat + CTA |
| **Reader (0 msgs, community-only)** | 1 Community cover → 2 Community numbers → 3 Seasons → 4 Topics → 5 “Что построили” → 6 “Честные цифры” → 7 Community share poster | **“Ты читаешь чат”** + “С нами” | **“Ты читаешь. Мы пишем.”** + community stats + CTA “Написать первое сообщение” |

For heavy users: drop percentile/ranking from the voice card. Count + active days is enough; “top-10%” turns the recap into a leaderboard and makes light users feel worse when they see shared screenshots.

---

## E. Privacy/sharing discomfort

Briefly, the things that would still make me uncomfortable as a member:

1. **People card is private, but screenshots exist.** Your copy must say “не попадает в ссылки и картинки” – not “никогда не уходит”. You cannot prevent a screenshot; do not promise that.
2. **Biggest thread and trace can leak other members’ names.** If a public version of “biggest thread” shows who replied, that violates the people-card promise. Public versions must redact names or those cards must be locked.
3. **Public link is a bearer token.** A random 12-char ID is not a secret once shared. You need “Отозвать ссылку” and a visible “Открыто X из N” grid. Without revocation, “public” is permanent.
4. **OG preview reveals name + archetype before the user sees the card.** Show a preview of the public link before enabling, or at least make the switch copy explicit: “Открыта по ссылке – имя и архетип видны в превью”.
5. **LLM line may quote or paraphrase others.** Public version must be generated from the user’s own messages only, no quotes, no names, and labelled “сгенерировано”.
6. **Default must be off everywhere.** No auto-public on end screen, no “поделиться всеми” without explicit confirmation. The grid should show exactly what is public before any bulk action.
