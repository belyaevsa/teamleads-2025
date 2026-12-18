// Light or dark for the landing, before the first paint (loaded in <head>, not deferred): the
// visitor's choice from the switch, else the system setting. The personal story pages do not load it.
(() => {
  const root = document.documentElement;
  let saved = null;
  try { saved = localStorage.getItem("theme"); } catch { /* storage blocked */ }
  const system = () => (matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark");
  const apply = (t) => { root.dataset.theme = t; document.dispatchEvent(new CustomEvent("themechange", { detail: t })); };
  apply(saved || system());
  matchMedia("(prefers-color-scheme: light)").addEventListener("change", () => { if (!saved) apply(system()); });
  window.toggleTheme = () => {
    const next = root.dataset.theme === "light" ? "dark" : "light";
    saved = next;
    try { localStorage.setItem("theme", next); } catch { /* storage blocked */ }
    apply(next);
    const m = document.querySelector('meta[name="theme-color"]');
    if (m) m.content = next === "light" ? "#F6F4EE" : "#12222B";
  };
})();

// Founder's letter: hide it (and the link under it) before the first paint, so the
// full text does not flash before letter.js starts typing. If letter.js never
// runs, show everything after a few seconds.
// The rest of the page waits for the letter too (see .letter-wait in site.css), unless the
// visitor came by a link to a section: then everything is shown at once.
const deepLink = /^#(?!top$|letter$)./.test(location.hash);
// A visitor who has already read the letter (typed to the end or «Показать целиком») gets it open.
let letterRead = false;
try { letterRead = localStorage.getItem("tnk2026-letter-read") === "1"; } catch (e) { /* private mode */ }
if (!deepLink && !letterRead && !matchMedia("(prefers-reduced-motion: reduce)").matches) {
  const root = document.documentElement;
  root.classList.add("letter-wait");
  setTimeout(() => { if (!document.querySelector(".letter-card.js-letter")) root.classList.remove("letter-wait"); }, 6000);
}
