"""Install generated art into the site and draw the 1200x630 share-preview cards.

    python install.py <picked pngs: hero.png, act-*.png, arch-<slug>.png, ...> <2026/site> <fonts dir with Inter-*.ttf>

Needs Pillow. The preview shows the archetype's user-facing title (archetypes.yaml `title`),
never the internal key.
"""
import sys, os, re
from PIL import Image, ImageDraw, ImageFont
pick, site, fonts = sys.argv[1], sys.argv[2], sys.argv[3]
arche, slug = {}, None
for line in open(os.path.join(site, "data/archetypes.yaml"), encoding="utf-8"):
    m = re.match(r"^\s+slug:\s*(\S+)", line)
    if m: slug = m.group(1)
    m = re.match(r'^\s+title:\s*"(.+)"', line)
    if m and slug: arche[slug] = m.group(1)
arche["community"] = "Наш 2026"
for f in os.listdir(pick):
    name = f[:-4]; im = Image.open(os.path.join(pick, f)).convert("RGB")
    if name.startswith("arch-"):
        im.resize((720, 720), Image.LANCZOS).save(f"{site}/static/img/arch/{name[5:]}.webp", quality=84)
    else:
        w = 1800 if name == "hero" else 1400
        im.resize((w, round(im.height * w / im.width)), Image.LANCZOS).save(f"{site}/static/img/scenes/{name}.webp", quality=82)
# OG cards 1200x630
bg = (18, 34, 43); gold = (254, 197, 12); paper = (245, 244, 238); muted = (150, 170, 180)
big = ImageFont.truetype(f"{fonts}/Inter-Bold.ttf", 76)
small = ImageFont.truetype(f"{fonts}/Inter-Regular.ttf", 30)
tiny = ImageFont.truetype(f"{fonts}/Inter-Bold.ttf", 24)
for slug, title in arche.items():
    og = Image.new("RGB", (1200, 630), bg)
    art = Image.open(os.path.join(pick, f"arch-{slug}.png")).convert("RGB").resize((630, 630), Image.LANCZOS)
    og.paste(art, (0, 0))
    d = ImageDraw.Draw(og)
    d.text((680, 150), "ТИМЛИД НЕ КОДИТ · ИТОГИ 2026", font=tiny, fill=gold)
    words, lines, cur = title.split(), [], ""
    font = big
    if max(d.textlength(w, font=big) for w in words) > 470:  # one long word: smaller type, not a broken line
        font = ImageFont.truetype(f"{fonts}/Inter-Bold.ttf", 64)
    for w in words:
        if cur and d.textlength(cur + " " + w, font=font) > 470: lines.append(cur); cur = w
        else: cur = (cur + " " + w).strip()
    lines.append(cur)
    y = 210
    for l in lines:
        d.text((680, y), l, font=font, fill=paper); y += 92 if font is big else 78
    d.text((680, y + 30), "Собери свой год:", font=small, fill=muted)
    d.text((680, y + 72), "2026.teamleads.kz", font=small, fill=paper)
    og.save(f"{site}/static/img/og/{slug}.png", optimize=True)
og = Image.open(os.path.join(pick, "hero.png")).convert("RGB")
w = round(og.width * 630 / og.height)
og = og.resize((w, 630), Image.LANCZOS)
og.crop(((w - 1200) // 2, 0, (w - 1200) // 2 + 1200, 630)).save(f"{site}/static/img/og/site.png", optimize=True)
print("archetypes:", len(arche))
