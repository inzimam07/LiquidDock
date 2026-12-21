#!/usr/bin/env python3
"""LiquidDock Microsoft Store promotional images (renders, not screenshots).

Premium cohesive set, 1920x1080, supersampled 2x. Clear liquid-glass dock:
blurred + saturation-lifted backdrop with edge refraction warp, specular rim,
gloss, caustics, single popped icon in a lens bubble. Generic app icons only
(no trademarked logos).
"""
import math, os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageEnhance, ImageFont

SS = 2
W, H = 1920 * SS, 1080 * SS
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Assets", "Store", "Promo")
os.makedirs(OUT, exist_ok=True)

FB = "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"
FR = "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
def font(sz, bold=True):
    return ImageFont.truetype(FB if bold else FR, int(sz * SS))

def lerp(a, b, t): return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))

def wallpaper(style="dark"):
    """Vivid purple/pink/blue gradient with soft glows + arc, like a premium desktop."""
    y, x = np.mgrid[0:H, 0:W].astype(np.float32)
    xn, yn = x / W, y / H
    if style == "dark":
        stops = [(0.0, (18, 10, 54)), (0.35, (58, 16, 120)), (0.62, (122, 24, 160)),
                 (0.82, (196, 38, 132)), (1.0, (120, 22, 62))]
    else:
        stops = [(0.0, (214, 226, 252)), (0.4, (232, 214, 250)), (0.7, (252, 222, 238)),
                 (1.0, (255, 236, 224))]
    t = np.clip(xn * 0.55 + yn * 0.65, 0, 1)
    img = np.zeros((H, W, 3), np.float32)
    for i in range(len(stops) - 1):
        t0, c0 = stops[i]; t1, c1 = stops[i + 1]
        m = (t >= t0) & (t <= t1)
        f = np.where(m, (t - t0) / max(t1 - t0, 1e-6), 0)
        for ch in range(3):
            img[..., ch] = np.where(m, c0[ch] + (c1[ch] - c0[ch]) * f, img[..., ch])
    # radial glows
    for cx, cy, r, col, amp in [(0.52, 0.42, 0.55, (255, 90, 200), 0.55),
                                (0.18, 0.15, 0.4, (70, 90, 255), 0.45),
                                (0.88, 0.85, 0.45, (255, 140, 80), 0.4)]:
        d = np.sqrt((xn - cx) ** 2 + (yn - cy) ** 2)
        g = np.exp(-(d / r) ** 2) * amp
        for ch in range(3):
            img[..., ch] += (col[ch] - img[..., ch]) * g * (0.55 if style == "dark" else 0.3)
    im = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").convert("RGBA")
    # luminous arc (planet rim) like the reference desktop
    arc = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(arc)
    cx, cy, r = W * 0.5, H * 1.02, W * 0.42
    col = (255, 170, 220, 200) if style == "dark" else (190, 130, 230, 160)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=5 * SS)
    arc = arc.filter(ImageFilter.GaussianBlur(6 * SS))
    im.alpha_composite(arc)
    d = ImageDraw.Draw(im)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=col, width=2 * SS)
    return im

# ---------- generic app icons ----------
ICONS = [  # (gradient top, bottom, glyph)
    ((255, 196, 64), (245, 150, 30), "folder"),
    ((64, 170, 255), (30, 90, 235), "globe"),
    ((70, 74, 92), (28, 30, 44), "terminal"),
    ((96, 205, 250), (40, 150, 230), "note"),
    ((168, 176, 192), (105, 114, 134), "gear"),
    ((255, 110, 90), (235, 55, 70), "chat"),
    ((186, 120, 255), (120, 60, 235), "music"),
    ((70, 220, 170), (20, 175, 120), "camera"),
    ((255, 150, 190), (240, 80, 150), "mail"),
    ((120, 200, 255), (70, 130, 245), "calendar"),
]

