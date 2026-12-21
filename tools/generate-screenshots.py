#!/usr/bin/env python3
"""LiquidDock screenshot-style preview renders (1920x1080, 2x supersampled).

Realistic desktop scenes with no headline text, reusing the promo design
system (clear glass dock, blur+refraction, single-icon pop, generic icons).
IMPORTANT: these are RENDERED PREVIEWS for design/listing preparation.
Real Microsoft Store screenshots must be captured on a Windows PC running
the app (backdrop blur toggled OFF so the dock appears in captures).
Run: python3 tools/generate-screenshots.py
Outputs: Assets/Store/Screenshots/Screenshot-0{1,2,3}-*.png + README.md
"""
import os
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Assets", "Store", "Screenshots")
os.makedirs(OUT, exist_ok=True)

# Reuse promo primitives without running its poster generation:
_src = open(os.path.join(ROOT, "tools", "generate-promo-images.py")).read()
_ns = {"__file__": os.path.join(ROOT, "tools", "generate-promo-images.py")}
exec(_src.split("# 1 — Hero")[0], _ns)
SS, W, H = _ns["SS"], _ns["W"], _ns["H"]
wallpaper, draw_dock, icon_tile, ICONS, font = (
    _ns["wallpaper"], _ns["draw_dock"], _ns["icon_tile"], _ns["ICONS"], _ns["font"])


def save(im, name):
    out = im.convert("RGB").resize((1920, 1080), Image.LANCZOS)
    out.save(os.path.join(OUT, name), optimize=True)
    print(name, out.size)


def desktop_icons(im):
    """A few generic desktop shortcut icons, top-left, with labels."""
    d = ImageDraw.Draw(im)
    labels = ["Projects", "Photos", "Music", "Notes"]
    for i, label in enumerate(labels):
        x, y = 56 * SS, (48 + i * 132) * SS
        tile = icon_tile(64 * SS, ICONS[(i * 3) % len(ICONS)])
        im.alpha_composite(tile, (x, y))
        f = font(19, bold=False)
        tw = d.textlength(label, font=f)
        d.text((x + 32 * SS - tw / 2 + 2, y + 72 * SS + 2), label,
               font=f, fill=(0, 0, 0, 160))
        d.text((x + 32 * SS - tw / 2, y + 72 * SS), label,
               font=f, fill=(255, 255, 255, 240))


def floating_taskbar(im):
    """Subtle clear floating taskbar hint below the dock (his setup)."""
    w, h = 760 * SS, 64 * SS
    x0, y0 = (W - w) // 2, H - 92 * SS
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.rounded_rectangle([x0, y0, x0 + w, y0 + h], h // 2,
                        fill=(255, 255, 255, 26), outline=(255, 255, 255, 150),
                        width=2 * SS)
    im.alpha_composite(layer)
    for i in range(6):
        tile = icon_tile(84 * SS, ICONS[(i + (3 if i >= 10 else 0)) % len(ICONS)]).resize((42 * SS, 42 * SS), Image.LANCZOS)
        im.alpha_composite(tile, (x0 + (86 + i * 104) * SS, y0 + 11 * SS))


def tooltip(im, cx, cy, text):
    d = ImageDraw.Draw(im)
    f = font(24, bold=True)
    tw = d.textlength(text, font=f)
    w, h = int(tw + 44 * SS), 52 * SS
    x0, y0 = int(cx * SS - w / 2), int(cy * SS)
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    ld.rounded_rectangle([x0, y0, x0 + w, y0 + h], h // 2,
                         fill=(24, 20, 48, 168), outline=(255, 255, 255, 200),
                         width=2 * SS)
    im.alpha_composite(layer.filter(ImageFilter.GaussianBlur(SS)))
    d = ImageDraw.Draw(im)
    d.text((cx * SS, y0 + h / 2), text, font=f,
           fill=(255, 255, 255, 255), anchor="mm")


# 1 — Desktop, dock above floating taskbar, one icon popped + tooltip
im = wallpaper("dark")
desktop_icons(im)
floating_taskbar(im)
box, centres = draw_dock(im, 960, 918, icon=88, n=8, popped=5, clock="12:41")
tooltip(im, centres[5], 918 - 168, "Chat")
save(im, "Screenshot-01-Desktop-Dock-Pop.png")

# 2 — Launcher open over desktop
im = wallpaper("dark")
desktop_icons(im)
# glass launcher panel
pw, ph = 880 * SS, 640 * SS
px0, py0 = (W - pw) // 2, 150 * SS
panel = Image.new("RGBA", (W, H), (0, 0, 0, 0))
pd = ImageDraw.Draw(panel)
pd.rounded_rectangle([px0, py0 + 16 * SS, px0 + pw, py0 + ph + 16 * SS],
                     44 * SS, fill=(10, 4, 30, 120))
im.alpha_composite(panel.filter(ImageFilter.GaussianBlur(24 * SS)))
panel = Image.new("RGBA", (W, H), (0, 0, 0, 0))
pd = ImageDraw.Draw(panel)
pd.rounded_rectangle([px0, py0, px0 + pw, py0 + ph], 44 * SS,
                     fill=(30, 26, 64, 118), outline=(255, 255, 255, 205),
                     width=3 * SS)
