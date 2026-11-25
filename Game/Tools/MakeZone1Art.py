#!/usr/bin/env python3
# MakeZone1Art.py : 존 1 맵용 오리지널 그림 묶음(Atlas.png + Atlas.json)을 만든다. 외부 그림 없이 코드로 그리므로 라이선스 문제가 없다.
#   python MakeZone1Art.py <출력 폴더> [--sheet <스프라이트 시트.jpg>]      (필요: pillow, numpy, 시트를 쓸 때는 scipy 도)
# --sheet 를 주면 나무/소나무/바위를 그 시트(SHEET_PARTS 에 적은 칸)에서 잘라 쓴다. 배경은 바깥에서 이어진 배경색만 지워서 외곽선이 남는다.
# 타일 질감은 가장자리가 이어지게(주기 잡음) 만들고, 오브젝트는 1 월드 단위 = 24 픽셀로 그린다(Zone1Map 이 같은 값으로 크기를 읽는다).
# 같은 이름의 PNG 로 Atlas.png 를 바꿔 넣으면 맵 데이터를 건드리지 않고 그림만 교체할 수 있다.
import json, math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

PPU = 24            # 월드 한 단위 = 24 픽셀 (오브젝트)
SS = 2              # 그릴 때의 초과 표본(축소해서 가장자리를 부드럽게)
TILE = 64           # 타일 질감 한 변(픽셀)
rng = np.random.default_rng(20261125)

def clamp01(a): return np.clip(a, 0.0, 1.0)

def periodic_noise(size, sigma):
    """가장자리가 이어지는 부드러운 잡음(0..1)."""
    n = rng.standard_normal((size, size))
    f = np.fft.fft2(n)
    fy = np.fft.fftfreq(size)[:, None]; fx = np.fft.fftfreq(size)[None, :]
    g = np.exp(-(fx ** 2 + fy ** 2) * (2 * np.pi * sigma) ** 2 / 2.0)
    o = np.real(np.fft.ifft2(f * g))
    lo, hi = np.percentile(o, 2), np.percentile(o, 98)
    return clamp01((o - lo) / (hi - lo + 1e-9))

def fractal(size, sigmas, weights):
    t = sum(w * periodic_noise(size, s) for s, w in zip(sigmas, weights))
    return clamp01(t / sum(weights))

def ramp(t, stops):
    """t(0..1) -> RGB. stops = [(pos, (r,g,b)), ...]"""
    t = np.asarray(t)
    out = np.zeros(t.shape + (3,))
    pos = [p for p, _ in stops]
    for c in range(3):
        out[..., c] = np.interp(t, pos, [col[c] for _, col in stops])
    return out

def to_img(rgb):
    return Image.fromarray(np.uint8(np.clip(rgb, 0, 255)), "RGB").convert("RGBA")

def wrap_draw(img, fn):
    """가장자리를 넘는 그림이 반대편에서 이어지도록 9번 그린다."""
    w, h = img.size
    for dx in (-w, 0, w):
        for dy in (-h, 0, h):
            fn(ImageDraw.Draw(img), dx, dy)

# ---------------------------------------------------------------- 타일

def tile_grass(kind="grass"):
    n = fractal(TILE, (10, 4, 1.6), (0.5, 0.32, 0.18))
    if kind == "grass": stops = [(0, (40, 98, 42)), (0.5, (68, 132, 52)), (1, (104, 168, 66))]
    elif kind == "meadow": stops = [(0, (66, 128, 52)), (0.5, (100, 160, 62)), (1, (150, 192, 82))]
    else: stops = [(0, (24, 58, 34)), (0.55, (44, 88, 44)), (1, (70, 112, 52))]      # forest floor
    img = to_img(ramp(n, stops))
    blade_dark = (28, 74, 34, 150) if kind != "meadow" else (46, 104, 44, 140)
    blade_light = (150, 204, 92, 150) if kind != "forest" else (96, 140, 70, 120)
    pts = [(rng.integers(0, TILE), rng.integers(0, TILE), rng.uniform(-0.45, 0.45), rng.integers(3, 7), rng.random() < 0.55) for _ in range(150)]
    def blades(d, ox, oy):
        for x, y, a, l, light in pts:
            d.line([(x + ox, y + oy), (x + ox + math.sin(a) * l, y + oy - math.cos(a) * l)], fill=blade_light if light else blade_dark, width=1)
    wrap_draw(img, blades)
    if kind == "meadow":
        dots = [(rng.integers(0, TILE), rng.integers(0, TILE), [(255, 252, 235), (255, 226, 96), (255, 170, 196), (186, 206, 255)][rng.integers(0, 4)]) for _ in range(16)]
        def flowers(d, ox, oy):
            for x, y, c in dots:
                d.ellipse([x + ox - 1, y + oy - 1, x + ox + 1, y + oy + 1], fill=c + (255,))
                d.point((x + ox, y + oy), fill=(255, 210, 60, 255))
        wrap_draw(img, flowers)
    if kind == "forest":
        lit = [(rng.integers(0, TILE), rng.integers(0, TILE), rng.integers(1, 3), rng.random() < 0.5) for _ in range(46)]
        def litter(d, ox, oy):
            for x, y, r, warm in lit:
                d.ellipse([x + ox - r, y + oy - r * 0.6, x + ox + r, y + oy + r * 0.6], fill=((120, 84, 40, 190) if warm else (86, 70, 36, 170)))
        wrap_draw(img, litter)
    return img

