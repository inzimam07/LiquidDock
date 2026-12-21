#!/usr/bin/env python3
"""LiquidDock app icon — beautiful liquid-glass dock, real-feel app icons,
app name perfectly visible.

Master: rich purple->magenta->blue tile, large clear glass capsule with
specular rim/gloss, six detailed miniature app icons inside their own
gradient containers (folder, browser, chat popped in a lens bubble,
terminal, settings gear, music), running dots, and "LiquidDock" in large
bold white type below the dock. Small sizes (<=96) simplify to pill + 3
icons (name returns at >=128 where it is legible).
Run: python3 tools/generate-app-icon.py
Outputs: Assets/liquiddock.png (1024), Assets/liquiddock.ico (multi-size).
"""
import math, os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONT_BOLD = "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf"
if not os.path.exists(FONT_BOLD):
    FONT_BOLD = "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"


# ---------------------------------------------------------------- backdrop
def _gradient(w, h):
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    t = np.clip((x / w) * 0.42 + (y / h) * 0.78, 0, 1)
    stops = [(0.0, (38, 18, 110)), (0.36, (104, 28, 168)),
             (0.66, (204, 42, 146)), (1.0, (44, 62, 198))]
    img = np.zeros((h, w, 3), np.float32)
    for i in range(len(stops) - 1):
        t0, c0 = stops[i]; t1, c1 = stops[i + 1]
        m = (t >= t0) & (t <= t1)
        f = np.where(m, (t - t0) / max(t1 - t0, 1e-6), 0)
        for ch in range(3):
            img[..., ch] = np.where(m, c0[ch] + (c1[ch] - c0[ch]) * f, img[..., ch])
    xn, yn = x / w, y / h
    for cx, cy, r, col, amp in [(0.66, 0.24, 0.52, (255, 116, 205), 0.55),
                                (0.10, 0.90, 0.52, (66, 124, 255), 0.5),
                                (0.50, 0.52, 0.42, (255, 170, 220), 0.22)]:
        d = np.sqrt((xn - cx) ** 2 + (yn - cy) ** 2)
        g = np.exp(-(d / r) ** 2) * amp
        for ch in range(3):
            img[..., ch] += (col[ch] - img[..., ch]) * g
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").convert("RGBA")


