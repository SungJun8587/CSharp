#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""render_equip_icons.py : Assets/equipicons/equip_<영웅>_<부위>_<단계>.png 를 그린다(장비 창, 상점, 관리 창).

App/Render/EquipArt.cs(GDI+)가 그리는 유럽 중세 기사 장비(긴 칼, 어깨 갑옷 흉갑, 사슬 목가리개 투구, 박차 장화, 판금 장갑)를 같은 도형으로 그린다.
영웅 4종(1~4) x 부위 5종(0 무기 / 1 갑옷 / 2 투구 / 3 신발 / 4 장갑) x 단계 6종(1~6) = 120장, 128px. 장비 모양은 영웅과 상관없어 영웅 4장이 같다.
단계는 카드 테두리/바탕 색과 금속 색(1 회색 / 2 초록 / 3 파랑 / 4 보라 / 5 주황 / 6 붉은 금), 아래 별 수로 구분하고 5단계부터 빛무리가 깔린다.
  python Tools/render_equip_icons.py [출력 Assets 폴더] [--sheet 파일.png]   (기본: ../Assets)   Pillow + numpy 필요. 도형 도우미는 Tools/gdi_preview.py.
"""
import math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gdi_preview import G, bez
from PIL import Image, ImageDraw

def C(r, g, b, a=255): return (r, g, b, a) if a != 255 else (r, g, b)
TL = [None, (232,236,238), (190,246,170), (170,214,255), (222,190,255), (255,220,150), (255,190,170)]
TD = [None, (108,118,128), (52,130,62), (40,86,190), (108,58,190), (200,100,22), (170,32,44)]
GOLD_H, GOLD_L = (250, 226, 150), (170, 112, 28)
LEA_H, LEA_L = (176, 116, 70), (84, 50, 26)

def curve(*segs):
    pts = []
    for s in segs:
        b = bez(*s, n=10)
        pts += b if not pts else b[1:]
    return pts

def draw(g, slot, tier):
    P, R, Ow = g.P, g.R, g.Ow
    g.Floor(0.14, 0.9, 0.72, 0.1)
    if tier == 0: hi, lo, line = C(150,160,175,70), C(90,100,115,60), C(150,160,175,120)
    else: hi, lo, line = TL[tier], TD[tier], C(20,24,36)
    if tier >= 5:
        g.Oval(R(0.08,0.08,0.84,0.84), C(lo[0],lo[1],lo[2],46)); g.Oval(R(0.2,0.2,0.6,0.6), C(hi[0],hi[1],hi[2],40))
    gh, gl = (hi, lo) if tier == 0 else (GOLD_H, GOLD_L)
    lh, ll = (hi, lo) if tier == 0 else (LEA_H, LEA_L)
    gem = C(150,160,175,90) if tier == 0 else C(255,90,90) if tier >= 5 else C(90,200,255) if tier >= 3 else C(250,240,180)
    dark = lambda a: C(0, 0, 0, a if tier else a // 2)
    lite = lambda a: C(255, 255, 255, a if tier else a // 3)
    def piece(pts, a, b, angle=90, w=1.0):
        g.Fill(pts, a, b, angle); g.Line(pts, line, Ow * w)
    def rivet(x, y, r=0.018):
        g.Oval(R(x - r, y - r, r * 2, r * 2), gl if tier else lo); g.Oval(R(x - r * 0.6, y - r * 0.7, r, r * 0.8), lite(150))
    def mirror(pts): return [(1 - x, y) for x, y in pts]
    if slot == 0: sword(g, hi, lo, line, gh, gl, lh, ll, gem, tier, piece, rivet, dark, lite)
    elif slot == 1: armor(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite, mirror)
    elif slot == 2: helmet(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite)
    elif slot == 3: boots(g, hi, lo, line, gh, gl, lh, ll, gem, tier, piece, rivet, dark, lite)
    else: gloves(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite)
    if tier >= 4: g.Sparkle(0.84, 0.14, 0.07, C(255,248,210,230))
    if tier == 6: g.Sparkle(0.14, 0.8, 0.05, C(255,230,200,200))

def sword(g, hi, lo, line, gh, gl, lh, ll, gem, tier, piece, rivet, dark, lite):
    P, R, Ow = g.P, g.R, g.Ow
    ang = math.radians(40); ca, sa = math.cos(ang), math.sin(ang)
    def T(x, y): return P(0.5 + x * ca - y * sa, 0.5 + x * sa + y * ca)
    tip, hw, gd = -0.46, 0.07, 0.10
    blade = [T(0, tip), T(hw * .95, tip + .11), T(hw, gd), T(-hw, gd), T(-hw * .95, tip + .11)]
    piece(blade, hi, lo, 0)
    g.solid([[T(0, tip), T(hw * .95, tip + .11), T(hw, gd), T(0, gd)]], (0,0,0,tier and 55 or 25))   # 오른쪽 사면은 어둡게
    g.solid([[T(0, tip), T(-hw * .95, tip + .11), T(-hw, gd), T(0, gd)]], (255,255,255,tier and 70 or 25))
    g.Seg(T(0, tip + .14), T(0, gd - .03), dark(110), Ow * 0.32)                                  # 피 홈
    g.Seg(T(-hw * .8, tip + .16), T(-hw * .8, gd - .04), lite(150), Ow * 0.28)
    # 날밑: 끝이 아래로 휜 십자 날밑
    guard = [T(-.19, gd + .03), T(-.15, gd - .015), T(.15, gd - .015), T(.19, gd + .03), T(.15, gd + .065), T(.05, gd + .045), T(-.05, gd + .045), T(-.15, gd + .065)]
    piece(guard, gh, gl, 90, 0.9)
    for sx in (-1, 1):
        k = T(sx * .19, gd + .03); g.Oval(R((k[0] - g.s[0]) / g.s[2] - .028, (k[1] - g.s[1]) / g.s[3] - .028, .056, .056), gh); g.Ring(R((k[0] - g.s[0]) / g.s[2] - .028, (k[1] - g.s[1]) / g.s[3] - .028, .056, .056), line, Ow * .5)
    c = T(0, gd + .02); g.Oval(R((c[0]-g.s[0])/g.s[2]-.026, (c[1]-g.s[1])/g.s[3]-.026, .052, .052), gem); g.Ring(R((c[0]-g.s[0])/g.s[2]-.026, (c[1]-g.s[1])/g.s[3]-.026, .052, .052), line, Ow * .45)
    # 손잡이: 가죽을 감은 모양
    grip = [T(-.032, gd + .06), T(.032, gd + .06), T(.028, gd + .25), T(-.028, gd + .25)]
    piece(grip, lh, ll, 0, 0.8)
    for k in range(4):
        y = gd + .09 + k * .045
        g.Seg(T(-.03, y), T(.03, y + .02), dark(120), Ow * .35)
    # 둥근 쇠공 모양 자루머리
    pc = T(0, gd + .30); pr = R((pc[0]-g.s[0])/g.s[2] - .05, (pc[1]-g.s[1])/g.s[3] - .05, .1, .1)
    g.Oval(pr, gh); g.Ring(pr, line, Ow * .7); g.Oval(R((pc[0]-g.s[0])/g.s[2] - .028, (pc[1]-g.s[1])/g.s[3] - .03, .03, .03), lite(190))

def armor(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite, mirror):
    P, R, Ow = g.P, g.R, g.Ow
    # 허리 갑옷 띠(아래부터 그려 위가 겹치게)
    for k in range(3):
        y0 = 0.64 + k * 0.075; w0 = 0.34 + k * 0.03
        piece([P(0.5 - w0, y0), P(0.5 + w0, y0), P(0.5 + w0 + .015, y0 + .085), P(0.5 - w0 - .015, y0 + .085)], hi, lo, 90, 0.85)
        g.Seg(P(0.5 - w0 + .02, y0 + .012), P(0.5 + w0 - .02, y0 + .012), lite(110), Ow * .3)
    # 가슴판
    chest = curve(((.38,.16),(.30,.18),(.24,.26),(.25,.40)), ((.25,.40),(.26,.52),(.32,.58),(.33,.66)), ((.33,.66),(.45,.69),(.55,.69),(.67,.66)),
                  ((.67,.66),(.68,.58),(.74,.52),(.75,.40)), ((.75,.40),(.76,.26),(.70,.18),(.62,.16)), ((.62,.16),(.58,.23),(.42,.23),(.38,.16)))
    piece([P(*p) for p in chest], hi, lo, 90)
    # 가슴 능선과 늑골선
    g.Seg(P(.5,.25), P(.5,.64), lite(170), Ow * .5)
    g.Seg(P(.52,.25), P(.52,.64), dark(70), Ow * .35)
    g.Seg(P(.5,.40), P(.37,.52), dark(80), Ow * .4); g.Seg(P(.5,.40), P(.63,.52), dark(80), Ow * .4)
    g.Seg(P(.37,.52), P(.34,.62), dark(60), Ow * .3); g.Seg(P(.63,.52), P(.66,.62), dark(60), Ow * .3)
    # 목깃: 금 장식
    g.Seg(P(.38,.17), P(.46,.235), gh, Ow * .8); g.Seg(P(.62,.17), P(.54,.235), gh, Ow * .8)
    # 허리띠와 버클
    piece([P(.32,.61), P(.68,.61), P(.69,.675), P(.31,.675)], gh, gl, 90, 0.8)
    g.Oval(R(.45,.6,.1,.09), gl if tier else lo); g.Oval(R(.465,.615,.07,.06), gem); g.Ring(R(.45,.6,.1,.09), line, Ow * .5)
    # 어깨 갑옷
    for mir in (False, True):
        sp = curve(((.07,.38),(.06,.20),(.20,.11),(.33,.18)), ((.33,.18),(.37,.27),(.33,.38),(.25,.43)), ((.25,.43),(.16,.45),(.07,.44),(.07,.38)))
        if mir: sp = mirror(sp)
        piece([P(*p) for p in sp], hi, lo, 60 if not mir else 120)
        a = (.12, .27) if not mir else (.88, .27); b = (.18,.15) if not mir else (.82,.15)
        g.Seg(P(.09,.36) if not mir else P(.91,.36), P(.26,.41) if not mir else P(.74,.41), gh, Ow * .8)      # 아래 금테
        g.Seg(P(*b), P(.27,.24) if not mir else P(.73,.24), lite(150), Ow * .4)
        rivet(.14 if not mir else .86, .31); rivet(.22 if not mir else .78, .36)

def helmet(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite):
    P, R, Ow = g.P, g.R, g.Ow
    # 사슬 목가리개(뒤)
    mail = [P(.2,.66), P(.8,.66), P(.86,.84), P(.5,.92), P(.14,.84)]
    mh, ml = ((200,206,214), (92,100,116)) if tier else (hi, lo)
    piece(mail, mh, ml, 90, 0.85)
    for k in range(7):
        x = .2 + k * .1
        if k < 6: g.Seg(P(x + .05, .72), P(x + .05, .86), dark(55), Ow * .25)
    # 투구 본체
    dome = curve(((.5,.07),(.72,.09),(.85,.28),(.83,.50)), ((.83,.50),(.82,.62),(.80,.70),(.74,.74)), ((.74,.74),(.64,.80),(.36,.80),(.26,.74)), ((.26,.74),(.20,.70),(.18,.62),(.17,.50)), ((.17,.50),(.15,.28),(.28,.09),(.5,.07)))
    piece([P(*p) for p in dome], hi, lo, 0)
    g.solid([[P(.5,.08), P(.56,.09), P(.58,.62), P(.42,.62), P(.44,.09)]], (255,255,255,tier and 45 or 20))   # 중앙 능선
    g.Seg(P(.5,.1), P(.5,.5), lite(150), Ow * .35)
    # 이마 금띠
    piece([P(.18,.33), P(.82,.33), P(.83,.40), P(.17,.40)], gh, gl, 90, 0.8)
    g.Oval(R(.46,.315,.08,.1), gem); g.Ring(R(.46,.315,.08,.1), line, Ow * .5)
    # 얼굴 가리개(바이저)
    visor = [P(.27,.43), P(.73,.43), P(.72,.64), P(.64,.74), P(.5,.78), P(.36,.74), P(.28,.64)]
    vh, vl = (lo, hi) if tier else (hi, lo)
    piece(visor, vh, vl, 90, 0.9)
    g.solid([[P(.31,.50), P(.69,.50), P(.67,.57), P(.33,.57)]], (8,10,18,tier and 245 or 90))   # 눈 틈
    g.Seg(P(.5,.58), P(.5,.74), dark(110), Ow * .4)
    for x in (.36, .41, .59, .64):
        g.Seg(P(x, .62), P(x, .68), dark(170), Ow * .3)                                         # 숨구멍
    for k in range(6): rivet(.24 + k * .104, .715, .012)
    g.Seg(P(.27,.43), P(.73,.43), lite(120), Ow * .3)
    # 깃털 장식
    if tier >= 3:
        pl = curve(((.46,.1),(.4,.0),(.58,-.02),(.7,.03)), ((.7,.03),(.66,.1),(.56,.12),(.54,.1)))
        pl = [(x, max(.02, y)) for x, y in pl]
        piece([P(*p) for p in pl], (255,140,130), (170,28,40), 0, 0.7)
        g.Seg(P(.5,.08), P(.66,.05), (255,255,255,170), Ow * .3)
    else:
        g.Oval(R(.46,.04,.08,.08), gh if tier else hi)

def boots(g, hi, lo, line, gh, gl, lh, ll, gem, tier, piece, rivet, dark, lite):
    P, R, Ow = g.P, g.R, g.Ow
    # 가죽 장화 목
    piece([P(.29,.10), P(.61,.10), P(.63,.54), P(.27,.54)], lh, ll, 0, 0.9)
    # 정강이 판
    piece([P(.35,.22), P(.57,.22), P(.58,.52), P(.33,.52)], hi, lo, 0, 0.8)
    g.Seg(P(.455,.24), P(.455,.5), lite(150), Ow * .4)
    # 가죽 끈과 버클
    for y in (.30, .42):
        g.Seg(P(.28,y), P(.62,y), (60,34,18) if tier else lo, Ow * 1.0)
        piece([P(.55,y-.035), P(.61,y-.035), P(.61,y+.035), P(.55,y+.035)], gh, gl, 90, 0.5)
    # 윗단 금테
    piece([P(.25,.08), P(.65,.08), P(.67,.17), P(.23,.17)], gh, gl, 90, 0.8)
    for k in range(3): rivet(.31 + k * .14, .125, .013)
    # 발: 뾰족한 철제 신발
    foot = curve(((.27,.52),(.62,.52),(.62,.52),(.64,.58)), ((.64,.58),(.74,.60),(.84,.64),(.94,.74)), ((.94,.74),(.95,.80),(.92,.83),(.88,.83)), ((.88,.83),(.60,.84),(.40,.84),(.20,.83)), ((.20,.83),(.18,.70),(.20,.58),(.27,.52)))
    piece([P(*p) for p in foot], hi, lo, 90)
    for x0, y0, x1, y1 in ((.69,.585,.7,.83), (.77,.61,.79,.83), (.85,.66,.86,.83)):
        g.Seg(P(x0,y0), P(x1,y1), dark(100), Ow * .35)
    g.Seg(P(.30,.58), P(.62,.58), lite(130), Ow * .3)
    # 밑창과 굽, 박차
    g.solid([[P(.18,.83), P(.9,.83), P(.9,.89), P(.18,.89)]], (30,24,22,255 if tier else 90))
    g.solid([[P(.18,.76), P(.34,.76), P(.34,.9), P(.18,.9)]], (50,34,22,255 if tier else 90))
    g.Seg(P(.16,.66), P(.08,.72), gh, Ow * .8); g.Oval(R(.04,.7,.07,.07), gh); g.Ring(R(.04,.7,.07,.07), line, Ow * .4)
    g.Oval(R(.45,.55,.07,.07), gem); g.Ring(R(.45,.55,.07,.07), line, Ow * .4)

def gloves(g, hi, lo, line, gh, gl, gem, tier, piece, rivet, dark, lite):
    P, R, Ow = g.P, g.R, g.Ow
    # 엄지(옆으로)
    th = [P(.68,.62), P(.80,.52), P(.90,.44), P(.95,.51), P(.88,.62), P(.74,.74)]
    piece(th, hi, lo, 45, 0.85)
    g.Seg(P(.80,.56), P(.88,.50), dark(100), Ow * .35)
    # 손가락 네 개(마디 갑옷)
    fx = [(.31, .27), (.42, .17), (.53, .13), (.64, .19)]
    for x, top in fx:
        f = [P(x - .045, .5), P(x - .05, top + .03), P(x, top - .005), P(x + .05, top + .03), P(x + .045, .5)]
        piece(f, hi, lo, 0, 0.75)
        for k in (1, 2):
            yy = top + (.5 - top) * k / 3.0
            g.Seg(P(x - .045, yy), P(x + .045, yy), dark(110), Ow * .38)
        g.Seg(P(x - .02, top + .03), P(x - .02, .48), lite(120), Ow * .25)
    # 손등 판
    back = curve(((.28,.72),(.26,.62),(.26,.52),(.28,.46)), ((.28,.46),(.45,.43),(.55,.43),(.72,.46)), ((.72,.46),(.74,.52),(.74,.62),(.72,.72)), ((.72,.72),(.55,.75),(.45,.75),(.28,.72)))
    piece([P(*p) for p in back], hi, lo, 90)
    g.Seg(P(.3,.5), P(.7,.5), dark(90), Ow * .35)
    for k in range(4): rivet(.34 + k * .1, .485, .014)
    g.Oval(R(.44,.57,.12,.11), gem); g.Ring(R(.44,.57,.12,.11), line, Ow * .5)
    # 나팔 모양 팔 보호대
    cuff = [P(.3,.72), P(.7,.72), P(.82,.93), P(.18,.93)]
    piece(cuff, hi, lo, 90)
    piece([P(.2,.86), P(.8,.86), P(.82,.93), P(.18,.93)], gh, gl, 90, 0.8)
    g.Seg(P(.5,.74), P(.5,.86), lite(130), Ow * .4)
    for k in range(5): rivet(.26 + k * .12, .895, .013)


def card(slot, tier, size=128):
    g = G(size, 4); draw(g, slot, tier)
    icon = g.done()
    edge = TD[tier]; lite = TL[tier]
    im = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    m = Image.new('L', (size * 4, size * 4), 0); ImageDraw.Draw(m).rounded_rectangle([4, 4, size * 4 - 5, size * 4 - 5], radius=size * 4 * 0.12, fill=255)
    m = m.resize((size, size), Image.LANCZOS)
    bg = Image.new('RGBA', (size, size), (26, 32, 44, 255)); tint = Image.new('RGBA', (size, size), edge + (70,)); bg = Image.alpha_composite(bg, tint)
    im.paste(bg, (0, 0), m)
    fr = Image.new('RGBA', (size * 4, size * 4), (0, 0, 0, 0)); ImageDraw.Draw(fr).rounded_rectangle([6, 6, size * 4 - 7, size * 4 - 7], radius=size * 4 * 0.12, outline=lite + (255,), width=max(4, size // 16))
    im = Image.alpha_composite(im, fr.resize((size, size), Image.LANCZOS))
    s = int(size * 0.8); icon = icon.resize((s, s), Image.LANCZOS)
    im.alpha_composite(icon, ((size - s) // 2, (size - s) // 2 - 2))
    d = ImageDraw.Draw(im)
    for k in range(tier):
        x = size / 2 + (k - (tier - 1) / 2.0) * 9; d.ellipse([x - 2.5, size - 11, x + 2.5, size - 6], fill=lite + (255,))
    return im

def main():
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'Assets')
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if args and '--sheet' not in sys.argv[1:2]: out = args[0]
    sheet_path = sys.argv[sys.argv.index('--sheet') + 1] if '--sheet' in sys.argv else None
    if sheet_path:
        im = Image.new('RGBA', (128 * 6, 128 * 5), (20, 24, 32, 255))
        for s in range(5):
            for t in range(1, 7): im.alpha_composite(card(s, t), ((t - 1) * 128, s * 128))
        im.convert('RGB').save(sheet_path); return
    d = os.path.join(out, 'equipicons'); os.makedirs(d, exist_ok=True)
    for h in range(1, 5):
        for s in range(5):
            for t in range(1, 7): card(s, t).save(os.path.join(d, 'equip_%d_%d_%d.png' % (h, s, t)))
    print('wrote 120 icons to', d)

if __name__ == '__main__':
    main()
