// Landing interactions for 2026.teamleads.kz. Progressive enhancement: the page is complete
// without this file. Rules: animate transform/opacity only, one requestAnimationFrame loop,
// IntersectionObserver for anything that waits for the viewport, passive listeners.
(() => {
  "use strict";
  const root = document.documentElement;
  root.classList.add("js");
  const RM = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const HAS_IO = "IntersectionObserver" in window;
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const dataEl = $("#landing-data");
  const D = dataEl ? JSON.parse(dataEl.textContent) : {};
  const fmt = (v, dec = 0) => v.toLocaleString("ru-RU", { minimumFractionDigits: dec, maximumFractionDigits: dec });
  const plural = (n, f) => {
    const a = Math.abs(n) % 100, b = a % 10;
    return f[a > 10 && a < 20 ? 2 : b === 1 ? 0 : b >= 2 && b <= 4 ? 1 : 2];
  };
  const easeOut = (t) => 1 - Math.pow(1 - t, 3);
  const easeInOut = (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
  const observe = (els, fn, opts) => {
    if (!HAS_IO) { els.forEach((el) => fn(el, true)); return null; }
    const io = new IntersectionObserver((es) => es.forEach((e) => fn(e.target, e.isIntersecting, io, e)), opts);
    els.forEach((el) => io.observe(el));
    return io;
  };

  // ---- the single animation loop: tasks return true to stay for the next frame ----
  const tasks = new Set();
  let looping = false;
  const loop = (now) => {
    tasks.forEach((t) => { if (!t(now)) tasks.delete(t); });
    if (tasks.size) requestAnimationFrame(loop); else looping = false;
  };
  const schedule = (t) => { tasks.add(t); if (!looping) { looping = true; requestAnimationFrame(loop); } };
  const tween = (ms, step) => {
    let t0 = -1;
    schedule((now) => {
      if (t0 < 0) t0 = now;
      const p = Math.min(1, (now - t0) / ms);
      step(p);
      return p < 1;
    });
  };

  // ---- tooltip ----
  const tip = $("#tip");
  const showTip = (text, x, y) => {
    if (!tip) return;
    tip.textContent = text;
    tip.hidden = false;
    const w = tip.offsetWidth, h = tip.offsetHeight;
    tip.style.transform = `translate(${clamp(x - w / 2, 8, innerWidth - w - 8)}px, ${y - h - 14 < 8 ? y + 18 : y - h - 14}px)`;
  };
  const tipAt = (el, text) => { const r = el.getBoundingClientRect(); showTip(text, r.left + r.width / 2, r.top); };
  const hideTip = () => { if (tip) tip.hidden = true; };

  // ---- generic tooltips: any [data-tip] (maturity charts and bars) ----
  $$("[data-tip]").forEach((el) => {
    const on = (e) => { if (e.type !== "pointerenter" || e.pointerType === "mouse") tipAt(el, el.dataset.tip); el.classList.add("on"); };
    const off = () => { hideTip(); el.classList.remove("on"); };
    el.addEventListener("pointerenter", on); el.addEventListener("pointerleave", off);
    el.addEventListener("click", () => tipAt(el, el.dataset.tip));
  });

  // ---- Metrika goals (metrika.js; a no-op without consent) ----
  const goal = (n, p) => { if (window.tlGoal) window.tlGoal(n, p); };
  $$('a[href*="start=itogi"]').forEach((a) => a.addEventListener("click", () =>
    goal("itogi_click", { placement: a.id === "sticky-cta" ? "sticky" : a.closest(".hero") ? "hero" : "page" })));

  // ---- theme switch (theme.js set the theme before paint) ----
  const tbtn = $("#theme-toggle");
  const tlabel = () => { if (tbtn) { const light = document.documentElement.dataset.theme === "light"; tbtn.textContent = light ? "☾" : "☀"; tbtn.title = light ? "Темная тема" : "Светлая тема"; } };
  if (tbtn && window.toggleTheme) { tbtn.addEventListener("click", () => { window.toggleTheme(); goal("theme", { to: document.documentElement.dataset.theme }); }); tlabel(); document.addEventListener("themechange", tlabel); }

  // ---- hover card for a named core member: avatar, name, one sentence, facts ----
  const personEls = new Map($$("#core-people .person").map((el) => [el.dataset.id, el]));
  const pcard = document.createElement("div");
  pcard.className = "pcard"; pcard.hidden = true; pcard.setAttribute("role", "tooltip");
  document.body.append(pcard);
  const node = (tag, cls, text) => { const n = document.createElement(tag); if (cls) n.className = cls; if (text) n.textContent = text; return n; };
  const showCard = (id, x, y) => {
    const el = personEls.get(id);
    if (!el) return false;
    const d = el.dataset, years = d.years.split(" ");
    pcard.replaceChildren();
    const head = node("div", "pc-head");
    const av = el.querySelector("img, .ini");
    if (av) head.append(av.cloneNode(true));
    const who = node("div", "pc-who");
    who.append(node("b", "", $(".pname", el).textContent));
    who.append(node("small", "", [d.since, years.length === 2 ? "в ядре 2025 и 2026" : `в ядре ${years[0]}`].filter(Boolean).join(" · ")));
    head.append(who);
    pcard.append(head);
    if (d.bio) pcard.append(node("p", "", d.bio));
    if (d.topics) { const t = node("div", "pc-topics"); d.topics.split("|").forEach((x) => t.append(node("span", "", x))); pcard.append(t); }
    pcard.hidden = false;
    const w = pcard.offsetWidth, h = pcard.offsetHeight;
    const top = y - h - 14 < 8 ? y + 22 : y - h - 14;
    pcard.style.transform = `translate(${clamp(x - w / 2, 8, innerWidth - w - 8)}px, ${top}px)`;
    return true;
  };
  const hideCard = () => { pcard.hidden = true; };
  let pinned = false; // review aid only: keeps the #pc card up while the page scrolls to it
  // review aid: /#pc shows the card of the first person in the list, placed over their chip
  if (location.hash === "#pc" && personEls.size) {
    const [id, el] = personEls.entries().next().value;
    el.scrollIntoView({ block: "center" });
    pinned = true;
    setTimeout(() => { const r = el.getBoundingClientRect(); showCard(id, r.left + r.width / 2, r.top); }, 600);
  }
  addEventListener("scroll", () => { if (!pinned) hideCard(); }, { passive: true });
  personEls.forEach((el, id) => {
    const at = () => { const r = el.getBoundingClientRect(); showCard(id, r.left + r.width / 2, r.top); };
    el.addEventListener("pointerenter", (e) => { if (e.pointerType === "mouse") at(); });
    el.addEventListener("pointerleave", (e) => { if (e.pointerType === "mouse") hideCard(); });
    el.addEventListener("focus", at);
    el.addEventListener("blur", hideCard);
    el.addEventListener("click", (e) => { if (e.pointerType !== "mouse") { pcard.hidden ? at() : hideCard(); } });
  });

  // ---- reveals ----
  const rv = $$(".rv");
  if (RM || !HAS_IO) rv.forEach((el) => el.classList.add("in"));
  else {
    const vh = innerHeight;
    const later = rv.filter((el) => {
      const r = el.getBoundingClientRect();
      if (r.top < vh && r.bottom > 0) { el.classList.add("in"); return false; }
      return true;
    });
    observe(later, (el, on, io) => { if (on) { el.classList.add("in"); io.unobserve(el); } }, { rootMargin: "0px 0px -8% 0px" });
  }

  // ---- count-ups ----
  const counters = $$("[data-count]");
  if (!RM && HAS_IO) {
    const widths = counters.map((el) => el.getBoundingClientRect().width);
    counters.forEach((el, i) => { el.style.minWidth = Math.ceil(widths[i]) + "px"; el.textContent = "0"; });
    observe(counters, (el, on, io) => {
      if (!on) return;
      io.unobserve(el);
      const end = parseFloat(el.dataset.count), dec = +(el.dataset.dec || 0);
      tween(900, (p) => { el.textContent = fmt(p < 1 ? end * easeOut(p) : end, dec); });
      // If animation frames stall (a throttled webview), never leave a wrong number on screen.
      setTimeout(() => { el.textContent = fmt(end, dec); }, 1400);
    }, { threshold: 0.6 });
  }

  // ---- scroll: progress bar, hero parallax, act image parallax (one rAF-batched handler) ----
  const bar = $(".progress i");
  const hero = $(".hero");
  const heroBg = $(".hero-bg");
  const wide = matchMedia("(min-width: 861px)");
  let heroVisible = true;
  const actsOn = new Set();
  if (hero) observe([hero], (el, on) => { heroVisible = on; });
  if (!RM) observe($$(".act"), (el, on) => { if (on) actsOn.add(el); else actsOn.delete(el); });
  const onScroll = () => {
    const y = scrollY, vh = innerHeight;
    // reads first
    const docH = root.scrollHeight - vh;
    const heroH = hero ? hero.offsetHeight : 1;
    const acts = wide.matches ? Array.from(actsOn, (sec) => [sec, sec.getBoundingClientRect()]) : [];
    // then writes
    if (bar) bar.style.transform = `scaleX(${docH > 0 ? clamp(y / docH, 0, 1) : 0})`;
    if (!RM && heroBg && heroVisible) heroBg.style.transform = `translate3d(0,${(clamp(y / heroH, 0, 1) * 8).toFixed(2)}px,0)`;
    acts.forEach(([sec, r]) => {
      const img = sec.querySelector("img");
      const off = clamp((r.top + r.height / 2 - vh / 2) / vh, -1, 1);
      if (img) img.style.transform = `translate3d(0,${(-off * 6).toFixed(2)}px,0)`;
    });
    return false;
  };
  addEventListener("scroll", () => schedule(onScroll), { passive: true });
  addEventListener("resize", () => schedule(onScroll), { passive: true });
  schedule(onScroll);

  // ---- scrollspy ----
  const spyLinks = $$(".spy a");
  const secs = spyLinks.map((a) => document.getElementById(a.hash.slice(1)));
  observe(secs.filter(Boolean), (el, on) => {
    if (!on) return;
    spyLinks.forEach((a) => { if (a.hash === "#" + el.id) a.setAttribute("aria-current", "true"); else a.removeAttribute("aria-current"); });
  }, { rootMargin: "-45% 0px -54% 0px" });

  // ---- sticky CTA on mobile: after the hero, hidden near the final CTA ----
  const sticky = $("#sticky-cta");
  const finale = $("#next");
  if (sticky && hero && finale) {
    let heroIn = true, endIn = false;
    const upd = () => {
      const show = !heroIn && !endIn;
      sticky.classList.toggle("show", show);
      sticky.setAttribute("aria-hidden", show ? "false" : "true");
      sticky.tabIndex = show ? 0 : -1;
    };
    observe([hero, finale], (el, on) => { if (el === hero) heroIn = on; else endIn = on; upd(); });
  }

  // ---- year chart ----
  const yc = $("#yc");
  if (yc && D.months && D.metrics) {
    const M = D.months, metrics = D.metrics;
    const H = +yc.dataset.h, top = +yc.dataset.top, Hp = H - top;
    const groups = $$(".yc-m", yc);
    const bars = groups.map((g) => $(".yc-bar", g));
    const vals = groups.map((g) => $(".val", g));
    const gridT = $$(".yc-grid text", yc);
    const btns = $$(".seg button", yc);
    const cap = $("#yc-cap");
    const detail = $("#yc-detail");
    const dd = {};
    $$("[data-k]", detail).forEach((el) => { dd[el.dataset.k] = el; });
    const rows = $$("dl div", detail);
    let cur = 0, sel = +yc.dataset.sel || 0;
    // the same "nice" top as yearchart.html: a round step whose half is a whole number
    const STEPS = [1, 1.2, 1.4, 1.5, 1.6, 2, 2.5, 3, 3.5, 4, 5, 6, 7, 8, 10];
    const nice = (max) => {
      const mag = Math.pow(10, Math.floor(Math.log10(max)));
      for (const c of STEPS) { const n = Math.round(c * mag); if (n >= max && n % 2 === 0) return n; }
      return 10 * mag;
    };
    const tipText = (i) => { const m = metrics[cur], v = M[i][m.field]; return `${M[i].name}: ${fmt(v)} ${plural(v, m.forms)}`; };
    const apply = () => {
      const m = metrics[cur];
      const vs = M.map((x) => x[m.field]);
      const max = Math.max(...vs), n = nice(max), hi = vs.indexOf(max);
      groups.forEach((g, i) => {
        bars[i].style.transform = `translateY(${(Hp * (1 - vs[i] / n)).toFixed(1)}px)`;
        g.classList.toggle("hi", i === hi);
        vals[i].textContent = fmt(vs[i]);
        g.setAttribute("aria-label", tipText(i));
      });
      gridT[0].textContent = fmt(n / 2);
      gridT[1].textContent = fmt(n);
      btns.forEach((b, i) => b.setAttribute("aria-pressed", i === cur ? "true" : "false"));
      rows.forEach((r, i) => r.classList.toggle("cur", i === cur));
      if (cap) cap.textContent = m.caption;
    };
    const select = (i, focus) => {
      sel = i;
      groups.forEach((g, j) => { g.classList.toggle("sel", j === i); g.tabIndex = j === i ? 0 : -1; });
      const mo = M[i];
      dd.title.textContent = mo.name + " " + mo.key.slice(0, 4);
      metrics.forEach((m) => { if (dd[m.field]) dd[m.field].textContent = fmt(mo[m.field]); });
      dd.new_authors.textContent = fmt(mo.new_authors);
      if (focus) { groups[i].focus(); tipAt(groups[i], tipText(i)); }
    };
    btns.forEach((b, i) => b.addEventListener("click", () => { if (i !== cur) { cur = i; apply(); } }));
    groups.forEach((g, i) => {
      g.addEventListener("pointerenter", (e) => { g.classList.add("on"); if (e.pointerType === "mouse") showTip(tipText(i), e.clientX, e.clientY); });
      g.addEventListener("pointermove", (e) => { if (e.pointerType === "mouse") showTip(tipText(i), e.clientX, e.clientY); }, { passive: true });
      g.addEventListener("pointerleave", () => { g.classList.remove("on"); hideTip(); });
      g.addEventListener("click", () => select(i));
      g.addEventListener("focus", () => tipAt(g, tipText(i)));
      g.addEventListener("blur", hideTip);
      g.addEventListener("keydown", (e) => {
        let j = -1;
        if (e.key === "ArrowRight" || e.key === "ArrowDown") j = Math.min(M.length - 1, i + 1);
        else if (e.key === "ArrowLeft" || e.key === "ArrowUp") j = Math.max(0, i - 1);
        else if (e.key === "Home") j = 0;
        else if (e.key === "End") j = M.length - 1;
        else if (e.key === "Enter" || e.key === " ") { e.preventDefault(); select(i, true); return; }
        if (j >= 0) { e.preventDefault(); select(j, true); }
      });
    });
    // grow the bars once when the chart scrolls into view
    const r = yc.getBoundingClientRect();
    if (!RM && HAS_IO && r.top > innerHeight) {
      yc.classList.add("noanim");
      bars.forEach((b) => { b.style.transform = `translateY(${Hp + 4}px)`; });
      void yc.offsetWidth;
      yc.classList.remove("noanim");
      observe([yc], (el, on, io) => { if (on) { io.unobserve(el); apply(); } }, { threshold: 0.35 });
    } else apply();
  }

  // ---- topic drift: one topic highlighted in every period ----
  const drift = $("#drift-grid");
  const trace = $("#drift-trace");
  if (drift && D.drift) {
    const topics = $$(".topic", drift);
    const hint = trace ? trace.textContent : "";
    let pinned = null;
    const set = (id) => {
      drift.classList.toggle("has-hl", !!id);
      topics.forEach((b) => {
        b.classList.toggle("match", b.dataset.topic === id);
        b.setAttribute("aria-pressed", b.dataset.topic === pinned ? "true" : "false");
      });
      if (!trace) return;
      if (!id) { trace.textContent = hint; return; }
      let title = "";
      const parts = D.drift.map((p) => {
        const t = p.topics.find((x) => x.id === id);
        if (t) title = t.title;
        return `${p.period} – ${t ? Math.round(t.share * 100) + "%" : D.drift_missing}`;
      });
      trace.textContent = "";
      const b = document.createElement("b");
      b.textContent = `«${title}»: `;
      trace.append(b, parts.join(" · "));
    };
    topics.forEach((b) => {
      b.addEventListener("pointerenter", (e) => { if (e.pointerType === "mouse") set(b.dataset.topic); });
      b.addEventListener("pointerleave", (e) => { if (e.pointerType === "mouse") set(pinned); });
      b.addEventListener("click", () => { pinned = pinned === b.dataset.topic ? null : b.dataset.topic; set(pinned); });
      b.addEventListener("focus", () => set(b.dataset.topic));
      b.addEventListener("blur", () => set(pinned));
    });
  }

  // ---- core network (canvas) ----
  const net = $("#net");
  if (net) {
    let started = false;
    observe([net], (el, on, io) => {
      if (!on || started) return;
      started = true;
      if (io) io.unobserve(el);
      fetch(net.dataset.src).then((r) => r.json()).then(initNet).catch(() => {});
    }, { rootMargin: "400px 0px" });
  }

  function initNet(data) {
    const cv = $("canvas", net);
    const stage = $(".net-stage", net);
    const ctx = cv.getContext("2d");
    const capEl = $("#net-cap");
    const btns = $$(".seg button", net);
    const formsPeople = net.dataset.formsPeople.split(","), formsPairs = net.dataset.formsPairs.split(",");
    // Colours come from the theme (CSS variables), so the map follows light and dark.
    const rgbOf = (v) => { const h = getComputedStyle(document.documentElement).getPropertyValue(v).trim().replace("#", "");
      return h.includes(",") ? h.split(",").map(Number) : [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16)); };
    let SKY, CORAL, EDGE, VEIL, PAPER;
    const palette = () => { SKY = rgbOf("--sky"); CORAL = rgbOf("--coral"); EDGE = rgbOf("--edge-rgb"); VEIL = rgbOf("--veil-rgb"); PAPER = rgbOf("--paper"); };
    palette();
    const EDGE_A = [0, 0.07, 0.12, 0.19, 0.3];
    const RAD = [0, 2.2, 3.2, 4.6, 6.4, 8.6];
    const Y = {};
    // The layout is dense in the middle: spread it radially (r -> sqrt r), keeping the angles.
    let maxR = 0;
    Object.keys(data).forEach((k) => data[k].nodes.forEach((n) => { maxR = Math.max(maxR, Math.hypot(n.x, n.y)); }));
    Object.keys(data).forEach((k) => data[k].nodes.forEach((n) => {
      const r = Math.hypot(n.x, n.y);
      if (r > 0) { const f = Math.sqrt(r / maxR) / (r / maxR) / maxR; n.x *= f; n.y *= f; }
    }));
    Object.keys(data).forEach((k) => {
      const nodes = data[k].nodes;
      const byId = new Map(nodes.map((n) => [n.id, n]));
      const byW = [[], [], [], [], []];
      const adj = new Map();
      data[k].edges.forEach(([a, b, w]) => {
        if (!byId.has(a) || !byId.has(b)) return;
        byW[clamp(w, 1, 4)].push([a, b]);
        if (!adj.has(a)) adj.set(a, []);
        if (!adj.has(b)) adj.set(b, []);
        adj.get(a).push(b); adj.get(b).push(a);
      });
      Y[k] = { nodes, byId, byW, adj, edges: data[k].edges.length, core: nodes.filter((n) => n.core).length };
    });
    let W = 0, dpr = 1, R = 1, k = 1;
    let fromY = null, toY = "2026", t = 1, items = [], itemById = new Map(), hover = null, visible = false;

    const resize = () => {
      W = stage.clientWidth;
      dpr = Math.min(2, devicePixelRatio || 1);
      cv.width = Math.round(W * dpr);
      cv.height = Math.round(W * dpr);
      R = W / 2 - 14;
      k = clamp(W / 560, 0.7, 1.2);
    };
    const build = (from, to) => {
      const a = from ? Y[from].byId : null, b = Y[to].byId;
      items = [];
      b.forEach((n, id) => items.push({ id, a: a ? a.get(id) || null : { x: 0, y: 0, s: n.s, core: n.core, settle: true }, b: n }));
      if (a) a.forEach((n, id) => { if (!b.has(id)) items.push({ id, a: n, b: null }); });
      itemById = new Map(items.map((it) => [it.id, it]));
    };
    const place = (p) => {
      const e = easeInOut(p);
      items.forEach((it) => {
        const a = it.a, b = it.b;
        let x, y, s, c, al;
        if (a && b) {
          x = a.x + (b.x - a.x) * e; y = a.y + (b.y - a.y) * e;
          s = RAD[a.s] + (RAD[b.s] - RAD[a.s]) * e;
          c = (a.core ? 1 : 0) + ((b.core ? 1 : 0) - (a.core ? 1 : 0)) * e;
          al = a.settle ? Math.min(1, p * 2.5) : 1;
        } else if (a) { x = a.x; y = a.y; s = RAD[a.s]; c = a.core ? 1 : 0; al = 1 - e; }
        else { x = b.x; y = b.y; s = RAD[b.s]; c = b.core ? 1 : 0; al = e; }
        it.px = W / 2 + x * R; it.py = W / 2 + y * R; it.r = s * k; it.c = c; it.al = al;
      });
    };
    const drawEdges = (yr, mult) => {
      if (!yr || mult <= 0.01) return;
      const byW = Y[yr].byW;
      ctx.lineWidth = 1;
      for (let w = 1; w <= 4; w++) {
        ctx.beginPath();
        byW[w].forEach(([a, b]) => {
          const p = itemById.get(a), q = itemById.get(b);
          if (!p || !q) return;
          ctx.moveTo(p.px, p.py); ctx.lineTo(q.px, q.py);
        });
        ctx.strokeStyle = `rgba(${EDGE},${(EDGE_A[w] * mult).toFixed(3)})`;
        ctx.stroke();
      }
    };
    const draw = (p) => {
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ctx.clearRect(0, 0, W, W);
      place(p);
      const e = easeInOut(p);
      const dim = hover ? 0.35 : 1;
      if (fromY) drawEdges(fromY, (1 - e) * dim);
      drawEdges(toY, (fromY ? e : p) * dim);
      if (hover && p >= 1) {
        ctx.beginPath();
        (Y[toY].adj.get(hover.id) || []).forEach((id) => {
          const q = itemById.get(id);
          if (q) { ctx.moveTo(hover.px, hover.py); ctx.lineTo(q.px, q.py); }
        });
        ctx.strokeStyle = `rgba(${VEIL},.8)`;
        ctx.lineWidth = 1.3;
        ctx.stroke();
      }
      // others first, then the core on top
      [false, true].forEach((corePass) => {
        items.forEach((it) => {
          if ((it.c >= 0.5) !== corePass || it.al <= 0.01) return;
          const col = SKY.map((v, i) => Math.round(v + (CORAL[i] - v) * it.c));
          if (it.c > 0.01) {
            ctx.beginPath();
            ctx.arc(it.px, it.py, it.r + 3.5 * k, 0, 6.2832);
            ctx.strokeStyle = `rgba(${CORAL},${(0.35 * it.c * it.al).toFixed(3)})`;
            ctx.lineWidth = 3 * k;
            ctx.stroke();
          }
          ctx.beginPath();
          ctx.arc(it.px, it.py, it.r, 0, 6.2832);
          ctx.fillStyle = `rgba(${col[0]},${col[1]},${col[2]},${(it.al * (0.6 + 0.4 * it.c)).toFixed(3)})`;
          ctx.fill();
        });
      });
      if (hover && p >= 1) {
        ctx.beginPath();
        ctx.arc(hover.px, hover.py, hover.r + 2.5, 0, 6.2832);
        ctx.strokeStyle = `rgb(${PAPER})`;
        ctx.lineWidth = 2;
        ctx.stroke();
      }
    };
    const redraw = () => schedule(() => { draw(t); return false; });
    document.addEventListener("themechange", () => { palette(); redraw(); });
    const caption = (yr) => {
      if (!capEl || !D.net) return;
      const y = Y[yr], n = y.nodes.length;
      capEl.textContent = D.net.replace("{year}", yr)
        .replace("{people}", `${n} ${plural(n, formsPeople)}`)
        .replace("{pairs}", `${y.edges} ${plural(y.edges, formsPairs)}`)
        .replace("{core}", String(y.core));
    };
    const animate = (ms) => {
      if (RM) { t = 1; redraw(); return; }
      t = 0;
      tween(ms, (p) => { t = p; draw(p); });
    };
    const go = (yr) => {
      if (yr === toY) return;
      const prev = toY;
      hover = null; hideTip();
      fromY = prev; toY = yr;
      build(prev, yr);
      btns.forEach((b) => b.setAttribute("aria-pressed", b.dataset.year === yr ? "true" : "false"));
      markPeople(yr);
      caption(yr);
      animate(900);
    };
    btns.forEach((b) => b.addEventListener("click", () => go(b.dataset.year)));

    const pick = (e) => {
      if (t < 1) return null;
      const r = cv.getBoundingClientRect();
      const x = e.clientX - r.left, y = e.clientY - r.top;
      let best = null, bd = Infinity;
      items.forEach((it) => {
        if (it.al < 0.5) return;
        const d = Math.hypot(it.px - x, it.py - y);
        if (d < it.r + (e.pointerType === "mouse" ? 5 : 12) && d < bd) { bd = d; best = it; }
      });
      return best;
    };
    const tipFor = (it) => (it.b.core && names.get(it.id)) ? `${names.get(it.id)} · ${net.dataset.coreLabel.toLowerCase()} ${toY}`
      : `${it.b.core ? net.dataset.coreLabel : net.dataset.otherLabel} · ${net.dataset.sizeLabel} ${it.b.s} из 5`;
    const setHover = (it, e) => {
      if (it !== hover) { hover = it; redraw(); }
      if (it) {
        const r = cv.getBoundingClientRect();
        // a named core member gets the full card, everyone else the anonymous one-liner
        if (it.b && it.b.core && showCard(it.id, r.left + it.px, r.top + it.py - it.r)) hideTip();
        else { hideCard(); showTip(tipFor(it), r.left + it.px, r.top + it.py - it.r); }
      } else { hideTip(); hideCard(); }
    };
    cv.addEventListener("pointermove", (e) => { if (e.pointerType === "mouse") setHover(pick(e), e); }, { passive: true });
    cv.addEventListener("pointerleave", (e) => { if (e.pointerType === "mouse") setHover(null); });
    cv.addEventListener("pointerdown", (e) => { if (e.pointerType !== "mouse") setHover(pick(e), e); }, { passive: true });
    addEventListener("scroll", () => { if (hover) setHover(null); }, { passive: true });
    addEventListener("resize", () => { if (!visible) return; resize(); redraw(); }, { passive: true });

    // Named core under the map: the year switch dims those not in that year's core; pointing at a
    // person lights up their dot and their links on the map.
    const people = $$("#core-people .person");
    const names = new Map(people.map((el) => [el.dataset.id, $(".pname", el).textContent]));
    function markPeople(yr) { people.forEach((el) => el.classList.toggle("off", !el.dataset.years.split(" ").includes(yr))); }
    const personHover = (el, on) => {
      const it = on ? itemById.get(el.dataset.id) : null;
      el.classList.toggle("on", !!it);
      hover = it && it.b && it.al > 0.5 ? it : null;
      redraw();
    };
    people.forEach((el) => {
      el.addEventListener("pointerenter", () => personHover(el, true));
      el.addEventListener("pointerleave", () => personHover(el, false));
      el.addEventListener("focus", () => personHover(el, true));
      el.addEventListener("blur", () => personHover(el, false));
    });
    markPeople(toY);

    resize();
    build(null, toY);
    caption(toY);
    observe([stage], (el, on, io) => {
      if (!on || visible) return;
      visible = true;
      if (io) io.unobserve(el);
      resize();
      animate(1100);
    }, { threshold: 0.3 });
  }
})();
