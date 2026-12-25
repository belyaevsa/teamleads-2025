/* /access/#t=<token> – trade the one-time link from the bot for a session.

   The token is 43 chars of base64url. It is removed from the address bar before anything
   else happens, so it does not linger in history or get copied along with the URL. The
   backend accepts it once: a second open, or one after it expired, gets 401. */
(function () {
  'use strict';

  var box = document.querySelector('[data-access]');
  if (!box) return;
  var statusEl = box.querySelector('[data-access-status]');
  var help = box.querySelector('[data-access-help]');
  var bot = box.querySelector('[data-access-bot]');
  var RETURN_KEY = 'tl-access-return';

  var m = /(?:^|[#&])t=([A-Za-z0-9_-]{43})(?:&|$)/.exec(location.hash);
  try { history.replaceState(null, '', location.pathname + location.search); } catch (e) { /* old browser */ }

  function fail(text) {
    statusEl.textContent = text;
    help.hidden = false;
    bot.hidden = false;
  }

  function back() {
    var to = '/events/';
    try {
      var saved = localStorage.getItem(RETURN_KEY);
      localStorage.removeItem(RETURN_KEY);
      // Only a path on this site: never an absolute or protocol-relative URL.
      if (saved && /^\/events\/[A-Za-z0-9_-]+\/?$/.test(saved)) to = saved;
    } catch (e) { /* private mode */ }
    location.replace(to);
  }

  if (!m) { fail('В ссылке нет ключа доступа.'); return; }

  fetch('/api/access/redeem', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token: m[1] })
  }).then(function (r) {
    if (r.status === 204 || r.ok) {
      statusEl.textContent = 'Готово, доступ открыт на 2 дня. Возвращаю к отчету…';
      back();
    } else if (r.status === 401 || r.status === 404 || r.status === 410) {
      fail('Эта ссылка уже использована или истекла.');
    } else if (r.status === 429) {
      fail('Слишком много попыток. Подождите минуту и откройте ссылку снова.');
    } else {
      fail('Не получилось открыть доступ. Попробуйте чуть позже.');
    }
  }).catch(function () {
    fail('Нет связи с сервером. Проверьте интернет и откройте ссылку снова.');
  });
})();
