// Easter egg: ./тимлид-не-кодит.sh – "an ordinary evening of a team lead", played as a timestamped log.
// Found through `ls` (an executable file in the root), read with `cat`, run with `./тимлид-не-кодит.sh`,
// `sh …` or `bash …`. Three stories rotate between runs. Lines appear one by one; a spinner with a
// fast-forward clock shows who is busy while the evening slips away. Any key skips to the end; with
// reduced motion the whole log is printed at once. Nothing is executed – it only prints text.
export function makeEggScript(S) {
  var print = S.print, el = S.el, out = S.out, body = S.body, reduced = S.reduced, w = S.w;
  var NAME = 'тимлид-не-кодит.sh';
  var FRAMES = '⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏';
  var KEY = 'tl_egg_evening';

  // who → css class of the terminal palette
  var WHO = { 'ты': 'accent', 'ты → агент': 'accent', 'агент': 'cy', 'семья': 'err', 'git': 'ok', 'github': 'ok' };
  function whoClass(who) { return WHO[who] || 'hint'; }   // Slack, <имя>

  // A step is a line [time, who, text] or a spinner {spin, from, to} (to may pass through stops).
  var STORIES = [
    {
      head: 'Запуск: обычный вечер тимлида. Пятница, 18:05.',
      steps: [
        ['18:05', 'Slack, Аня', 'билд на мастере красный, релиз в понедельник'],
        ['18:06', 'ты', 'гляну одним глазом. Только посмотреть.'],
        { spin: 'ты смотришь логи…', path: ['18:06', '18:09'] },
        ['18:09', 'ты', 'понятно, одна строчка. Но я тимлид, я не кодю.'],
        ['18:10', 'ты → агент', 'почини тест в payments, там одна строчка'],
        { spin: 'агент работает…', path: ['18:10', '18:14'] },
        ['18:14', 'агент', 'готово. Заодно обновил 3 зависимости и отрефакторил модуль оплат'],
        ['18:15', 'ты', '…речь была про одну строчку'],
        { spin: 'CI гоняет тесты…', path: ['18:15', '18:31'] },
        ['18:31', 'агент', 'тесты падают в 12 местах. Чиню?'],
        ['18:32', 'ты', 'нет. Сам посмотрю. Быстрее, чем объяснять.'],
        { spin: 'ты смотришь код…', path: ['18:32', '19:15', '19:40'] },
        ['19:40', 'ты', 'раз уж все открыто, поправлю и этот костыль 2023 года'],
        { spin: 'ты кодишь…', path: ['19:40', '20:30', '21:15'] },
        ['21:15', 'семья', 'ужин остыл'],
        ['21:16', 'ты', 'заканчиваю, 5 минут'],
        { spin: 'ты все еще кодишь…', path: ['21:16', '22:30', '23:40'] },
        ['23:40', 'git', '47 files changed, 1 312 insertions(+), 86 deletions(−)'],
        ['23:41', 'Slack, Аня', 'спасибо! а мы бы в понедельник за 10 минут поправили 🙂']
      ],
      moral: 'Тимлид не кодит. Тимлид за 6 часов делает то, что команда сделала бы за 10 минут.'
    },
    {
      head: 'Запуск: обычный вторник тимлида. 16:30.',
      steps: [
        ['16:30', 'Slack, продакт', 'можно к четвергу оценку по новому онбордингу?'],
        ['16:31', 'ты', 'агент напишет спеку, я только проверю'],
        ['16:32', 'ты → агент', 'напиши спеку на онбординг, вот бриф из трех строк'],
        { spin: 'агент пишет спеку…', path: ['16:32', '16:38'] },
        ['16:38', 'агент', 'готово, 14 страниц. Добавил блокчейн-верификацию и мобильное приложение'],
        ['16:39', 'ты', '…в брифе такого нет'],
        ['16:40', 'ты → агент', 'убери лишнее, оставь суть'],
        { spin: 'агент переписывает…', path: ['16:40', '16:47'] },
        ['16:47', 'агент', 'готово, 2 абзаца. Суть: «сделать онбординг»'],
        { spin: 'ты перечитываешь бриф…', path: ['16:47', '17:30'] },
        ['17:30', 'ты', 'ладно, каркас напишу сам, агент допишет'],
        { spin: 'ты пишешь спеку…', path: ['17:30', '19:00', '20:45'] },
        ['20:45', 'семья', 'мы ужинаем без тебя'],
        ['20:46', 'ты', 'еще один раздел'],
        { spin: 'ты все еще пишешь спеку…', path: ['20:46', '22:10', '23:05'] },
        ['23:05', 'git', 'spec.md · 9 страниц · автор: ты · соавтор: агент (исправил опечатку)'],
        ['23:06', 'Slack, продакт', 'о, спасибо! кстати, онбординг перенесли на следующий квартал 🙂']
      ],
      moral: 'Тимлид не кодит. Тимлид пишет спеку, которую должен был написать агент, к задаче, которой уже нет.'
    },
    {
      head: 'Запуск: обычная среда тимлида. 17:50.',
      steps: [
        ['17:50', 'Slack, Тимур', 'PR готов, агент помогал. Глянешь до релиза?'],
        ['17:51', 'ты', 'конечно. Ревью – это и есть работа тимлида, тут без кода.'],
        { spin: 'открывается PR…', path: ['17:51', '17:53'] },
        ['17:53', 'github', '+3 418 −27 · 63 файла · 1 коммит «fix»'],
        ['17:54', 'ты → агент', 'сделай саммари этого PR'],
        { spin: 'агент читает PR…', path: ['17:54', '18:02'] },
        ['18:02', 'агент', 'PR добавляет функциональность и улучшает код. Рисков нет.'],
        ['18:03', 'ты', '…спасибо, очень помогло'],
        { spin: 'ты читаешь PR…', path: ['18:03', '19:10', '20:20'] },
        ['20:20', 'ты', 'тут гонка в кэше. Проще поправить, чем объяснять в комментарии.'],
        { spin: 'ты кодишь…', path: ['20:20', '21:30'] },
        ['21:30', 'семья', 'дети спрашивают, где ты'],
        ['21:31', 'ты', 'на ревью. Почти.'],
        { spin: 'ты все еще кодишь…', path: ['21:31', '22:40', '23:20'] },
        ['23:20', 'git', 'твой коммит поверх PR: 21 file changed'],
        ['23:21', 'Slack, Тимур', 'ой, а я его уже откатил и переделал по-другому 🙂']
      ],
      moral: 'Тимлид не кодит. Тимлид ревьюит, пока не перепишет, и узнает об этом последним.'
    }
  ];

  // What `cat тимлид-не-кодит.sh` shows: a serious-looking script whose comments give it away.
  var SOURCE = [
    '#!/usr/bin/env bash',
    '# тимлид-не-кодит.sh – обычный вечер тимлида',
    '# Тимлид не кодит. Этот скрипт – исключение.',
    '# TODO: делегировать',
    'set -euo pipefail',
    '',
    'look_at_the_build        # только посмотреть',
    'delegate_to_agent        # я тимлид, я не кодю',
    'fix_it_myself            # быстрее, чем объяснять',
    'echo "5 минут" >&family  # ×3',
    'git commit -am "fix"     # 23:40',
    '',
    '# запуск: ./' + NAME
  ];

  var job = null;   // the run in progress: { queue, i, timer, spinner }

  function line(t, who, text) {
    var n = el('div', 'ln');
    n.appendChild(el('span', 'dim', '[' + t + '] '));
    n.appendChild(el('span', whoClass(who), (who + ':').padEnd(16, ' ')));
    n.appendChild(el('span', null, text));
    out.appendChild(n); body.scrollTop = body.scrollHeight;
  }
  function mins(hhmm) { var p = hhmm.split(':'); return +p[0] * 60 + +p[1]; }
  function hhmm(m) { var h = Math.floor(m / 60) % 24, mm = m % 60; return (h < 10 ? '0' : '') + h + ':' + (mm < 10 ? '0' : '') + mm; }

  // Spinner + a clock that runs through the stops of `path`; a longer stretch of the evening
  // gets more screen time: 12–30 s (SLOW × 1,2–3 s), so the clock ticks at a believable pace.
  // Any key skips to the end.
  var SLOW = 10;
  function spinner(step, done) {
    var a = mins(step.path[0]), b = mins(step.path[step.path.length - 1]);
    var ms = SLOW * Math.max(1200, Math.min(3000, 900 + (b - a) * 12));
    var n = el('div', 'ln dim'); out.appendChild(n);
    var t0 = Date.now(), f = 0;
    function frame() {
      var k = Math.min(1, (Date.now() - t0) / ms);
      var now = hhmm(Math.round(a + (b - a) * k));
      var trail = step.path.slice(1, -1).filter(function (s) { return mins(s) < mins(now); });
      n.textContent = FRAMES[f++ % FRAMES.length] + ' ' + step.spin + ' ' + [step.path[0]].concat(trail).concat(now === step.path[0] ? [] : [now]).join(' → ');
      body.scrollTop = body.scrollHeight;
      if (k >= 1) { clearInterval(job.spinner); job.spinner = null; n.remove(); done(); }
    }
    job.spinner = setInterval(frame, 80); frame();
  }

  function finish(story) {
    print('');
    print('✓ Готово.', 'ok');
    print('  ' + story.moral, 'accent');
    print('');
    print('  В следующий раз попробуй делегировать: sim', 'hint');
    job = null;
  }

  function next(story) {
    if (!job) return;
    if (job.i >= story.steps.length) { finish(story); return; }
    var step = story.steps[job.i++];
    if (job.fast) {   // skipped or reduced motion: lines only, no spinners
      if (Array.isArray(step)) line(step[0], step[1], step[2]);
      next(story); return;
    }
    if (Array.isArray(step)) { line(step[0], step[1], step[2]); job.timer = setTimeout(function () { next(story); }, 650); }
    else spinner(step, function () { job.timer = setTimeout(function () { next(story); }, 150); });
  }

  function pick() {
    var i = 0;
    try { i = (parseInt(w.localStorage.getItem(KEY), 10) + 1) || 0; w.localStorage.setItem(KEY, String(i % STORIES.length)); } catch (e) { i = Math.floor(Math.random() * STORIES.length); }
    return STORIES[i % STORIES.length];
  }

  function exec() {
    if (job) return;
    var story = pick();
    job = { i: 0, fast: reduced, timer: null, spinner: null, story: story };
    print(story.head, 'dim');
    if (!reduced) print('(любая клавиша – пропустить)', 'dim');
    print('');
    next(story);
  }

  // Any key while it plays: print the rest at once.
  function skip() {
    if (!job || job.fast) return;
    job.fast = true;
    if (job.timer) clearTimeout(job.timer);
    if (job.spinner) { clearInterval(job.spinner); job.spinner = null; var last = out.lastChild; if (last) last.remove(); }
    next(job.story);
  }

  function isScript(arg) { return !!arg && arg.replace(/^\.?\//, '') === NAME; }
  function viaShell(a) {
    if (isScript(a[0])) exec();
    else print((a[0] ? a[0] + ': нет такого скрипта' : 'укажите скрипт') + '. Подсказка: ls', 'err');
  }

  var commands = { sh: viaShell, bash: viaShell };
  commands['./' + NAME] = exec;
  commands[NAME] = function () { print(NAME + ': команда не найдена. Скрипты запускают так: ./' + NAME, 'err'); };

  return { name: NAME, source: SOURCE, isScript: isScript, commands: commands, isActive: function () { return !!job; }, skip: skip };
}
