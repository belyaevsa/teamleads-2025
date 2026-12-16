# Surprises and agent challenges – proposal (16 Dec 2026)

Inputs: Codex and Qwen 4 Max brainstormed from the same brief (no member data in it); a web research pass on
agent benchmarks, AI games, hackathon judging, Wrapped-style personalization and easter eggs. This file is the
synthesis and a recommended plan. Raw answers: Codex and Qwen outputs in the session scratchpad (not kept).

## What all three agree on

1. **Personalization stays private; competition uses synthetic cases.** A member's own recap can shape *their*
   task, shown only to them. Anything scored or compared uses invented services, teams and incidents – never
   real chat text, people or employers. (Codex, research; Qwen's ideas that feed a member's own messages to a
   cloud agent are kept only as an opt-in, local mode with a preview.)
2. **Score artifacts deterministically; an LLM judge is advisory at most.** Research on LLM judges shows
   position, verbosity and self-preference bias, and entries can carry instructions that steer the judge.
3. **One event, not three.** One final submission per person, a broad window, no speed bonus, ties allowed,
   rules and tie policy published before the start, an appeal window after.
4. **Don't run members' code on our machines.** Prefer submissions that are data (findings, test vectors, a
   recipe we run with a fixed model) over executable patches. Terminal-Bench's 2026 integrity update (edited
   timeouts, embedded solutions, agents fetching answers online) is the warning.
5. **Recognition, not money.** A digest feature, the recipe "hall", choosing the next challenge, a demo slot.
6. **No shame mechanics.** No rankings of people, streaks, XP, "level up from lurker", social-graph games,
   "AI reads your chat and tells you what you did wrong", auto-DMs to all members.

## Already taken (teamleads.kz terminal has them)

`sudo`, `vim`, `rm -rf /`, `git log` / `git blame`, `coffee`, `whoami`, `fortune`, `42`, `top`, a tamagotchi.
New eggs must not repeat these.

## For 25 December – small, no new infrastructure

