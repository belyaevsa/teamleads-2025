// Founder's letter: the sheet slides in, then the text types itself about 3–4 times
// faster than a person types, replaying the author's own typos and their fixes.
// Markup in data-raw: {typed|final}. Without JS, with reduced motion or after
// «Показать письмо целиком», the page shows the final text that Hugo rendered.
(() => {
  const card = document.getElementById("letter-card");
  if (!card) return;
  const ps = [...card.querySelectorAll("p[data-raw]")];
  const skip = document.getElementById("letter-skip");
  const RM = matchMedia("(prefers-reduced-motion: reduce)").matches;
  if (RM || !("IntersectionObserver" in window)) { card.classList.add("shown"); return; }

  const finals = ps.map((p) => p.textContent);
  // A person types about 4–5 characters a second; we type about 3.5 times faster.
  const CHAR = 62, SPACE = 45, COMMA = 210, STOP = 420, PARA = 650, THINK = 380, BACK = 55;
  const jitter = (ms) => ms * (0.6 + Math.random() * 0.8);

  // Parse "text {typed|final} text" into steps.
  const steps = (raw) => {
    const out = [];
    const re = /\{([^|}]*)\|([^}]*)\}/g;
    let i = 0, m;
    while ((m = re.exec(raw))) {
      if (m.index > i) out.push({ type: raw.slice(i, m.index) });
      out.push({ type: m[1], fix: m[2] });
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
    ps.forEach((p, i) => { p.textContent = finals[i]; p.classList.remove("typing", "todo"); p.removeAttribute("aria-hidden"); });
    sr.remove();
    cursor.remove();
    card.classList.remove("is-typing");
    card.style.minHeight = "";
    skip.hidden = true;
  };

  const typeInto = async (node, text) => {
    for (const ch of text) {
      if (stopped) return;
      node.data += ch;
      await wait(jitter(ch === " " ? SPACE : /[,;:–]/.test(ch) ? COMMA : /[.!?…]/.test(ch) ? STOP : CHAR));
    }
  };

  const run = async () => {
    // Keep the sheet at its final height so the page below does not jump.
    card.style.minHeight = card.offsetHeight + "px";
    card.classList.add("is-typing");
    card.prepend(sr);
    ps.forEach((p) => { p.textContent = ""; p.classList.add("todo"); p.setAttribute("aria-hidden", "true"); });
    skip.hidden = false;
    await wait(500);
    for (const p of ps) {
      if (stopped) return;
      p.classList.remove("todo");
      p.classList.add("typing");
      const node = document.createTextNode("");
      p.append(node, cursor);
      for (const s of steps(p.dataset.raw)) {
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
  sr.textContent = finals.join("\n\n");

  const io = new IntersectionObserver((es) => {
    if (!es.some((e) => e.isIntersecting)) return;
    io.disconnect();
    card.classList.add("shown");
    setTimeout(run, 700);
  }, { threshold: 0, rootMargin: "0px 0px -25% 0px" });
  card.classList.add("js-letter");
  io.observe(card);
})();
