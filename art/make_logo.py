#!/usr/bin/env python3
"""Draws the RDR2 Redux wordmark: an italic "Redux" under a spaced-out "RDR2", in the
website's colours (near-black, bone, brass, ember).

Writes, in art/: header-1300x372.png (README, installer, Nexus header), logo-1920x1080.png
(Nexus main image), logo-1024.png (square), icon-1024.png and icon.ico (installer), and
setup-cover.jpg (the setup video's poster frame), then copies the website's files to
docs/assets/.

Fonts (in art/fonts): TeX Gyre Pagella (GUST Font License) and Oswald (SIL OFL).
Run: python3 art/make_logo.py"""
import shutil
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
DOCS = HERE.parent / "docs" / "assets"
ITALIC = str(HERE / "fonts/texgyrepagella-italic.otf")
BOLD_ITALIC = str(HERE / "fonts/texgyrepagella-bolditalic.otf")
OSWALD = str(HERE / "fonts/Oswald.ttf")

INK = (10, 9, 8)
LIFT = (31, 24, 18)
BONE = (239, 231, 214)
BONE_DIM = (194, 183, 163)
BRASS = (201, 161, 90)
EMBER = (207, 51, 32)


def oswald(size, weight=600):
    f = ImageFont.truetype(OSWALD, int(size))
    try:
        f.set_variation_by_axes([weight])
    except Exception:
        pass
    return f


def ground(w, h, lift=1.0):
    """Near-black with a warm lift at the top centre, like the website's background."""
    img = Image.new("RGB", (w, h), INK)
    glow = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(glow)
    steps = 60
    for i in range(steps):
        t = i / steps
        rx, ry = w * (0.75 - 0.6 * t), h * (0.75 - 0.6 * t)
        d.ellipse([w / 2 - rx, -ry * 0.55, w / 2 + rx, ry * 1.1], fill=int(255 * t * lift))
    return Image.composite(Image.new("RGB", (w, h), LIFT), img, glow.resize((w, h)))


def grain(img):
    noise = Image.effect_noise(img.size, 18).convert("RGB")
    return Image.blend(img, noise, 0.03)


def spaced(d, cx, y, text, font, fill, spacing):
    """Text centred on cx with extra letter spacing; y is the top."""
    w = sum(d.textlength(c, font=font) for c in text) + spacing * (len(text) - 1)
    x = cx - w / 2
    for c in text:
        d.text((x, y), c, font=font, fill=fill)
        x += d.textlength(c, font=font) + spacing


def centred(d, cx, cy, text, font, fill):
    """Text whose ink box is centred on (cx, cy)."""
    l, t, r, b = d.textbbox((0, 0), text, font=font)
    d.text((cx - (l + r) / 2, cy - (t + b) / 2), text, font=font, fill=fill)


def wordmark(d, cx, top, size, tagline=None):
    """RDR2 / Redux / ember rule / tagline, stacked from `top`. size = height of "Redux"."""
    spaced(d, cx, top, "RDR2", oswald(size * 0.19), BRASS, size * 0.11)
    redux = ImageFont.truetype(ITALIC, int(size * 1.05))
    centred(d, cx, top + size * 0.82, "Redux", redux, BONE)
    rule_y = top + size * 1.45
    d.rectangle([cx - size * 0.16, rule_y, cx + size * 0.16, rule_y + max(2, size * 0.012)], fill=EMBER)
    if tagline:
        spaced(d, cx, rule_y + size * 0.12, tagline, oswald(size * 0.12, 500), BONE_DIM, size * 0.03)
    return rule_y + size * 0.3


def render(w, h, size):
    S = 2
    img = ground(w * S, h * S)
    d = ImageDraw.Draw(img)
    total = size * 1.75   # RDR2 to the tagline
    wordmark(d, w * S / 2, (h * S - total * S) / 2, size * S, "STORY CO-OP, REWORKED")
    return grain(img.resize((w, h), Image.LANCZOS))


def render_banner(w=1300, h=372):
    S = 2
    img = ground(w * S, h * S, 0.8)
    d = ImageDraw.Draw(img)
    size = 172
    wordmark(d, w * S / 2, (h - size * 1.75) / 2 * S, size * S, "STORY CO-OP, REWORKED")
    return grain(img.resize((w, h), Image.LANCZOS))


def render_cover(w=1280, h=720):
    """The setup video's poster frame."""
    S = 2
    img = ground(w * S, h * S)
    d = ImageDraw.Draw(img)
    size = 250
    end = wordmark(d, w * S / 2, (h - size * 1.75) / 2 * S - 30 * S, size * S)
    spaced(d, w * S / 2, end + 6 * S, "SETUP GUIDE", oswald(34 * S, 500), BONE_DIM, 12 * S)
    return grain(img.resize((w, h), Image.LANCZOS))


def render_icon(size=1024):
    """An italic R over a short ember bar. Below 48 px the bold italic, so it doesn't fade."""
    S = 4 if size < 64 else 2
    W = size * S
    img = Image.new("RGB", (W, W), INK) if size < 64 else ground(W, W, 0.7)
    d = ImageDraw.Draw(img)
    bold = size < 48
    font = ImageFont.truetype(BOLD_ITALIC if bold else ITALIC, int(W * (0.92 if bold else 0.86)))
    centred(d, W * 0.5, W * (0.44 if bold else 0.45), "R", font, BONE)
    bar_h = W * (0.07 if bold else 0.03)
    y = W * (0.86 if bold else 0.84)
    d.rectangle([W * 0.28, y, W * 0.72, y + bar_h], fill=EMBER)
    img = img.resize((size, size), Image.LANCZOS)
    return img if size < 64 else grain(img)


if __name__ == "__main__":
    out = {
        "header-1300x372.png": render_banner(),
        "logo-1920x1080.png": render(1920, 1080, 420),
        "logo-1024.png": render(1024, 1024, 300),
        "icon-1024.png": render_icon(1024),
    }
    for name, img in out.items():
        img.save(HERE / name, optimize=True)
    render_cover().save(HERE / "setup-cover.jpg", quality=88)
    sizes = [16, 24, 32, 48, 64, 128, 256]
    icons = [render_icon(s) for s in sizes]
    icons[-1].save(HERE / "icon.ico", sizes=[(s, s) for s in sizes], append_images=icons[:-1])
    for name in ("header-1300x372.png", "icon-1024.png", "setup-cover.jpg"):
        shutil.copyfile(HERE / name, DOCS / name)
    print("wrote", ", ".join(list(out) + ["setup-cover.jpg", "icon.ico"]), "and copied the website's files")
