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
  // The letter is done (typed or skipped): show the link and the rest of the page.
  const ready = () => {
    if (prev) prev.classList.add("ready");
    const root = document.documentElement;
    if (root.classList.contains("letter-done")) return;
    root.classList.add("letter-done");
    // Sections were display:none, let the charts measure themselves again.
    requestAnimationFrame(() => dispatchEvent(new Event("resize")));
  };
  if (RM || !("IntersectionObserver" in window)) { card.classList.add("shown"); ready(); document.documentElement.classList.remove("letter-wait"); return; }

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
    clearTimeout(timer);
    ps.forEach((p, i) => { p.innerHTML = finals[i]; p.classList.remove("typing", "todo"); p.removeAttribute("aria-hidden"); });
    sr.remove();
    cursor.remove();
    card.classList.remove("is-typing");
    skip.hidden = true;
    ready();
  };

  const typeInto = async (node, text) => {
    for (const ch of text) {
      if (stopped) return;
      node.data += ch;
      await wait(jitter(ch === " " ? SPACE : /[,;:–]/.test(ch) ? COMMA : /[.!?…]/.test(ch) ? STOP : CHAR));
    }
  };

  const run = async () => {
    // The sheet grows with the text, line by line.
    card.classList.add("is-typing");
    card.prepend(sr);
    ps.forEach((p) => { p.textContent = ""; p.classList.add("todo"); p.setAttribute("aria-hidden", "true"); });
    skip.hidden = false;
    await wait(500);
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
    setTimeout(run, 700);
  }, { threshold: 0, rootMargin: "0px 0px -25% 0px" });
  card.classList.add("js-letter");
  io.observe(card);
})();