def tile_dirt():
    n = fractal(TILE, (9, 3.5, 1.3), (0.45, 0.35, 0.2))
    img = to_img(ramp(n, [(0, (112, 86, 56)), (0.5, (142, 112, 74)), (1, (172, 140, 96))]))
    peb = [(rng.integers(0, TILE), rng.integers(0, TILE), rng.uniform(1.0, 2.6)) for _ in range(34)]
    def pebbles(d, ox, oy):
        for x, y, r in peb:
            d.ellipse([x + ox - r + 0.8, y + oy - r * 0.7 + 1, x + ox + r + 0.8, y + oy + r * 0.7 + 1], fill=(70, 52, 34, 120))
            d.ellipse([x + ox - r, y + oy - r * 0.7, x + ox + r, y + oy + r * 0.7], fill=(176, 152, 118, 235))
            d.ellipse([x + ox - r * 0.5, y + oy - r * 0.5, x + ox, y + oy - r * 0.1], fill=(214, 194, 160, 200))
    wrap_draw(img, pebbles)
    return img

def tile_stone():
    pts = np.array([(rng.uniform(0, TILE), rng.uniform(0, TILE)) for _ in range(9)])
    ys, xs = np.mgrid[0:TILE, 0:TILE]
    best = np.full((TILE, TILE), 1e9); second = np.full((TILE, TILE), 1e9); ident = np.zeros((TILE, TILE), int)
    for i, (px, py) in enumerate(pts):
        d = np.full((TILE, TILE), 1e9)
        for ox in (-TILE, 0, TILE):
            for oy in (-TILE, 0, TILE):
                d = np.minimum(d, np.hypot(xs - (px + ox), ys - (py + oy)))
        better = d < best
        second = np.where(better, best, np.minimum(second, d)); ident = np.where(better, i, ident); best = np.where(better, d, best)
    edge = clamp01((second - best) / 3.2)
    tone = rng.uniform(0.78, 1.12, len(pts))[ident]
    grain = fractal(TILE, (2.2, 1.0), (0.6, 0.4))
    base = (112 + 40 * (grain - 0.5)) * tone
    rgb = np.stack([base * 1.0, base * 1.02, base * 1.08], -1)
    rgb *= (0.42 + 0.58 * edge)[..., None]
    rgb += (clamp01(1 - best / 14) * 10)[..., None]
    return to_img(rgb)

def tile_sand():
    n = fractal(TILE, (10, 3, 1.2), (0.4, 0.35, 0.25))
    ys, xs = np.mgrid[0:TILE, 0:TILE]
    ripple = 0.5 + 0.5 * np.sin((ys + 9 * periodic_noise(TILE, 8)) * 2 * np.pi / 16)
    t = clamp01(0.7 * n + 0.3 * ripple)
    img = to_img(ramp(t, [(0, (190, 166, 112)), (0.55, (214, 192, 138)), (1, (232, 212, 160))]))
    sp = [(rng.integers(0, TILE), rng.integers(0, TILE), rng.random() < 0.5) for _ in range(60)]
    def specks(d, ox, oy):
        for x, y, dark in sp: d.point((x + ox, y + oy), fill=(150, 124, 80, 170) if dark else (250, 240, 206, 190))
    wrap_draw(img, specks)
    return img

def tile_water():
    n = fractal(TILE, (9, 4), (0.6, 0.4))
    ridge = 1 - np.abs(2 * fractal(TILE, (5, 2.5), (0.6, 0.4)) - 1)
    t = clamp01(0.65 * n + 0.35 * ridge)
    rgb = ramp(t, [(0, (28, 78, 140)), (0.55, (46, 118, 178)), (1, (92, 170, 214))])
    caustic = clamp01((ridge - 0.86) * 8)
    rgb += caustic[..., None] * np.array([70, 80, 60])
    return to_img(rgb)

def tile_bridge():
    img = to_img(np.full((TILE, TILE, 3), (118, 82, 48), float))
    d = ImageDraw.Draw(img)
    plank = TILE // 4
    for i in range(4):
        y0 = i * plank
        tone = int(rng.integers(-14, 15))
        d.rectangle([0, y0, TILE, y0 + plank - 1], fill=(138 + tone, 98 + tone, 58 + tone, 255))
        for k in range(8):                                   # 나뭇결
            gy = y0 + int(rng.integers(2, plank - 2)); gx = int(rng.integers(0, TILE - 12))
            d.line([(gx, gy), (gx + int(rng.integers(6, 18)), gy)], fill=(104 + tone, 70 + tone, 38 + tone, 150), width=1)
        d.line([(0, y0), (TILE, y0)], fill=(60, 38, 20, 255), width=1)
        d.line([(0, y0 + plank - 1), (TILE, y0 + plank - 1)], fill=(176, 134, 86, 140), width=1)
        for nx in (4, TILE - 5):
            d.ellipse([nx - 1, y0 + plank // 2 - 1, nx + 1, y0 + plank // 2 + 1], fill=(58, 44, 36, 255))
    return img

# ---------------------------------------------------------------- 오브젝트 도구

def canvas(w, h):
    return Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))

