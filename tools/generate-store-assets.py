#!/usr/bin/env python3
"""Generate Microsoft Store / MSIX visual assets for LiquidDock.

Artwork: clear liquid-glass dock pill (bright specular rim, translucent
body, colourful app dots, one popped icon) over a deep purple/pink/blue
gradient — matching the app's material, drawn programmatically so every
size is crisp. Run: python3 tools/generate-store-assets.py
Outputs to Assets/Store/.
"""
from PIL import Image, ImageDraw, ImageFilter
import os

OUT = os.path.join(os.path.dirname(__file__), "..", "Assets", "Store")
os.makedirs(OUT, exist_ok=True)
S = 4  # supersample factor


def gradient(w, h, stops):
    """Vertical gradient through (pos, (r,g,b)) stops."""
    img = Image.new("RGB", (1, h))
    px = img.load()
    for y in range(h):
        t = y / max(h - 1, 1)
        for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
            if p0 <= t <= p1:
                f = (t - p0) / max(p1 - p0, 1e-6)
                px[0, y] = tuple(int(c0[i] + (c1[i] - c0[i]) * f) for i in range(3))
                break
    return img.resize((w, h))


def wallpaper(w, h):
    """Purple/pink/blue gradient with a soft glowing orb, like the
    reference desktop wallpaper."""
    img = gradient(w, h, [(0.0, (24, 16, 64)), (0.45, (88, 28, 135)),
                          (0.75, (176, 38, 120)), (1.0, (64, 20, 70))])
    orb = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(orb)
    r = int(min(w, h) * 0.62)
    cx, cy = w // 2, int(h * 0.34)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(255, 90, 180, 110))
    orb = orb.filter(ImageFilter.GaussianBlur(min(w, h) // 8))
    img = Image.alpha_composite(img.convert("RGBA"), orb)
    # bright rim arc on the orb
    arc = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(arc)
    d.arc([cx - r, cy - r, cx + r, cy + r], start=15, end=165,
          fill=(255, 190, 220, 200), width=max(2, min(w, h) // 90))
    arc = arc.filter(ImageFilter.GaussianBlur(2))
    return Image.alpha_composite(img, arc)


DOTS = [(245, 180, 60), (60, 170, 245), (70, 210, 140),
        (245, 100, 90), (170, 120, 250), (90, 220, 220)]


def draw_dock(img, cx, cy, width, popped=2):
    """Clear glass pill centred at (cx, cy) with app dots; one popped."""
    h = int(width * 0.20)
    x0, y0, x1, y1 = cx - width // 2, cy - h // 2, cx + width // 2, cy + h // 2
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    # soft shadow
    d.rounded_rectangle([x0, y0 + h // 7, x1, y1 + h // 7], radius=h // 2,
                        fill=(0, 0, 20, 90))
    layer = layer.filter(ImageFilter.GaussianBlur(h // 9))
    img.alpha_composite(layer)
    # glass on its own layer, alpha-composited so the body stays CLEAR
    glass = Image.new("RGBA", img.size, (0, 0, 0, 0))
    g = ImageDraw.Draw(glass)
    g.rounded_rectangle([x0, y0, x1, y1], radius=h // 2,
                        fill=(255, 255, 255, 30))
    # gloss: soft ellipse clipped to the pill
    gloss = Image.new("RGBA", img.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(gloss)
    gd.ellipse([x0 + width * 0.06, y0 - h * 0.55, x1 - width * 0.06, y0 + h * 0.45],
               fill=(255, 255, 255, 52))
    gloss = gloss.filter(ImageFilter.GaussianBlur(h // 10))
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([x0, y0, x1, y1], radius=h // 2, fill=255)
    glass.alpha_composite(Image.composite(gloss, Image.new("RGBA", img.size, (0, 0, 0, 0)), mask))
    g = ImageDraw.Draw(glass)
    g.rounded_rectangle([x0, y0, x1, y1], radius=h // 2,
                        outline=(255, 255, 255, 235), width=max(2, h // 30))
    g.rounded_rectangle([x0 + 5, y0 + 5, x1 - 5, y1 - 5], radius=h // 2 - 5,
                        outline=(255, 255, 255, 70), width=max(1, h // 70))
    img.alpha_composite(glass)
    d = ImageDraw.Draw(img, "RGBA")
    # app dots
    n = len(DOTS)
    cell = width / (n + 0.6)
    for i, c in enumerate(DOTS):
        dx = x0 + cell * (i + 0.8)
        r = h * (0.34 if i == popped else 0.26)
        dy = cy - (h * 0.22 if i == popped else 0)
        if i == popped:  # lens bubble behind popped icon (own layer: clear)
            bubble = Image.new("RGBA", img.size, (0, 0, 0, 0))
            bd = ImageDraw.Draw(bubble)
            bd.ellipse([dx - r * 1.45, dy - r * 1.45, dx + r * 1.45, dy + r * 1.45],
                       fill=(255, 255, 255, 36), outline=(255, 255, 255, 210),
                       width=max(2, h // 90))
            img.alpha_composite(bubble)
            d = ImageDraw.Draw(img, "RGBA")
        d.rounded_rectangle([dx - r, dy - r, dx + r, dy + r], radius=r * 0.42,
                            fill=c + (255,))
        d.ellipse([dx - r * 0.45, dy - r * 0.62, dx + r * 0.1, dy - r * 0.18],
                  fill=(255, 255, 255, 120))
        # running dot
        d.ellipse([dx - 3, y1 - h * 0.14, dx + 3, y1 - h * 0.14 + 6],
                  fill=(255, 255, 255, 230))
    return img


_APP_ICON = None
def _app_icon():
    global _APP_ICON
    if _APP_ICON is None:
        import importlib.util
        spec = importlib.util.spec_from_file_location(
            "app_icon", os.path.join(os.path.dirname(__file__), "generate-app-icon.py"))
        _APP_ICON = importlib.util.module_from_spec(spec); spec.loader.exec_module(_APP_ICON)
    return _APP_ICON

def square_icon(size):
    # Same artwork as the app icon so Store/taskbar/app match exactly.
    return _app_icon().draw_icon(size)


def wide(w, h, dock_frac=0.78, cy_frac=0.58):
    # Same design system as app icon: real-feel icons + prominent name.
    return _app_icon().draw_wide(w, h)


def save(img, name):
    img.convert("RGBA").save(os.path.join(OUT, name))
    print(name, img.size)


# MSIX tile/logo set (scale-100 base names; manifest references these,
# scale variants below let Windows pick sharper assets at high DPI)
BASES = {"Square44x44Logo": 44, "Square71x71Logo": 71,
         "Square150x150Logo": 150, "Square310x310Logo": 310,
         "StoreLogo": 50}
for name, size in BASES.items():
    save(square_icon(size), f"{name}.png")
    for scale in (125, 150, 200, 400):
        save(square_icon(round(size * scale / 100)),
             f"{name}.scale-{scale}.png")
# taskbar/Alt-Tab target sizes for Square44x44
for t in (16, 24, 32, 48, 256):
    save(square_icon(t), f"Square44x44Logo.targetsize-{t}.png")
    save(square_icon(t), f"Square44x44Logo.targetsize-{t}_altform-unplated.png")

save(wide(310, 150), "Wide310x150Logo.png")
for scale in (125, 150, 200, 400):
    save(wide(round(310 * scale / 100), round(150 * scale / 100)),
         f"Wide310x150Logo.scale-{scale}.png")

# Splash screen (620x300 base; app does not show one, included for
# completeness if the manifest ever enables it)
save(wide(620, 300, dock_frac=0.62, cy_frac=0.55), "SplashScreen.png")

# Store listing logo 300x300 (heroes/promo: tools/generate-promo-images.py)
save(square_icon(300), "StoreListingLogo-300x300.png")
print("done ->", os.path.normpath(OUT))