pd.rounded_rectangle([px0 + 8 * SS, py0 + 8 * SS, px0 + pw - 8 * SS,
                      py0 + ph // 3], 40 * SS, fill=(255, 255, 255, 34))
im.alpha_composite(panel)
d = ImageDraw.Draw(im)
# search box
sx0, sy0, sx1, sy1 = px0 + 44 * SS, py0 + 40 * SS, px0 + pw - 44 * SS, py0 + 112 * SS
_sl = Image.new("RGBA", (W, H), (0, 0, 0, 0))
ImageDraw.Draw(_sl).rounded_rectangle([sx0, sy0, sx1, sy1], 36 * SS,
                    fill=(255, 255, 255, 42), outline=(255, 255, 255, 170),
                    width=2 * SS)
im.alpha_composite(_sl); d = ImageDraw.Draw(im)
d.ellipse([sx0 + 30 * SS, sy0 + 22 * SS, sx0 + 58 * SS, sy0 + 50 * SS],
          outline=(255, 255, 255, 230), width=4 * SS)
d.line([sx0 + 54 * SS, sy0 + 46 * SS, sx0 + 68 * SS, sy0 + 60 * SS],
       fill=(255, 255, 255, 230), width=4 * SS)
d.text((sx0 + 88 * SS, (sy0 + sy1) / 2), "Search apps", font=font(28, bold=False),
       fill=(255, 255, 255, 205), anchor="lm")
names = ["Files", "Browser", "Terminal", "Notes", "Settings",
         "Chat", "Music", "Camera", "Mail", "Calendar",
         "Photos", "Maps", "Clock", "Weather", "Store"]
for i, name in enumerate(names):
    col, row = i % 5, i // 5
    cx = px0 + (118 + col * 162) * SS
    cy = py0 + (196 + row * 152) * SS
    tile = icon_tile(84 * SS, ICONS[(i + (3 if i >= 10 else 0)) % len(ICONS)])
    im.alpha_composite(tile, (int(cx - 42 * SS), int(cy - 42 * SS)))
    f = font(21, bold=False)
    tw = d.textlength(name, font=f)
    d.text((cx - tw / 2, cy + 56 * SS), name, font=f,
           fill=(255, 255, 255, 238))
draw_dock(im, 960, 962, icon=80, n=8, popped=None, clock="12:41")
save(im, "Screenshot-02-Launcher-Open.png")

# 3 — Dock over colourful maximized app content (blur/refraction visible)
im = Image.new("RGBA", (W, H), (245, 246, 250, 255))
d = ImageDraw.Draw(im)
# app window chrome
d.rectangle([0, 0, W, 64 * SS], fill=(255, 255, 255, 255))
d.text((36 * SS, 32 * SS), "Gallery", font=font(26, bold=True),
       fill=(40, 38, 60, 255), anchor="lm")
# Windows caption buttons (minimize / maximize / close)
for i, glyph in enumerate(["min", "max", "close"]):
    cx = (1760 + i * 64) * SS
    if glyph == "min":
        d.line([cx - 11 * SS, 32 * SS, cx + 11 * SS, 32 * SS], fill=(60, 58, 80, 255), width=3 * SS)
    elif glyph == "max":
        d.rectangle([cx - 10 * SS, 22 * SS, cx + 10 * SS, 42 * SS], outline=(60, 58, 80, 255), width=3 * SS)
    else:
        d.line([cx - 10 * SS, 22 * SS, cx + 10 * SS, 42 * SS], fill=(60, 58, 80, 255), width=3 * SS)
        d.line([cx - 10 * SS, 42 * SS, cx + 10 * SS, 22 * SS], fill=(60, 58, 80, 255), width=3 * SS)
# colourful photo tiles filling the window
cols = [(255, 150, 90), (90, 170, 255), (150, 90, 255), (70, 220, 170),
        (255, 110, 150), (255, 205, 80), (80, 200, 230), (240, 90, 90),
        (120, 230, 140), (170, 130, 255), (255, 170, 120), (100, 150, 255)]
for i, c in enumerate(cols):
    col, row = i % 4, i // 4
    x0 = (36 + col * 468) * SS; y0 = (92 + row * 330) * SS
    x1, y1 = x0 + 432 * SS, y0 + 294 * SS
    tile = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    td = ImageDraw.Draw(tile)
    td.rounded_rectangle([x0, y0, x1, y1], 28 * SS, fill=c + (255,))
    td.ellipse([x0 + 250 * SS, y0 + 30 * SS, x0 + 400 * SS, y0 + 180 * SS],
               fill=(255, 255, 255, 90))
    td.polygon([(x0, y1), (x0 + 170 * SS, y0 + 130 * SS),
                (x0 + 300 * SS, y1)], fill=(0, 0, 0, 42))
    im.alpha_composite(tile)
draw_dock(im, 960, 962, icon=84, n=8, popped=2, dark=False, clock="12:41")
save(im, "Screenshot-03-Over-App-Blur-Refraction.png")

with open(os.path.join(OUT, "README.md"), "w") as fh:
    fh.write("""# Screenshot previews (rendered — read before uploading)

These three 1920x1080 images are **rendered previews** in the LiquidDock
design system, made for listing preparation and design judgement.

They are **not** captures of the running app. For the Microsoft Store
submission, capture real screenshots on the Windows PC running LiquidDock
(backdrop blur toggled OFF in Settings, otherwise the dock is excluded
from screen capture and will not appear), following the shot list in
`docs/STORE_SUBMISSION.md`. Uploading renders as screenshots would
misrepresent the app (Store policy 10.1).

- Screenshot-01-Desktop-Dock-Pop.png — desktop, dock above floating
  taskbar, single icon popped with lens + tooltip
- Screenshot-02-Launcher-Open.png — all-apps launcher panel over desktop
- Screenshot-03-Over-App-Blur-Refraction.png — dock over colourful
  maximized app content, blur/refraction at the rim
""")
print("README.md written")
