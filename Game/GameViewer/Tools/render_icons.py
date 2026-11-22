#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""render_icons.py : Assets/skillicons/*.png, Assets/currencyicons/*.png 를 다시 그린다.

512px 로 그린 뒤 128px 로 줄인다(안티앨리어싱). 외부 에셋 없이 Pillow + numpy 만 쓴다.
  python Tools/render_icons.py [출력 Assets 폴더]   (기본: ../Assets)
구성: 금속 테두리 + 속성색 방사형 배경 + 그림자/외곽선/면 그라데이션/모서리 하이라이트가 들어간 문양 + 글로우 + 반짝임.
"""
import math, os, random, sys
import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

S = 512
OUT = 128


# ------------------------------------------------------------------ 기본 도구
def new():
    return Image.new('RGBA', (S, S), (0, 0, 0, 0))


def mask():
    return Image.new('L', (S, S), 0)


def lerp(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(len(a)))


def lighten(c, t):
    return tuple(min(255, int(v + (255 - v) * t)) for v in c[:3])


def darken(c, t):
    return tuple(int(v * (1 - t)) for v in c[:3])


def rot(pts, ang, scale=1.0, c=(256, 256)):
    a = math.radians(ang)
    ca, sa = math.cos(a), math.sin(a)
    out = []
    for x, y in pts:
        dx, dy = (x - c[0]) * scale, (y - c[1]) * scale
        out.append((c[0] + dx * ca - dy * sa, c[1] + dx * sa + dy * ca))
    return out


def chaikin(pts, n=2, closed=True, k=0.25):
    for _ in range(n):
        out = []
        m = len(pts)
        for i in range(m if closed else m - 1):
            p, q = pts[i], pts[(i + 1) % m]
            out.append((p[0] * (1 - k) + q[0] * k, p[1] * (1 - k) + q[1] * k))
            out.append((p[0] * k + q[0] * (1 - k), p[1] * k + q[1] * (1 - k)))
        pts = out
    return pts


def poly(pts, smooth=0, k=0.25):
    m = mask()
    if smooth:
        pts = chaikin(pts, smooth, True, k)
    ImageDraw.Draw(m).polygon(pts, fill=255)
    return m


def ell(c, rx, ry=None):
    ry = rx if ry is None else ry
    m = mask()
    ImageDraw.Draw(m).ellipse([c[0] - rx, c[1] - ry, c[0] + rx, c[1] + ry], fill=255)
    return m


def ring(c, r, w):
    return ImageChops.subtract(ell(c, r), ell(c, r - w))


def line(p, q, w):
    m = mask()
    d = ImageDraw.Draw(m)
    d.line([p, q], fill=255, width=int(w))
    r = w / 2
    for x, y in (p, q):
        d.ellipse([x - r, y - r, x + r, y + r], fill=255)
    return m


def union(*ms):
    out = ms[0]
    for m in ms[1:]:
        out = ImageChops.lighter(out, m)
    return out


def rounded(m, r):
    return m.filter(ImageFilter.GaussianBlur(r)).point(lambda v: 255 if v > 127 else 0)


def erode(m, r):
    return m.filter(ImageFilter.GaussianBlur(r)).point(lambda v: 255 if v > 230 else 0)


def dilate(m, r):
    return m.filter(ImageFilter.GaussianBlur(r)).point(lambda v: 255 if v > 12 else 0)


def rotm(m, ang, c=(256, 256)):
    return m.rotate(-ang, center=c, resample=Image.BICUBIC)


def solid(m, col, alpha=255):
    im = Image.new('RGBA', (S, S), tuple(col[:3]) + (0,))
    a = m if alpha >= 255 else m.point(lambda v: int(v * alpha / 255))
    im.putalpha(a)
    return im


def gradfill(m, top, bot, horizontal=False):
    bb = m.getbbox()
    if not bb:
        return Image.new('RGBA', (S, S), (0, 0, 0, 0))
    x0, y0, x1, y1 = bb
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    t = (xx - x0) / max(1, x1 - x0) if horizontal else (yy - y0) / max(1, y1 - y0)
    t = np.clip(t, 0, 1)[..., None]
    a = np.array(top[:3], np.float32)
    b = np.array(bot[:3], np.float32)
    rgb = a * (1 - t) + b * t
    arr = np.dstack([rgb, np.array(m, np.float32)[..., None]]).astype(np.uint8)
    return Image.fromarray(arr, 'RGBA')


def paint(layer, m, top, bot, ow=7, outline=(16, 12, 22), shadow=True, bevel=True, horizontal=False):
    """면 그라데이션 + 외곽선 + 그림자 + 위쪽 하이라이트/아래쪽 음영."""
    if shadow:
        sh = ImageChops.offset(dilate(m, ow), 0, 9).filter(ImageFilter.GaussianBlur(8))
        layer.alpha_composite(solid(sh, (0, 0, 0), 150))
    if ow:
        layer.alpha_composite(solid(dilate(m, ow), outline))
    layer.alpha_composite(gradfill(m, top, bot, horizontal))
    if bevel:
        hi = ImageChops.subtract(m, ImageChops.offset(m, 0, 7))
        hi = ImageChops.multiply(hi, erode(m, 1).point(lambda v: 255 if v else 0) if False else hi)
        lo = ImageChops.subtract(m, ImageChops.offset(m, 0, -7))
        layer.alpha_composite(solid(lo, darken(bot, 0.45), 120))
        layer.alpha_composite(solid(hi, lighten(top, 0.55), 190))
        lf = ImageChops.subtract(m, ImageChops.offset(m, 6, 0))
        layer.alpha_composite(solid(lf, lighten(top, 0.5), 90))


def spark(layer, x, y, r, col=(255, 255, 255), a=230):
    m = mask()
    d = ImageDraw.Draw(m)
    d.polygon([(x, y - r), (x + r * .16, y - r * .16), (x + r, y), (x + r * .16, y + r * .16),
               (x, y + r), (x - r * .16, y + r * .16), (x - r, y), (x - r * .16, y - r * .16)], fill=255)
    glow = m.filter(ImageFilter.GaussianBlur(r * .35))
    layer.alpha_composite(solid(glow, col, a // 2))
    layer.alpha_composite(solid(m, col, a))


# ------------------------------------------------------------------ 테마
THEMES = {
    'warm':   dict(bg=((140, 84, 36), (34, 18, 12)),  fr=((255, 226, 140), (140, 90, 30)),  glow=(255, 176, 70)),
    'fire':   dict(bg=((170, 58, 22), (44, 12, 10)),  fr=((255, 178, 120), (130, 50, 30)),  glow=(255, 120, 40)),
    'green':  dict(bg=((56, 122, 56), (12, 34, 18)),  fr=((196, 244, 154), (70, 122, 50)),  glow=(150, 255, 120)),
    'poison': dict(bg=((84, 112, 40), (18, 28, 14)),  fr=((206, 234, 124), (92, 112, 40)),  glow=(150, 255, 80)),
    'blue':   dict(bg=((44, 108, 158), (10, 24, 46)), fr=((176, 228, 255), (60, 112, 162)), glow=(110, 200, 255)),
    'purple': dict(bg=((100, 54, 150), (24, 12, 42)), fr=((228, 194, 255), (112, 72, 164)), glow=(190, 120, 255)),
    'holy':   dict(bg=((160, 128, 52), (48, 36, 12)), fr=((255, 244, 176), (162, 122, 42)), glow=(255, 236, 140)),
    'earth':  dict(bg=((120, 88, 54), (34, 24, 16)),  fr=((232, 204, 154), (122, 92, 52)),  glow=(240, 172, 84)),
    'red':    dict(bg=((150, 44, 44), (38, 10, 12)),  fr=((255, 176, 164), (132, 52, 52)),  glow=(255, 92, 72)),
    'teal':   dict(bg=((44, 126, 124), (10, 36, 38)), fr=((176, 244, 238), (52, 122, 122)), glow=(100, 240, 220)),
    'steel':  dict(bg=((86, 98, 120), (22, 26, 38)),  fr=((228, 236, 248), (102, 112, 134)), glow=(176, 204, 255)),
    'gold':   dict(bg=((120, 96, 40), (30, 24, 10)),  fr=((255, 238, 160), (150, 110, 36)), glow=(255, 214, 90)),
}


def rr_mask(margin, radius):
    m = mask()
    ImageDraw.Draw(m).rounded_rectangle([margin, margin, S - margin, S - margin], radius=radius, fill=255)
    return m


def frame_bg(theme, seed):
    t = THEMES[theme]
    rnd = random.Random(seed)
    inner = rr_mask(22, 70)
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    d = np.sqrt((xx - 256) ** 2 + (yy - 220) ** 2) / 330.0
    d = np.clip(d, 0, 1)[..., None]
    c0 = np.array(t['bg'][0], np.float32)
    c1 = np.array(t['bg'][1], np.float32)
    rgb = c0 * (1 - d) + c1 * d
    # 은은한 대각 결 + 노이즈
    rgb += (np.sin((xx + yy) / 9.0)[..., None] * 3.0)
    rgb += np.array(np.random.RandomState(seed).normal(0, 3.0, (S, S, 1)), np.float32)
    # 아래쪽을 더 어둡게
    rgb *= (1.0 - 0.35 * np.clip((yy - 300) / 212.0, 0, 1))[..., None]
    arr = np.dstack([np.clip(rgb, 0, 255), np.array(inner, np.float32)[..., None]]).astype(np.uint8)
    bg = Image.fromarray(arr, 'RGBA')
    # 위쪽 유리 광택
    gl = mask()
    ImageDraw.Draw(gl).ellipse([-80, -330, S + 80, 210], fill=255)
    gl = ImageChops.multiply(gl, inner).filter(ImageFilter.GaussianBlur(3)).point(lambda v: int(v * 0.13))
    bg.alpha_composite(solid(gl, (255, 255, 255), 255))
    # 테두리(금속)
    outer = rr_mask(4, 84)
    frame = ImageChops.subtract(outer, rr_mask(22, 70))
    fl = gradfill(frame, t['fr'][0], t['fr'][1])
    bg.alpha_composite(fl)
    bg.alpha_composite(solid(ImageChops.subtract(frame, ImageChops.offset(frame, 0, 5)), (255, 255, 255), 150))
    bg.alpha_composite(solid(ImageChops.subtract(frame, ImageChops.offset(frame, 0, -5)), (0, 0, 0), 110))
    line_in = ImageChops.subtract(rr_mask(22, 70), rr_mask(30, 64))
    bg.alpha_composite(solid(line_in, (8, 6, 12), 200))
    line_hi = ImageChops.subtract(rr_mask(30, 64), rr_mask(34, 60))
    bg.alpha_composite(solid(line_hi, lighten(t['fr'][0], 0.2), 70))
    return bg, inner


def make_icon(glyph, theme, seed=1, sparks=3):
    t = THEMES[theme]
    bg, inner = frame_bg(theme, seed)
    g = glyph()
    sz = int(S * 1.08)
    g = g.resize((sz, sz), Image.LANCZOS).crop(((sz - S) // 2, (sz - S) // 2, (sz - S) // 2 + S, (sz - S) // 2 + S))
    g.putalpha(ImageChops.multiply(g.getchannel('A'), rr_mask(34, 58)))
    # 글로우
    a = g.getchannel('A')
    gl = a.filter(ImageFilter.GaussianBlur(22)).point(lambda v: int(v * 0.75))
    bg.alpha_composite(ImageChops.multiply(solid(gl, t['glow'], 255), Image.merge('RGBA', [inner] * 4)))
    bg.alpha_composite(g)
    rnd = random.Random(seed * 7)
    sl = new()
    for _ in range(sparks):
        spark(sl, rnd.randint(80, 432), rnd.randint(70, 300), rnd.randint(9, 17), lighten(t['glow'], 0.6), 220)
    bg.alpha_composite(sl)
    img = bg.resize((OUT, OUT), Image.LANCZOS)
    return img.filter(ImageFilter.UnsharpMask(radius=1.0, percent=60, threshold=2))


# ------------------------------------------------------------------ 문양들
STEEL = ((244, 248, 255), (118, 134, 170))
GOLD = ((255, 232, 130), (186, 116, 30))
WOOD = ((178, 128, 78), (84, 52, 30))


def g_sword(ang=40, scale=1.0, blade=STEEL, guard=GOLD):
    L = new()
    T = lambda p: rot(p, ang, scale)
    paint(L, poly(T([(256, 48), (282, 98), (282, 318), (230, 318), (230, 98)])), *blade)
    paint(L, poly(T([(250, 104), (262, 104), (262, 304), (250, 304)])), (176, 190, 220), (96, 110, 148), ow=0, shadow=False, bevel=False)
    paint(L, poly(T([(172, 324), (198, 314), (314, 314), (340, 324), (330, 350), (182, 350)]), 1), *guard)
    paint(L, poly(T([(243, 350), (269, 350), (269, 416), (243, 416)])), *WOOD)
    cx, cy = rot([(256, 432)], ang, scale)[0]
    paint(L, ell((cx, cy), 22 * scale), *guard)
    return L


def g_arrow(ang=0, scale=1.0, head=STEEL, fletch=((150, 226, 110), (60, 130, 50)), L=None, dx=0, dy=0, piv=(256, 256)):
    L = L or new()
    T = lambda p: rot([(x + dx, y + dy) for x, y in p], ang, scale, piv)
    paint(L, poly(T([(250, 120), (262, 120), (262, 424), (250, 424)])), *WOOD, ow=5)
    paint(L, poly(T([(256, 36), (296, 134), (256, 114), (216, 134)]), 0), *head, ow=6)
    paint(L, poly(T([(256, 342), (304, 368), (304, 436), (256, 410)])), *fletch, ow=5)
    paint(L, poly(T([(256, 342), (208, 368), (208, 436), (256, 410)])), darken(fletch[0], .12), fletch[1], ow=5)
    return L


def g_spear(ang=0, scale=1.0, head=STEEL, cloth=((255, 110, 90), (150, 30, 30)), L=None, dx=0, dy=0, piv=(256, 256)):
    L = L or new()
    T = lambda p: rot([(x + dx, y + dy) for x, y in p], ang, scale, piv)
    paint(L, poly(T([(250, 160), (262, 160), (262, 452), (250, 452)])), *WOOD, ow=5)
    if cloth:
        paint(L, poly(T([(262, 178), (310, 210), (290, 262), (262, 232)]), 1), *cloth, ow=5)
    paint(L, poly(T([(256, 30), (290, 116), (272, 168), (240, 168), (222, 116)]), 1), *head, ow=6)
    paint(L, poly(T([(252, 52), (260, 52), (260, 150), (252, 150)])), (170, 188, 222), (96, 112, 150), ow=0, shadow=False, bevel=False)
    paint(L, poly(T([(236, 166), (276, 166), (276, 184), (236, 184)])), *GOLD, ow=5)
    return L


def g_burst(n=12, ro=210, ri=100, ang=0, top=(255, 236, 140), bot=(240, 110, 30), core=True, c=(256, 256), L=None):
    L = L or new()
    pts = []
    for i in range(n * 2):
        r = ro if i % 2 == 0 else ri
        a = math.radians(ang + i * 180 / n - 90)
        pts.append((c[0] + r * math.cos(a), c[1] + r * math.sin(a)))
    paint(L, poly(pts), top, bot)
    if core:
        paint(L, ell(c, ri * .55), (255, 255, 255), lighten(top, .4), ow=0, shadow=False, bevel=False)
    return L


def g_flame(c=(256, 256), s=1.0, ang=0, outer=((255, 214, 90), (230, 70, 20)), inner=((255, 255, 220), (255, 190, 60)), L=None):
    L = L or new()
    base = [(256, 44), (292, 128), (344, 198), (360, 288), (332, 386), (256, 444), (180, 386), (152, 288), (170, 214),
            (200, 140), (224, 206), (242, 138)]
    T = lambda p, k=1.0: rot([(256 + (x - 256) * k + c[0] - 256, 256 + (y - 256) * k + c[1] - 256) for x, y in p], ang, s, c)
    paint(L, poly(T(base), 2), *outer)
    ib = [(256, 190), (284, 250), (306, 312), (284, 388), (256, 414), (228, 388), (206, 312), (230, 250)]
    paint(L, poly(T(ib, 1.0), 2), *inner, ow=0, shadow=False)
    return L


def g_crescent(c=(256, 256), R=190, d=(40, -52), top=(255, 240, 190), bot=(240, 140, 40), rr=1.0, L=None, ow=7):
    L = L or new()
    m = ImageChops.subtract(ell(c, R), ell((c[0] + d[0], c[1] + d[1]), R * rr))
    paint(L, m, top, bot, ow=ow)
    return L


def g_horn(ang=0, col=GOLD, waves=3, wcol=(255, 236, 150), L=None):
    L = L or new()
    T = lambda p: rot(p, ang)
    paint(L, poly(T([(96, 218), (136, 218), (334, 112), (360, 138), (360, 374), (334, 400), (136, 294), (96, 294)]), 2, .2), *col)
    paint(L, poly(T([(96, 226), (132, 226), (132, 286), (96, 286)])), (140, 96, 60), (70, 40, 26), ow=5)
    for i in range(waves):
        r = 70 + i * 48
        m = ImageChops.subtract(ell((356, 256), r, r + 12), ell((356, 256), r - 20, r - 8))
        cut = mask()
        ImageDraw.Draw(cut).rectangle([356, 0, S, S], fill=255)
        m = ImageChops.multiply(m, cut)
        paint(L, rotm(m, ang), wcol, lighten(wcol, -0) if False else darken(wcol, .35), ow=5)
    return L


def g_shield(col=((120, 190, 255), (36, 84, 160)), emblem=True):
    L = new()
    pts = [(256, 54), (404, 96), (396, 262), (256, 450), (116, 262), (108, 96)]
    outer = poly(pts, 3, .22)
    paint(L, outer, *GOLD)
    inner = erode(outer, 11)
    paint(L, inner, *col, ow=4, shadow=False)
    if emblem:
        paint(L, rounded(union(poly([(236, 130), (276, 130), (276, 380), (236, 380)]), poly([(168, 190), (344, 190), (344, 228), (168, 228)])), 5),
              (255, 255, 255), (200, 220, 245), ow=4)
    return L


def g_cross(col=((190, 255, 190), (50, 190, 90)), halo=False):
    L = new()
    if halo:
        for i in range(12):
            a = i * 30
            paint(L, poly(rot([(256, 20), (270, 80), (242, 80)], a)), (255, 250, 200), (255, 210, 90), ow=0, shadow=False, bevel=False)
    m = rounded(union(poly([(206, 84), (306, 84), (306, 428), (206, 428)]), poly([(84, 206), (428, 206), (428, 306), (84, 306)])), 9)
    paint(L, m, *col)
    paint(L, erode(m, 14), lighten(col[0], .6), col[0], ow=0, shadow=False, bevel=False)
    return L


def g_cloud(col=((190, 240, 120), (60, 130, 50)), n=7, seed=3):
    L = new()
    rnd = random.Random(seed)
    parts = [ell((256, 300), 130, 78)]
    for (x, y, r) in [(170, 270, 68), (256, 220, 82), (344, 272, 70), (210, 330, 62), (306, 334, 60)]:
        parts.append(ell((x, y), r))
    m = union(*parts)
    paint(L, m, *col)
    for (x, y, r) in [(200, 210, 16), (306, 190, 12), (350, 330, 14), (150, 330, 10)]:
        paint(L, ell((x, y), r), lighten(col[0], .5), col[0], ow=4, shadow=False)
    return L


def g_flask(liquid=((190, 255, 120), (40, 150, 40))):
    L = new()
    body = union(ell((256, 328), 112), poly([(222, 150), (290, 150), (290, 250), (222, 250)]), poly([(206, 140), (306, 140), (306, 166), (206, 166)]))
    paint(L, body, (222, 242, 255), (120, 170, 205))
    liq = ImageChops.multiply(ell((256, 332), 98), poly([(0, 300), (S, 300), (S, S), (0, S)]))
    paint(L, liq, *liquid, ow=0, shadow=False)
    paint(L, ell((256, 300), 98, 14), lighten(liquid[0], .5), liquid[0], ow=0, shadow=False, bevel=False)
    paint(L, poly([(228, 96), (284, 96), (290, 148), (222, 148)], 1), (190, 130, 80), (96, 58, 34), ow=5)
    for (x, y, r) in [(226, 360, 14), (290, 340, 10), (262, 396, 8)]:
        paint(L, ring((x, y), r, 4), (255, 255, 255), lighten(liquid[0], .5), ow=0, shadow=False, bevel=False)
    paint(L, poly([(196, 292), (214, 280), (214, 380), (196, 372)], 2), (255, 255, 255), (230, 245, 255), ow=0, shadow=False, bevel=False)
    return L


def g_splat(col=((170, 255, 190), (30, 160, 110)), seed=5):
    L = new()
    rnd = random.Random(seed)
    pts = []
    n = 14
    for i in range(n):
        a = i * 2 * math.pi / n
        r = rnd.choice([150, 190, 140, 200, 160]) if i % 2 == 0 else rnd.choice([100, 110, 95])
        pts.append((256 + r * math.cos(a), 262 + r * math.sin(a)))
    paint(L, poly(pts, 3), *col)
    for (x, y, r) in [(104, 130, 22), (410, 150, 18), (420, 384, 24), (96, 396, 16), (256, 60, 16)]:
        paint(L, ell((x, y), r), *col, ow=5)
    paint(L, poly([(180, 200), (230, 170), (250, 190), (206, 240)], 2), (255, 255, 255), (220, 255, 240), ow=0, shadow=False, bevel=False)
    for (x, y, r) in [(300, 300, 14), (240, 330, 10)]:
        paint(L, ring((x, y), r, 4), (255, 255, 255), (220, 255, 240), ow=0, shadow=False, bevel=False)
    return L


def g_rings(col=((200, 245, 255), (60, 150, 220))):
    L = new()
    for i, r in enumerate((190, 140, 90)):
        m = ImageChops.subtract(ell((256, 292), r, r * .52), ell((256, 292), r - 22, (r - 22) * .52))
        paint(L, m, lighten(col[0], .2 - i * .1), col[1], ow=5)
    g_burst(8, 90, 42, 0, (255, 255, 255), col[0], True, (256, 292), L)
    return L


def g_ground(glow=((255, 220, 120), (240, 100, 30)), rocks=True):
    L = new()
    paint(L, poly([(44, 310), (110, 290), (200, 300), (312, 290), (404, 300), (468, 316), (468, 452), (44, 452)], 1, .15),
          (176, 140, 100), (74, 52, 38))
    crack = [(256, 296), (236, 340), (276, 372), (240, 420), (262, 452), (292, 452), (272, 414), (310, 368), (268, 336)]
    paint(L, poly(crack), *glow, ow=4, shadow=False)
    if rocks:
        for (pts, dy) in [([(150, 220), (206, 196), (230, 250), (178, 270)], 0), ([(300, 130), (366, 120), (384, 180), (320, 200)], 0),
                          ([(240, 70), (284, 60), (298, 104), (254, 116)], 0), ([(380, 240), (426, 228), (436, 272), (394, 282)], 0)]:
            paint(L, poly(pts, 1, .2), (214, 180, 140), (96, 68, 48))
    return L


def g_chains():
    L = new()
    links = [((176, 184), 45), ((256, 256), -45), ((336, 328), 45)]
    for (c, a) in links:
        m = ImageChops.subtract(ell((256, 256), 100, 56), ell((256, 256), 76, 34))
        m = m.rotate(-a, center=(256, 256), resample=Image.BICUBIC)
        m = ImageChops.offset(m, int(c[0] - 256), int(c[1] - 256))
        paint(L, m, (240, 244, 255), (96, 108, 140))
    return L


def g_lightning(col=((255, 255, 230), (255, 214, 60))):
    L = new()
    paint(L, poly([(318, 36), (176, 262), (252, 262), (196, 476), (356, 214), (274, 214)], 0), *col)
    return L


def g_meteor():
    L = new()
    c = (330, 320)
    dvec = (-0.7071, -0.7071)
    pv = (0.7071, -0.7071)
    tail = [(c[0] + pv[0] * 112, c[1] + pv[1] * 112), (c[0] + dvec[0] * 330, c[1] + dvec[1] * 330), (c[0] - pv[0] * 112, c[1] - pv[1] * 112)]
    paint(L, poly(tail, 2, .2), (255, 220, 100), (240, 70, 20))
    tail2 = [(c[0] + pv[0] * 60, c[1] + pv[1] * 60), (c[0] + dvec[0] * 220, c[1] + dvec[1] * 220), (c[0] - pv[0] * 60, c[1] - pv[1] * 60)]
    paint(L, poly(tail2, 2, .2), (255, 255, 230), (255, 190, 60), ow=0, shadow=False)
    rnd = random.Random(2)
    pts = [(c[0] + (104 + rnd.randint(-14, 14)) * math.cos(i * math.pi / 6), c[1] + (104 + rnd.randint(-14, 14)) * math.sin(i * math.pi / 6)) for i in range(12)]
    paint(L, poly(pts, 2), (170, 120, 96), (60, 34, 30))
    for (p, q) in [((290, 290), (330, 330)), ((330, 330), (350, 380)), ((330, 330), (380, 300))]:
        paint(L, line(p, q, 8), (255, 190, 80), (240, 90, 30), ow=0, shadow=False, bevel=False)
    return L


def g_scope(col=((240, 250, 255), (90, 140, 200)), arrow=False):
    L = new()
    paint(L, ring((256, 256), 168, 24), *col)
    paint(L, ring((256, 256), 96, 12), *col, ow=4)
    for (p, q) in [((256, 40), (256, 140)), ((256, 372), (256, 472)), ((40, 256), (140, 256)), ((372, 256), (472, 256))]:
        paint(L, line(p, q, 14), *col, ow=5)
    paint(L, ell((256, 256), 20), (255, 140, 120), (220, 40, 40), ow=4)
    return L


def g_eye():
    L = new()
    almond = ImageChops.multiply(ell((256, 140), 220, 190), ell((256, 372), 220, 190))
    paint(L, almond, (240, 250, 255), (150, 190, 230))
    paint(L, ell((256, 256), 82), (130, 230, 255), (30, 90, 190), ow=5)
    paint(L, ell((256, 256), 36), (20, 24, 44), (6, 8, 20), ow=0, shadow=False, bevel=False)
    paint(L, ell((232, 232), 14), (255, 255, 255), (230, 245, 255), ow=0, shadow=False, bevel=False)
    return L


def g_armor():
    L = new()
    pts = [(142, 96), (206, 70), (256, 100), (306, 70), (370, 96), (396, 176), (350, 256), (340, 424), (172, 424), (162, 256), (116, 176)]
    paint(L, poly(pts, 2, .2), *STEEL)
    paint(L, poly([(256, 110), (276, 110), (276, 420), (236, 420), (236, 110)]), (200, 212, 236), (110, 126, 160), ow=0, shadow=False, bevel=False)
    crack = [(300, 170), (270, 230), (314, 262), (262, 320), (304, 372)]
    for p, q in zip(crack, crack[1:]):
        paint(L, line(p, q, 10), (30, 22, 30), (10, 6, 12), ow=0, shadow=False, bevel=False)
    return L


def g_chevrons(col=((255, 236, 150), (240, 150, 40))):
    L = new()
    for i, (dx, a) in enumerate([(0, 255), (96, 255), (192, 255)]):
        pts = [(60 + dx, 120), (118 + dx, 120), (198 + dx, 256), (118 + dx, 392), (60 + dx, 392), (140 + dx, 256)]
        t = 1 - i * .22
        paint(L, poly(pts, 1, .12), lerp(col[0], (255, 255, 255), 0.0) if i == 2 else col[0], col[1], ow=5)
    return L


def g_stars_lines(L, col=(255, 255, 255), side=1):
    for i, (y, ln) in enumerate([(150, 120), (210, 170), (330, 150), (390, 110)]):
        paint(L, line((60 if side > 0 else 452, y), ((60 + ln) if side > 0 else (452 - ln), y), 8), lighten(col, 0), col, ow=0, shadow=False, bevel=False)
    return L


# ------------------------------------------------------------------ 스킬 -> 문양 + 테마
def compose(*fns):
    def f():
        L = new()
        for fn in fns:
            L.alpha_composite(fn())
        return L
    return f


def at(fn, ang=0, scale=1.0, dx=0, dy=0):
    """문양을 통째로 회전/축소/이동."""
    def f():
        L = fn()
        if scale != 1.0:
            sz = int(S * scale)
            L2 = L.resize((sz, sz), Image.LANCZOS)
            L = new()
            L.alpha_composite(L2, ((S - sz) // 2, (S - sz) // 2))
        if ang:
            L = L.rotate(-ang, center=(256, 256), resample=Image.BICUBIC)
        if dx or dy:
            L = ImageChops.offset(L, dx, dy)
            # offset 은 감싸므로 가장자리 잔상을 지운다
        return L
    return f


def burst_bg(top, bot, n=12, ro=215, ri=120):
    return lambda: g_burst(n, ro, ri, 8, top, bot, core=False)


def arrows_fan(n=3, spread=26, col=((150, 226, 110), (60, 130, 50)), head=STEEL, scale=.8):
    def f():
        L = new()
        for i in range(n):
            a = (i - (n - 1) / 2) * spread
            g_arrow(a, scale, head, col, L, 0, 0, (256, 430))
        return L
    return f


def arrows_rain(col=((150, 226, 110), (60, 130, 50)), head=STEEL, scale=.72):
    def f():
        L = new()
        for i, (dx, dy) in enumerate([(-120, 40), (0, -30), (120, 50)]):
            g_arrow(155, scale, head, col, L, dx, dy)
        return L
    return f


def spears_fan(n=3, spread=30, scale=.78, cloth=((255, 110, 90), (150, 30, 30)), head=STEEL):
    def f():
        L = new()
        for i in range(n):
            a = (i - (n - 1) / 2) * spread
            g_spear(a, scale, head, cloth, L, 0, 0, (256, 440))
        return L
    return f


ICONS = {}


def add(i, fn, theme):
    ICONS[i] = (fn, theme)


add(0, compose(burst_bg((255, 232, 150), (230, 130, 40), 10, 200, 130), lambda: g_sword(40)), 'steel')       # basic
add(1, compose(burst_bg((255, 224, 130), (240, 110, 40), 12, 215, 130), lambda: g_sword(40, .92)), 'warm')   # 강타
add(2, compose(lambda: g_crescent((256, 256), 200, (46, -58), (255, 244, 200), (240, 150, 50)),
               lambda: g_crescent((256, 256), 140, (32, -40), (255, 255, 240), (255, 200, 90), ow=5)), 'gold')   # 회전베기
add(3, compose(g_scope, lambda: g_arrow(40, .82)), 'green')                                                  # 정밀사격
add(4, compose(lambda: g_stars_lines(new()), arrows_rain()), 'teal')                          # 화살비
add(5, lambda: g_flame(), 'fire')                                                                            # 파이어볼
add(6, compose(burst_bg((255, 220, 110), (230, 70, 20), 14, 220, 105), lambda: g_flame((256, 270), .62)), 'fire')  # 폭발
add(7, lambda: g_horn(-8, GOLD, 3, (255, 240, 160)), 'warm')                                                 # 전투 함성
add(8, lambda: g_ground(), 'earth')                                                                          # 대지 강타
add(9, lambda: g_horn(8, ((255, 150, 130), (170, 40, 40)), 3, (255, 190, 160)), 'red')                        # 포효
add(10, g_flask, 'poison')                                                                                   # 독 안개
add(11, g_splat, 'green')                                                                                    # 점액 폭발
add(12, lambda: g_cross(), 'green')                                                                          # 치유
add(13, lambda: g_cross(((255, 250, 200), (255, 190, 60)), True), 'holy')                                    # 치유의 빛
add(14, compose(lambda: g_flame((256 - 84, 262), .56, -42), lambda: g_flame((256 + 84, 262), .56, 42), lambda: g_flame((256, 270), .78, 0)), 'fire')  # 화염 부채
add(15, compose(lambda: ring_target(), lambda: g_arrow(90, .95)), 'blue')                                    # 관통 사격
add(16, g_rings, 'teal')                                                                                     # 충격파
add(17, lambda: g_shield(), 'blue')                                                                          # 수호의 방패
add(18, compose(lambda: g_stars_lines(new(), (255, 200, 190), -1), lambda: g_spear(45, 1.0)), 'red')  # 관통 찌르기
add(19, compose(lambda: g_crescent((256, 256), 205, (50, -60), (200, 250, 245), (60, 170, 170)), lambda: g_spear(45, .8)), 'teal')  # 회전 창격
add(20, compose(g_chains, lambda: g_arrow(-30, .7, STEEL, ((180, 210, 255), (60, 100, 190)))), 'steel')       # 속박 사격
add(21, compose(lambda: g_arrow(40, .92, ((200, 255, 150), (60, 150, 60)), ((120, 220, 90), (40, 110, 40))), lambda: drips()), 'poison')  # 독화살
add(22, g_eye, 'blue')                                                                                       # 집중
add(23, arrows_fan(3, 30, scale=.86), 'green')                                                                # 일제 사격
add(24, compose(lambda: g_crescent((256, 256), 190, (-50, -50), (255, 170, 150), (200, 40, 50)), lambda: g_spear(30, .92)), 'red')  # 찢는 창끝
add(25, compose(g_chevrons, lambda: g_spear(90, .62, STEEL, ((255, 220, 120), (200, 120, 30)), None, 60, 0)), 'warm')  # 질풍 돌격
add(26, compose(g_armor, lambda: g_spear(180, .8, STEEL, ((255, 110, 90), (150, 30, 30)), None, 0, 60)), 'steel')  # 갑옷 꿰기
add(27, compose(lambda: g_crescent((256, 270), 230, (0, -90), (255, 232, 170), (200, 110, 30)), lambda: g_sword(0, .5)), 'earth')  # 제압 휘두르기
add(28, lambda: g_ground(((255, 240, 160), (255, 120, 40))), 'earth')                                        # 대지 분쇄
add(29, lambda: g_cloud(((200, 150, 255), (90, 40, 150))), 'purple')                                          # 맹독 구름
add(60, compose(burst_bg((255, 160, 130), (200, 40, 40), 14, 225, 120), lambda: g_sword(40, .9, ((255, 240, 240), (200, 120, 130)))), 'red')  # 분노의 일격
add(61, compose(g_rings, at(g_ground, 0, .6, 0, 70)), 'earth')                                        # 지축 흔들기
add(62, compose(g_scope, lambda: g_arrow(-45, .75, STEEL, ((255, 160, 130), (170, 50, 50)))), 'red')          # 저격
add(63, arrows_rain(((170, 255, 130), (50, 160, 60)), ((210, 255, 160), (60, 150, 60))), 'poison')  # 독화살 세례
add(64, g_meteor, 'fire')                                                                                    # 유성
add(65, g_chains, 'purple')                                                                                  # 속박의 사슬
add(66, compose(g_lightning, lambda: g_spear(40, .72, ((235, 248, 255), (120, 170, 230)))), 'blue')           # 섬광 찌르기
add(67, compose(lambda: g_crescent((256, 256), 205, (50, -60), (210, 235, 255), (90, 120, 200)), spears_fan(3, 32, .72)), 'steel')  # 창의 폭풍


def ring_target():
    L = new()
    for r, c in ((170, (250, 250, 255)), (110, (255, 120, 110)), (52, (250, 250, 255))):
        paint(L, ring((256, 256), r, 22), c, darken(c, .3), ow=5)
    return L


def drips():
    L = new()
    for (x, y, r) in [(120, 360, 16), (150, 420, 12), (96, 430, 9)]:
        paint(L, poly([(x, y - r * 2), (x + r, y), (x, y + r), (x - r, y)], 2), (210, 255, 140), (60, 170, 50), ow=4)
    return L


# ------------------------------------------------------------------ 재화
def g_coin():
    L = new()
    c = (256, 256)
    paint(L, ell(c, 196), (255, 238, 140), (190, 120, 30), ow=8)
    paint(L, ring(c, 176, 16), (255, 250, 200), (200, 140, 40), ow=0, shadow=False)
    paint(L, ell(c, 152), (255, 220, 100), (214, 140, 36), ow=0, shadow=False)
    pts = []
    for i in range(10):
        r = 104 if i % 2 == 0 else 46
        a = math.radians(i * 36 - 90)
        pts.append((256 + r * math.cos(a), 262 + r * math.sin(a)))
    paint(L, poly(pts), (255, 252, 210), (240, 170, 50), ow=4)
    for i in range(24):
        a = math.radians(i * 15)
        x, y = 256 + 186 * math.cos(a), 256 + 186 * math.sin(a)
        paint(L, ell((x, y), 4), (150, 90, 20), (110, 60, 10), ow=0, shadow=False, bevel=False)
    return L


def g_gem():
    L = new()
    top = [(150, 130), (362, 130), (448, 232), (64, 232)]
    bottom = [(64, 232), (448, 232), (256, 452)]
    paint(L, poly(bottom), (110, 200, 255), (20, 70, 190))
    paint(L, poly(top), (200, 240, 255), (80, 170, 245))
    paint(L, poly([(64, 232), (150, 130), (200, 232)]), (160, 220, 255), (70, 160, 240), ow=0, shadow=False, bevel=False)
    paint(L, poly([(150, 130), (256, 130), (200, 232)]), (230, 250, 255), (140, 210, 255), ow=0, shadow=False, bevel=False)
    paint(L, poly([(256, 130), (362, 130), (312, 232), (200, 232)]), (190, 235, 255), (90, 180, 250), ow=0, shadow=False, bevel=False)
    paint(L, poly([(362, 130), (448, 232), (312, 232)]), (110, 190, 245), (40, 120, 220), ow=0, shadow=False, bevel=False)
    paint(L, poly([(64, 232), (200, 232), (256, 452)]), (90, 180, 255), (20, 90, 200), ow=0, shadow=False, bevel=False)
    paint(L, poly([(312, 232), (448, 232), (256, 452)]), (40, 110, 220), (10, 50, 150), ow=0, shadow=False, bevel=False)
    return L


def g_plain(glyph, theme):
    # 재화 아이콘은 틀 없이 문양만 (원본도 틀이 없다)
    L = glyph()
    out = new()
    a = L.getchannel('A')
    gl = a.filter(ImageFilter.GaussianBlur(14)).point(lambda v: int(v * .5))
    out.alpha_composite(solid(gl, THEMES[theme]['glow'], 255))
    out.alpha_composite(L)
    sl = new()
    rnd = random.Random(11)
    for _ in range(3):
        spark(sl, rnd.randint(110, 400), rnd.randint(90, 330), rnd.randint(14, 24), (255, 255, 255), 235)
    out.alpha_composite(sl)
    img = out.resize((OUT, OUT), Image.LANCZOS)
    return img.filter(ImageFilter.UnsharpMask(radius=1.0, percent=60, threshold=2))


def main():
    base = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'Assets')
    sk = os.path.join(base, 'skillicons')
    cu = os.path.join(base, 'currencyicons')
    os.makedirs(sk, exist_ok=True)
    os.makedirs(cu, exist_ok=True)
    for i, (fn, theme) in sorted(ICONS.items()):
        name = 'basic.png' if i == 0 else 'skill_%d.png' % i
        make_icon(fn, theme, seed=i + 3).save(os.path.join(sk, name))
    g_plain(g_coin, 'gold').save(os.path.join(cu, 'currency_1.png'))
    g_plain(g_gem, 'blue').save(os.path.join(cu, 'currency_2.png'))
    print('icons:', len(ICONS), '+ 2 currency')


if __name__ == '__main__':
    main()
