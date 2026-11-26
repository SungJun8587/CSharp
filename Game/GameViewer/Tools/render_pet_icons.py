#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""render_pet_icons.py : Assets/petticons/pet_<단계>.png 를 그린다(판다 창의 상점 칸, 관리 창의 판다 단계 고르기, 도감).

512px 로 그린 뒤 160px 로 줄인다. render_icons.py 의 도구를 같이 쓴다.
  python Tools/render_pet_icons.py [출력 Assets 폴더]   (기본: ../Assets)
단계(PetTier.json 의 Tier 1~5)마다 털색/눈/장신구/테두리/배경이 다르고, 아래에 단계 수만큼 별이 켜진다.
  1 아기 판다(새싹 대나무, 흰색 카드) / 2 초록 판다(목도리) / 3 푸른 판다(얼음 결정) / 4 보라 판다(리본과 하트) / 5 황금 판다(왕관, 광배, 날개)
"""
import math, os, random, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter
import render_icons as ri
from render_icons import (S, new, mask, poly, ell, union, solid, gradfill, paint, spark, lighten, darken, dilate, erode, rr_mask)

CX = 256
OUT = 160

THEME = {
    # fur: (밝은, 어두운) 털 / patch: 무늬(귀, 눈, 팔다리) / eye: 눈동자 / bg: 배경(가운데, 가장자리) / fr: 테두리(위, 아래) / glow: 후광
    1: dict(fur=((255, 255, 250), (208, 216, 222)), patch=((70, 72, 84), (22, 22, 30)), eye=(40, 44, 70), bg=((248, 250, 254), (112, 122, 146)), fr=((250, 252, 255), (134, 144, 164)), glow=(232, 240, 255), cheek=(255, 150, 160)),
    2: dict(fur=((238, 255, 228), (176, 218, 166)), patch=((52, 104, 66), (18, 48, 28)), eye=(30, 80, 44), bg=((150, 214, 150), (30, 78, 52)), fr=((204, 246, 204), (62, 132, 84)), glow=(150, 255, 170), cheek=(255, 150, 140)),
    3: dict(fur=((236, 246, 255), (166, 196, 244)), patch=((72, 104, 188), (22, 34, 100)), eye=(40, 110, 230), bg=((120, 190, 255), (20, 40, 110)), fr=((236, 246, 255), (92, 118, 176)), glow=(130, 210, 255), cheek=(255, 170, 200)),
    4: dict(fur=((246, 238, 255), (204, 180, 244)), patch=((124, 84, 196), (52, 26, 110)), eye=(110, 50, 200), bg=((190, 150, 255), (52, 24, 112)), fr=((236, 224, 255), (120, 84, 176)), glow=(190, 150, 255), cheek=(255, 150, 200)),
    5: dict(fur=((255, 250, 206), (244, 204, 92)), patch=((204, 148, 36), (104, 66, 10)), eye=(180, 110, 10), bg=((255, 226, 120), (120, 70, 14)), fr=((255, 246, 176), (190, 118, 18)), glow=(255, 226, 120), cheek=(255, 150, 100)),
}


def rrect(x0, y0, x1, y1, r):
    m = mask()
    ImageDraw.Draw(m).rounded_rectangle([x0, y0, x1, y1], radius=r, fill=255)
    return m


def card_layers(tier):
    """바탕 카드와 테두리. 반환: (카드 이미지, 안쪽 마스크)."""
    t = THEME[tier]
    inner = rrect(26, 26, S - 26, S - 26, 74)
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    d = np.clip(np.sqrt((xx - CX) ** 2 + (yy - 230) ** 2) / 340.0, 0, 1)[..., None]
    c0 = np.array(t['bg'][0], np.float32)
    c1 = np.array(t['bg'][1], np.float32)
    rgb = c0 * (1 - d) + c1 * d
    rgb *= (1.0 - 0.30 * np.clip((yy - 330) / 170.0, 0, 1))[..., None]
    rgb += np.array(np.random.RandomState(tier).normal(0, 2.5, (S, S, 1)), np.float32)
    arr = np.dstack([np.clip(rgb, 0, 255), np.array(inner, np.float32)[..., None]]).astype(np.uint8)
    card = Image.fromarray(arr, 'RGBA')
    # 배경 장식(단계마다)
    deco = new()
    rnd = random.Random(tier * 11)
    if tier == 5:                                       # 광배: 중앙에서 퍼지는 빛줄기
        dd = ImageDraw.Draw(mask())
        rays = mask()
        rd = ImageDraw.Draw(rays)
        for i in range(16):
            a0 = math.radians(i * 22.5 - 5)
            a1 = math.radians(i * 22.5 + 5)
            rd.polygon([(CX, 230), (CX + math.cos(a0) * 420, 230 + math.sin(a0) * 420), (CX + math.cos(a1) * 420, 230 + math.sin(a1) * 420)], fill=255)
        rays = rays.filter(ImageFilter.GaussianBlur(2)).point(lambda v: int(v * 0.40))
        deco.alpha_composite(solid(rays, (255, 250, 210), 255))
    for _ in range(9):
        x, y, r = rnd.randint(60, 452), rnd.randint(60, 300), rnd.randint(8, 18)
        if tier in (1, 2):                              # 대나무 잎 조각
            lf = poly([(x, y - r * 1.6), (x + r * .8, y), (x, y + r * 1.6), (x - r * .8, y)], smooth=2)
            deco.alpha_composite(solid(lf, lighten(t['bg'][0], 0.35), 70))
        elif tier == 3:                                 # 눈송이/얼음 점
            spark(deco, x, y, r * 1.1, (230, 246, 255), 150)
        elif tier == 4:                                 # 작은 하트
            deco.alpha_composite(solid(heart(x, y, r * 1.3), (230, 214, 255), 110))
        else:
            spark(deco, x, y, r * 1.2, (255, 252, 214), 190)
    deco.putalpha(ImageChops.multiply(deco.getchannel('A'), inner))
    card.alpha_composite(deco)
    # 위쪽 유리 광택
    gl = mask()
    ImageDraw.Draw(gl).ellipse([-80, -330, S + 80, 190], fill=255)
    gl = ImageChops.multiply(gl, inner).filter(ImageFilter.GaussianBlur(3)).point(lambda v: int(v * 0.14))
    card.alpha_composite(solid(gl, (255, 255, 255), 255))
    # 금속 테두리
    outer = rrect(4, 4, S - 4, S - 4, 88)
    frame = ImageChops.subtract(outer, inner)
    card.alpha_composite(solid(dilate(outer, 3), (10, 8, 14), 255))
    card.alpha_composite(gradfill(frame, t['fr'][0], t['fr'][1]))
    card.alpha_composite(solid(ImageChops.subtract(frame, ImageChops.offset(frame, 0, 5)), (255, 255, 255), 160))
    card.alpha_composite(solid(ImageChops.subtract(frame, ImageChops.offset(frame, 0, -5)), (0, 0, 0), 110))
    card.alpha_composite(solid(ImageChops.subtract(inner, rrect(32, 32, S - 32, S - 32, 68)), (8, 6, 12), 210))
    # 모서리 보석(3단계 이상)
    if tier >= 3:
        gem = {3: ((190, 236, 255), (40, 110, 230)), 4: ((255, 200, 224), (210, 40, 120)), 5: ((255, 240, 160), (240, 120, 20))}[tier]
        for (gx, gy) in ((46, 46), (S - 46, 46), (46, S - 46), (S - 46, S - 46)):
            paint(card, diamond(gx, gy, 26, 30), gem[0], gem[1], ow=5, outline=(20, 10, 20), shadow=False)
    return card, inner


def heart(cx, cy, s):
    pts = []
    for i in range(48):
        a = i / 48.0 * math.tau
        x = 16 * math.sin(a) ** 3
        y = -(13 * math.cos(a) - 5 * math.cos(2 * a) - 2 * math.cos(3 * a) - math.cos(4 * a))
        pts.append((cx + x * s / 16.0, cy + y * s / 16.0))
    return poly(pts)


def diamond(cx, cy, rx, ry):
    return poly([(cx, cy - ry), (cx + rx, cy), (cx, cy + ry), (cx - rx, cy)], smooth=1, k=0.1)


def star(cx, cy, r):
    pts = []
    for i in range(10):
        a = math.radians(-90 + i * 36)
        rr = r if i % 2 == 0 else r * 0.45
        pts.append((cx + math.cos(a) * rr, cy + math.sin(a) * rr))
    return poly(pts, smooth=1, k=0.1)


def fur_paint(layer, m, t, ow=6):
    paint(layer, m, t['fur'][0], t['fur'][1], ow=ow, outline=(24, 18, 30), shadow=False, bevel=False)


def patch_paint(layer, m, t, ow=5):
    paint(layer, m, t['patch'][0], t['patch'][1], ow=ow, outline=(10, 8, 14), shadow=False, bevel=False)


def make_pet(tier):
    t = THEME[tier]
    card, inner = card_layers(tier)
    L = new()

    # --- 후광
    halo = ell((CX, 250), 210, 190).filter(ImageFilter.GaussianBlur(40))
    L.alpha_composite(solid(halo, t['glow'], 120))

    # --- 5단계: 광배(둥근 후광 고리) + 날개
    if tier == 5:
        ringm = ImageChops.subtract(ell((CX, 236), 214), ell((CX, 236), 196))
        L.alpha_composite(solid(ringm.filter(ImageFilter.GaussianBlur(1.5)), (255, 244, 170), 210))
        for side in (-1, 1):
            for i in range(4):
                ang = -40 + i * 20
                L2 = 150 - i * 14
                base = (CX + side * 120, 300 + i * 6)
                a = math.radians(ang)
                tip = (base[0] + side * math.cos(a) * L2, base[1] + math.sin(a) * L2 * 0.9 - 30)
                nx, ny = -(tip[1] - base[1]), tip[0] - base[0]
                nl = math.hypot(nx, ny) or 1
                mid = ((base[0] + tip[0]) / 2, (base[1] + tip[1]) / 2)
                wv = 32
                m = poly([base, (mid[0] + nx / nl * wv, mid[1] + ny / nl * wv), tip, (mid[0] - nx / nl * wv, mid[1] - ny / nl * wv)], smooth=2, k=0.22)
                paint(L, m, (255, 252, 226), (250, 214, 120), ow=5, outline=(120, 76, 10), shadow=False, bevel=True)

    # --- 몸(가슴 위쪽만 보인다) + 팔
    body = ell((CX, 440), 132, 96)
    fur_paint(L, body, t)
    belly = ell((CX, 452), 82, 60)
    L.alpha_composite(solid(belly, lighten(t['fur'][0], 0.2), 110))
    # 목도리(2단계) / 망토(5단계)
    if tier == 2:
        sc = poly([(CX - 120, 352), (CX + 120, 352), (CX + 100, 398), (CX, 412), (CX - 100, 398)], smooth=2, k=0.2)
        paint(L, sc, (255, 150, 90), (200, 62, 30), ow=6, outline=(70, 22, 8), shadow=False)
        for i in range(4):
            sx = CX - 78 + i * 52
            L.alpha_composite(solid(poly([(sx, 366), (sx + 18, 362), (sx + 30, 400), (sx + 12, 404)]), (255, 226, 170), 150))
        tail = poly([(CX + 40, 398), (CX + 96, 400), (CX + 86, 462), (CX + 36, 452)], smooth=2, k=0.2)
        paint(L, tail, (255, 150, 90), (200, 62, 30), ow=6, outline=(70, 22, 8), shadow=False)
    if tier == 5:
        cape = poly([(CX - 150, 360), (CX + 150, 360), (CX + 170, 500), (CX - 170, 500)], smooth=2, k=0.18)
        paint(L, cape, (232, 60, 70), (120, 10, 28), ow=6, outline=(60, 6, 14), shadow=False)
        L.alpha_composite(solid(ell((CX, 372), 38, 14), (255, 228, 120), 255))
        paint(L, diamond(CX, 380, 20, 24), (255, 240, 170), (240, 140, 20), ow=4, outline=(80, 40, 6), shadow=False)
    # 앞발(무늬색) - 아이템을 잡는다
    for side in (-1, 1):
        arm = ell((CX + side * 110, 410), 40, 54)
        patch_paint(L, arm, t)

    # --- 귀
    for side in (-1, 1):
        ear = ell((CX + side * 134, 108), 56)
        patch_paint(L, ear, t, ow=6)
        inn = ell((CX + side * 134, 112), 28)
        L.alpha_composite(solid(inn, lighten(t['patch'][0], 0.25), 255))
        L.alpha_composite(solid(ell((CX + side * 134 - 6, 98), 14, 10), (255, 255, 255), 70))

    # --- 머리
    head = ell((CX, 240), 158, 132)
    fur_paint(L, head, t, ow=7)
    # 머리 안쪽 음영(아래) + 위쪽 하이라이트
    shade = ImageChops.subtract(head, ImageChops.offset(head, 0, -22)).filter(ImageFilter.GaussianBlur(10))
    L.alpha_composite(solid(ImageChops.multiply(shade, erode(head, 3)), darken(t['fur'][1], 0.25), 120))
    L.alpha_composite(solid(ImageChops.multiply(ell((CX - 36, 160), 96, 44).filter(ImageFilter.GaussianBlur(14)), head), (255, 255, 255), 110))

    # --- 눈 무늬 + 눈
    for side in (-1, 1):
        ex, ey = CX + side * 76, 252
        patch = ri.rotm(ell((ex, ey), 46, 62), side * 24, (ex, ey))
        patch_paint(L, patch, t, ow=4)
        iris = ell((ex + side * 2, ey - 2), 24, 30)
        L.alpha_composite(solid(iris, t['eye'], 255))
        # 눈동자 그라데이션(아래가 밝게)
        L.alpha_composite(ImageChops.multiply(gradfill(iris, darken(t['eye'], 0.2), lighten(t['eye'], 0.45)), Image.merge('RGBA', [iris] * 4)))
        L.alpha_composite(solid(ell((ex + side * 2, ey + 4), 12, 16), (12, 10, 18), 255))
        L.alpha_composite(solid(ell((ex - 7, ey - 14), 10, 12), (255, 255, 255), 255))
        L.alpha_composite(solid(ell((ex + 9, ey + 8), 5, 5), (255, 255, 255), 230))
        if tier >= 3:
            spark(L, ex + 12, ey - 8, 9, (255, 255, 255), 230)
    # --- 코, 입, 볼
    nose = poly([(CX - 24, 296), (CX + 24, 296), (CX + 14, 316), (CX - 14, 316)], smooth=3, k=0.3)
    paint(L, nose, (74, 66, 84), (16, 12, 20), ow=3, outline=(8, 6, 12), shadow=False, bevel=False)
    L.alpha_composite(solid(ell((CX - 7, 301), 8, 4), (255, 255, 255), 170))
    mouth = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    md = ImageDraw.Draw(mouth)
    md.line([(CX, 316), (CX, 334)], fill=(30, 20, 30, 255), width=6)
    md.arc([CX - 40, 318, CX, 350], 10, 150, fill=(30, 20, 30, 255), width=6)
    md.arc([CX, 318, CX + 40, 350], 30, 170, fill=(30, 20, 30, 255), width=6)
    L.alpha_composite(mouth)
    for side in (-1, 1):
        L.alpha_composite(solid(ell((CX + side * 122, 316), 28, 15).filter(ImageFilter.GaussianBlur(5)), t['cheek'], 190))

    # --- 장신구
    if tier == 1:                                       # 머리 위 새싹
        stem = poly([(CX - 5, 116), (CX + 5, 116), (CX + 4, 82), (CX - 4, 82)])
        paint(L, stem, (150, 220, 90), (60, 140, 40), ow=4, outline=(16, 70, 20), shadow=False, bevel=False)
        for side in (-1, 1):
            lf = ri.rotm(poly([(CX, 84), (CX + side * 62, 52), (CX + side * 20, 96)], smooth=3, k=0.28), 0)
            paint(L, lf, (200, 250, 120), (50, 150, 50), ow=4, outline=(14, 70, 20), shadow=False)
    if tier == 3:                                       # 이마 얼음 결정
        paint(L, diamond(CX, 150, 20, 40), (240, 252, 255), (90, 180, 255), ow=5, outline=(20, 50, 130), shadow=False)
        paint(L, diamond(CX - 36, 160, 12, 26), (230, 248, 255), (100, 190, 255), ow=4, outline=(20, 50, 130), shadow=False)
        paint(L, diamond(CX + 36, 160, 12, 26), (230, 248, 255), (100, 190, 255), ow=4, outline=(20, 50, 130), shadow=False)
    if tier == 4:                                       # 큰 리본
        c0 = (CX + 110, 120)
        for side in (-1, 1):
            rb = poly([c0, (c0[0] + side * 76, c0[1] - 40), (c0[0] + side * 84, c0[1] + 36)], smooth=3, k=0.25)
            paint(L, rb, (206, 160, 255), (120, 50, 210), ow=5, outline=(46, 10, 90), shadow=False)
        paint(L, ell(c0, 20), (226, 196, 255), (120, 50, 210), ow=5, outline=(46, 10, 90), shadow=False)
        L.alpha_composite(solid(heart(CX - 112, 196, 22), (190, 130, 255), 230))
    if tier == 5:                                       # 왕관 + 이마 보석
        cr = poly([(CX - 90, 128), (CX - 100, 62), (CX - 48, 98), (CX, 40), (CX + 48, 98), (CX + 100, 62), (CX + 90, 128)], smooth=1, k=0.12)
        paint(L, cr, (255, 248, 190), (236, 150, 24), ow=6, outline=(100, 58, 6), shadow=True)
        band = rrect(CX - 92, 112, CX + 92, 138, 10)
        paint(L, band, (255, 236, 130), (214, 124, 16), ow=5, outline=(100, 58, 6), shadow=False, bevel=True)
        for gx, col in ((CX - 100, (255, 100, 110)), (CX, (110, 200, 255)), (CX + 100, (255, 100, 110))):
            L.alpha_composite(solid(ell((gx, 64 if gx != CX else 46), 10), col, 255))
        L.alpha_composite(solid(ell((CX, 125), 12, 12), (255, 90, 110), 255))
        L.alpha_composite(solid(ell((CX - 3, 121), 4, 4), (255, 255, 255), 255))

    # --- 들고 있는 것(앞발 사이)
    if tier == 1:
        for dx in (-18, 18):
            b = poly([(CX + dx - 14, 372), (CX + dx + 14, 372), (CX + dx + 12, 470), (CX + dx - 12, 470)], smooth=1, k=0.08)
            paint(L, b, (176, 232, 110), (66, 150, 52), ow=5, outline=(14, 70, 20), shadow=False)
            L.alpha_composite(solid(rrect(CX + dx - 14, 404, CX + dx + 14, 410, 3), (40, 110, 40), 255))
    elif tier == 2:
        b = poly([(CX - 20, 368), (CX + 20, 368), (CX + 16, 478), (CX - 16, 478)], smooth=1, k=0.08)
        paint(L, b, (176, 232, 110), (66, 150, 52), ow=5, outline=(14, 70, 20), shadow=False)
        for yy_ in (404, 440):
            L.alpha_composite(solid(rrect(CX - 20, yy_, CX + 20, yy_ + 7, 3), (40, 110, 40), 255))
        lf = poly([(CX + 16, 380), (CX + 70, 352), (CX + 44, 396)], smooth=3, k=0.28)
        paint(L, lf, (200, 250, 120), (50, 150, 50), ow=4, outline=(14, 70, 20), shadow=False)
    elif tier == 3:
        paint(L, diamond(CX, 424, 40, 62), (240, 252, 255), (80, 170, 255), ow=6, outline=(18, 50, 140), shadow=True)
        L.alpha_composite(solid(poly([(CX, 362), (CX + 40, 424), (CX, 424)]), (255, 255, 255), 90))
    elif tier == 4:
        paint(L, heart(CX, 420, 76), (206, 160, 255), (110, 40, 200), ow=6, outline=(50, 10, 100), shadow=True)
        L.alpha_composite(solid(ell((CX - 22, 398), 14, 9), (255, 255, 255), 200))
    else:
        paint(L, ell((CX, 424), 48), (255, 250, 190), (240, 150, 20), ow=6, outline=(100, 58, 6), shadow=True)
        paint(L, star(CX, 424, 34), (255, 255, 255), (255, 214, 90), ow=3, outline=(160, 90, 10), shadow=False, bevel=False)

    # --- 한 번 더 앞발(아이템 앞)
    for side in (-1, 1):
        paw = ell((CX + side * 52, 440), 34, 28)
        patch_paint(L, paw, t, ow=5)
        L.alpha_composite(solid(ell((CX + side * 52 - 6, 432), 12, 7), (255, 255, 255), 55))

    # --- 반짝임
    sp = new()
    rnd = random.Random(tier * 5)
    if tier >= 3:
        spark(sp, 96, 130, 22, (255, 255, 255), 235)
        spark(sp, 420, 190, 16, (255, 255, 255), 220)
    if tier == 5:
        spark(sp, 82, 330, 14, (255, 250, 210), 230)
        spark(sp, 440, 340, 18, (255, 250, 210), 230)
    L.alpha_composite(sp)
    L.putalpha(ImageChops.multiply(L.getchannel('A'), inner))

    # --- 단계 별(아래 띠)
    st = new()
    bar = rrect(CX - 20 - tier * 34, 478, CX + 20 + tier * 34, 506, 14)
    st.alpha_composite(solid(bar, (14, 10, 18), 200))
    for i in range(tier):
        x = CX - (tier - 1) * 34 / 2.0 * 1 + i * 34 - (tier - 1) * 17 + (tier - 1) * 17
        x = CX + (i - (tier - 1) / 2.0) * 38
        paint(st, star(x, 493, 17), (255, 250, 190), (244, 170, 30), ow=3, outline=(90, 50, 6), shadow=False, bevel=False)
    card.alpha_composite(L)
    card.alpha_composite(st)
    # 카드 모서리를 다시 깎는다(바깥)
    outer = rrect(4, 4, S - 4, S - 4, 88)
    card.putalpha(ImageChops.multiply(card.getchannel('A'), outer))
    return card


def main():
    base = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'Assets')
    out = os.path.join(base, 'petticons')
    os.makedirs(out, exist_ok=True)
    for tier in range(1, 6):
        img = make_pet(tier).resize((OUT, OUT), Image.LANCZOS).filter(ImageFilter.UnsharpMask(radius=1.0, percent=55, threshold=2))
        img.save(os.path.join(out, 'pet_%d.png' % tier))
    print('pet icons: 5 x %dpx' % OUT)


if __name__ == '__main__':
    main()
