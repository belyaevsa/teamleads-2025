"""Local preview for 2026/site: serves the built site and fakes the recap API from a recaps file.

Mirrors the production rules: URLs only ever carry random ids. On start it gives every person a
random login token and every shareable card a random 12-char id, and writes token -> name to
--tokens (keep it outside the repo).

    python3 -I devserver.py <site/public> <recaps.json> <port> --tokens <tokens.tsv>
    open http://127.0.0.1:<port>/me/#t=<token from tokens.tsv>
"""
import argparse, functools, http.server, json, re, secrets, string

ap = argparse.ArgumentParser()
ap.add_argument("site"); ap.add_argument("recaps"); ap.add_argument("port", type=int)
ap.add_argument("--tokens", required=True)
a = ap.parse_args()

ALPHABET = string.ascii_letters + string.digits + "-_"
rid = lambda n: "".join(secrets.choice(ALPHABET) for _ in range(n))
SHAREABLE = ["cover", "voice", "rhythm", "topics", "thread", "trace", "archetype", "community", "summary"]
data = json.load(open(a.recaps, encoding="utf-8"))
users = {}       # token -> user key
state = {}       # user key -> {"share": id, "cards": {type: id}, "public": set()}
by_card, by_share = {}, {}
# A restart keeps the tokens already handed out (matched by name), so open links still work.
old = {}
try:
    for line in open(a.tokens, encoding="utf-8"):
        t, name, *_ = line.rstrip("\n").split("\t"); old[name] = t
except FileNotFoundError:
    pass
with open(a.tokens, "w", encoding="utf-8") as f:
    for u, r in data["users"].items():
        t = old.get(r["name"]) or secrets.token_urlsafe(32); users[t] = u
        s = {"share": rid(10), "cards": {k: rid(12) for k in SHAREABLE}, "public": set()}
        state[u] = s; by_share[s["share"]] = u
        for k, cid in s["cards"].items(): by_card[cid] = (u, k)
        f.write(f"{t}\t{r['name']}\t{r['archetype']}\t{r['voice']['messages']}\n")
    # A reader: a member with no messages in the chat, to preview the reader cards.
    reader_token = old.get("Читатель Демо") or secrets.token_urlsafe(32)
    f.write(f"{reader_token}\tЧитатель Демо\t–\t0\n")


def sanitized(u):
    r = json.loads(json.dumps(data["users"][u]))
    for p in r.get("people", []): p.pop("user_tgid", None)
    return r


def card_data(u, k):
    r = sanitized(u)
    t = r.get("topics") or {}
    return {"cover": {"first_name": r["first_name"], "member_since": r["member_since"]}, "voice": r["voice"],
            "rhythm": r["rhythm"], "topics": r["topics"], "thread": r["top_thread"], "trace": r["trace"],
            "archetype": r["archetype"], "community": data["community"],
            "summary": {"archetype": r["archetype"], "messages": r["voice"]["messages"], "light": r["voice"]["light"],
                        "active_days": r["voice"]["active_days"],
                        "top_topic": (t.get("top") or [{}])[0].get("title")}}[k]


def cards(u):
    s = state[u]
    return [{"type": k, "id": cid, "public": k in s["public"]} for k, cid in s["cards"].items()]


class H(http.server.SimpleHTTPRequestHandler):
    def _json(self, obj, code=200):
        b = json.dumps(obj, ensure_ascii=False).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def _body(self):
        return json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))) or b"{}")

    def do_POST(self):
        if self.path != "/api/recap/me": return self._json({}, 404)
        t = self._body().get("token", "")
        if t == reader_token:  # someone who has not written in the chat: no recap, reader cards
            return self._json({"year": 2026, "community": data["community"], "recap": None, "cards": [], "shareId": None})
        u = users.get(t)
        if not u: return self._json({}, 401)
        self._json({"year": 2026, "community": data["community"], "recap": sanitized(u),
                    "cards": cards(u), "shareId": state[u]["share"]})

    def do_PUT(self):
        b = self._body(); u = users.get(b.get("token", ""))
        if not u: return self._json({}, 401)
        want = set(b.get("publicCards", []))
        if not want <= set(SHAREABLE): return self._json({"error": "unknown card"}, 400)
        state[u]["public"] = want
        self._json({"cards": cards(u), "shareId": state[u]["share"]})

    def do_GET(self):
        m = re.fullmatch(r"/api/recap/card/([\w-]+)", self.path)
        if m:
            hit = by_card.get(m.group(1))
            if not hit or hit[1] not in state[hit[0]]["public"]: return self._json({}, 404)
            u, k = hit; r = data["users"][u]
            return self._json({"year": 2026, "type": k, "firstName": r["first_name"], "archetype": r["archetype"], "data": card_data(u, k)})
        m = re.fullmatch(r"/api/recap/shared/([\w-]+)", self.path)
        if m:
            u = by_share.get(m.group(1))
            if not u: return self._json({}, 404)
            r = data["users"][u]
            return self._json({"year": 2026, "firstName": r["first_name"], "archetype": r["archetype"],
                               "cards": {k: card_data(u, k) for k in state[u]["public"]}})
        return super().do_GET()

    def log_message(self, *args): pass


print(f"serving on http://127.0.0.1:{a.port} – tokens in {a.tokens}")
http.server.ThreadingHTTPServer(("127.0.0.1", a.port), functools.partial(H, directory=a.site)).serve_forever()