def finish(img):
    w, h = img.size
    return img.resize((w // SS, h // SS), Image.LANCZOS)

def shadow(img, cx, cy, rx, ry, alpha=95):
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(layer).ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=(10, 24, 12, alpha))
    layer = layer.filter(ImageFilter.GaussianBlur(ry * 0.45))
    img.alpha_composite(layer)

def shaded_blob(img, cx, cy, rx, ry, base, light=(-0.35, -0.5), leaf_dots=True, rim=0.55):
    """밝은 쪽이 왼쪽 위인 덩어리(수관/덤불). base 는 RGB."""
    w, h = img.size
    x0, y0 = max(0, int(cx - rx - 2)), max(0, int(cy - ry - 2)); x1, y1 = min(w, int(cx + rx + 3)), min(h, int(cy + ry + 3))
    ys, xs = np.mgrid[y0:y1, x0:x1]
    nx = (xs - cx) / rx; ny = (ys - cy) / ry
    r2 = nx ** 2 + ny ** 2
    inside = r2 <= 1.0
    z = np.sqrt(np.clip(1 - r2, 0, 1))
    lam = clamp01(0.5 + 0.5 * (nx * light[0] * -1 + ny * light[1] * -1) * 1.0 + 0.25 * z)
    shade = 0.58 + 0.62 * lam
    shade = shade * (rim + (1 - rim) * z ** 0.5)
    col = np.array(base, float)[None, None, :] * shade[..., None]
    col += (clamp01(lam - 0.78) * 70)[..., None] * np.array([0.9, 1.0, 0.5])
    alpha = np.where(inside, 255, 0)
    edge = clamp01((1 - np.sqrt(r2)) * min(rx, ry) / 1.2)      # 가장자리 부드럽게
    alpha = np.uint8(255 * edge * inside)
    layer = np.dstack([np.uint8(np.clip(col, 0, 255)), alpha])
    patch = Image.fromarray(layer, "RGBA")
    if leaf_dots:
        d = ImageDraw.Draw(patch)
        for _ in range(int(rx * ry / 55)):
            px = rng.uniform(0, x1 - x0); py = rng.uniform(0, y1 - y0)
            lx = (px + x0 - cx) / rx; ly = (py + y0 - cy) / ry
            if lx * lx + ly * ly > 0.86: continue
            up = (lx * light[0] + ly * light[1]) < 0
            c = tuple(int(np.clip(v * (1.32 if up else 0.7), 0, 255)) for v in base)
            rr = rng.uniform(1.2, 2.6) * SS
            d.ellipse([px - rr, py - rr * 0.8, px + rr, py + rr * 0.8], fill=c + (170 if up else 120,))
    img.alpha_composite(patch, (x0, y0))

def trunk(img, cx, base_y, top_y, w_bottom, w_top, color=(92, 62, 38)):
    d = ImageDraw.Draw(img)
    poly = [(cx - w_bottom * 0.5 - w_bottom * 0.25, base_y), (cx - w_top * 0.5, top_y), (cx + w_top * 0.5, top_y), (cx + w_bottom * 0.5 + w_bottom * 0.25, base_y)]
    d.polygon(poly, fill=color + (255,))
    for i in range(6):                                           # 껍질 결
        t = rng.uniform(-0.4, 0.4)
        d.line([(cx + t * w_bottom, base_y - 2), (cx + t * w_top, top_y + 2)], fill=(color[0] - 26, color[1] - 20, color[2] - 14, 190), width=max(1, SS))
    d.line([(cx - w_top * 0.35, top_y), (cx - w_bottom * 0.45, base_y)], fill=(color[0] + 34, color[1] + 26, color[2] + 20, 170), width=max(1, SS))

# ---------------------------------------------------------------- 나무

def make_tree(name_w, name_h, hue, seed_shift=0):
    w, h = name_w * SS, name_h * SS
    img = canvas(name_w, name_h)
    shadow(img, w * 0.5, h * 0.965, w * 0.30, h * 0.028, 110)
    trunk(img, w * 0.5, h * 0.95, h * 0.56, w * 0.115, w * 0.07)
    centers = [(0.5, 0.40, 0.30, 0.25), (0.30, 0.50, 0.21, 0.17), (0.70, 0.50, 0.21, 0.17), (0.34, 0.33, 0.22, 0.19), (0.66, 0.33, 0.22, 0.19), (0.5, 0.22, 0.20, 0.17), (0.5, 0.52, 0.26, 0.17)]
    order = sorted(range(len(centers)), key=lambda i: -centers[i][1])      # 뒤(위)에서 앞(아래)으로
    for i in order:
        cx, cy, rx, ry = centers[i]
        v = rng.uniform(0.92, 1.08)
        base = tuple(int(np.clip(c * v, 0, 255)) for c in hue)
        shaded_blob(img, w * cx, h * cy, w * rx, h * ry, base)
    return finish(img)

def make_pine(name_w, name_h, hue):
    w, h = name_w * SS, name_h * SS
    img = canvas(name_w, name_h)
    shadow(img, w * 0.5, h * 0.965, w * 0.26, h * 0.026, 110)
    d = ImageDraw.Draw(img)
    trunk(img, w * 0.5, h * 0.95, h * 0.78, w * 0.12, w * 0.09, (84, 56, 34))
    tiers = 5
    for k in range(tiers):
        top = h * (0.05 + 0.15 * k); bot = h * (0.30 + 0.14 * k)
        half = w * (0.20 + 0.075 * k)
        cx = w * 0.5
        pts = [(cx, top)]
        n = 9
        for i in range(n + 1):                                    # 아래쪽 가장자리를 톱니로
            t = i / n
            x = cx - half + 2 * half * t
            y = bot + (math.sin(t * math.pi * 4) * 0.012 * h) - (abs(t - 0.5) * 0.04 * h)
            pts.append((x, y))
        base = tuple(int(c * (0.86 + 0.07 * k)) for c in hue)
        layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
        ImageDraw.Draw(layer).polygon(pts, fill=base + (255,))
        # 왼쪽 위 빛: 왼쪽 반을 밝게, 오른쪽 반을 어둡게
        ImageDraw.Draw(layer).polygon([(cx, top), (cx - half, bot), (cx, bot - h * 0.02)], fill=tuple(int(min(255, c * 1.22)) for c in base) + (255,))
        ImageDraw.Draw(layer).polygon([(cx, top), (cx + half, bot), (cx, bot - h * 0.02)], fill=tuple(int(c * 0.78) for c in base) + (255,))
        for _ in range(26):
            px = rng.uniform(cx - half * 0.8, cx + half * 0.8); py = rng.uniform(top + (bot - top) * 0.15, bot - 4)
            ImageDraw.Draw(layer).line([(px, py), (px + rng.uniform(-3, 3) * SS, py + rng.uniform(3, 7) * SS)], fill=tuple(int(c * 0.62) for c in base) + (140,), width=SS)
        img.alpha_composite(layer)
    return finish(img)

def make_bush(name_w, name_h, hue, berries=False):
    w, h = name_w * SS, name_h * SS
    img = canvas(name_w, name_h)
    shadow(img, w * 0.5, h * 0.9, w * 0.40, h * 0.07, 100)
    for cx, cy, rx, ry in [(0.30, 0.62, 0.26, 0.32), (0.70, 0.62, 0.26, 0.32), (0.50, 0.48, 0.30, 0.38), (0.5, 0.72, 0.36, 0.24)]:
        shaded_blob(img, w * cx, h * cy, w * rx, h * ry, tuple(int(c * rng.uniform(0.94, 1.06)) for c in hue))
    if berries:
        d = ImageDraw.Draw(img)
        for _ in range(16):
            px = rng.uniform(w * 0.2, w * 0.8); py = rng.uniform(h * 0.25, h * 0.75); r = 2.4 * SS
            d.ellipse([px - r, py - r, px + r, py + r], fill=(206, 40, 56, 255)); d.ellipse([px - r * 0.5, py - r * 0.6, px, py - r * 0.1], fill=(255, 150, 150, 220))
    return finish(img)

def make_rock(name_w, name_h, mossy=False):
    w, h = name_w * SS, name_h * SS
    img = canvas(name_w, name_h)
    shadow(img, w * 0.5, h * 0.9, w * 0.42, h * 0.08, 120)
    pts = [(0.08, 0.85), (0.04, 0.55), (0.18, 0.28), (0.42, 0.10), (0.68, 0.14), (0.9, 0.38), (0.96, 0.68), (0.84, 0.88), (0.5, 0.94)]
    pts = [(w * x + rng.uniform(-0.015, 0.015) * w, h * y + rng.uniform(-0.02, 0.02) * h) for x, y in pts]
    d = ImageDraw.Draw(img)
    d.polygon(pts, fill=(118, 118, 124, 255))
    cx, cy = w * 0.5, h * 0.55
    for i in range(len(pts)):                                    # 면 나누기: 가운데에서 각 모서리로, 왼쪽 위가 밝다
        a, b = pts[i], pts[(i + 1) % len(pts)]
        mx, my = (a[0] + b[0]) / 2 - cx, (a[1] + b[1]) / 2 - cy
        lit = clamp01(0.5 - (mx * -0.5 + my * -0.8) / (w * 0.5))
        tone = 0.62 + 0.75 * float(lit)
        d.polygon([(cx, cy), a, b], fill=(int(120 * tone), int(121 * tone), int(128 * tone), 255))
    d.line(pts + [pts[0]], fill=(40, 40, 48, 255), width=2 * SS // 1)
    for _ in range(14):
        x = rng.uniform(w * 0.2, w * 0.8); y = rng.uniform(h * 0.25, h * 0.8)
        d.line([(x, y), (x + rng.uniform(-8, 8) * SS, y + rng.uniform(2, 9) * SS)], fill=(50, 50, 58, 120), width=1)
    if mossy:
        for _ in range(7):
            shaded_blob(img, rng.uniform(w * 0.22, w * 0.7), rng.uniform(h * 0.16, h * 0.4), rng.uniform(w * 0.07, w * 0.14), rng.uniform(h * 0.05, h * 0.09), (74, 128, 52), leaf_dots=False, rim=0.8)
    return finish(img)

# ---------------------------------------------------------------- 건물/소품

def make_house(name_w, name_h, wall, roof, trim):
    w, h = name_w * SS, name_h * SS
    img = canvas(name_w, name_h)
    shadow(img, w * 0.5, h * 0.95, w * 0.50, h * 0.04, 120)
    d = ImageDraw.Draw(img)
    wall_top, wall_bot = h * 0.46, h * 0.93
    x0, x1 = w * 0.10, w * 0.90
    d.rectangle([x0, wall_bot - h * 0.06, x1, wall_bot], fill=(104, 102, 100, 255))           # 돌 기초
    for i in range(14):
        sx = x0 + (x1 - x0) * i / 14
        d.line([(sx, wall_bot - h * 0.06), (sx + rng.uniform(-2, 2), wall_bot)], fill=(62, 60, 58, 255), width=SS)
    d.rectangle([x0, wall_top, x1, wall_bot - h * 0.06], fill=wall + (255,))
    for i in range(1, 22):                                                                      # 세로 널빤지
        px = x0 + (x1 - x0) * i / 22
        d.line([(px, wall_top), (px, wall_bot - h * 0.06)], fill=tuple(int(c * 0.72) for c in wall) + (200,), width=SS)
    d.rectangle([x0, wall_top, x0 + w * 0.022, wall_bot - h * 0.06], fill=trim + (255,)); d.rectangle([x1 - w * 0.022, wall_top, x1, wall_bot - h * 0.06], fill=trim + (255,))
    # 문과 창
    dx0, dx1 = w * 0.44, w * 0.58
    d.rectangle([dx0, wall_bot - h * 0.30, dx1, wall_bot - h * 0.06], fill=(72, 46, 28, 255))
    d.rectangle([dx0 + 3 * SS, wall_bot - h * 0.30 + 3 * SS, dx1 - 3 * SS, wall_bot - h * 0.06], outline=(40, 26, 16, 255), width=SS)
    d.ellipse([dx1 - 7 * SS, wall_bot - h * 0.17, dx1 - 3 * SS, wall_bot - h * 0.15], fill=(226, 190, 90, 255))
    for wx in (w * 0.22, w * 0.68):
        d.rectangle([wx, wall_top + h * 0.07, wx + w * 0.12, wall_top + h * 0.21], fill=(60, 44, 32, 255))
        d.rectangle([wx + 3 * SS, wall_top + h * 0.07 + 3 * SS, wx + w * 0.12 - 3 * SS, wall_top + h * 0.21 - 3 * SS], fill=(246, 214, 120, 255))
        d.line([(wx + w * 0.06, wall_top + h * 0.07), (wx + w * 0.06, wall_top + h * 0.21)], fill=(60, 44, 32, 255), width=SS)
        d.line([(wx, wall_top + h * 0.14), (wx + w * 0.12, wall_top + h * 0.14)], fill=(60, 44, 32, 255), width=SS)
        d.rectangle([wx - w * 0.025, wall_top + h * 0.07, wx, wall_top + h * 0.21], fill=trim + (255,)); d.rectangle([wx + w * 0.12, wall_top + h * 0.07, wx + w * 0.145, wall_top + h * 0.21], fill=trim + (255,))
    # 지붕: 사다리꼴 + 기와 줄무늬 + 처마 그림자
    r_top, r_bot = h * 0.06, h * 0.50
    roof_poly = [(w * 0.02, r_bot), (w * 0.22, r_top), (w * 0.78, r_top), (w * 0.98, r_bot)]
    shade = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(shade).rectangle([x0, r_bot, x1, r_bot + h * 0.05], fill=(0, 0, 0, 90))
    img.alpha_composite(shade.filter(ImageFilter.GaussianBlur(5 * SS)))
    base_img = img
    img = Image.new("RGBA", base_img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.polygon(roof_poly, fill=roof + (255,))
    rows = 9
    for i in range(rows):
        y = r_top + (r_bot - r_top) * i / rows
        t0 = i / rows; t1 = (i + 1) / rows
        xl = w * 0.22 - (w * 0.20) * t1; xr = w * 0.78 + (w * 0.20) * t1
        tone = 0.86 + 0.18 * ((i % 2) * 0.5)
        d.line([(xl, r_top + (r_bot - r_top) * t1), (xr, r_top + (r_bot - r_top) * t1)], fill=tuple(int(c * 0.6) for c in roof) + (255,), width=SS)
        step = w * 0.055
        k = 0.0
        while xl + k * step < xr:
            cx = xl + k * step + (step / 2 if i % 2 else 0)
            d.arc([cx - step / 2, r_top + (r_bot - r_top) * t0, cx + step / 2, r_top + (r_bot - r_top) * t1 + step * 0.2], 0, 180, fill=tuple(int(c * 0.66) for c in roof) + (200,), width=SS)
            d.line([(cx, r_top + (r_bot - r_top) * t0), (cx, r_top + (r_bot - r_top) * t1)], fill=tuple(int(min(255, c * tone * 1.12)) for c in roof) + (150,), width=SS)
            k += 1
    d.line([(w * 0.02, r_bot), (w * 0.22, r_top), (w * 0.78, r_top), (w * 0.98, r_bot)], fill=tuple(int(c * 0.45) for c in roof) + (255,), width=2 * SS)
    d.line([(w * 0.22, r_top + 2), (w * 0.78, r_top + 2)], fill=tuple(int(min(255, c * 1.35)) for c in roof) + (255,), width=2 * SS)
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).polygon(roof_poly, fill=255)
    clipped = Image.new("RGBA", img.size, (0, 0, 0, 0)); clipped.paste(img, (0, 0), mask)
    base_img.alpha_composite(clipped)
    img = base_img
    d = ImageDraw.Draw(img)
    d.line([(w * 0.02, r_bot), (w * 0.22, r_top), (w * 0.78, r_top), (w * 0.98, r_bot)], fill=tuple(int(c * 0.45) for c in roof) + (255,), width=2 * SS)
    d.rectangle([w * 0.66, h * 0.0, w * 0.74, r_top + h * 0.08], fill=(112, 108, 104, 255))          # 굴뚝
    d.rectangle([w * 0.64, h * 0.0, w * 0.76, h * 0.025], fill=(86, 82, 80, 255))
    return finish(img)

def make_crate():
    w = h = 48 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    shadow(img, w * 0.5, h * 0.9, w * 0.42, h * 0.07, 120)
    d = ImageDraw.Draw(img)
    d.rectangle([w * 0.1, h * 0.18, w * 0.9, h * 0.88], fill=(150, 108, 62, 255), outline=(60, 38, 20, 255), width=2 * SS)
    for i in range(1, 4):
        y = h * 0.18 + h * 0.70 * i / 4
        d.line([(w * 0.1, y), (w * 0.9, y)], fill=(96, 66, 36, 255), width=SS)
    d.line([(w * 0.1, h * 0.18), (w * 0.9, h * 0.88)], fill=(104, 72, 40, 255), width=3 * SS)
    d.line([(w * 0.9, h * 0.18), (w * 0.1, h * 0.88)], fill=(104, 72, 40, 255), width=3 * SS)
    d.polygon([(w * 0.1, h * 0.18), (w * 0.18, h * 0.10), (w * 0.98, h * 0.10), (w * 0.9, h * 0.18)], fill=(184, 140, 84, 255), outline=(60, 38, 20, 255))
    return finish(img)

def make_well():
    w, h = 72 * SS, 84 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    shadow(img, w * 0.5, h * 0.93, w * 0.42, h * 0.05, 120)
    d = ImageDraw.Draw(img)
    for px in (w * 0.18, w * 0.78):                                                                # 기둥
        d.rectangle([px, h * 0.12, px + w * 0.05, h * 0.70], fill=(100, 68, 40, 255), outline=(52, 34, 20, 255))
    d.polygon([(w * 0.06, h * 0.20), (w * 0.5, h * 0.0), (w * 0.94, h * 0.20)], fill=(150, 70, 50, 255), outline=(70, 30, 22, 255))
    d.rectangle([w * 0.18, h * 0.30, w * 0.82, h * 0.34], fill=(86, 58, 34, 255))
    d.line([(w * 0.5, h * 0.32), (w * 0.5, h * 0.55)], fill=(180, 160, 120, 255), width=SS)
    d.ellipse([w * 0.14, h * 0.58, w * 0.86, h * 0.92], fill=(112, 112, 116, 255), outline=(48, 48, 54, 255), width=2 * SS)
    d.ellipse([w * 0.24, h * 0.63, w * 0.76, h * 0.82], fill=(28, 70, 110, 255))
    d.ellipse([w * 0.30, h * 0.66, w * 0.52, h * 0.72], fill=(100, 160, 210, 200))
    for i in range(10):
        a = i / 10 * math.pi * 2
        d.arc([w * 0.14, h * 0.58, w * 0.86, h * 0.92], math.degrees(a), math.degrees(a) + 20, fill=(60, 60, 68, 255), width=SS)
    return finish(img)

def make_sign():
    w, h = 48 * SS, 72 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    shadow(img, w * 0.5, h * 0.94, w * 0.30, h * 0.03, 110)
    d = ImageDraw.Draw(img)
    d.rectangle([w * 0.46, h * 0.30, w * 0.54, h * 0.95], fill=(96, 64, 38, 255), outline=(48, 30, 18, 255))
    d.polygon([(w * 0.08, h * 0.16), (w * 0.82, h * 0.16), (w * 0.94, h * 0.26), (w * 0.82, h * 0.36), (w * 0.08, h * 0.36)], fill=(176, 132, 80, 255), outline=(60, 38, 20, 255))
    for i in range(3): d.line([(w * 0.16, h * (0.21 + 0.05 * i)), (w * 0.74, h * (0.21 + 0.05 * i))], fill=(86, 58, 34, 255), width=SS)
    return finish(img)

def make_flowers(variant):
    w, h = 48 * SS, 36 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    palette = [[(255, 250, 235), (255, 228, 110)], [(255, 160, 190), (255, 230, 120)]][variant]
    for _ in range(7):
        x = rng.uniform(w * 0.15, w * 0.85); y = rng.uniform(h * 0.45, h * 0.92); top = y - rng.uniform(h * 0.22, h * 0.42)
        d.line([(x, y), (x + rng.uniform(-3, 3), top)], fill=(58, 120, 52, 255), width=SS)
        d.ellipse([x - 5 * SS, y - 3 * SS, x + 1, y], fill=(70, 138, 58, 255))
        r = rng.uniform(2.6, 3.8) * SS
        for k in range(5):
            a = k / 5 * math.pi * 2
            d.ellipse([x + 3 + math.cos(a) * r * 0.9 - r * 0.6, top + math.sin(a) * r * 0.9 - r * 0.6, x + 3 + math.cos(a) * r * 0.9 + r * 0.6, top + math.sin(a) * r * 0.9 + r * 0.6], fill=palette[0] + (255,))
        d.ellipse([x + 3 - r * 0.4, top - r * 0.4, x + 3 + r * 0.4, top + r * 0.4], fill=palette[1] + (255,))
    return finish(img)

# ---------------------------------------------------------------- 외부 스프라이트 시트

# 시트(1024x1024, 배경 (61,68,78))에서 쓰는 칸: 이름 -> (x, y, w, h, 배율, 뒤집기, 색조 이동(0..255 HSV 단위), 밝기)
SHEET_BG = (61, 68, 78)
SHEET_PARTS = {
    "tree_a": (12, 825, 165, 174, 1.15, False, 0, 1.0),        # 둥근 나무
    "tree_b": (12, 825, 165, 174, 1.30, True, 8, 0.86),        # 같은 나무를 뒤집고 키우고 조금 더 어둡게
    "tree_c": (12, 825, 165, 174, 1.00, False, -52, 1.04),     # 같은 나무를 가을색으로
    "pine_a": (207, 832, 61, 158, 1.30, False, 0, 1.0),        # 사이프러스
    "pine_b": (851, 20, 68, 115, 1.50, False, 0, 1.0),         # 청록 결정 나무
    "rock_a": (309, 855, 115, 118, 0.85, False, 0, 1.0),
    "rock_b": (586, 856, 117, 118, 0.80, True, 0, 0.94),
    "rock_c": (448, 855, 117, 119, 0.85, False, 0, 1.0),       # 금 광석 박힌 바위
}

def cut_from_sheet(sheet, rect, scale, flip, hue_shift, bright):
    import scipy.ndimage as nd
    x, y, w, h = rect
    pad = 4
    crop = sheet.crop((x - pad, y - pad, x + w + pad, y + h + pad)).convert("RGB")
    a = np.array(crop).astype(float)
    bg = np.array(SHEET_BG, float)
    dist = np.abs(a - bg).max(axis=2)
    bgish = dist < 24
    lab, n = nd.label(bgish)
    border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    outside = np.isin(lab, list(border))
    fg = ~outside
    lab2, n2 = nd.label(fg)                                                # 가장 큰 덩어리만(떨어진 부스러기 제거)
    if n2 > 1:
        sizes = nd.sum(fg, lab2, range(1, n2 + 1)); fg = lab2 == (1 + int(np.argmax(sizes)))
    core = nd.binary_erosion(fg, iterations=1)                              # 가장자리 한 겹은 배경색이 섞여 있어 버린다
    alpha = np.clip(nd.gaussian_filter(core.astype(float), 0.7) * 1.25, 0, 1)
    idx = nd.distance_transform_edt(~core, return_distances=False, return_indices=True)
    filled = a[idx[0], idx[1]]                                              # 바깥 색은 가장 가까운 안쪽 색으로(배경 번짐 제거)
    rgb = np.where(core[..., None], a, filled)
    img = Image.fromarray(np.uint8(np.clip(rgb, 0, 255)), "RGB")
    if hue_shift or bright != 1.0:
        hsv = np.array(img.convert("HSV")).astype(int)
        green = (hsv[..., 0] > 40) & (hsv[..., 0] < 140) & (hsv[..., 1] > 45)          # 잎(초록)만 색조를 옮기고 줄기/바위는 그대로
        hsv[..., 0] = np.where(green, (hsv[..., 0] + hue_shift) % 256, hsv[..., 0])
        hsv[..., 2] = np.clip(hsv[..., 2] * bright, 0, 255)
        img = Image.fromarray(np.uint8(hsv), "HSV").convert("RGB")
    out = img.convert("RGBA"); out.putalpha(Image.fromarray(np.uint8(alpha * 255)))
    bbox = out.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    out = out.crop(bbox)
    if flip: out = out.transpose(Image.FLIP_LEFT_RIGHT)
    if scale != 1.0: out = out.resize((max(1, int(out.width * scale)), max(1, int(out.height * scale))), Image.LANCZOS)
    # 발밑 그림자
    padx, pady = 8, 8
    canvas_img = Image.new("RGBA", (out.width + 2 * padx, out.height + pady), (0, 0, 0, 0))
    sh = Image.new("RGBA", canvas_img.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).ellipse([canvas_img.width * 0.5 - out.width * 0.36, out.height - 5, canvas_img.width * 0.5 + out.width * 0.36, out.height + 7], fill=(8, 20, 10, 105))
    canvas_img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(3)))
    canvas_img.alpha_composite(out, (padx, 0))
    return canvas_img

