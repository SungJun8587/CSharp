#!/usr/bin/env python3
"""make_glyph_icons.py : 창 안 글자 앞에 붙는 작은 아이콘 한 장(Assets/ui/glyphs.png, 64px 칸 8열 x 3줄)을 코드로 그린다.
  python Tools/make_glyph_icons.py [Assets 폴더]
칸 번호(왼쪽 위부터 가로로) = UiGlyph 번호: 0 공격력(칼) 1 방어력(방패) 2 공격 속도(칼 둘) 3 사거리(조준) 4 초당 공격력(폭발) 5 이동 속도(신발) 6 체력 회복(십자)
7 MP 회복(소용돌이) 8 체력(하트) 9 MP(보석) 10 처치(해골) 11 사망(해골) 12 총 피해(폭발) 13 받은 피해(방패) 14 전투력(칼 둘 금색) 15 공적치(월계관)
16 물약 17 안내(느낌표 원) 18 정렬(목록) 19 확장(네 방향 화살표) 20 스킬(번개) 21 계급(갈매기) 22 경험치(별) 23 가방. 4배로 그려 줄여서 부드럽게 한다. 필요: pillow."""
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter

S, Q = 64, 4
TAN, TAN_D, GOLD, RED, BLUE, WHITE = (226, 212, 172), (140, 120, 84), (255, 205, 84), (232, 70, 70), (70, 160, 255), (245, 245, 250)


def cell():
    im = Image.new("RGBA", (S * Q, S * Q), (0, 0, 0, 0)); return im, ImageDraw.Draw(im)


def P(pts): return [(x * Q, y * Q) for x, y in pts]


def line(d, a, b, w, col): d.line([(a[0] * Q, a[1] * Q), (b[0] * Q, b[1] * Q)], fill=col, width=int(w * Q))


def sword(d, x0, y0, x1, y1, col=TAN, hi=WHITE):
    ang = math.atan2(y1 - y0, x1 - x0); nx, ny = -math.sin(ang), math.cos(ang); L = math.hypot(x1 - x0, y1 - y0)
    tip = (x1, y1); bx, by = x0 + (x1 - x0) * 0.28, y0 + (y1 - y0) * 0.28
    d.polygon(P([(bx + nx * 4.6, by + ny * 4.6), tip, (bx - nx * 4.6, by - ny * 4.6)]), fill=col)
    line(d, (bx, by), tip, 1.6, hi)
    gx, gy = x0 + (x1 - x0) * 0.26, y0 + (y1 - y0) * 0.26
    line(d, (gx + nx * 7, gy + ny * 7), (gx - nx * 7, gy - ny * 7), 3.2, TAN_D)
    line(d, (x0, y0), (gx, gy), 3.4, TAN_D)


def g_sword(d): sword(d, 12, 52, 52, 12)


def shield_path(cx, cy, w, h):
    return [(cx - w, cy - h), (cx + w, cy - h), (cx + w, cy + h * 0.1), (cx, cy + h), (cx - w, cy + h * 0.1)]


def g_shield(d, col=TAN):
    d.polygon(P(shield_path(32, 32, 17, 20)), fill=col)
    d.polygon(P(shield_path(32, 33, 12.5, 15)), fill=(70, 80, 96))
    line(d, (32, 22), (32, 42), 3, col); line(d, (24, 29), (40, 29), 3, col)


def g_swords2(d, col=TAN):
    sword(d, 10, 54, 50, 14, col); sword(d, 54, 54, 14, 14, col)


