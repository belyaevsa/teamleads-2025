// «Твой 2026»: personal recap as stories (mode "me") and shared cards (mode "shared").
// One card model feeds the story slide, the grid tile and the 1080x1920 PNG.
// Spec agreed in the design review (2026/plan/design-review.md): content-aware timer, tap 30/70,
// hold to pause, horizontal swipe, swipe down to the grid, controls in a rail outside the card.
(() => {
  const root = document.getElementById("recap");
  const cfg = JSON.parse(document.getElementById("recap-data").textContent);
  const api = root.dataset.api;
  const bot = root.dataset.bot;
  const tg = window.Telegram && window.Telegram.WebApp && window.Telegram.WebApp.initData ? window.Telegram.WebApp : null;
  const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const CHAT = "2424547330";
  const READER_ORDER = ["reader", "r_who", "r_help", "r_tools", "community", "r_first"];
  const ORDER = ["cover", "voice", "rhythm", "topics", "thread", "people", "trace", "community", "summary"];
  const fmt = (n) => Number(n).toLocaleString("ru-RU");
  const arch = (key) => cfg.archetypes[key] || { slug: "community", title: "Наш 2026", text: "" };
  const plural = (n, one, few, many) => {
    const m10 = n % 10, m100 = n % 100;
    return m10 === 1 && m100 !== 11 ? one : m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14) ? few : many;
  };
  const clip = (s, n) => (s = String(s).trim().replace(/\s+/g, " "), s.length > n ? s.slice(0, n - 1).trimEnd() + "…" : s);
  const dateRu = (iso) => iso ? new Date(iso + "T12:00:00").toLocaleDateString("ru-RU", { day: "numeric", month: "long" }) : "";
  const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  const haptic = (kind, arg) => { try { tg && tg.HapticFeedback && tg.HapticFeedback[kind](arg); } catch { /* old client */ } };
  const cap = (s) => s ? s[0].toUpperCase() + s.slice(1) : s;

  // ---- card model -------------------------------------------------------
  // The archetype key (e.g. "Ветеран") is internal; people only see arch(key).title.
  function build(type, d, ctx) {
    const a = arch(ctx.archetype);
    const art = `/img/arch/${a.slug}.webp`;
    switch (type) {
      case "cover":
        return { type, art, kicker: "Тимлид не кодит · 2026", big: (d && d.first_name) || ctx.firstName || "",
                 title: a.title, text: a.text, foot: d && d.member_since ? `в сообществе с ${d.member_since}` : "" };
      case "voice":
        if (!d || d.light) return null;
        return { type, said: d.said || null, kicker: "Твой голос", count: d.messages,
                 title: plural(d.messages, "сообщение за год", "сообщения за год", "сообщений за год"),
                 list: [`${d.active_days} ${plural(d.active_days, "день", "дня", "дней")} в разговоре`,
                        d.longest_streak_days >= 3 ? `${d.longest_streak_days} ${plural(d.longest_streak_days, "день", "дня", "дней")} подряд – самая длинная серия` : null].filter(Boolean) };
      case "rhythm":
        if (!d) return null;
        return { type, kicker: "Твой ритм", big: `${d.peak_hour}:00`, title: cap(d.label),
                 text: `Чаще всего – в ${d.peak_weekday}.`, bars: d.hours };
      case "topics":
        if (!d || !d.top || !d.top.length) return null;
        return { type, kicker: "Твои темы", title: d.top[0].title, list: d.top.slice(1).map((t) => t.title),
                 quote: d.line, said: d.said || null, foot: "Строку по твоим сообщениям написала языковая модель" };
      case "thread":
        if (!d || (d.thread_size || 0) < 3) return null;
        return { type, kicker: "Твой тред", count: d.thread_size,
                 title: plural(d.thread_size, "сообщение выросло из одной твоей реплики", "сообщения выросли из одной твоей реплики", "сообщений выросли из одной твоей реплики"),
                 quote: d.excerpt ? clip(d.excerpt, 160) : null, text: dateRu(d.date),
                 link: d.message_id && ctx.owner ? `https://t.me/c/${CHAT}/${d.message_id}` : null };
      case "people":
        if (!d || !d.length) return null;
        return { type, private: true, kicker: "Твои люди", title: "С кем у тебя больше всего диалогов",
                 list: d.map((p) => `${p.name} – ${fmt(p.exchanges)} ${plural(p.exchanges, "ответ", "ответа", "ответов")} друг другу`),
                 foot: "Только для тебя: эта карточка не попадает в ссылки и картинки" };
      case "trace": {
        const m = (d && d.insight_mentions) || [];
        if (!m.length) return null;
        return { type, kicker: "Твой след", count: m.length,
                 title: plural(m.length, "раз твое сообщение открыло тему недельного дайджеста", "раза твои сообщения открывали темы дайджеста", "раз твои сообщения открывали темы дайджеста"),
                 list: m.slice(0, 3).map((x) => `«${clip(x.title, 70)}»`) };
      }
      case "community": {
        const c = d || {};
        return { type, art: "/img/arch/community.webp", kicker: "Наш 2026", count: c.messages || cfg.year.messages,
                 title: "сообщений сообщества за год",
                 text: ctx.reader ? (cfg.members ? `Их написали ${c.authors || cfg.year.authors} человек. А в чате нас ${cfg.members.now} – большинство читает, и ты среди них.`
                                                 : `Их написали ${c.authors || cfg.year.authors} человек, а читают намного больше – и ты среди них.`)
                                  : `Их написали ${c.authors || cfg.year.authors} человек. Твой голос – один из них.` };
      }
      case "summary": {
        const s = d || {};
        return { type, poster: true, art, kicker: "Мой 2026 в «Тимлид не кодит»", title: a.title,
                 list: [s.messages && !s.light ? `${fmt(s.messages)} ${plural(s.messages, "сообщение", "сообщения", "сообщений")}` : null,
                        s.active_days ? `${s.active_days} ${plural(s.active_days, "день", "дня", "дней")} в разговоре` : null,
                        s.top_topic ? `главная тема – ${s.top_topic}` : null].filter(Boolean) };
      }
      case "r_who": case "r_help": case "r_tools": case "r_first": {
        const s = (cfg.story.reader_cards || {})[type];
        if (!s) return null;
        return { type, art: s.art, kicker: s.kicker, title: s.title, text: s.text, list: s.list,
                 link: s.link, linkText: s.link_text };
      }
      case "reader":
        return { type, art: "/img/arch/quiet-voice.webp", kicker: "Тимлид не кодит · 2026", title: cfg.story.reader_title, text: cfg.story.reader_text };
    }
    return null;
  }

  function fromRecap(r, community) {
    const t = r.topics && r.topics.top && r.topics.top[0];
    return {
      cover: { first_name: r.first_name, member_since: r.member_since }, voice: r.voice, rhythm: r.rhythm,
      topics: r.topics, people: r.people, thread: r.top_thread, trace: r.trace, community,
      summary: { messages: r.voice && r.voice.messages, light: r.voice && r.voice.light,
                 active_days: r.voice && r.voice.active_days, top_topic: t && t.title },
    };
  }

  // Milliseconds on screen: longer for cards with more to read (design review, B.1).
  function duration(c) {
    const words = [c.title, c.text, c.quote, c.said && c.said.text, ...(c.list || [])].join(" ").split(/\s+/).filter(Boolean).length;
    return Math.min(10, Math.max(6, 5 + 0.18 * words + (c.bars ? 0.8 : 0))) * 1000;
  }

  // ---- slide HTML --------------------------------------------------------
  function slideHtml(c) {
    const bars = c.bars ? `<div class="bars">${c.bars.map((v) => `<i style="--h:${Math.round(100 * v / Math.max(...c.bars, 1))}%"></i>`).join("")}</div>` : "";
    const big = c.count !== undefined ? `<p class="big" data-count="${c.count}">${reduced ? fmt(c.count) : "0"}</p>`
              : c.big !== undefined && c.big !== "" ? `<p class="big${String(c.big).length > 7 ? " long" : ""}">${esc(c.big)}</p>` : "";
    return `<article class="slide slide-${c.type}${c.art ? " has-art" : ""}${c.poster ? " poster" : ""}">
      ${c.art ? `<img class="art" src="${c.art}" alt="" draggable="false">` : ""}
      <div class="slide-body">
        <p class="kicker">${esc(c.kicker)}</p>
        ${big}
        ${c.title ? `<h2 class="${c.type === "cover" ? "stamp" : ""}">${esc(c.title)}</h2>` : ""}
        ${bars}
        ${c.text ? `<p class="row">${esc(c.text)}</p>` : ""}
        ${c.list && c.list.length ? `<ul>${c.list.map((x) => `<li class="row">${esc(x)}</li>`).join("")}</ul>` : ""}
        ${c.quote ? `<blockquote class="row">${esc(c.quote)}</blockquote>` : ""}
        ${c.said ? `<figure class="said row"><p>${esc(clip(c.said.text, 180))}</p><figcaption>${c.said.date ? `в чате, ${esc(dateRu(c.said.date))}` : "в чате"}</figcaption></figure>` : ""}
        ${c.link ? `<a class="tlink row" href="${esc(c.link)}" target="_blank" rel="noopener">${esc(c.linkText || "открыть в чате →")}</a>` : ""}
        ${c.foot ? `<p class="foot">${esc(c.foot)}</p>` : ""}
      </div>
    </article>`;
  }

  // ---- PNG (1080x1920) ---------------------------------------------------
  const FALLBACK = ', -apple-system, "Segoe UI", Roboto, system-ui, sans-serif'; // Inter files are Latin-only
  async function png(c) {
    await document.fonts.ready;
    const W = 1080, H = 1920, P = 96, cv = document.createElement("canvas");
    cv.width = W; cv.height = H;
    const g = cv.getContext("2d");
    g.fillStyle = "#12222B"; g.fillRect(0, 0, W, H);
    let y;
    if (c.art) {
      g.drawImage(await loadImg(c.art), 0, 0, W, W);
      const grad = g.createLinearGradient(0, W - 320, 0, W);
      grad.addColorStop(0, "rgba(18,34,43,0)"); grad.addColorStop(1, "#12222B");
      g.fillStyle = grad; g.fillRect(0, W - 320, W, 320);
      y = W + 10;
    } else { g.fillStyle = "#00AFCA"; g.fillRect(P, P, 120, 10); y = 360; }
    const text = (s, font, color, lh, max = 6) => {
      g.font = font + FALLBACK; g.fillStyle = color;
      for (const line of wrap(g, s, W - 2 * P).slice(0, max)) { g.fillText(line, P, y); y += lh; }
    };
    text(c.kicker.toUpperCase(), "700 34px Inter", "#FEC50C", 56);
    const big = c.count !== undefined ? fmt(c.count) : c.big;
    if (big !== undefined && big !== "") {
      const long = String(big).length > 7;
      y += long ? 120 : 170; text(String(big), long ? "700 120px Geologica" : "700 180px Geologica", "#F5F4EE", long ? 130 : 190, 2);
    }
    if (c.title) { y += 30; text(c.title, `700 ${c.poster ? 80 : 64}px Geologica`, "#F5F4EE", c.poster ? 96 : 80, 4); }
    if (c.bars) {
      const max = Math.max(...c.bars, 1), bw = (W - 2 * P) / 24; y += 30;
      c.bars.forEach((v, i) => { const h = 200 * v / max; g.fillStyle = "#00AFCA"; g.fillRect(P + i * bw + 3, y + 200 - h, bw - 6, h); });
      y += 250;
    }
    if (c.text && c.type !== "cover") { y += 20; text(c.text, "400 44px Inter", "#C9D3D8", 62, 6); }
    if (c.list) for (const li of c.list) { y += 12; text("· " + li, "400 44px Inter", "#F5F4EE", 60, 3); }
    if (c.quote) { y += 30; text("«" + c.quote + "»", "italic 400 44px Inter", "#F5F4EE", 62, 6); }
    if (c.said) { // a chat bubble with the person's own words
      g.font = "400 42px Inter" + FALLBACK;
      const lines = wrap(g, clip(c.said.text, 180), W - 2 * P - 80).slice(0, 5), bh = 56 + lines.length * 58 + 52;
      y += 40;
      g.fillStyle = "#243C49"; g.beginPath(); g.roundRect(P, y, W - 2 * P, bh, [36, 36, 36, 8]); g.fill();
      g.fillStyle = "#F5F4EE"; lines.forEach((l, k) => g.fillText(l, P + 40, y + 84 + k * 58));
      g.font = "600 30px Inter" + FALLBACK; g.fillStyle = "#00AFCA";
      g.fillText(c.said.date ? `в чате, ${dateRu(c.said.date)}` : "в чате", P + 40, y + bh - 30);
      y += bh;
    }
    if (!c.art && c.emblem && y < H - 640) {
      const em = await loadImg(c.emblem), S = 560, ex = W - S - 40, ey = H - S - 150;
      g.drawImage(em, ex, ey, S, S);
      const fade = g.createRadialGradient(ex + S / 2, ey + S / 2, S * 0.32, ex + S / 2, ey + S / 2, S * 0.72);
      fade.addColorStop(0, "rgba(18,34,43,0)"); fade.addColorStop(1, "#12222B");
      g.fillStyle = fade; g.fillRect(ex - 2, ey - 2, S + 4, S + 4);
    }
    g.font = "600 36px Inter" + FALLBACK; g.fillStyle = "#8FA3AD"; g.fillText("2026.teamleads.kz", P, H - P);
    return new Promise((res) => cv.toBlob(res, "image/png"));
  }
  function wrap(g, s, max) {
    const out = [];
    for (const para of String(s).split("\n")) {
      let line = "";
      for (const w of para.split(/\s+/)) {
        const t = line ? line + " " + w : w;
        if (g.measureText(t).width > max && line) { out.push(line); line = w; } else line = t;
      }
      out.push(line);
    }
    return out;
  }
  const loadImg = (src) => new Promise((res, rej) => { const i = new Image(); i.onload = () => res(i); i.onerror = rej; i.src = src; });

  // ---- API --------------------------------------------------------------
  function auth() {
    if (tg) return { initData: tg.initData };
    const m = location.hash.match(/t=([\w-]+)/);
    return m ? { token: m[1] } : null;
  }
  async function call(method, path, body) {
    const r = await fetch(api + path, { method, headers: body ? { "Content-Type": "application/json" } : {}, body: body ? JSON.stringify(body) : undefined });
    if (!r.ok) throw Object.assign(new Error(r.statusText), { status: r.status });
    return r.status === 204 ? null : r.json();
  }

  // ---- story viewer -------------------------------------------------------
  function Viewer(state) {
    let i = 0, start = 0, elapsed = 0, paused = false, raf = 0, holdTimer = 0;
    const el = document.createElement("div");
    el.className = "viewer";
    el.innerHTML = `
      <div class="frame">
        <div class="timer">${state.cards.map((c) => `<span class="pseg${c.public ? " pub" : ""}"><i></i></span>`).join("")}</div>
        <button class="x" type="button" aria-label="Все карточки">✕</button>
        <div class="stage" tabindex="0" aria-live="polite"></div>
        ${reduced ? `<div class="manual"><button type="button" data-go="-1">Назад</button><button type="button" data-go="1">Далее</button></div>` : ""}
      </div>
      <button class="nav nav-prev" type="button" aria-label="Назад">‹</button>
      <button class="nav nav-next" type="button" aria-label="Далее">›</button>
      ${state.owner ? `<div class="rail">
        <button class="r-grid" type="button"><span aria-hidden="true">▦</span> Все карточки</button>
        <button class="r-pub" type="button" aria-pressed="false"></button>
        <span class="r-lock" hidden>🔒 Только для тебя</span>
        <button class="r-save" type="button"><span aria-hidden="true">↓</span> Скачать картинку</button>
      </div>` : state.reader ? `<div class="rail">
        <button class="r-grid" type="button"><span aria-hidden="true">▦</span> Все карточки</button>
        <a class="tlink r-chat" href="https://t.me/teamleads_kz" target="_blank" rel="noopener">Открыть чат сообщества</a>
      </div>` : `<div class="rail rail-guest"><a class="btn" href="https://t.me/${bot}?start=itogi">Собрать свой 2026</a></div>`}`;
    const stage = el.querySelector(".stage");
    const frame = el.querySelector(".frame");
    const segs = [...el.querySelectorAll(".pseg")];

    function show(n, dir = 1) {
      i = Math.max(0, Math.min(state.cards.length - 1, n));
      const c = state.cards[i];
      stage.innerHTML = slideHtml(c);
      const slide = stage.firstElementChild;
      slide.style.setProperty("--dx", `${24 * dir}px`);
      // Start the entry transition with a forced reflow, not requestAnimationFrame: a webview that
      // throttles frames must still show the slide.
      void slide.offsetWidth;
      slide.classList.add("in");
      countUp(slide);
      segs.forEach((s, k) => { s.firstElementChild.style.transform = `scaleX(${k < i ? 1 : 0})`; });
      start = performance.now(); elapsed = 0; paused = false; el.classList.remove("paused"); c.ms = duration(c);
      syncRail();
      haptic("selectionChanged");
      if (!reduced) loop();
    }
    function loop() {
      cancelAnimationFrame(raf);
      const tick = (t) => {
        if (!el.isConnected) return;
        if (!paused) {
          const p = Math.min(1, (elapsed + t - start) / state.cards[i].ms);
          segs[i].firstElementChild.style.transform = `scaleX(${p})`;
          if (p >= 1) return next();
        }
        raf = requestAnimationFrame(tick);
      };
      raf = requestAnimationFrame(tick);
    }
    function pause() { if (!paused) { paused = true; elapsed += performance.now() - start; el.classList.add("paused"); } }
    function resume() { if (paused) { paused = false; start = performance.now(); el.classList.remove("paused"); } }
    function next() { if (i < state.cards.length - 1) { haptic("impactOccurred", "light"); show(i + 1, 1); } else { stop(); state.onEnd(); } }
    function prev() { haptic("impactOccurred", "light"); show(i - 1, -1); }
    function stop() { cancelAnimationFrame(raf); }
    const close = () => { stop(); state.onClose(); };

    // Gestures (design review B): tap 30/70, hold to pause, horizontal swipe, swipe down → grid.
    let p0 = null;
    stage.addEventListener("pointerdown", (e) => {
      if (e.target.closest("a,button,input,label")) return;
      p0 = { x: e.clientX, y: e.clientY, t: performance.now(), axis: null };
      stage.setPointerCapture(e.pointerId);
      holdTimer = setTimeout(pause, 250);
    });
    stage.addEventListener("pointermove", (e) => {
      if (!p0) return;
      const dx = e.clientX - p0.x, dy = e.clientY - p0.y;
      if (!p0.axis && Math.hypot(dx, dy) > 12) p0.axis = Math.abs(dx) > Math.abs(dy) * 1.2 ? "x" : dy > 0 ? "y" : "none";
      if (p0.axis) clearTimeout(holdTimer);
      const slide = stage.firstElementChild;
      if (p0.axis === "x") {
        const edge = (i === 0 && dx > 0) || (i === state.cards.length - 1 && dx < 0);
        slide.style.transform = `translateX(${edge ? dx * 0.3 : dx}px)`;
      } else if (p0.axis === "y" && dy > 0) {
        frame.style.transform = `translateY(${dy}px)`;
        el.style.setProperty("--fade", String(Math.max(0, 1 - dy / 400)));
      }
    });
    const end = (e) => {
      if (!p0) return;
      clearTimeout(holdTimer);
      const dx = e.clientX - p0.x, dy = e.clientY - p0.y, dt = Math.max(1, performance.now() - p0.t), w = stage.clientWidth;
      const slide = stage.firstElementChild;
      const reset = () => { slide.style.transform = ""; frame.style.transform = ""; el.style.removeProperty("--fade"); };
      const axis = p0.axis, x0 = p0.x;
      p0 = null;
      if (axis === "x" && (Math.abs(dx) > 0.28 * w || Math.abs(dx) / dt > 0.4)) { reset(); return dx < 0 ? next() : prev(); }
      if (axis === "y" && (dy > 110 || dy / dt > 0.6)) { reset(); return close(); }
      if (!axis && dt < 250) { reset(); return (x0 - stage.getBoundingClientRect().left) < 0.3 * w ? prev() : next(); }
      slide.classList.add("snap"); frame.classList.add("snap"); reset();
      setTimeout(() => { slide.classList.remove("snap"); frame.classList.remove("snap"); }, 200);
      resume();
    };
    stage.addEventListener("pointerup", end);
    stage.addEventListener("pointercancel", end);
    el.querySelector(".nav-prev").addEventListener("click", prev);
    el.querySelector(".nav-next").addEventListener("click", next);
    el.querySelector(".x").addEventListener("click", close);
    el.querySelectorAll("[data-go]").forEach((b) => b.addEventListener("click", () => (b.dataset.go > 0 ? next() : prev())));
    const keys = (e) => {
      if (!el.isConnected) return document.removeEventListener("keydown", keys);
      if (e.target.closest && e.target.closest("input")) return;
      if (e.key === "ArrowRight") next(); else if (e.key === "ArrowLeft") prev();
      else if (e.key === " ") { e.preventDefault(); paused ? resume() : pause(); }
      else if (e.key === "Escape") close();
    };
    document.addEventListener("keydown", keys);
    const vis = () => { if (!el.isConnected) return document.removeEventListener("visibilitychange", vis); document.hidden ? pause() : resume(); };
    document.addEventListener("visibilitychange", vis);

    // Rail: the public switch and the image button sit outside the slide, so they never land in a PNG.
    function syncRail() {
      if (!state.owner) return;
      const c = state.cards[i], pub = el.querySelector(".r-pub");
      const locked = !!c.private || !c.id;
      pub.hidden = locked;
      el.querySelector(".r-lock").hidden = !locked;
      pub.setAttribute("aria-pressed", c.public ? "true" : "false");
      pub.textContent = c.public ? "Не делиться" : "Поделиться";
      el.querySelector(".r-save").hidden = !!c.private;
    }
    if (state.reader) el.querySelector(".r-grid").addEventListener("click", close);
    if (state.owner) {
      el.querySelector(".rail").addEventListener("pointerdown", pause);
      el.querySelector(".r-grid").addEventListener("click", close);
      el.querySelector(".r-pub").addEventListener("click", async () => {
        pause();
        const c = state.cards[i];
        try { await state.setPublic(c, !c.public); }
        catch { haptic("notificationOccurred", "warning"); return toast("Не сохранилось. Попробуй еще раз."); }
        segs[i].classList.toggle("pub", c.public); syncRail();
        if (c.public) { haptic("notificationOccurred", "success"); shareToast(c); } else toast("Ссылка выключена");
        setTimeout(resume, 1200);
      });
      el.querySelector(".r-save").addEventListener("click", async () => {
        pause();
        await saveImage(state.cards[i]);
        setTimeout(resume, 1500);
      });
    }
    return { el, show, stop };
  }

  // ---- helpers shared by the screens ----------------------------------------
  function toast(msg, action) {
    document.querySelectorAll(".toast").forEach((t) => t.remove());
    const t = document.createElement("div");
    t.className = "toast";
    t.setAttribute("role", "status");
    t.innerHTML = `<span>${esc(msg)}</span>${action ? `<button type="button">${esc(action.label)}</button>` : ""}`;
    if (action) t.querySelector("button").addEventListener("click", action.run);
    document.body.appendChild(t);
    requestAnimationFrame(() => t.classList.add("in"));
    setTimeout(() => { t.classList.remove("in"); setTimeout(() => t.remove(), 300); }, 4200);
  }
  const cardUrl = (c) => `${location.origin}/r/${c.id}`;
  const shareToast = (c) => toast("Ссылка активна: имя и роль видны в превью", { label: tg ? "Отправить" : "Скопировать", run: () => shareLink(cardUrl(c)) });
  async function shareLink(url) {
    if (tg) return tg.openTelegramLink(`https://t.me/share/url?url=${encodeURIComponent(url)}&text=${encodeURIComponent("Мой 2026 в «Тимлид не кодит»")}`);
    if (navigator.share) { try { await navigator.share({ url }); return; } catch { /* cancelled */ } }
    try { await navigator.clipboard.writeText(url); toast("Ссылка скопирована"); } catch { prompt("Ссылка:", url); }
  }
  async function saveImage(c) {
    const busy = setTimeout(() => toast("Готовим картинку…"), 600);
    const blob = await png(c);
    clearTimeout(busy);
    const file = new File([blob], `2026-${c.type}.png`, { type: "image/png" });
    if (!tg && navigator.canShare && navigator.canShare({ files: [file] })) {
      try { await navigator.share({ files: [file] }); return; } catch { /* cancelled: fall through */ }
    }
    if (tg) { // the Telegram webview can't download a blob: show the image, long-press saves it
      const sheet = document.createElement("div");
      sheet.className = "sheet";
      sheet.innerHTML = `<img src="${URL.createObjectURL(blob)}" alt=""><p>Нажми и удерживай картинку, чтобы сохранить</p><button class="btn" type="button">Готово</button>`;
      sheet.querySelector("button").addEventListener("click", () => sheet.remove());
      document.body.appendChild(sheet);
      return;
    }
    const a = Object.assign(document.createElement("a"), { href: URL.createObjectURL(blob), download: file.name });
    a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
  }
  function countUp(scope) {
    scope.querySelectorAll("[data-count]").forEach((n) => {
      const to = Number(n.dataset.count);
      if (reduced) { n.textContent = fmt(to); return; }
      const t0 = performance.now() + 120, D = 700;
      const step = (t) => {
        const p = Math.max(0, Math.min(1, (t - t0) / D));
        n.textContent = fmt(Math.round(to * (1 - Math.pow(1 - p, 3))));
        if (p < 1 && n.isConnected) requestAnimationFrame(step);
      };
      requestAnimationFrame(step);
      setTimeout(() => { if (n.isConnected) n.textContent = fmt(to); }, 1200); // stalled frames: still the right number
    });
  }

  // ---- screens ------------------------------------------------------------
  function renderGrid(state) {
    const shareable = state.cards.filter((c) => !c.private && c.id);
    const open = shareable.filter((c) => c.public).length;
    root.innerHTML = `
      <header class="recap-head">
        <p class="kicker">Тимлид не кодит · итоги 2026</p>
        <h1>${esc(state.heading)}</h1>
        ${state.owner ? `<p class="muted">Открыто ${open} из ${shareable.length}. Открытая карточка видна по своей ссылке, имя и роль – в превью. Выключишь – ссылка перестанет работать.</p>` : ""}
      </header>
      <button class="btn play" type="button">▶ Смотреть историю</button>
      <div class="tiles">${state.cards.map((c, k) => `
        <div class="gcard${c.art ? " has-art" : ""}${c.public ? " is-pub" : ""}" data-k="${k}" style="--k:${k}">
          <button class="tile-open" type="button" aria-label="Открыть: ${esc(c.kicker)}">
            ${c.art ? `<img src="${c.art}" alt="" loading="lazy">` : ""}
            <span class="tile-kicker">${esc(c.kicker)}</span>
            <span class="tile-title">${esc(c.count !== undefined ? fmt(c.count) + " " : "")}${esc(c.title || "")}</span>
          </button>
          ${state.owner ? (c.private || !c.id ? `<span class="tile-lock">🔒 Только для тебя</span>`
            : `<label class="tile-pub"><input type="checkbox" role="switch" ${c.public ? "checked" : ""}> Поделиться</label>`) : ""}
        </div>`).join("")}</div>
      ${state.owner && state.shareId ? `<div class="sharebar"><button class="btn ghost" id="shareall" type="button">Поделиться открытыми карточками</button></div>` : ""}
      ${state.owner ? `<p class="privacy">${esc(cfg.story.privacy)}</p><p class="muted small">Данные по ${dateRu(cfg.until)}.</p>` : ""}`;
    root.querySelector(".play").addEventListener("click", () => openStory(state, 0));
    root.querySelectorAll(".gcard").forEach((t) => {
      const c = state.cards[Number(t.dataset.k)];
      t.querySelector(".tile-open").addEventListener("click", () => openStory(state, Number(t.dataset.k)));
      const sw = t.querySelector(".tile-pub input");
      if (sw) sw.addEventListener("change", async () => {
        try { await state.setPublic(c, sw.checked); } catch { sw.checked = !sw.checked; return toast("Не сохранилось. Попробуй еще раз."); }
        if (c.public) shareToast(c); else toast("Ссылка выключена");
        renderGrid(state);
      });
    });
    const all = root.querySelector("#shareall");
    if (all) all.addEventListener("click", () => {
      if (!state.cards.some((c) => c.public)) return toast("Сначала открой хотя бы одну карточку");
      shareLink(`${location.origin}/r/${state.shareId}`);
    });
    if (tg) tg.BackButton.hide();
  }

  function renderEnd(state) {
    const poster = state.cards.find((c) => c.type === "summary") || state.cards[state.cards.length - 1];
    root.innerHTML = `<div class="end">
      ${slideHtml(poster)}
      <div class="end-actions">
        ${state.owner ? `<button class="btn" data-a="save" type="button">Сохранить картинку</button>
          ${poster.id ? `<button class="btn ghost" data-a="share" type="button">Поделиться</button>` : ""}`
          : `<a class="btn" href="https://t.me/${bot}?start=itogi">Собрать свой 2026</a>`}
        <button class="btn ghost" data-a="grid" type="button">${state.owner ? "Все карточки" : "Итоги сообщества"}</button>
        <button class="linkish" data-a="again" type="button">Смотреть снова</button>
      </div></div>`;
    countUp(root);
    root.querySelector(".end .slide").classList.add("in");
    const act = (a, f) => { const b = root.querySelector(`[data-a="${a}"]`); if (b) b.addEventListener("click", f); };
    act("save", () => saveImage(poster));
    act("share", async () => {
      // Sharing the poster makes it public on purpose: the person just pressed «Поделиться».
      if (!poster.public) { try { await state.setPublic(poster, true); } catch { return toast("Не сохранилось. Попробуй еще раз."); } }
      shareLink(cardUrl(poster));
    });
    act("grid", () => (state.owner ? renderGrid(state) : (location.href = "/")));
    act("again", () => openStory(state, 0));
    if (tg) tg.BackButton.hide();
  }

  function openStory(state, at) {
    const v = Viewer(state);
    root.innerHTML = "";
    root.appendChild(v.el);
    v.show(at, 1);
    v.el.querySelector(".stage").focus({ preventScroll: true });
    if (tg) {
      if (state.back) tg.BackButton.offClick(state.back);
      state.back = () => { v.stop(); state.onClose(); };
      tg.BackButton.onClick(state.back);
      tg.BackButton.show();
    }
  }

  function fail(html) { root.innerHTML = `<div class="recap-head"><p>${html}</p></div>`; }

  function telegramChrome() {
    if (!tg) return;
    tg.ready(); tg.expand();
    // Inside the Mini App a link must go through Telegram: t.me opens in the app, the rest in a browser.
    document.addEventListener("click", (e) => {
      const a = e.target.closest("a.tlink");
      if (!a) return;
      e.preventDefault();
      if (/^https:\/\/t\.me\//.test(a.href)) tg.openTelegramLink(a.href); else tg.openLink(a.href);
    });
    try { tg.setHeaderColor("#12222B"); tg.setBackgroundColor("#12222B"); } catch { /* old client */ }
    if (tg.isVersionAtLeast && tg.isVersionAtLeast("7.7") && tg.disableVerticalSwipes) tg.disableVerticalSwipes();
    const vh = () => document.documentElement.style.setProperty("--tg-vh", `${tg.viewportStableHeight || innerHeight}px`);
    vh(); tg.onEvent("viewportChanged", vh);
  }

  // ---- pages ----------------------------------------------------------------
  async function me() {
    telegramChrome();
    const a = auth();
    if (!a) return fail(`Итоги открываются из Падавана: напиши <a href="https://t.me/${bot}?start=itogi">/itogi</a> боту сообщества.`);
    let res;
    try { res = await call("POST", "/recap/me", a); } catch (e) {
      return fail(e.status === 401 ? esc(cfg.story.error_auth) : "Сервер не ответил. Попробуй еще раз через минуту.");
    }
    const reader = !res.recap;
    const ctx = { archetype: reader ? null : res.recap.archetype, reader, owner: true };
    const data = reader ? { community: res.community } : fromRecap(res.recap, res.community);
    const ids = Object.fromEntries((res.cards || []).map((c) => [c.type, c]));
    const emblem = `/img/arch/${arch(ctx.archetype).slug}.webp`;
    const cards = (reader ? READER_ORDER : ORDER).map((t) => build(t, data[t], ctx)).filter(Boolean)
      .map((c) => Object.assign(c, { emblem, id: ids[c.type] && ids[c.type].id, public: !!(ids[c.type] && ids[c.type].public) }));
    const state = {
      cards, owner: !reader, reader, shareId: res.shareId,
      heading: reader ? cfg.story.reader_title : `${res.recap.first_name}, твой 2026`,
      onEnd: () => renderEnd(state), onClose: () => renderGrid(state),
      async setPublic(c, on) {
        const want = cards.filter((x) => x.id && (x === c ? on : x.public)).map((x) => x.type);
        const r = await call("PUT", "/recap/me/share", { ...auth(), publicCards: want });
        const got = Object.fromEntries((r.cards || []).map((x) => [x.type, x]));
        cards.forEach((x) => { if (got[x.type]) x.public = !!got[x.type].public; });
      },
    };
    const want = (location.hash.match(/png=(\w+)/) || [])[1]; // review aid: #t=…&png=<type>
    if (want) {
      const c = cards.find((x) => x.type === want);
      if (c) { renderGrid(state); const img = new Image(); img.className = "png-preview"; img.src = URL.createObjectURL(await png(c)); root.prepend(img); return; }
    }
    if (/(^|&|#)grid\b/.test(location.hash)) return renderGrid(state);
    if (/(^|&|#)end\b/.test(location.hash)) return renderEnd(state);
    openStory(state, Number((location.hash.match(/at=(\d+)/) || [])[1] || 0)); // #…&at=<n>: start at card n
  }

  async function shared() {
    const h = location.hash.replace(/^#/, "");
    const cardId = (h.match(/^c=([\w-]+)/) || [])[1];
    const gone = `Эта карточка больше не открыта. <a href="/">Итоги сообщества</a> – на месте.`;
    let cards, firstName, archetype;
    try {
      if (cardId) {
        const r = await call("GET", `/recap/card/${encodeURIComponent(cardId)}`);
        ({ firstName, archetype } = r);
        cards = [build(r.type, r.data, { archetype, firstName })].filter(Boolean);
      } else if (h) {
        const r = await call("GET", `/recap/shared/${encodeURIComponent(h)}`);
        ({ firstName, archetype } = r);
        cards = ORDER.filter((k) => k in r.cards).map((k) => build(k, r.cards[k], { archetype, firstName })).filter(Boolean);
      } else return fail("Ссылка неполная.");
    } catch { return fail(gone); }
    if (!cards.length) return fail(gone);
    const emblem = `/img/arch/${arch(archetype).slug}.webp`;
    cards.forEach((c) => { c.emblem = emblem; });
    const state = { cards, owner: false, heading: `${firstName} делится своим 2026`,
                    onEnd: () => renderEnd(state), onClose: () => renderEnd(state) };
    openStory(state, 0);
  }

  (root.dataset.mode === "shared" ? shared : me)();
})();