def _arc(im, cx, cy, r, width, alpha=120):
    layer = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).ellipse([cx - r, cy - r, cx + r, cy + r],
                                  outline=(255, 196, 228, alpha), width=width)
    im.alpha_composite(layer.filter(ImageFilter.GaussianBlur(max(2, width // 2))))


# ------------------------------------------------------------ icon containers
def _tile(size, top, bottom):
    """Rounded-square container with vertical gradient, gloss, rim, shadow."""
    s = size
    grad = np.zeros((s, s, 4), np.uint8)
    for ch in range(3):
        grad[..., ch] = np.linspace(top[ch], bottom[ch], s, dtype=np.float32)[:, None]
    grad[..., 3] = 255
    tile = Image.fromarray(grad, "RGBA")
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * 0.30), fill=255)
    tile.putalpha(mask)
    gloss = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(gloss).ellipse([-s * 0.15, -s * 0.55, s * 1.05, s * 0.42],
                                  fill=(255, 255, 255, 66))
    gloss = gloss.filter(ImageFilter.GaussianBlur(max(2, s // 18)))
    gloss.putalpha(Image.composite(gloss.split()[3], Image.new("L", (s, s), 0), mask))
    tile.alpha_composite(gloss)
    d = ImageDraw.Draw(tile, "RGBA")
    d.rounded_rectangle([1, 1, s - 2, s - 2], radius=int(s * 0.30),
                        outline=(255, 255, 255, 110), width=max(2, s // 64))
    return tile


def _paste_icon(im, tile, cx, cy):
    s = tile.width
    sh = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle(
        [cx - s / 2, cy - s / 2 + s * 0.07, cx + s / 2, cy + s / 2 + s * 0.07],
        radius=int(s * 0.30), fill=(10, 2, 34, 120))
    im.alpha_composite(sh.filter(ImageFilter.GaussianBlur(max(2, s // 16))))
    im.alpha_composite(tile, (int(cx - s / 2), int(cy - s / 2)))


def icon_folder(s):
    t = _tile(s, (255, 214, 92), (245, 158, 32)); d = ImageDraw.Draw(t, "RGBA")
    # back folder + tab
    d.rounded_rectangle([s*0.13, s*0.30, s*0.52, s*0.46], radius=s*0.06, fill=(214, 128, 18, 255))
    d.rounded_rectangle([s*0.13, s*0.38, s*0.87, s*0.76], radius=s*0.08, fill=(232, 148, 26, 255))
    # paper
    d.rounded_rectangle([s*0.24, s*0.34, s*0.76, s*0.66], radius=s*0.04, fill=(255, 252, 244, 255))
    for i, yy in enumerate((0.44, 0.52, 0.60)):
        d.line([s*0.32, s*yy, s*(0.68 - i*0.07), s*yy], fill=(170, 180, 200, 255), width=max(2, int(s*0.035)))
    # front flap
    d.rounded_rectangle([s*0.13, s*0.50, s*0.87, s*0.78], radius=s*0.09, fill=(255, 196, 64, 255))
    d.rounded_rectangle([s*0.13, s*0.50, s*0.87, s*0.60], radius=s*0.09, fill=(255, 222, 130, 255))
    return t


def icon_browser(s):
    t = _tile(s, (56, 189, 248), (37, 99, 235)); d = ImageDraw.Draw(t, "RGBA")
    cx = cy = s / 2; r = s * 0.315
    d.ellipse([cx-r, cy-r, cx+r, cy+r], fill=(224, 242, 254, 255), outline=(255,255,255,255), width=max(2, int(s*0.03)))
    d.ellipse([cx-r*0.46, cy-r, cx+r*0.46, cy+r], outline=(37, 99, 235, 255), width=max(2, int(s*0.032)))
    d.line([cx-r, cy, cx+r, cy], fill=(37, 99, 235, 255), width=max(2, int(s*0.032)))
    return t


def icon_chat(s):
    t = _tile(s, (74, 222, 128), (16, 163, 74)); d = ImageDraw.Draw(t, "RGBA")
    d.rounded_rectangle([s*0.16, s*0.20, s*0.84, s*0.68], radius=s*0.20, fill=(255,255,255,255))
    d.polygon([(s*0.30, s*0.64), (s*0.30, s*0.84), (s*0.52, s*0.66)], fill=(255,255,255,255))
    for i, xx in enumerate((0.34, 0.50, 0.66)):
        r = s * 0.055
        d.ellipse([s*xx-r, s*0.44-r, s*xx+r, s*0.44+r], fill=(22, 163, 74, 255))
    return t


def icon_terminal(s):
    t = _tile(s, (51, 65, 85), (15, 23, 42)); d = ImageDraw.Draw(t, "RGBA")
    d.rounded_rectangle([s*0.14, s*0.18, s*0.86, s*0.82], radius=s*0.10,
                        fill=(2, 6, 23, 160), outline=(148, 163, 184, 160), width=max(2, int(s*0.022)))
    for i, c in enumerate([(248,113,113),(251,191,36),(74,222,128)]):
        r = s*0.035; xx = s*(0.24 + i*0.11)
        d.ellipse([xx-r, s*0.27-r, xx+r, s*0.27+r], fill=c+(255,))
    w = max(3, int(s*0.055))
    d.line([s*0.26, s*0.46, s*0.42, s*0.58, s*0.26, s*0.70], fill=(74, 222, 128, 255), width=w, joint="curve")
    d.line([s*0.50, s*0.70, s*0.72, s*0.70], fill=(226, 232, 240, 255), width=w)
    return t


def icon_gear(s):
    t = _tile(s, (203, 213, 225), (100, 116, 139)); d = ImageDraw.Draw(t, "RGBA")
    cx = cy = s/2
    pts = []
    for i in range(16):
        ang = i * math.pi / 8
        r = s * (0.36 if i % 2 == 0 else 0.295)
        pts.append((cx + r*math.cos(ang), cy + r*math.sin(ang)))
    d.polygon(pts, fill=(241, 245, 249, 255), outline=(71, 85, 105, 255), width=max(2, int(s*0.02)))
    r = s*0.27; d.ellipse([cx-r, cy-r, cx+r, cy+r], fill=(226, 232, 240, 255))
    r = s*0.155; d.ellipse([cx-r, cy-r, cx+r, cy+r], fill=(59, 130, 246, 255))
    r = s*0.085; d.ellipse([cx-r, cy-r, cx+r, cy+r], fill=(219, 234, 254, 255))
    return t


def icon_music(s):
    t = _tile(s, (251, 113, 133), (190, 24, 93)); d = ImageDraw.Draw(t, "RGBA")
    # beamed eighth notes
    d.polygon([(s*0.42, s*0.24), (s*0.74, s*0.18), (s*0.74, s*0.34), (s*0.42, s*0.40)], fill=(255,255,255,255))
    d.rectangle([s*0.42, s*0.24, s*0.475, s*0.66], fill=(255,255,255,255))
    d.rectangle([s*0.685, s*0.18, s*0.74, s*0.60], fill=(255,255,255,255))
    d.ellipse([s*0.24, s*0.60, s*0.50, s*0.78], fill=(255,255,255,255))
    d.ellipse([s*0.51, s*0.54, s*0.77, s*0.72], fill=(255,255,255,255))
    return t


ICONS = [icon_folder, icon_browser, icon_chat, icon_terminal, icon_gear, icon_music]
POPPED = 2  # chat


# ---------------------------------------------------------------- dock + name
def _draw_dock(im, cx, cy, pill_w, pill_h, icons, popped, simplified=False):
    w, h = im.size
    x0, x1, y0, y1 = cx - pill_w/2, cx + pill_w/2, cy - pill_h/2, cy + pill_h/2
    radius = pill_h / 2
    sh = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle([x0, y0 + pill_h*0.16, x1, y1 + pill_h*0.16],
                                         radius, fill=(10, 2, 34, 150))
    im.alpha_composite(sh.filter(ImageFilter.GaussianBlur(max(3, int(pill_h*0.09)))))
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle([x0, y0, x1, y1], radius, fill=255)
    glass = Image.new("RGBA", (w, h), (255, 255, 255, 30))
    gloss = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ImageDraw.Draw(gloss).ellipse([x0 + pill_w*0.04, y0 - pill_h*0.66,
                                   x1 - pill_w*0.04, y0 + pill_h*0.40],
                                  fill=(255, 255, 255, 82))
    gloss = gloss.filter(ImageFilter.GaussianBlur(max(3, int(pill_h*0.05))))
    glass.alpha_composite(Image.composite(gloss, Image.new("RGBA", (w, h), (0,0,0,0)), mask))
    # refraction edge band: bright inner band near rim
    band = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    bd = ImageDraw.Draw(band)
    bd.rounded_rectangle([x0+3, y0+3, x1-3, y1-3], radius-3,
                         outline=(160, 220, 255, 90), width=max(3, int(pill_h*0.045)))
    band = band.filter(ImageFilter.GaussianBlur(max(2, int(pill_h*0.03))))
    glass.alpha_composite(Image.composite(band, Image.new("RGBA", (w, h), (0,0,0,0)), mask))
    glass.putalpha(Image.composite(glass.split()[3], Image.new("L", (w, h), 0), mask))
    im.alpha_composite(glass)
    d = ImageDraw.Draw(im, "RGBA")
    rim_w = max(3, int(pill_h * 0.028))
    d.rounded_rectangle([x0, y0, x1, y1], radius, outline=(255,255,255,248), width=rim_w)
    inset = rim_w * 2.0
    d.rounded_rectangle([x0+inset, y0+inset, x1-inset, y1-inset], radius-inset,
                        outline=(255,255,255,80), width=max(2, rim_w//2))

    n = len(icons)
    icon_s = min(pill_h * (0.62 if simplified else 0.60), pill_w / n * 0.84)
    for i, fn in enumerate(icons):
        dx = x0 + pill_w * (i + 0.5) / n
        is_pop = i == popped
        s = int(icon_s * (1.32 if is_pop else 1.0))
        dy = cy - pill_h * (0.27 if is_pop else -0.01)
        if is_pop:
            br = s * 0.72
            bub = Image.new("RGBA", (w, h), (0, 0, 0, 0))
            bd = ImageDraw.Draw(bub)
            bd.ellipse([dx-br, dy-br, dx+br, dy+br], fill=(255,255,255,38),
                       outline=(255,255,255,235), width=max(3, int(pill_h*0.02)))
            bd.ellipse([dx-br*0.58, dy-br*0.84, dx+br*0.34, dy-br*0.32],
                       fill=(255,255,255,92))
            im.alpha_composite(bub.filter(ImageFilter.GaussianBlur(2)))
        _paste_icon(im, fn(s), dx, dy)
        if not simplified:
            rr = max(3, pill_h * 0.026); ry = y1 - pill_h * 0.115
            dd = ImageDraw.Draw(im, "RGBA")
            dd.ellipse([dx-rr, ry-rr, dx+rr, ry+rr], fill=(255,255,255,240))


def _draw_name(im, cx, cy, target_w, text="LiquidDock"):
    # fit bold type to target width, white with soft shadow
    size = 100
    while True:
        font = ImageFont.truetype(FONT_BOLD, size)
        bbox = ImageDraw.Draw(im).textbbox((0, 0), text, font=font)
        if bbox[2] - bbox[0] >= target_w or size > 900:
            break
        size += 10
    font = ImageFont.truetype(FONT_BOLD, size)
    bbox = ImageDraw.Draw(im).textbbox((0, 0), text, font=font)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    x, y = cx - tw/2 - bbox[0], cy - th/2 - bbox[1]
    sh = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).text((x, y + size*0.045), text, font=font, fill=(16, 2, 44, 190))
    im.alpha_composite(sh.filter(ImageFilter.GaussianBlur(max(2, size//28))))
    ImageDraw.Draw(im, "RGBA").text((x, y), text, font=font, fill=(255, 255, 255, 255))
    return size


_CACHE = {}

def draw_icon(size, simplified=None):
    """Render icon at `size` px. Simplified (no name, 3 icons) at <=96px."""
    if simplified is None:
        simplified = size <= 96
    if simplified in _CACHE:
        return _CACHE[simplified].resize((size, size), Image.LANCZOS)
    w = h = 2048
    im = _gradient(w, h)
    _arc(im, w*0.5, h*1.22, w*0.64, int(w*0.007), 110)
    _arc(im, w*0.5, h*1.22, w*0.585, int(w*0.004), 60)
    if simplified:
        _draw_dock(im, w/2, h*0.52, w*0.92, w*0.40,
                   [icon_folder, icon_chat, icon_gear], popped=1, simplified=True)
    else:
        _draw_dock(im, w/2, h*0.40, w*0.90, w*0.335, ICONS, popped=POPPED)
        _draw_name(im, w/2, h*0.745, w*0.80)
        # thin divider sparkle under name
        d = ImageDraw.Draw(im, "RGBA")
        dw = w * 0.16
        d.rounded_rectangle([w/2-dw, h*0.865, w/2+dw, h*0.865 + w*0.012],
                            radius=w*0.006, fill=(255, 255, 255, 150))
    tile_r = int(w * 0.225)
    tile_mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(tile_mask).rounded_rectangle([0, 0, w-1, h-1], tile_r, fill=255)
    im.putalpha(tile_mask)
    rim = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ImageDraw.Draw(rim).rounded_rectangle([3, 3, w-4, h-4], tile_r,
                                          outline=(255,255,255,130), width=int(w*0.005))
    rim.putalpha(Image.composite(rim.split()[3], Image.new("L", (w, h), 0), tile_mask))
    im.alpha_composite(rim)
    _CACHE[simplified] = im
    return im.resize((size, size), Image.LANCZOS)


def draw_wide(w_px, h_px):
    """Wide tile / splash: dock + prominent name, same design system."""
    scale = max(1, 2048 // max(w_px, 1))
    w, h = w_px * scale, h_px * scale
    im = _gradient(w, h)
    _arc(im, w*0.5, h*1.55, w*0.42, max(3, int(w*0.005)), 100)
    _draw_dock(im, w/2, h*0.40, w*0.72, h*0.42, ICONS, popped=POPPED)
    _draw_name(im, w/2, h*0.80, w*0.52)
    return im.resize((w_px, h_px), Image.LANCZOS)


def main():
    assets = os.path.join(ROOT, "Assets")
    draw_icon(1024).save(os.path.join(assets, "liquiddock.png"))
    sizes = [(s, s) for s in (16, 24, 32, 48, 64, 128, 256)]
    imgs = [draw_icon(s) for s, _ in sizes]
    imgs[-1].save(os.path.join(assets, "liquiddock.ico"), format="ICO",
                  sizes=sizes, append_images=imgs[:-1])
    print("liquiddock.png 1024, liquiddock.ico", sizes)


if __name__ == "__main__":
    main()