def g_aim(d):
    d.ellipse([c * Q for c in (14, 14, 50, 50)], outline=TAN, width=4 * Q // 1)
    d.ellipse([c * Q for c in (26, 26, 38, 38)], fill=TAN)
    for a, b in (((32, 5), (32, 18)), ((32, 46), (32, 59)), ((5, 32), (18, 32)), ((46, 32), (59, 32))): line(d, a, b, 3.4, TAN)


def burst(d, col, cx=32, cy=32, r1=26, r2=12, n=8):
    pts = []
    for i in range(n * 2):
        a = math.pi * i / n - math.pi / 2; r = r1 if i % 2 == 0 else r2
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    d.polygon(P(pts), fill=col); d.ellipse([c * Q for c in (cx - 6, cy - 6, cx + 6, cy + 6)], fill=(255, 240, 200))


def g_boot(d):
    d.polygon(P([(22, 8), (38, 8), (38, 34), (54, 42), (54, 54), (14, 54), (14, 44), (22, 40)]), fill=TAN)
    d.polygon(P([(14, 50), (54, 50), (54, 56), (14, 56)]), fill=TAN_D)
    line(d, (22, 20), (38, 20), 2.4, TAN_D)


def g_plus(d):
    line(d, (32, 8), (32, 56), 12, (70, 190, 255)); line(d, (8, 32), (56, 32), 12, (70, 190, 255))
    line(d, (32, 12), (32, 52), 5, (200, 240, 255)); line(d, (12, 32), (52, 32), 5, (200, 240, 255))


def g_swirl(d):
    for i, col in enumerate(((60, 130, 255), (150, 200, 255))):
        pts = []
        for k in range(0, 300, 6):
            a = math.radians(k + i * 120); r = 5 + k * 0.085
            pts.append((32 + r * math.cos(a), 32 + r * math.sin(a)))
        d.line(P(pts), fill=col, width=(5 - i) * Q)


def g_heart(d):
    pts = []
    for k in range(0, 360, 4):
        t = math.radians(k); x = 16 * math.sin(t) ** 3; y = -(13 * math.cos(t) - 5 * math.cos(2 * t) - 2 * math.cos(3 * t) - math.cos(4 * t))
        pts.append((32 + x * 1.55, 30 + y * 1.55))
    d.polygon(P(pts), fill=RED)
    d.ellipse([c * Q for c in (16, 14, 26, 22)], fill=(255, 170, 170))


def g_gem(d):
    d.polygon(P([(32, 6), (56, 26), (32, 58), (8, 26)]), fill=BLUE)
    d.polygon(P([(32, 6), (44, 26), (32, 58), (20, 26)]), fill=(130, 205, 255))
    d.polygon(P([(8, 26), (56, 26), (44, 26), (20, 26)]), fill=(40, 110, 220))
    line(d, (8, 26), (56, 26), 1.6, WHITE)


def g_skull(d):
    d.ellipse([c * Q for c in (12, 8, 52, 46)], fill=TAN); d.rectangle([c * Q for c in (22, 38, 42, 54)], fill=TAN)
    for cx in (24, 40): d.ellipse([c * Q for c in (cx - 6, 24, cx + 6, 36)], fill=(40, 44, 54))
    d.polygon(P([(32, 36), (28, 43), (36, 43)]), fill=(40, 44, 54))
    for x in (27, 32, 37): line(d, (x, 46), (x, 54), 1.6, (40, 44, 54))


def g_shield_small(d): g_shield(d, (200, 205, 215))


def g_laurel(d):
    for sgn in (-1, 1):
        for k in range(6):
            a = math.radians(100 + k * 22) if sgn < 0 else math.radians(80 - k * 22)
            cx, cy = 32 + sgn * (-18 + 0) * 0 + sgn * 17 * math.sin(math.radians(k * 24 + 10)) * 1.0, 50 - k * 8.5
            ex, ey = cx + sgn * 8, cy - 5
            d.polygon(P([(cx, cy), (ex, ey - 3), (ex + sgn * 4, ey + 3)]), fill=GOLD)
    d.ellipse([c * Q for c in (24, 22, 40, 38)], fill=GOLD); d.ellipse([c * Q for c in (28, 26, 36, 34)], fill=(255, 240, 200))


def g_potion(d):
    d.polygon(P([(26, 6), (38, 6), (38, 20), (50, 44), (46, 56), (18, 56), (14, 44), (26, 20)]), fill=(120, 150, 170))
    d.polygon(P([(24, 34), (40, 34), (50, 46), (46, 56), (18, 56), (14, 46)]), fill=RED)
    d.rectangle([c * Q for c in (25, 4, 39, 10)], fill=(190, 150, 90))


def g_info(d):
    d.ellipse([c * Q for c in (6, 6, 58, 58)], outline=GOLD, width=4 * Q)
    line(d, (32, 16), (32, 36), 6, GOLD); d.ellipse([c * Q for c in (28, 42, 36, 50)], fill=GOLD)


def g_list(d):
    for y in (16, 32, 48):
        d.ellipse([c * Q for c in (8, y - 4, 16, y + 4)], fill=TAN); line(d, (22, y), (56, y), 5, TAN)


def g_expand(d):
    for (cx, cy, dx, dy) in ((12, 12, 1, 1), (52, 12, -1, 1), (12, 52, 1, -1), (52, 52, -1, -1)):
        line(d, (cx, cy), (cx + dx * 16, cy + dy * 16), 4.5, GOLD)
        d.polygon(P([(cx, cy), (cx + dx * 14, cy), (cx, cy + dy * 14)]), fill=GOLD)


def g_bolt(d):
    d.polygon(P([(36, 4), (14, 36), (30, 36), (24, 60), (50, 26), (34, 26)]), fill=GOLD)


def g_rank(d):
    for i in range(3):
        y = 10 + i * 16
        d.polygon(P([(10, y + 14), (32, y), (54, y + 14), (54, y + 22), (32, y + 8), (10, y + 22)]), fill=GOLD if i == 0 else (210, 175, 70))


def g_star(d):
    pts = []
    for i in range(10):
        a = math.pi * i / 5 - math.pi / 2; r = 28 if i % 2 == 0 else 12
        pts.append((32 + r * math.cos(a), 33 + r * math.sin(a)))
    d.polygon(P(pts), fill=GOLD)


def g_bag(d):
    d.rounded_rectangle([c * Q for c in (10, 20, 54, 58)], radius=8 * Q, fill=(170, 112, 60))
    d.arc([c * Q for c in (20, 4, 44, 36)], 180, 360, fill=(120, 76, 40), width=5 * Q)
    d.rectangle([c * Q for c in (26, 34, 38, 46)], fill=GOLD)


GL = [g_sword, g_shield, g_swords2, g_aim, lambda d: burst(d, GOLD), g_boot, g_plus, g_swirl, g_heart, g_gem, g_skull, g_skull, lambda d: burst(d, (255, 150, 60)),
      g_shield_small, lambda d: g_swords2(d, GOLD), g_laurel, g_potion, g_info, g_list, g_expand, g_bolt, g_rank, g_star, g_bag]


def main():
    dst = os.path.join(sys.argv[1] if len(sys.argv) > 1 else "Assets", "ui"); os.makedirs(dst, exist_ok=True)
    cols = 8; rows = (len(GL) + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * S, rows * S), (0, 0, 0, 0))
    for i, f in enumerate(GL):
        im, d = cell(); f(d)
        shadow = im.filter(ImageFilter.GaussianBlur(2 * Q)); sh = Image.new("RGBA", im.size, (0, 0, 0, 0)); sh.paste((0, 0, 0, 150), mask=shadow.split()[-1])
        sh.alpha_composite(im); small = sh.resize((S, S), Image.LANCZOS)
        sheet.alpha_composite(small, ((i % cols) * S, (i // cols) * S))
    sheet.save(os.path.join(dst, "glyphs.png"), optimize=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
