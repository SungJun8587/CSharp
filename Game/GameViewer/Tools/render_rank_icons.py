#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""render_rank_icons.py : Assets/rankicons/rank_<번호>.png 를 그린다(닉네임 앞 계급 휘장).

512px 로 그린 뒤 64px(rank_N.png)와 32px(rank_N_s.png)로 줄인다. render_icons.py 의 도구(paint/gradfill/poly ...)를 같이 쓴다.
  python Tools/render_rank_icons.py [출력 Assets 폴더]   (기본: ../Assets)
계급 번호와 모양은 Rank.json 의 순서를 따른다(Core/Logic/RankShape.cs 와 같은 규칙, 대한민국 국군 계급장):
  0 훈련병(계급장 없음) / 1~4 병(막대 1~4) / 5~8 부사관(무궁화 + 갈매기표 1~4) / 9 준위(금색 마름모) / 10~12 위관(은색 마름모 1~3)
  / 13~15 영관(무궁화 1~3) / 16~19 장성(별 1~4)
계급군마다 방패 윤곽, 금속 테두리, 바탕색, 문양이 다르다. 높을수록 테두리가 화려해지고(월계수, 날개, 왕관, 후광) 한눈에 구분된다.
"""
import math, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter
import render_icons as ri
from render_icons import (S, new, mask, poly, ell, union, solid, gradfill, paint, spark, lighten, darken, dilate, erode, rot, chaikin)

CX = 256


# ------------------------------------------------------------------ 모양
def shield_pts(sc=1.0, top=44, bottom=480, wide=186, shoulder=84, waist=330):
    """방패 윤곽(좌우 대칭). 위가 넓고 아래가 뾰족하다. sc 로 가운데 기준 축소."""
    p = [(CX - wide, top + 22), (CX - wide * 0.55, top - 4), (CX, top + 20), (CX + wide * 0.55, top - 4), (CX + wide, top + 22),
         (CX + wide, shoulder + 150), (CX + wide * 0.82, waist), (CX + wide * 0.42, bottom - 70), (CX, bottom),
         (CX - wide * 0.42, bottom - 70), (CX - wide * 0.82, waist), (CX - wide, shoulder + 150)]
    cy = (top + bottom) / 2.0
    return [(CX + (x - CX) * sc, cy + (y - cy) * sc) for x, y in p]


def shield(sc=1.0, **kw):
    return poly(shield_pts(sc, **kw), smooth=3, k=0.25)


def chevron(cy, w=150, t=46, drop=52):
    """위가 뾰족한 갈매기표 하나(띠). cy 는 꼭짓점 높이."""
    pts = [(CX - w, cy + drop), (CX, cy), (CX + w, cy + drop), (CX + w, cy + drop + t), (CX, cy + t), (CX - w, cy + drop + t)]
    return poly(pts, smooth=1, k=0.12)


def star_pts(cx, cy, r, ang=-90, inner=0.42):
    out = []
    for i in range(10):
        a = math.radians(ang + i * 36)
        rr = r if i % 2 == 0 else r * inner
        out.append((cx + math.cos(a) * rr, cy + math.sin(a) * rr))
    return out


def star(cx, cy, r):
    return poly(star_pts(cx, cy, r), smooth=1, k=0.1)


def diamond(cx, cy, rx, ry):
    return poly([(cx, cy - ry), (cx + rx, cy), (cx, cy + ry), (cx - rx, cy)], smooth=1, k=0.1)


def leaf(cx, cy, length, width, ang):
    pts = [(0, -length / 2), (width / 2, -length * 0.15), (width * 0.34, length * 0.3), (0, length / 2), (-width * 0.34, length * 0.3), (-width / 2, -length * 0.15)]
    a = math.radians(ang)
    ca, sa = math.cos(a), math.sin(a)
    return poly([(cx + x * ca - y * sa, cy + x * sa + y * ca) for x, y in pts], smooth=2, k=0.25)


def wing(side, spread=1.0):
    """방패 옆으로 뻗는 깃털 날개(side -1 왼쪽, +1 오른쪽). 깃털 5장을 위로 부채꼴로 펼친다(앞쪽 깃털이 짧다)."""
    ms = []
    for i in range(5):
        ang = -52 + i * 19                      # 위쪽(-52도)에서 아래쪽(+24도)으로
        L = (128 - i * 6) * spread
        base = (CX + side * 150, 236 + i * 10)
        a = math.radians(ang)
        tip = (base[0] + side * math.cos(a) * L, base[1] + math.sin(a) * L)
        nx, ny = -(tip[1] - base[1]), tip[0] - base[0]
        nl = math.hypot(nx, ny) or 1
        wv = 34 * spread
        mid = ((base[0] + tip[0]) / 2, (base[1] + tip[1]) / 2)
        pts = [base, (mid[0] + nx / nl * wv, mid[1] + ny / nl * wv), tip, (mid[0] - nx / nl * wv, mid[1] - ny / nl * wv)]
        ms.append(poly(pts, smooth=2, k=0.22))
    return ms


# ------------------------------------------------------------------ 한 계급
# 종류(kind): 0 훈련병(계급장 없음) 1 병(막대) 2 부사관(무궁화+갈매기) 3 준위(금색 마름모) 4 위관(은색 마름모) 5 영관(무궁화) 6 장성(별)
SILVER = ((255, 255, 255), (170, 182, 204))
GOLDM = ((255, 244, 170), (230, 150, 30))
PAL = {
    # 테두리(위, 아래), 바탕(위, 아래), 문양(위, 아래), 글로우
    0: dict(rim=((190, 194, 202), (84, 88, 100)), plate=((84, 90, 100), (34, 38, 48)), sym=SILVER, glow=(160, 168, 184)),
    1: dict(rim=((226, 236, 200), (96, 120, 70)), plate=((96, 132, 62), (30, 54, 28)), sym=SILVER, glow=(190, 240, 130)),
    2: dict(rim=((255, 236, 150), (170, 104, 22)), plate=((52, 84, 150), (16, 28, 66)), sym=GOLDM, glow=(255, 214, 100)),
    3: dict(rim=((255, 236, 150), (170, 104, 22)), plate=((30, 120, 118), (8, 40, 44)), sym=GOLDM, glow=(255, 214, 100)),
    4: dict(rim=((246, 250, 255), (112, 126, 150)), plate=((34, 88, 170), (10, 26, 74)), sym=SILVER, glow=(170, 210, 255)),
    5: dict(rim=((255, 240, 168), (184, 112, 20)), plate=((118, 52, 170), (36, 14, 74)), sym=SILVER, glow=(220, 190, 255)),
    6: dict(rim=((255, 246, 190), (200, 120, 16)), plate=((196, 36, 52), (74, 8, 22)), sym=SILVER, glow=(255, 120, 80)),
}


def flower(cx, cy, r):
    """무궁화: 둥근 꽃잎 5장."""
    ms = []
    for k in range(5):
        a = -90 + k * 72
        c = (cx + math.cos(math.radians(a)) * r * 0.52, cy + math.sin(math.radians(a)) * r * 0.52)
        e = ell(c, r * 0.52, r * 0.52)
        ms.append(e)
    return union(*ms)


def flower_lines(cx, cy, r):
    m = mask()
    d = ImageDraw.Draw(m)
    for k in range(5):
        a = math.radians(-90 + k * 72 + 36)
        d.line([(cx, cy), (cx + math.cos(a) * r * 0.9, cy + math.sin(a) * r * 0.9)], fill=255, width=max(3, int(r * 0.07)))
    return m


def paint_flower(layer, cx, cy, r, top, bot, ow=6, outline=(20, 14, 30)):
    paint(layer, flower(cx, cy, r), top, bot, ow=ow, outline=outline)
    layer.alpha_composite(solid(flower_lines(cx, cy, r), darken(bot, 0.55), 170))
    paint(layer, ell((cx, cy), r * 0.2), lighten(top, 0.4), darken(bot, 0.1), ow=3, outline=darken(bot, 0.6), shadow=False, bevel=False)


def make_rank(rank):
    kind, n = shape(rank)
    pal = PAL[kind]
    layer = new()

    # --- 후광(준위 이상)
    if kind >= 3:
        a = shield(1.15).filter(ImageFilter.GaussianBlur(26 if kind == 6 else 16))
        layer.alpha_composite(solid(a, pal['glow'], 170 if kind == 6 else 90))

    # --- 날개(장성) / 월계수(영관)
    if kind == 6:
        wgold = ((255, 244, 180), (214, 134, 20))
        for side in (-1, 1):
            ws = wing(side, 1.0 + 0.06 * n)
            for m in reversed(ws):
                paint(layer, m, wgold[0], wgold[1], ow=6, outline=(70, 36, 6), shadow=False, bevel=True)
    if kind == 5:
        lg = ((206, 255, 150), (52, 132, 46))
        for side in (-1, 1):
            for i in range(7):
                tt = i / 6.0
                x = CX + side * (198 + 16 * math.sin(tt * math.pi))
                y = 410 - tt * 270
                paint(layer, leaf(x, y, 84, 40, side * (18 + tt * 46)), lg[0], lg[1], ow=5, outline=(12, 56, 18), shadow=False, bevel=True)

    # --- 방패: 테두리 -> 바탕
    rim = shield(1.0)
    paint(layer, rim, pal['rim'][0], pal['rim'][1], ow=9, outline=(20, 14, 18), shadow=True, bevel=True)
    plate = shield(0.82)
    layer.alpha_composite(solid(dilate(plate, 4), (8, 6, 12), 255))
    layer.alpha_composite(plate_gradient(plate, pal['plate']))
    inner_line = ImageChops.subtract(shield(0.9), shield(0.86))
    layer.alpha_composite(solid(inner_line, lighten(pal['rim'][0], 0.2), 150))
    if kind >= 3:
        notch = ImageChops.subtract(shield(0.8), shield(0.77))
        layer.alpha_composite(solid(notch, (255, 255, 255), 40))

    # --- 문양(대한민국 국군 계급장)
    sym = new()
    st, sb = pal['sym']
    if kind == 1:                                       # 가로 막대(짝대기) 1~4개
        gap = 62
        top = 262 - (n - 1) * gap / 2 - 20
        for i in range(n):
            bar = poly([(CX - 112, top + i * gap), (CX + 112, top + i * gap), (CX + 112, top + i * gap + 40), (CX - 112, top + i * gap + 40)], smooth=1, k=0.08)
            paint(sym, bar, st, sb, ow=6, outline=(20, 34, 16))
    elif kind == 2:                                     # 무궁화 + 갈매기표(위가 뾰족) 1~4개
        gap = 46
        base = 292 - (n - 1) * gap / 2
        paint_flower(sym, CX, base - 96, 62, st, sb, ow=5, outline=(60, 34, 4))
        for i in range(n):
            paint(sym, chevron(base + i * gap - 22, w=104, t=30, drop=34), st, sb, ow=5, outline=(60, 34, 4))
    elif kind == 3:                                     # 준위: 금색 마름모 1개
        paint(sym, diamond(CX, 262, 84, 112), st, sb, ow=7, outline=(60, 34, 4))
        sym.alpha_composite(solid(poly([(CX, 150), (CX + 84, 262), (CX, 262)]), (255, 255, 255), 80))
        sym.alpha_composite(solid(poly([(CX, 262), (CX - 84, 262), (CX, 374)]), (120, 60, 0), 60))
    elif kind == 4:                                     # 위관: 은색 마름모 1~3개
        rx, ry, gx = {1: (66, 88, 0), 2: (54, 72, 66), 3: (42, 56, 48)}[n]
        left = CX - (n - 1) * gx
        for i in range(n):
            x = left + i * gx * 2 if n > 1 else CX
            paint(sym, diamond(x, 262, rx, ry), st, sb, ow=6, outline=(10, 22, 56))
            sym.alpha_composite(solid(poly([(x, 262 - ry), (x + rx, 262), (x, 262)]), (255, 255, 255), 100))
    elif kind == 5:                                     # 영관: 무궁화 1~3송이
        pos = {1: [(CX, 256, 96)], 2: [(CX - 76, 262, 70), (CX + 76, 262, 70)], 3: [(CX, 190, 62), (CX - 74, 308, 62), (CX + 74, 308, 62)]}[n]
        for (x, y, r) in pos:
            paint_flower(sym, x, y, r, st, sb, ow=5, outline=(30, 10, 56))
    elif kind == 6:                                     # 장성: 별 1~4개
        r = {1: 92, 2: 66, 3: 56, 4: 48}[n]
        pos = {1: [(CX, 250)], 2: [(CX - 76, 256), (CX + 76, 256)],
               3: [(CX, 188), (CX - 78, 310), (CX + 78, 310)],
               4: [(CX, 170), (CX - 86, 262), (CX + 86, 262), (CX, 350)]}[n]
        for (x, y) in pos:
            paint(sym, star(x, y, r), st, sb, ow=6, outline=(70, 14, 14))
            sp = star(x, y, r * 0.45)
            sym.alpha_composite(solid(sp, (255, 255, 255), 110))

    # 문양 발광
    glow = sym.getchannel('A').filter(ImageFilter.GaussianBlur(14)).point(lambda v: int(v * 0.5))
    layer.alpha_composite(ImageChops.multiply(solid(glow, pal['glow'], 255), Image.merge('RGBA', [shield(0.82)] * 4)))
    layer.alpha_composite(sym)

    # --- 방패 위 유리 광택
    gl = mask()
    ImageDraw.Draw(gl).ellipse([CX - 250, -310, CX + 250, 190], fill=255)
    gl = ImageChops.multiply(gl, shield(0.82)).filter(ImageFilter.GaussianBlur(2)).point(lambda v: int(v * 0.16))
    layer.alpha_composite(solid(gl, (255, 255, 255), 255))
    if kind == 6 and n == 4:                            # 대장: 왕관
        crown = poly([(CX - 70, 78), (CX - 70, 30), (CX - 34, 58), (CX, 10), (CX + 34, 58), (CX + 70, 30), (CX + 70, 78)], smooth=1, k=0.1)
        paint(layer, crown, (255, 246, 180), (232, 148, 24), ow=6, outline=(70, 36, 6), shadow=False)
        layer.alpha_composite(solid(ell((CX, 52), 12), (255, 80, 90), 255))
    sl = new()
    if kind >= 3:
        spark(sl, CX - 138, 92, 22 if kind == 6 else 16, lighten(pal['glow'], 0.7), 235)
    if kind == 6:
        spark(sl, CX + 150, 360, 16, lighten(pal['glow'], 0.7), 220)
    layer.alpha_composite(sl)
    return layer


def plate_gradient(m, cols):
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    d = np.clip(np.sqrt((xx - CX) ** 2 + ((yy - 210) * 1.1) ** 2) / 280.0, 0, 1)[..., None]
    c0 = np.array(cols[0], np.float32)
    c1 = np.array(cols[1], np.float32)
    rgb = c0 * (1 - d) + c1 * d
    rgb *= (1.0 - 0.28 * np.clip((yy - 300) / 200.0, 0, 1))[..., None]
    arr = np.dstack([np.clip(rgb, 0, 255), np.array(m, np.float32)[..., None]]).astype(np.uint8)
    return Image.fromarray(arr, 'RGBA')


def shape(rank):
    """RankShape.Of 와 같은 규칙: (kind, count). Core/Logic/RankShape.cs 참고."""
    if rank <= 0: return 0, 0
    if rank <= 4: return 1, rank
    if rank <= 8: return 2, rank - 4
    if rank == 9: return 3, 1
    if rank <= 12: return 4, rank - 9
    if rank <= 15: return 5, rank - 12
    return 6, min(4, rank - 15)


def crop_square(img, pad=8):
    bb = img.getchannel('A').point(lambda v: 255 if v > 90 else 0).getbbox()
    cx = (bb[0] + bb[2]) / 2.0
    cy = (bb[1] + bb[3]) / 2.0
    half = max(bb[2] - bb[0], bb[3] - bb[1]) / 2.0 + pad
    return img.crop((int(cx - half), int(cy - half), int(cx + half), int(cy + half)))


def main():
    base = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'Assets')
    out = os.path.join(base, 'rankicons')
    os.makedirs(out, exist_ok=True)
    for rank in range(20):
        big = make_rank(rank)
        sq = crop_square(big, 10)
        a = sq.resize((64, 64), Image.LANCZOS).filter(ImageFilter.UnsharpMask(radius=0.8, percent=50, threshold=2))
        b = sq.resize((32, 32), Image.LANCZOS).filter(ImageFilter.UnsharpMask(radius=0.7, percent=70, threshold=2))
        a.save(os.path.join(out, 'rank_%d.png' % rank))
        b.save(os.path.join(out, 'rank_%d_s.png' % rank))
    print('rank icons: 20 x (64px, 32px)')


if __name__ == '__main__':
    main()
