// Founder's letter: the sheet slides in, then the text types itself about 7 times
// faster than a person types, replaying the author's own typos and their fixes,
// and underlines key phrases as if with a pen right after typing them.
// Markup in data-raw: {typed|final} and [[phrase]]. Without JS, with reduced motion
// or after «Показать целиком», the page shows the final text that Hugo rendered.
(() => {
  const card = document.getElementById("letter-card");
  if (!card) return;
  const ps = [...card.querySelectorAll("p[data-raw]")];
  const skip = document.getElementById("letter-skip");
  // The link to last year's letter appears once this one is written.
  const prev = document.getElementById("letter-prev");
  const RM = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const LETTER_READ = "tnk2026-letter-read"; // same key in theme.js
  // The letter is done (typed or skipped): show the link and the rest of the page.
  const ready = () => {
    if (prev) prev.classList.add("ready");
    const root = document.documentElement;
    if (root.classList.contains("letter-done")) return;
    root.classList.add("letter-done");
    // Sections were display:none, let the charts measure themselves again.
    requestAnimationFrame(() => dispatchEvent(new Event("resize")));
  };
  // No animation with reduced motion, or when theme.js did not hold the page back
  // (a link to a section): the letter is just there.
  if (RM || !("IntersectionObserver" in window) || !document.documentElement.classList.contains("letter-wait")) {
    card.classList.add("shown"); ready(); document.documentElement.classList.remove("letter-wait"); return;
  }

  const finals = ps.map((p) => p.innerHTML);
  const plain = ps.map((p) => p.textContent);
  // A person types about 4–5 characters a second; we type about 7 times faster.
  // The pause before a fix stays longer, so the slip is still noticeable.
  const CHAR = 31, SPACE = 22, COMMA = 105, STOP = 210, PARA = 325, THINK = 280, BACK = 30;
  const jitter = (ms) => ms * (0.6 + Math.random() * 0.8);

  // Parse "text {typed|final} [[phrase]] text" into steps.
  const steps = (raw) => {
    const out = [];
    const re = /\{([^|}]*)\|([^}]*)\}|\[\[|\]\]/g;
    let i = 0, m;
    while ((m = re.exec(raw))) {
      if (m.index > i) out.push({ type: raw.slice(i, m.index) });
      if (m[0] === "[[") out.push({ mark: "start" });
      else if (m[0] === "]]") out.push({ mark: "end" });
      else out.push({ type: m[1], fix: m[2] });
      i = re.lastIndex;
    }
    if (i < raw.length) out.push({ type: raw.slice(i) });
    return out;
  };

  let stopped = false, timer = 0;
  const wait = (ms) => new Promise((r) => { timer = setTimeout(r, ms); });
  const cursor = document.createElement("span");
  cursor.className = "letter-cursor";
  cursor.setAttribute("aria-hidden", "true");

  const finish = () => {
    stopped = true;
    // This visitor has read the letter (to the end or «Показать целиком»): next time it is simply open.
    try { localStorage.setItem(LETTER_READ, "1"); } catch (e) { /* private mode */ }
    clearTimeout(timer);
    ps.forEach((p, i) => { p.innerHTML = finals[i]; p.classList.remove("typing", "todo"); p.removeAttribute("aria-hidden"); });
    sr.remove();
    cursor.remove();
    card.classList.remove("is-typing");
    skip.hidden = true;
    ready();
  };

  // Follow the cursor down the page while the letter grows. A visitor who scrolls
  // or swipes on their own takes over; following resumes once the cursor is back in view.
  let follow = true;
  const takeOver = () => { follow = false; };
  addEventListener("wheel", takeOver, { passive: true });
  addEventListener("touchmove", takeOver, { passive: true });
  addEventListener("keydown", (e) => { if (/^(Arrow|Page|Home|End| )/.test(e.key)) takeOver(); });
  const title = document.querySelector("#letter h2");
  let lastCheck = 0;
  const keepInView = () => {
    // Measuring the cursor forces a layout, so do it a few times a second, not per letter.
    const now = performance.now();
    if (now - lastCheck < 200 || !cursor.isConnected) return;
    lastCheck = now;
    const r = cursor.getBoundingClientRect(), vh = innerHeight;
    if (!follow) {
      if (r.top > vh * 0.3 && r.bottom < vh * 0.8) follow = true;
      return;
    }
    // Keep the cursor above 80% of the screen. While the heading still fits, scroll no
    // further than bringing it near the top; past that the heading may go.
    let over = r.bottom - vh * 0.8;
    if (over <= 0) return;
    const head = title ? title.getBoundingClientRect().top - 64 : 0;
    if (head > 0 && r.bottom < vh * 0.94) over = Math.min(over, head);
    if (over > 1) scrollBy({ top: Math.ceil(over), behavior: "smooth" });
  };

  const typeInto = async (node, text) => {
    for (const ch of text) {
      if (stopped) return;
      node.data += ch;
      keepInView();
      await wait(jitter(ch === " " ? SPACE : /[,;:–]/.test(ch) ? COMMA : /[.!?…]/.test(ch) ? STOP : CHAR));
    }
  };

  // Empty the sheet at once, while it is still hidden, so the full text never flashes
  // before the typing starts. The sheet then grows with the text, line by line.
  const prepare = () => {
    card.classList.add("is-typing");
    card.prepend(sr);
    ps.forEach((p) => { p.textContent = ""; p.classList.add("todo"); p.setAttribute("aria-hidden", "true"); });
    ps[0].classList.remove("todo");
    ps[0].append(cursor);
  };

  const run = async () => {
    await wait(300);
    for (const p of ps) {
      if (stopped) return;
      p.classList.remove("todo");
      p.classList.add("typing");
      let node = document.createTextNode("");
      p.append(node, cursor);
      let mark = null;
      for (const s of steps(p.dataset.raw)) {
        if (stopped) return;
        if (s.mark === "start") {
          // Type the phrase into its own span, the pen follows once it is done.
          mark = document.createElement("span");
          mark.className = "letter-mark";
          node = document.createTextNode("");
          mark.append(node);
          p.insertBefore(mark, cursor);
          continue;
        }
        if (s.mark === "end") {
          const m = mark;
          m.style.setProperty("--pen", Math.min(1.6, 0.35 + m.textContent.length * 0.022).toFixed(2) + "s");
          requestAnimationFrame(() => requestAnimationFrame(() => m.classList.add("drawn")));
          node = document.createTextNode("");
          p.insertBefore(node, cursor);
          mark = null;
          await wait(jitter(THINK));
          continue;
        }
        await typeInto(node, s.type);
        if (s.fix === undefined || stopped) continue;
        // Notice the slip, erase back to the common prefix, type the fix.
        let k = 0;
        while (k < s.type.length && k < s.fix.length && s.type[k] === s.fix[k]) k++;
        await wait(jitter(THINK));
        for (let n = s.type.length - k; n > 0 && !stopped; n--) {
          node.data = node.data.slice(0, -1);
          await wait(jitter(BACK));
        }
        await typeInto(node, s.fix.slice(k));
      }
      p.classList.remove("typing");
      await wait(jitter(PARA));
    }
    if (!stopped) finish();
  };

  skip.addEventListener("click", finish);
  // Screen readers get the whole text at once, not the letters as they appear.
  const sr = document.createElement("div");
  sr.className = "sr-only";
  sr.textContent = plain.join("\n\n");

  const io = new IntersectionObserver((es) => {
    if (!es.some((e) => e.isIntersecting)) return;
    io.disconnect();
    card.classList.add("shown");
    skip.hidden = false;
    setTimeout(run, 700);
  }, { threshold: 0, rootMargin: "0px 0px -8% 0px" });
  card.classList.add("js-letter");
  prepare();
  io.observe(card);
})();
