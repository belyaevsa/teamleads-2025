"""Avatars for the named core on the landing: the current Telegram profile photo, else the 2025
avatar of the same name, else none (the page draws initials).

    TG_BOT_TOKEN=... python core_avatars.py private-core-map.json site/static/img/core \
        [--fallback ../2025/hugo-claude/data/profiles.json]     (needs Pillow)

Only reads from Telegram (getUserProfilePhotos, getFile). Photos the person hides from
non-contacts are not returned, and that is respected: no photo means initials. Files are named
by the random id from network_view.py, 160x160 webp; the folder is cleared first.
"""
import argparse, io, json, os, pathlib, sys, urllib.parse, urllib.request
from PIL import Image

ap = argparse.ArgumentParser()
ap.add_argument("map"); ap.add_argument("out")
ap.add_argument("--fallback", help="2025 profiles.json; avatars are looked up next to it")
a = ap.parse_args()
token = os.environ.get("TG_BOT_TOKEN") or sys.exit("TG_BOT_TOKEN is not set")
api = f"https://api.telegram.org/bot{token}"
people = json.load(open(a.map, encoding="utf-8"))
out = pathlib.Path(a.out); out.mkdir(parents=True, exist_ok=True)
for f in out.glob("*.webp"): f.unlink()

old = {}
if a.fallback:
    root = pathlib.Path(a.fallback).resolve().parent.parent / "assets"
    for group in json.load(open(a.fallback, encoding="utf-8")).values():
        for p in group if isinstance(group, list) else []:
            f = root / p.get("avatar", "").lstrip("/")
            if f.is_file(): old[" ".join(p["name"].split()).casefold()] = f


def get(method, **q):
    with urllib.request.urlopen(f"{api}/{method}?{urllib.parse.urlencode(q)}", timeout=20) as r:
        return json.load(r)


def telegram_photo(tgid):
    try:
        ph = get("getUserProfilePhotos", user_id=tgid, limit=1)["result"]["photos"]
        if not ph: return None
        size = min((s for s in ph[0] if s["width"] >= 160), key=lambda s: s["width"], default=ph[0][-1])
        path = get("getFile", file_id=size["file_id"])["result"]["file_path"]
        with urllib.request.urlopen(f"https://api.telegram.org/file/bot{token}/{path}", timeout=20) as r:
            return r.read()
    except Exception as e:  # a user the bot cannot see, a network hiccup: fall back
        print("  telegram:", type(e).__name__, file=sys.stderr)
        return None


def save(raw, dst):
    im = Image.open(io.BytesIO(raw) if isinstance(raw, bytes) else raw).convert("RGB")
    s = min(im.size)
    im = im.crop(((im.width - s) // 2, (im.height - s) // 2, (im.width + s) // 2, (im.height + s) // 2))
    im.resize((160, 160), Image.LANCZOS).save(dst, "webp", quality=82)


got = {"telegram": 0, "2025": 0, "none": 0}
for pid, p in people.items():
    raw = telegram_photo(p["tgid"])
    src = "telegram" if raw else None
    if not raw and p["name"].casefold() in old:
        raw, src = old[p["name"].casefold()], "2025"
    if raw: save(raw, out / f"{pid}.webp")
    got[src or "none"] += 1
print(got)