def icon_tile(size, spec):
    top, bot, glyph = spec
    s = size
    grad = np.zeros((s, s, 3), np.float32)
    for ch in range(3):
        grad[..., ch] = np.linspace(top[ch], bot[ch], s)[:, None]
    im = Image.fromarray(grad.astype(np.uint8)).convert("RGBA")
    # diagonal gloss
    gloss = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    gd = ImageDraw.Draw(gloss)
    gd.polygon([(0, 0), (s, 0), (0, s * 0.72)], fill=(255, 255, 255, 52))
    im.alpha_composite(gloss.filter(ImageFilter.GaussianBlur(s // 14)))
    d = ImageDraw.Draw(im)
    u = s / 100.0; wht = (255, 255, 255, 255); lw = max(3, int(7 * u))
    if glyph == "folder":
        d.rounded_rectangle([18*u, 30*u, 82*u, 74*u], 8*u, fill=wht)
        d.rounded_rectangle([18*u, 24*u, 48*u, 38*u], 6*u, fill=wht)
    elif glyph == "globe":
        d.ellipse([22*u, 22*u, 78*u, 78*u], outline=wht, width=lw)
        d.ellipse([38*u, 22*u, 62*u, 78*u], outline=wht, width=max(2, lw-2))
        d.line([22*u, 50*u, 78*u, 50*u], fill=wht, width=max(2, lw-2))
    elif glyph == "terminal":
        d.line([30*u, 34*u, 50*u, 50*u], fill=wht, width=lw)
        d.line([50*u, 50*u, 30*u, 66*u], fill=wht, width=lw)
        d.line([56*u, 68*u, 74*u, 68*u], fill=wht, width=lw)
    elif glyph == "note":
        for i, yy in enumerate([32, 48, 64]):
            d.line([28*u, yy*u, (72 if i < 2 else 56)*u, yy*u], fill=wht, width=lw)
    elif glyph == "gear":
        for a in range(8):
            ang = a * math.pi / 4
            x1, y1 = 50*u + 20*u*math.cos(ang), 50*u + 20*u*math.sin(ang)
            x2, y2 = 50*u + 31*u*math.cos(ang), 50*u + 31*u*math.sin(ang)
            d.line([x1, y1, x2, y2], fill=wht, width=int(11*u))
        d.ellipse([31*u, 31*u, 69*u, 69*u], fill=wht)
        d.ellipse([42*u, 42*u, 58*u, 58*u], fill=bot + (255,))
    elif glyph == "chat":
        d.rounded_rectangle([20*u, 26*u, 80*u, 66*u], 16*u, fill=wht)
        d.polygon([(34*u, 64*u), (34*u, 82*u), (54*u, 64*u)], fill=wht)
        for cx in (38, 50, 62):
            d.ellipse([(cx-4)*u, 42*u, (cx+4)*u, 50*u], fill=bot + (255,))
    elif glyph == "music":
        d.ellipse([28*u, 62*u, 48*u, 80*u], fill=wht)
        d.ellipse([60*u, 56*u, 80*u, 74*u], fill=wht)
        d.rectangle([44*u, 28*u, 49*u, 70*u], fill=wht)
        d.rectangle([76*u, 22*u, 81*u, 64*u], fill=wht)
        d.polygon([(44*u, 28*u), (81*u, 22*u), (81*u, 36*u), (44*u, 42*u)], fill=wht)
    elif glyph == "camera":
        d.rounded_rectangle([18*u, 32*u, 82*u, 74*u], 10*u, fill=wht)
        d.rounded_rectangle([38*u, 24*u, 62*u, 36*u], 5*u, fill=wht)
        d.ellipse([38*u, 40*u, 62*u, 66*u], fill=bot + (255,))
        d.ellipse([45*u, 47*u, 55*u, 59*u], fill=wht)
    elif glyph == "mail":
        d.rounded_rectangle([18*u, 30*u, 82*u, 72*u], 8*u, fill=wht)
        d.line([20*u, 34*u, 50*u, 56*u], fill=bot + (255,), width=lw)
        d.line([80*u, 34*u, 50*u, 56*u], fill=bot + (255,), width=lw)
    elif glyph == "calendar":
        d.rounded_rectangle([22*u, 26*u, 78*u, 76*u], 8*u, fill=wht)
        d.rectangle([22*u, 26*u, 78*u, 42*u], fill=bot + (255,))
        for cx in (36, 50, 64):
            for cy in (54, 66):
                d.ellipse([(cx-3.5)*u, (cy-3.5)*u, (cx+3.5)*u, (cy+3.5)*u], fill=bot + (255,))
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s-1, s-1], int(s * 0.24), fill=255)
    im.putalpha(mask)
    # rim light
    rim = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(rim).rounded_rectangle([1, 1, s-2, s-2], int(s*0.24),
                                           outline=(255, 255, 255, 110), width=max(2, s//48))
    im.alpha_composite(rim)
    return im

# ---------- glass dock ----------
def refract_blur(bg, box, radius):
    """Crop backdrop, blur, saturate, warp edges inward (lens refraction)."""
    x0, y0, x1, y1 = [int(v) for v in box]
    pad = 40 * SS
    crop = bg.crop((x0 - pad, y0 - pad, x1 + pad, y1 + pad)).convert("RGB")
    crop = crop.filter(ImageFilter.GaussianBlur(16 * SS))
    crop = ImageEnhance.Color(crop).enhance(1.28)
    crop = ImageEnhance.Brightness(crop).enhance(1.06)
    a = np.asarray(crop).astype(np.float32)
    h, w = a.shape[:2]
    # rounded-rect mask of pill within padded crop
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle([pad, pad, w - pad - 1, h - pad - 1], radius, fill=255)
    m = np.asarray(mask.filter(ImageFilter.GaussianBlur(14 * SS))).astype(np.float32) / 255.0
    gy, gx = np.gradient(m)
    pull = 26 * SS  # max sample pull toward centre near rim
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    # gradient points inward; sample from further inward near the rim band
    band = 4 * m * (1 - m)
    sx = np.clip(xx + gx * pull * band * 4, 0, w - 1).astype(int)
    sy = np.clip(yy + gy * pull * band * 4, 0, h - 1).astype(int)
    warped = a[sy, sx]
    # chromatic fringe near rim
    fringe = (band > 0.55).astype(np.float32)
    if fringe.any():
        sh = 2 * SS
        warped[..., 0] = np.where(fringe > 0, np.roll(warped[..., 0], sh, axis=1), warped[..., 0])
        warped[..., 2] = np.where(fringe > 0, np.roll(warped[..., 2], -sh, axis=1), warped[..., 2])
    out = Image.fromarray(np.clip(warped, 0, 255).astype(np.uint8)).convert("RGBA")
    out.putalpha(mask)
    return out.crop((pad, pad, pad + (x1 - x0), pad + (y1 - y0)))

def draw_dock(im, cx, cy, icon=92, n=8, popped=3, dark=True, clock="12:41", running=(0, 5, 6, 7)):
    """Draw glass dock centred at (cx,cy) in final-image px (pre-SS coords)."""
    icon *= SS; gap = int(icon * 0.34); pad_x = int(icon * 0.62)
    clock_w = int(icon * 1.55)
    width = pad_x * 2 + n * icon + (n - 1) * gap + int(icon * 0.5) + clock_w
    height = int(icon * 1.62)
    x0, y0 = int(cx * SS - width / 2), int(cy * SS - height / 2)
    x1, y1 = x0 + width, y0 + height
    radius = height // 2
    # soft shadow
    sh = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle([x0, y0 + 14*SS, x1, y1 + 14*SS], radius, fill=(10, 4, 30, 130))
    im.alpha_composite(sh.filter(ImageFilter.GaussianBlur(22 * SS)))
    # backdrop glass
    im.alpha_composite(refract_blur(im.copy(), (x0, y0, x1, y1), radius), (x0, y0))
    # tint whisper + gloss + rim
    layer = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    tint = (16, 14, 34, 42) if dark else (255, 255, 255, 46)
    ld.rounded_rectangle([0, 0, width-1, height-1], radius, fill=tint)
    gloss = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    gd = ImageDraw.Draw(gloss)
    gd.rounded_rectangle([6*SS, 4*SS, width-6*SS, int(height*0.52)], radius, fill=(255, 255, 255, 54))
    gloss = gloss.filter(ImageFilter.GaussianBlur(10 * SS))
    mask = Image.new("L", (width, height), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, width-1, height-1], radius, fill=255)
    gloss.putalpha(Image.composite(gloss.split()[3], Image.new("L", (width, height), 0), mask))
    layer.alpha_composite(gloss)
    # specular rim: bright top/bottom, faded sides (drawn as gradient-ish strokes)
    for inset, alpha, wd in [(1, 235, 3), (5, 90, 2)]:
        ld.rounded_rectangle([inset, inset, width-1-inset, height-1-inset],
                             radius - inset, outline=(255, 255, 255, alpha), width=wd * SS // 2 + 1)
    # caustic corners
    for ex in (int(width*0.06), int(width*0.94)):
        ca = Image.new("RGBA", (width, height), (0, 0, 0, 0))
        ImageDraw.Draw(ca).ellipse([ex-70*SS, -30*SS, ex+70*SS, 46*SS], fill=(255, 255, 255, 90))
        layer.alpha_composite(ca.filter(ImageFilter.GaussianBlur(18 * SS)))
    layer.putalpha(Image.composite(layer.split()[3], Image.new("L", (width, height), 0), mask))
    im.alpha_composite(layer, (x0, y0))
    d = ImageDraw.Draw(im)
    fg = (255, 255, 255, 255) if dark else (34, 30, 52, 255)
    # launcher glyph (4 dots)
    gx = x0 + pad_x - int(icon * 0.08); gy = (y0 + y1) // 2
    # icons start after a separator zone: shift right
    start = x0 + pad_x + int(icon * 0.55)
    for dx in (-1, 1):
        for dy in (-1, 1):
            r = int(icon * 0.085)
            d.ellipse([gx + dx*int(icon*0.15) - r, gy + dy*int(icon*0.15) - r,
                       gx + dx*int(icon*0.15) + r, gy + dy*int(icon*0.15) + r], fill=fg)
    sep_x = x0 + pad_x + int(icon * 0.34)
    d.line([sep_x, y0 + int(height*0.24), sep_x, y1 - int(height*0.24)],
           fill=(255, 255, 255, 110) if dark else (40, 36, 70, 90), width=2*SS)
    centres = []
    for i in range(n):
        ix = start + i * (icon + gap)
        centres.append(ix + icon // 2)
        if i == popped:
            continue
        tile = icon_tile(icon, ICONS[i % len(ICONS)])
        im.alpha_composite(tile, (ix, (y0 + y1)//2 - icon//2))
        if i in running:
            r = 5 * SS
            d.ellipse([ix + icon//2 - r, y1 - int(height*0.13) - r,
                       ix + icon//2 + r, y1 - int(height*0.13) + r], fill=fg)
    # separator + clock
    sep2 = start + n * icon + (n - 1) * gap + int(icon * 0.28)
    d.line([sep2, y0 + int(height*0.24), sep2, y1 - int(height*0.24)],
           fill=(255, 255, 255, 110) if dark else (40, 36, 70, 90), width=2*SS)
    cf = font(icon / SS * 0.42, bold=True)
    tw = d.textlength(clock, font=cf)
    d.text((sep2 + (clock_w - tw)/2 + 8*SS, (y0+y1)/2), clock, font=cf, fill=fg, anchor="lm")
    # popped icon with lens bubble
    if popped is not None and 0 <= popped < n:
        pcx = centres[popped]
        psize = int(icon * 1.5)
        pcy = (y0 + y1)//2 - int(icon * 0.42)
        bub_r = int(psize * 0.66)
        bub = Image.new("RGBA", (bub_r*2, bub_r*2), (0, 0, 0, 0))
        bd = ImageDraw.Draw(bub)
        bd.ellipse([2, 2, bub_r*2-3, bub_r*2-3], fill=(255, 255, 255, 36),
                   outline=(255, 255, 255, 220), width=3*SS)
        bd.ellipse([int(bub_r*0.35), int(bub_r*0.16), int(bub_r*1.25), int(bub_r*0.62)],
                   fill=(255, 255, 255, 70))
        bub = bub.filter(ImageFilter.GaussianBlur(2*SS))
        im.alpha_composite(bub, (pcx - bub_r, pcy - bub_r))
        tile = icon_tile(psize, ICONS[popped % len(ICONS)])
        im.alpha_composite(tile, (pcx - psize//2, pcy - psize//2))
        if popped in running:
            r = 5 * SS
            d = ImageDraw.Draw(im)
            d.ellipse([pcx - r, y1 - int(height*0.13) - r, pcx + r, y1 - int(height*0.13) + r], fill=fg)
    return (x0//SS, y0//SS, x1//SS, y1//SS), [c//SS for c in centres]

def text_center(im, y, s, size, bold=True, color=(255,255,255,255), tracking=0):
    d = ImageDraw.Draw(im); f = font(size, bold)
    if tracking:
        widths = [d.textlength(ch, font=f) for ch in s]
        total = sum(widths) + tracking * SS * (len(s) - 1)
        x = W/2 - total/2
        for ch, wd in zip(s, widths):
            d.text((x, y*SS), ch, font=f, fill=color, anchor="lm"); x += wd + tracking*SS
    else:
        d.text((W/2, y*SS), s, font=f, fill=color, anchor="mm")

def save(im, name):
    out = im.convert("RGB").resize((1920, 1080), Image.LANCZOS)
    out.save(os.path.join(OUT, name), optimize=True)
    print(name, out.size)
    return out

WHITE = (255, 255, 255, 255); SUB = (238, 232, 255, 225)
INK = (32, 28, 54, 255); INKSUB = (74, 68, 104, 255)

# 1 — Hero main (dark)
im = wallpaper("dark")
text_center(im, 238, "LiquidDock", 104, True, WHITE, tracking=1)
text_center(im, 330, "A Liquid Glass dock for Windows", 40, False, SUB)
draw_dock(im, 960, 660, icon=96, n=8, popped=3, dark=True)
text_center(im, 940, "Real blur  ·  Real refraction  ·  Never in your way", 27, False, (255,255,255,190))
save(im, "01-Hero-LiquidDock.png")
# hero refresh dark/light (Store hero slots)
save(im, "Hero-1920x1080-dark.png")
im = wallpaper("light")
text_center(im, 238, "LiquidDock", 104, True, INK, tracking=1)
text_center(im, 330, "A Liquid Glass dock for Windows", 40, False, INKSUB)
draw_dock(im, 960, 660, icon=96, n=8, popped=3, dark=False)
text_center(im, 940, "Real blur  ·  Real refraction  ·  Never in your way", 27, False, (60,54,92,200))
save(im, "Hero-1920x1080-light.png")

# 2 — Single-icon pop close-up
im = wallpaper("dark")
text_center(im, 210, "Only the icon you touch pops", 62, True, WHITE)
text_center(im, 288, "Its neighbours stay perfectly still.", 34, False, SUB)
box, centres = draw_dock(im, 960, 640, icon=128, n=7, popped=3, dark=True)
# cursor arrow at popped icon
d = ImageDraw.Draw(im)
cx, cy = centres[3]*SS + 52*SS, 640*SS - 30*SS
pts = [(cx, cy), (cx, cy+64*SS), (cx+17*SS, cy+48*SS), (cx+27*SS, cy+74*SS),
       (cx+40*SS, cy+68*SS), (cx+30*SS, cy+42*SS), (cx+50*SS, cy+42*SS)]
d.polygon(pts, fill=(255,255,255,255), outline=(20,16,40,255))
save(im, "02-Feature-Icon-Pop.png")

# 3 — Blur + refraction over colourful content
im = wallpaper("dark")
# colourful content blocks behind dock (album-art-like tiles, generic)
d = ImageDraw.Draw(im)
tiles = [((255,170,40),(240,90,60)), ((60,200,255),(40,110,240)), ((255,90,170),(190,50,220)),
         ((90,235,180),(30,180,140)), ((255,220,90),(250,160,50)), ((150,130,255),(90,70,230))]
for i, (c1, c2) in enumerate(tiles):
    tx = 190 + i * 262
    tile = icon_tile(216*SS, (c1, c2, ["music","camera","chat","globe","mail","calendar"][i]))
    im.alpha_composite(tile, (tx*SS, 470*SS))
text_center(im, 210, "Real blur. Real refraction.", 62, True, WHITE)
text_center(im, 288, "Your wallpaper and windows bend softly at the edge of the glass.", 34, False, SUB)
draw_dock(im, 960, 640, icon=96, n=8, popped=None, dark=True)
save(im, "03-Feature-Blur-Refraction.png")

# 4 — Knows when to disappear
im = wallpaper("dark")
# maximized app window mock
win = Image.new("RGBA", (W, H), (0,0,0,0))
wd = ImageDraw.Draw(win)
wd.rounded_rectangle([330*SS, 330*SS, 1590*SS, 1030*SS], 28*SS, fill=(24, 24, 38, 235),
                     outline=(255,255,255,70), width=2*SS)
for i, c in enumerate([(255,95,86),(255,189,46),(39,201,63)]):
    wd.ellipse([(372+i*44)*SS, 362*SS, (396+i*44)*SS, 386*SS], fill=c+(255,))
for i, ww in enumerate([980, 860, 1020, 720, 900]):
    wd.rounded_rectangle([400*SS, (452+i*86)*SS, (400+ww)*SS, (484+i*86)*SS], 14*SS,
                         fill=(58,56,80,255))
im.alpha_composite(win)
text_center(im, 190, "Knows when to disappear", 62, True, WHITE)
text_center(im, 268, "Fullscreen, it vanishes. Over maximized apps, it slides away.", 34, False, SUB)
# dock peeking at bottom edge, faded
peek = wallpaper("dark")
draw_dock(peek, 960, 1062, icon=92, n=8, popped=None, dark=True)
strip = peek.crop((0, 960*SS, W, H))
strip.putalpha(Image.new("L", strip.size, 150))
im.alpha_composite(strip, (0, 960*SS))
save(im, "04-Feature-Auto-Hide.png")

# 5 — Running apps + launcher
im = wallpaper("dark")
text_center(im, 170, "Your running apps, beautifully", 62, True, WHITE)
text_center(im, 246, "Pinned and running, merged — with their real icons.", 34, False, SUB)
# launcher panel
panel_w, panel_h = 760*SS, 430*SS
px, py = (W-panel_w)//2, 330*SS
sh = Image.new("RGBA", (W, H), (0,0,0,0))
ImageDraw.Draw(sh).rounded_rectangle([px, py+14*SS, px+panel_w, py+panel_h+14*SS], 36*SS, fill=(10,4,30,130))
im.alpha_composite(sh.filter(ImageFilter.GaussianBlur(22*SS)))
im.alpha_composite(refract_blur(im.copy(), (px, py, px+panel_w, py+panel_h), 36*SS), (px, py))
ov = Image.new("RGBA", (W, H), (0,0,0,0)); od = ImageDraw.Draw(ov)
od.rounded_rectangle([px, py, px+panel_w, py+panel_h], 36*SS, fill=(20,16,44,64),
                    outline=(255,255,255,215), width=3*SS)
od.rounded_rectangle([px+36*SS, py+32*SS, px+panel_w-36*SS, py+96*SS], 30*SS,
                    fill=(255,255,255,34), outline=(255,255,255,150), width=2*SS)
im.alpha_composite(ov)
d = ImageDraw.Draw(im)
d.text((px+66*SS, py+64*SS), "Search apps", font=font(30, False), fill=(255,255,255,190), anchor="lm")
labels = ["Files", "Browser", "Terminal", "Notes", "Settings", "Chat", "Music", "Camera"]
for i, lab in enumerate(labels):
    col, row = i % 4, i // 4
    tx = px + (86 + col*168)*SS; ty = py + (132 + row*148)*SS
    im.alpha_composite(icon_tile(84*SS, ICONS[i]), (tx, ty))
    d = ImageDraw.Draw(im)
    d.text((tx+42*SS, ty+108*SS), lab, font=font(24, False), fill=WHITE, anchor="mm")
draw_dock(im, 960, 920, icon=84, n=8, popped=6, dark=True)
save(im, "05-Feature-Running-Apps-Launcher.png")

# 6 — Dark + light pair
dark_im = wallpaper("dark"); light_im = wallpaper("light")
draw_dock(dark_im, 480, 600, icon=76, n=6, popped=2, dark=True)
draw_dock(light_im, 1440, 600, icon=76, n=6, popped=2, dark=False)
im = dark_im.copy()
right = light_im.crop((W//2, 0, W, H))
im.alpha_composite(right, (W//2, 0))
d = ImageDraw.Draw(im)
d.line([W//2, 0, W//2, H], fill=(255,255,255,160), width=3*SS)
# headline with split colours
f = font(62, True); s = "Beautiful in dark and light"
tw = d.textlength(s, font=f)
d.text((W/2 - tw/2, 240*SS), s, font=f, fill=WHITE, anchor="lm")
# recolour right half of headline ink by overlaying clipped copy
overlay = Image.new("RGBA", (W, H), (0,0,0,0))
od = ImageDraw.Draw(overlay)
od.text((W/2 - tw/2, 240*SS), s, font=f, fill=INK, anchor="lm")
im.alpha_composite(overlay.crop((W//2, 0, W, H)), (W//2, 0))
cap = "Auto theme follows Windows — the glass stays clear."
d.text((960*SS, 880*SS), cap, font=font(32, False), fill=(255,255,255,225), anchor="mm")
# ink copy clipped to light half
ov = Image.new("RGBA", (W, H), (0,0,0,0))
ImageDraw.Draw(ov).text((960*SS, 880*SS), cap, font=font(32, False), fill=(74,68,104,255), anchor="mm")
im.alpha_composite(ov.crop((W//2, 0, W, H)), (W//2, 0))
save(im, "06-Dark-and-Light.png")

print("done ->", OUT)