def sheet_sprites(path):
    sheet = Image.open(path)
    return {name: cut_from_sheet(sheet, (x, y, w, h), sc, fl, hs, br) for name, (x, y, w, h, sc, fl, hs, br) in SHEET_PARTS.items()}

# ---------------------------------------------------------------- 묶기

def pack(sprites):
    """선반식으로 1024 폭에 담는다. 반환: (이미지, {이름: 칸})"""
    order = sorted(sprites.items(), key=lambda kv: -kv[1].size[1])
    W = 1024; x = y = 2; row_h = 0; rects = {}; place = []
    for name, im in order:
        iw, ih = im.size
        if x + iw + 2 > W: x = 2; y += row_h + 2; row_h = 0
        place.append((name, im, x, y)); rects[name] = {"X": x, "Y": y, "W": iw, "H": ih}
        x += iw + 2; row_h = max(row_h, ih)
    H = 1
    while H < y + row_h + 2: H *= 2
    atlas = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    for name, im, px, py in place: atlas.alpha_composite(im, (px, py))
    return atlas, rects

def main():
    args = [a for a in sys.argv[1:]]
    sheet = None
    if "--sheet" in args:
        i = args.index("--sheet"); sheet = args[i + 1]; del args[i:i + 2]
    out = args[0] if args else "."
    os.makedirs(out, exist_ok=True)
    s = {}
    s["tile_grass"] = tile_grass("grass"); s["tile_meadow"] = tile_grass("meadow"); s["tile_forest"] = tile_grass("forest")
    s["tile_dirt"] = tile_dirt(); s["tile_stone"] = tile_stone(); s["tile_sand"] = tile_sand(); s["tile_water"] = tile_water(); s["tile_bridge"] = tile_bridge()
    s["tree_a"] = make_tree(168, 216, (62, 142, 58)); s["tree_b"] = make_tree(192, 228, (46, 120, 52)); s["tree_c"] = make_tree(160, 208, (128, 150, 52))
    s["pine_a"] = make_pine(120, 216, (30, 94, 62)); s["pine_b"] = make_pine(132, 228, (36, 106, 66))
    s["bush_a"] = make_bush(96, 66, (58, 128, 56)); s["bush_b"] = make_bush(84, 60, (74, 140, 60), berries=True)
    s["rock_a"] = make_rock(96, 72); s["rock_b"] = make_rock(72, 60, mossy=True)
    s["house_a"] = make_house(384, 336, (206, 176, 130), (168, 76, 56), (120, 82, 50)); s["house_b"] = make_house(336, 312, (232, 226, 212), (70, 98, 128), (96, 70, 46))
    s["crate"] = make_crate(); s["well"] = make_well(); s["sign"] = make_sign()
    s["flowers_a"] = make_flowers(0); s["flowers_b"] = make_flowers(1)
    if sheet:
        s.update(sheet_sprites(sheet))
        s["pine_a"] = s["pine_a"]; s["pine_b"] = s["pine_b"]
    atlas, rects = pack(s)
    atlas.save(os.path.join(out, "Atlas.png"))
    with open(os.path.join(out, "Atlas.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"Image": "Atlas.png", "Sprites": rects}, f, indent=2)
    print("wrote", len(rects), "sprites,", atlas.size)

if __name__ == "__main__":
    main()