| # | Egg | Where / how found | What happens | Effort |
|---|---|---|---|---|
| 1 | **The title is executable** (Codex's top pick) | teamleads.kz terminal: `ls` shows `тимлид-не-кодит.sh` | `./тимлид-не-кодит.sh` "runs": «Проверяем… Один маленький фикс… Изменено 47 файлов.» – «Ладно. Иногда кодит.» Ends with a link to the simulator | S |
| 2 | **Konami code → meetup №19** (Qwen) | 2026 landing, ↑↑↓↓←→←→BA | Terminal-green skin and a hidden card: «Митап №19: ты и твой агент. Дата – когда напишешь первый тред в 2027» | S |
| 3 | **Past the last card** (Qwen) | Personal recap: swipe past the end card | A private bonus card from data the page already has: your rarest hour, your archetype if only questions counted. Own data, never sent anywhere | S |
| 4 | **2026: completed with warnings** (Codex) | 2026 landing, tap the finished year bar | «Не все ADR дописаны. Некоторые встречи могли быть сообщением. Продолжение возможно без полного рефакторинга.» | S |
| 5 | **`../2027/`** (Codex) | A discreet link at the end of the landing → the terminal | A directory: `README` with the January challenge teaser, `experiments/`, `do-not-promise-everything.txt`. In January it fills with the challenge pack | S |
| 6 | **`/man padavan`** (Qwen) and **`/tea`** (Codex) | The bot | A real man page for the bot (`BUGS: отвечает на голосовые лучше, чем на вопросы о зарплате`); `/tea`: «Сначала чай. Потом: что сломалось, кому мешает, какой следующий безопасный шаг?» | S |

Accessibility: every hidden control works with keyboard and touch; after launch a single hint («здесь есть что
найти») so discovery is a pleasure, not a test.

## The bridge that makes personal agent challenges safe: «Экспорт для агента»

A button on `/me`: download your own recap as Markdown plus a small prompt pack (a `CLAUDE.md`/`AGENTS.md`
ready file). The member runs any agent locally on it; we process nothing and see nothing. The page shows
exactly what is in the file and says plainly that opening it in a cloud agent sends it to that provider.
This unlocks Qwen's personal ideas without the privacy cost:
- «Постмортем твоего года» – a blameless postmortem of your own year, with 2027 action items;
- «Спека из твоей темы» – an agent spec that turns your most-discussed topic into a reusable lead artifact.
Unscored, private, shareable only if the member chooses. Effort: S–M.

## January: one challenge, one competition

**Challenge – «Патч, который выглядит отлично»** (both models' top pick, research's recommended format).
A small synthetic repo with an AI-made change that looks polished and hides 3–4 real defects (retrying a
non-idempotent call, logging a token, swallowed error, broken cancellation) plus harmless distractions.
- Members use any agent. They submit **structured findings** (file, location, failure condition, evidence) –
  data, not code.
- Scored automatically against the known defects; unsupported accusations cost points; location ranges so
  line shifts don't matter.
- Practice pack is the same for everyone (good for a meetup discussion); the official round uses variants with
  rotated defects, so copying a neighbour's answer fails.
- Personalization: the variant's domain follows the member's top topic (agents, hiring, an API, the bot).
- What it teaches: trusting generated work through evidence – the year's hottest topic, hands-on.

**Competition – «Кубок приемочных тестов»** (Codex). Members turn a vague request ("make the digest publisher
reliable") into test vectors in a fixed JSON schema. We run them against one correct and several subtly broken
implementations: the correct one must pass; the score is how many broken ones the vectors reject.
- Data-only submissions, fully deterministic, safe to run, any agent allowed.
- The community keeps the winning test suites as a reusable exercise.
- Calendar: Jan 4 practice pack · Jan 11–17 one final submission · Jan 18 results at the meetup, cases
  published for objections.

**Not ranked, running alongside – «Зал рецептов»** (Qwen's league, softened): members submit an agent recipe
for a monthly theme (January: 1-on-1). We run them with a fixed model on synthetic cases and publish the
outputs side by side; peers comment. Recognition by category («лучше всех держит неопределенность»), no single
winner, no LLM judge picking winners.

**Later (February+), only if January draws more than ~5 entries per round:** an incident tabletop at a meetup
(pairs: commander + agent operator, a deterministic simulator), the prompt-injection "archive" challenge on a
synthetic archive with fake secrets, Qwen's bot↔terminal `login` bridge.

## Riskiest assumptions – test before building

| Assumption | Cheap test |
|---|---|
| People find the eggs | Give the terminal and landing to 5 members without hints; add one hint if nobody looks |
| The patch challenge teaches judgment, not trivia | One repo, 3 defects, 5 leads with their own agents; watch what they find and why |
| The test cup measures real coverage | Pilot with a few deliberately different suites; if a trivial suite or a hard-coded trick wins, fix the benchmark before announcing |
| Enough people take part | Count entries in the first round before building any league scaffolding |

## What to avoid (merged)

A "digital twin" of another member; guessing games over who talks to whom; ranking people by maturity, helpfulness
or AI skill; attaching recap data to challenge files by default; public MCP or agent hosting in season one;
token-spending races; LLM-judged empathy or management quality; daily streaks; auto-DMs to all 590 members;
eggs that delay or break the recap; nine December extras on top of an already large launch.

## Lessons from the research (with sources)

- SWE-bench publishes trajectories and logs so results can be checked; "verified" labels still don't guarantee
  clean tests (OpenAI's 2026 note on contamination in hard tasks). <https://github.com/SWE-bench/experiments>
- Terminal-Bench 2.1 closed community submissions after reward hacking; it zeroed hacked trials and added an
  appeal process. Define cheating before judging. <https://www.tbench.ai/news/leaderboard-integrity-update>
- Kaggle Konwinski Prize: tasks collected after the submission freeze; a penalty for wrong patches and a light
  one for skipping – rewarding knowing when not to ship. <https://www.kaggle.com/competitions/konwinski-prize>
- Lakera Gandalf: one clear goal and levels drew over a million players; use only dummy secrets.
  <https://gandalf.lakera.ai/>
- AgentDojo: score "legitimate work done" and "attack avoided" separately – a defender that refuses everything
  is useless. <https://arxiv.org/abs/2406.13352>
- Advent of Code removed its global leaderboard (stress, attacks); don't build an AI ranking on top of it.
  <https://adventofcode.com/2025/about>
- Advent of Prompt's speed bonus hurts busy people and other time zones – use broad windows.
  <https://craftingaiprompts.org/advent-of-prompt>
- LLM-as-judge biases: <https://arxiv.org/abs/2306.05685>; manipulation by entries: <https://arxiv.org/html/2504.18333v1>
- Google I/O 2025 puzzle: personalized riddles without personal data – seeded variants from a template.
  <https://blog.google/innovation-and-ai/technology/developers-tools/google-io-2025-puzzle-ai/>
- Spotify Wrapped 2024: users missed familiar facts when AI commentary took over – keep facts inspectable.
