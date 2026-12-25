/* Paywalled details of a meetup page.

   The built page holds only the teaser (title, date, tags, main topic, open questions).
   Topics, chat threads, participants, opinions, takeaways and the recording live in the
   backend; a member with a session (cookie set by /access/ after a one-time link from the
   bot) gets them from GET /api/reports/<slug> and this script renders them with the same
   markup the Hugo partials used to produce.

   Every string from the payload goes in as textContent or an attribute – never innerHTML –
   so a report cannot inject markup into the page.

   Without a session (401) the gate stays: «Получить доступ» opens the bot, and the page
   path is remembered so /access/ can bring the member back here. */
(function () {
  'use strict';

  var root = document.querySelector('[data-report-private]');
  if (!root) return;

  var slug = root.getAttribute('data-slug');
  var chatBase = (root.getAttribute('data-chat-base') || 'https://t.me/teamleads_kz').replace(/\/+$/, '');
  var gate = root.querySelector('[data-rp-gate]');
  var content = root.querySelector('[data-rp-content]');
  var status = root.querySelector('[data-rp-status]');
  var toc = document.querySelector('[data-rp-toc]');
  var RETURN_KEY = 'tl-access-return';

  // Same palette and the same index rules as the Hugo templates, so colours do not move
  // when a page switches from server to client rendering. Hugo's `len` counts bytes.
  var PALETTE = ['#00AFCA', '#FEC50C', '#8B5CF6', '#F59E0B', '#10B981', '#EF4444'];
  var enc = window.TextEncoder ? new TextEncoder() : null;
  function byteLen(s) { s = String(s || ''); return enc ? enc.encode(s).length : unescape(encodeURIComponent(s)).length; }

  var request = root.querySelector('[data-rp-request]');
  if (request) request.addEventListener('click', function () {
    try { localStorage.setItem(RETURN_KEY, location.pathname); } catch (e) { /* private mode */ }
  });

  function say(text) {
    if (!status) return;
    status.textContent = text;
    status.hidden = !text;
  }

  /* ---- tiny DOM builder (text only) ------------------------------------- */
  function h(tag, attrs, kids) {
    var el = document.createElement(tag);
    if (attrs) Object.keys(attrs).forEach(function (k) {
      var v = attrs[k];
      if (v === null || v === undefined || v === false) return;
      if (k === 'class') el.className = v;
      else if (k === 'style') el.setAttribute('style', v);
      else el.setAttribute(k, v === true ? '' : String(v));
    });
    (kids || []).forEach(function (c) {
      if (c === null || c === undefined || c === false) return;
      el.appendChild(typeof c === 'string' || typeof c === 'number' ? document.createTextNode(String(c)) : c);
    });
    return el;
  }
  function has(v) { return v !== null && v !== undefined && v !== ''; }
  function safeColor(c, fallback) { return /^#[0-9a-fA-F]{3,8}$/.test(String(c || '')) ? c : fallback; }
  function safeId(s) { return String(s || '').replace(/[^A-Za-z0-9_-]/g, ''); }
  function msgUrl(id) { return chatBase + '/' + encodeURIComponent(String(id)); }
  // Photo links come from our own API; anything else is dropped rather than rendered.
  function safeSrc(src) { src = String(src || ''); return /^\/api\/reports\/[A-Za-z0-9_-]+\/files\/[A-Za-z0-9._-]+$/.test(src) ? src : null; }

  /* ---- sections --------------------------------------------------------- */

  function renderTopics(d, hasAudio) {
    var threads = (d.chat && d.chat.threads) || [];
    var ol = h('ol', { class: 'topics-timeline' + (hasAudio ? ' has-audio' : '') });
    d.topics.forEach(function (t, i) {
      var n = i + 1;
      var seek = hasAudio && has(t.start);
      var rail = h('div', { class: 'topic-rail' }, seek ? [
        h('button', { type: 'button', class: 'topic-node is-seek', 'data-ap-seek': t.start,
          'aria-label': 'Слушать тему «' + (t.title || '') + '» с отметки ' + t.start, title: 'Слушать с этого момента' }, [n]),
        h('span', { class: 'topic-time', 'aria-hidden': 'true' }, ['▶\u00a0', h('span', { 'data-ap-fmt': t.start }, [String(t.start)])])
      ] : [h('span', { class: 'topic-node', 'aria-hidden': 'true' }, [n])]);
      var body = h('div', { class: 'topic-body' }, [h('h3', null, [t.title || '']), h('p', null, [t.body || ''])]);
      if (t.chat) {
        threads.filter(function (th) { return th.id === t.chat; }).forEach(function (th) {
          body.appendChild(h('a', { class: 'topic-chat-link', href: '#chat-' + safeId(t.chat) }, ['↓ В чате: ' + (th.title || '')]));
        });
      }
      ol.appendChild(h('li', { class: 'topic-block', id: 'topic-' + n, style: '--topic-c: ' + PALETTE[i % PALETTE.length] }, [rail, body]));
    });
    return h('div', { class: 'report-topics', id: 'topics' }, [h('h2', null, ['Подтемы и их суть']), ol]);
  }

  function renderChat(chat, hasAudio) {
    var box = h('div', { class: 'report-chat', id: 'chat' }, [h('h2', null, ['Параллельно в чате'])]);
    if (chat.intro) box.appendChild(h('p', { class: 'chat-intro' }, [chat.intro]));
    (chat.threads || []).forEach(function (th) {
      var meta = h('div', { class: 'chat-thread-meta' });
      if (th.time) meta.appendChild(h('span', { class: 'chat-time' }, [String(th.time)]));
      if (hasAudio && has(th.start)) {
        meta.appendChild(h('button', { type: 'button', class: 'chat-seek', 'data-ap-seek': th.start, title: 'Слушать этот момент записи' },
          ['▶\u00a0', h('span', { 'data-ap-fmt': th.start }, [String(th.start)])]));
      }
      var sec = h('section', { class: 'chat-thread', id: th.id ? 'chat-' + safeId(th.id) : null },
        [h('header', { class: 'chat-thread-head' }, [h('h3', null, [th.title || '']), meta])]);
      if (th.note) sec.appendChild(h('p', { class: 'chat-note' }, [th.note]));
      if (th.messages && th.messages.length) {
        var ul = h('ul', { class: 'chat-messages' });
        th.messages.forEach(function (m) {
          var li = h('li', null, [h('a', { class: 'chat-msg-link', href: msgUrl(m.id), target: '_blank', rel: 'noopener' }, ['#' + m.id])]);
          if (m.author) { li.appendChild(document.createTextNode(' ')); li.appendChild(h('strong', null, [m.author + ':'])); }
          li.appendChild(document.createTextNode(' ' + (m.text || '')));
          ul.appendChild(li);
        });
        sec.appendChild(ul);
      }
      if (th.photos && th.photos.length) {
        var gal = h('div', { class: 'chat-gallery' });
        th.photos.forEach(function (p) {
          var src = safeSrc(p.src);
          if (!src) return;
          var cap = h('figcaption', null, [p.caption || '']);
          if (has(p.id)) {
            cap.appendChild(document.createTextNode(' · '));
            cap.appendChild(h('a', { href: msgUrl(p.id), target: '_blank', rel: 'noopener' }, ['#' + p.id]));
          }
          gal.appendChild(h('figure', { class: 'chat-photo' }, [
            h('a', { href: src, target: '_blank', rel: 'noopener' }, [
              h('img', { src: src, alt: p.caption || '', loading: 'lazy', width: 600, height: 800 })]),
            cap]));
        });
        sec.appendChild(gal);
      }
      box.appendChild(sec);
    });
    return box;
  }

  function renderParticipants(list) {
    var grid = h('div', { class: 'participants-grid' });
    list.forEach(function (p) {
      var name = String(p.name || '');
      var parts = name.split(' ');
      var ini = (Array.from(parts[0] || '')[0] || '').toUpperCase();
      if (parts.length > 1) ini += (Array.from(parts[1] || '')[0] || '').toUpperCase();
      var info = h('div', { class: 'participant-info' }, [h('strong', null, [name])]);
      if (p.role) info.appendChild(h('span', null, [p.role]));
      grid.appendChild(h('div', { class: 'participant' }, [
        h('span', { class: 'participant-avatar', style: '--pa: ' + PALETTE[byteLen(name) % PALETTE.length], 'aria-hidden': 'true' }, [ini]),
        info]));
    });
    return h('div', { class: 'report-participants', id: 'participants' }, [h('h2', null, ['Участники']), grid]);
  }

  function renderOpinions(op) {
    var cols = op.columns || [];
    var head = h('tr', null, [h('th', null, ['Вопрос'])].concat(cols.map(function (c) { return h('th', null, [c]); })));
    var body = h('tbody');
    (op.rows || []).forEach(function (r) {
      var tr = h('tr', null, [h('td', { 'data-label': 'Вопрос' }, [h('strong', null, [r.question || ''])])]);
      (r.values || []).forEach(function (v, j) { tr.appendChild(h('td', { 'data-label': cols[j] || '' }, [String(v)])); });
      body.appendChild(tr);
    });
    return h('div', { class: 'report-opinions', id: 'opinions' }, [
      h('h2', null, ['Различные мнения']),
      h('div', { class: 'opinions-table-wrap' }, [h('table', { class: 'opinions-table' }, [h('thead', null, [head]), body])])]);
  }

  function renderTakeaways(list) {
    var grid = h('div', { class: 'takeaways-grid' });
    list.forEach(function (t) {
      var accent = safeColor(t.accent, PALETTE[byteLen(t.title) % PALETTE.length]);
      grid.appendChild(h('div', { class: 'takeaway' + (t.wide ? ' takeaway-wide' : ''), style: '--takeaway-accent: ' + accent + ';' },
        [h('h3', null, [t.title || '']), h('p', null, [t.body || ''])]));
    });
    return h('div', { class: 'report-takeaways', id: 'takeaways' }, [h('h2', null, ['Основные выводы']), grid]);
  }

  function renderPlayer(d) {
    var tpl = document.querySelector('template[data-rp-player]');
    if (!tpl || !d.audio || !/^https:\/\//.test(String(d.audio))) return null;
    var frag = tpl.content.cloneNode(true);
    var section = frag.querySelector('[data-audio-player]');
    var source = frag.querySelector('[data-rp-audio-src]');
    if (!section || !source) return null;
    source.setAttribute('src', d.audio);
    source.removeAttribute('data-rp-audio-src');

    var chapters = (d.topics || []).filter(function (t) { return has(t.start); });
    var box = frag.querySelector('[data-ap-chapters]');
    var label = frag.querySelector('[data-ap-expand-label]');
    if (chapters.length && box) {
      var ol = box.querySelector('ol');
      chapters.forEach(function (t) {
        ol.appendChild(h('li', null, [h('button', { type: 'button', class: 'ap-chapter', 'data-ap-seek': t.start }, [
          h('span', { class: 'ap-chapter-time', 'data-ap-fmt': t.start }, [String(t.start)]),
          h('span', { class: 'ap-chapter-title' }, [t.title || ''])])]));
      });
      if (label) label.textContent = 'Подтемы';
    } else if (box) {
      box.parentNode.removeChild(box);
    }
    return section;
  }

  function loadPlayerScript() {
    var src = root.getAttribute('data-player-src');
    if (!src || document.querySelector('script[data-rp-player-js]')) return;
    var s = document.createElement('script');
    s.src = src;
    s.defer = true;
    s.setAttribute('data-rp-player-js', '');
    document.body.appendChild(s);
  }

  function tocItem(href, label) { return h('li', null, [h('a', { href: href }, [label])]); }

  function render(d) {
    var hasAudio = false;
    var items = [];
    var player = renderPlayer(d);
    if (player) { hasAudio = true; content.appendChild(player); items.push(tocItem('#listen', 'Слушать запись')); }
    if (d.topics && d.topics.length) { content.appendChild(renderTopics(d, hasAudio)); items.push(tocItem('#topics', 'Подтемы')); }
    if (d.chat && d.chat.threads && d.chat.threads.length) { content.appendChild(renderChat(d.chat, hasAudio)); items.push(tocItem('#chat', 'Параллельно в чате')); }
    if (d.participants && d.participants.length) { content.appendChild(renderParticipants(d.participants)); items.push(tocItem('#participants', 'Участники')); }
    if (d.opinions && d.opinions.rows && d.opinions.rows.length) { content.appendChild(renderOpinions(d.opinions)); items.push(tocItem('#opinions', 'Различные мнения')); }
    if (d.takeaways && d.takeaways.length) { content.appendChild(renderTakeaways(d.takeaways)); items.push(tocItem('#takeaways', 'Основные выводы')); }

    if (gate) gate.parentNode.removeChild(gate);
    if (toc) {
      var gateItem = toc.querySelector('[data-rp-toc-gate]');
      items.forEach(function (li) { toc.insertBefore(li, gateItem || toc.firstChild); });
      if (gateItem) gateItem.parentNode.removeChild(gateItem);
    }
    root.classList.add('is-open');

    if (hasAudio) loadPlayerScript();
    document.dispatchEvent(new CustomEvent('report:rendered'));

    // A deep link (#topic-3, #chat-slides) pointed at something that did not exist yet.
    if (location.hash.length > 1) {
      var target = document.getElementById(decodeURIComponent(location.hash.slice(1)));
      if (target) target.scrollIntoView();
    }
  }

  fetch('/api/reports/' + encodeURIComponent(slug), { credentials: 'same-origin', headers: { Accept: 'application/json' } })
    .then(function (r) {
      if (r.status === 401) return null;
      if (r.status === 404) { say('Подробности этой встречи еще не загружены. Загляните позже.'); return null; }
      if (!r.ok) throw new Error('HTTP ' + r.status);
      return r.json();
    })
    .then(function (d) { if (d) render(d); })
    .catch(function () { say('Не получилось загрузить подробности. Обновите страницу чуть позже.'); });
})();
