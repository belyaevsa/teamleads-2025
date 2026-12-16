// Yandex.Metrika – the teamleads.kz counter, loaded only after consent (an external file: the CSP allows
// no inline scripts). The landing asks; the personal pages (/me/, /r/) never show the banner over a story
// and count only someone who already agreed, and then in a private mode:
//  – no webvisor and no click map: the cards show names, quotes and a private card;
//  – the hit carries the path only: the part after # holds the personal login token or card id.
(() => {
  const ID = 106055675;
  const KEY = "tl_cookie_consent"; // the same key as teamleads.kz ("1" agreed, "0" declined)
  const personal = document.body.classList.contains("app"); // /me/ and /r/
  const get = () => { try { return localStorage.getItem(KEY); } catch { return null; } };
  const set = (v) => { try { localStorage.setItem(KEY, v); } catch { /* storage blocked */ } };

  function load() {
    if (window.__tlMetrika) return;
    window.__tlMetrika = true;
    window.ym = window.ym || function () { (window.ym.a = window.ym.a || []).push(arguments); };
    window.ym.l = Date.now();
    const s = document.createElement("script");
    s.async = true; s.src = `https://mc.yandex.ru/metrika/tag.js?id=${ID}`;
    document.head.append(s);
    if (personal) {
      // defer: no automatic hit (it would carry the full address); one hit by hand, path only, and no
      // bounce timer, which reports with the current address too
      window.ym(ID, "init", { defer: true, webvisor: false, clickmap: false, trackLinks: false, trackHash: false, accurateTrackBounce: false });
      window.ym(ID, "hit", location.origin + location.pathname, { title: document.title });
    } else {
      window.ym(ID, "init", { ssr: true, webvisor: true, clickmap: true, accurateTrackBounce: true, trackLinks: true });
    }
  }
  // goals without ids or personal data: window.tlGoal("itogi_click", { placement: "hero" })
  // (landing only: a goal may report the current address, which on /me/ holds the token)
  window.tlGoal = (name, params) => { if (!personal && window.__tlMetrika && window.ym) window.ym(ID, "reachGoal", name, params || {}); };

  const state = get();
  if (state === "1") return load();
  if (state === "0" || personal) return;

  const box = document.createElement("div");
  box.className = "consent"; box.setAttribute("role", "dialog"); box.setAttribute("aria-label", "Согласие на cookie");
  box.innerHTML = `<p>Мы используем cookie и <b>Яндекс.Метрику</b>, чтобы понимать, как читают итоги, и делать их лучше. Личные карточки Метрика не записывает.</p>
    <div class="consent-btns"><button type="button" class="btn" data-ok>Принять</button><button type="button" class="consent-no" data-no>Без метрики</button></div>`;
  const close = () => { box.classList.add("out"); setTimeout(() => box.remove(), 220); };
  box.querySelector("[data-ok]").addEventListener("click", () => { set("1"); load(); close(); });
  box.querySelector("[data-no]").addEventListener("click", () => { set("0"); close(); });
  const show = () => document.body.append(box);
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", show); else show();
})();
