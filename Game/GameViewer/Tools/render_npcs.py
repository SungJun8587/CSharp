#!/usr/bin/env python3
"""render_npcs.py : NPC 일곱 명(죽림 노인/상인/교관/약초꾼/숲지기/죽공예 장인/판다 돌보미)을 영웅과 같은 스타일라이즈드 3D 로 렌더한다.
사용:  python3 render_npcs.py <출력폴더>      ->  <출력폴더>/npc_{look}.png (400x400, 투명 배경, 앞모습, 발밑 가운데 고정)
의존: numpy, Pillow, 같은 폴더의 render_heroes.py (전부 직접 만든 형태이며 외부 모델/텍스처를 쓰지 않는다)."""
import math, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render_heroes as rh
from render_heroes import Builder, C, rot, SKIN, SKIN_L, SH_SKIN, head

ONES = np.ones(3)


def hat_cone(b, y, r, h, col, k=1.0, **kw):
    b.cone((0, y, 0), r, 0.02, h, col, k=k, **kw)


def legs_and_feet(b, pants, boot, robe=None):
    b.group()
    for s in (-1, 1):
        b.seg((s * 0.12, 1.40, 0), (s * 0.13, 0.55, 0.01), 0.115, 0.085, pants, n=3)
        b.seg((s * 0.13, 0.55, 0.01), (s * 0.135, 0.12, 0.02), 0.085, 0.07, boot, n=2, spec=0.3)
        b.E((s * 0.135, 0.07, 0.10), (0.085, 0.07, 0.16), boot * 0.9, spec=0.3)
        b.E((s * 0.135, 0.02, 0.12), (0.075, 0.025, 0.16), boot * 0.5)


def torso(b, cloth, cloth2, trim, w=1.0, belt=True, long=0.0):
    b.group()
    b.E((0, 1.40, 0), (0.25 * w, 0.17, 0.19 * w), cloth2)
    b.E((0, 1.66, 0), (0.22 * w, 0.26, 0.16 * w), cloth, spec=0.1)
    b.E((0, 1.98, 0.005), (0.255 * w, 0.22, 0.17 * w), cloth, spec=0.1)
    b.E((0, 2.14, 0), (0.30 * w, 0.09, 0.15 * w), cloth * 0.95)
    b.E((0, 2.27, 0), (0.07, 0.10, 0.07), SKIN, sh=SH_SKIN)                         # 목
    if belt:
        b.E((0, 1.50, 0), (0.27 * w, 0.05, 0.205 * w), cloth2 * 0.85, spec=0.2)
        b.E((0, 1.50, 0.205 * w), (0.06, 0.055, 0.03), trim, spec=0.8)
    if long > 0:                                                                   # 긴 옷자락(로브/두루마기)
        b.cone((0, 1.45 - long, 0), 0.40 * w + long * 0.12, 0.26 * w, long, cloth, k=0.78, spec=0.1)
        b.E((0, 1.45 - long + 0.02, 0), (0.43 * w + long * 0.12, 0.035, 0.34 + long * 0.08), trim, spec=0.3)


def arms(b, cloth, trim, hand=SKIN, pose='down', sleeve=0.095):
    b.group()
    for s in (-1, 1):
        sh = np.array([s * 0.33, 2.10, 0.0])
        if pose == 'hold' and s == 1:                      # 오른손은 앞으로 들어 무언가를 쥔다
            el = np.array([s * 0.44, 1.78, 0.10]); hd = np.array([s * 0.43, 1.82, 0.30])
        elif pose == 'chest' and s == 1:
            el = np.array([s * 0.40, 1.78, 0.12]); hd = np.array([s * 0.16, 1.92, 0.27])
        elif pose == 'fold':
            el = np.array([s * 0.36, 1.72, 0.10]); hd = np.array([s * 0.10, 1.66, 0.26])
        else:
            el = np.array([s * 0.40, 1.74, 0.03]); hd = np.array([s * 0.40, 1.42, 0.10])
        b.seg(sh, el, 0.105, sleeve, cloth, n=2)
        b.seg(el, hd, sleeve, sleeve * 0.9 + 0.01, cloth, n=2)
        b.E(hd + (hd - el) * 0.05, (0.07, 0.075, 0.07), hand, sh=SH_SKIN)
        b.E(el, (sleeve * 1.05, sleeve * 0.9, sleeve * 1.05), trim, spec=0.2)      # 소매 끝 단


def beard(b, col, length=0.30):
    b.group()
    hc = np.array([0, 2.52, 0.0])
    b.E(hc + [0, -0.16, 0.19], (0.20, 0.13, 0.11), col, spec=0.15)
    b.cone(hc + [0, -0.15 - length, 0.20], 0.13, 0.20, length, col, k=0.5, spec=0.15)
    for s in (-1, 1):
        b.E(hc + [s * 0.11, -0.02, 0.23], (0.09, 0.05, 0.05), col, rot('z', s * 0.4), spec=0.15)   # 콧수염


def brows_white(b, col, y=2.60):
    for s in (-1, 1):
        b.E((s * 0.122, y, 0.235), (0.095, 0.03, 0.04), col, rot('z', -s * 0.18), sh=ONES * 0.9)


def hair_back(b, col, long=0.0, bun=False, front=True, lite=None):
    rh.hair_cap(b, col, lite if lite is not None else col * 1.2, front=front)
    hc = np.array([0, 2.52, 0.0])
    if long > 0:
        b.cone(hc + [0, -0.2 - long, -0.14], 0.20, 0.30, long, col, k=0.55, spec=0.35)
    if bun:
        b.E(hc + [0, 0.30, -0.10], (0.15, 0.13, 0.14), col, spec=0.4)


def bamboo_hat(b, col, trim, r=0.54, drop=0.10):
    b.group()
    hc = np.array([0, 2.52, 0.0])
    b.cone(hc + [0, 0.25, 0.0], r, 0.18, 0.28, col, k=1.0, spec=0.1)                # 넓은 삿갓
    b.E(hc + [0, 0.25, 0.0], (r, 0.022, r), trim, spec=0.2)                          # 챙 테두리
    for k in range(3):                                                               # 삿갓 결
        b.E(hc + [0, 0.33 + k * 0.07, 0.0], (r * (0.78 - k * 0.2), 0.012, r * (0.78 - k * 0.2)), trim * 0.9)
    b.E(hc + [0, 0.56, 0.0], (0.05, 0.05, 0.05), trim, spec=0.3)
    for s in (-1, 1):
        b.seg(hc + [s * 0.26, 0.23, 0.12], hc + [s * 0.20, -0.20, 0.18], 0.012, 0.012, trim * 0.8)   # 턱끈


def staff(b, x, top, col, orb=None):
    b.group()
    b.seg((x, 0.02, 0.18), (x, top, 0.18), 0.032, 0.026, col, n=4, spec=0.2)
    b.E((x, top + 0.02, 0.18), (0.052, 0.05, 0.052), col * 0.7)
    if orb is not None:
        b.E((x, top + 0.12, 0.18), (0.085, 0.085, 0.085), orb, spec=0.7)
        b.E((x, top + 0.14, 0.2), (0.03, 0.03, 0.02), C(255, 255, 255), emis=True)


def hand_over_staff(b, x):
    b.E((x, 1.20, 0.18), (0.075, 0.08, 0.075), SKIN, sh=SH_SKIN)


# ------------------------------------------------------------------------------------------- 인물

def elder():
    """0 죽림 노인 하오: 대나무 삿갓, 흰 수염, 연초록 두루마기, 용머리 지팡이."""
    b = Builder()
    green, green_d, sash, wood = C(132, 184, 112), C(70, 116, 70), C(212, 164, 80), C(110, 76, 46)
    legs_and_feet(b, C(226, 220, 196), C(96, 74, 52))
    torso(b, green, green_d, sash, w=1.02, long=0.80)
    b.group(); b.B((0, 1.98, 0.17), (0.07, 0.30, 0.012), C(238, 234, 214), spec=0.1)        # 흰 속옷 깃
    b.E((0, 1.50, 0.205), (0.28, 0.07, 0.215), sash, spec=0.3)                               # 허리띠(넓게)
    arms(b, green, C(236, 232, 210), pose='hold', sleeve=0.115)
    staff(b, 0.43, 1.78, wood, orb=C(150, 210, 100))
    b.group(); b.E((0.43, 1.82, 0.30 - 0.12), (0.075, 0.08, 0.075), SKIN, sh=SH_SKIN)
    head(b, C(190, 190, 196), C(70, 50, 36), brow=-0.1)
    brows_white(b, C(236, 236, 240))
    beard(b, C(250, 250, 252), 0.34)
    hair_back(b, C(236, 236, 242), front=False)
    bamboo_hat(b, C(198, 160, 88), C(150, 112, 56))
    return b.P


def merchant():
    """1 상인 도: 두건, 콧수염, 주황 조끼, 등에 큰 보따리와 금화 주머니."""
    b = Builder()
    vest, shirt, belt, pack = C(224, 138, 60), C(240, 228, 196), C(120, 78, 44), C(172, 126, 78)
    b.group()                                                                                   # 등의 큰 보따리(몸 뒤)
    b.E((0, 1.82, -0.36), (0.50, 0.46, 0.30), pack, spec=0.1)
    b.E((0, 2.20, -0.30), (0.20, 0.10, 0.16), pack * 0.8)
    b.E((-0.18, 1.70, -0.60), (0.20, 0.20, 0.12), C(120, 150, 190))
    legs_and_feet(b, C(94, 78, 64), C(76, 52, 38))
    torso(b, shirt, belt, C(236, 190, 70), w=1.08)
    b.group()
    for s in (-1, 1):
        b.E((s * 0.19, 1.92, 0.10), (0.15, 0.30, 0.10), vest, rot('z', -s * 0.06), spec=0.1)   # 조끼
        b.E((s * 0.07, 1.98, 0.20), (0.025, 0.28, 0.02), C(250, 214, 120), spec=0.5)             # 단추 줄
    for k in range(3): b.E((0, 2.10 - k * 0.18, 0.205), (0.022, 0.022, 0.014), C(250, 214, 120), spec=0.8)
    arms(b, shirt, vest, pose='chest', sleeve=0.10)
    b.group()                                                                                   # 손에 든 금화 주머니
    b.E((0.17, 1.86, 0.34), (0.11, 0.13, 0.10), C(152, 108, 60), spec=0.1)
    b.E((0.17, 1.99, 0.34), (0.06, 0.03, 0.06), C(236, 190, 70), spec=0.6)
    b.E((0.17, 1.88, 0.435), (0.045, 0.045, 0.012), C(255, 220, 96), spec=0.9)
    head(b, C(80, 56, 40), C(70, 50, 36), brow=0.05)
    b.group(); hc = np.array([0, 2.52, 0.0])
    for s in (-1, 1): b.E(hc + [s * 0.07, -0.085, 0.265], (0.075, 0.03, 0.03), C(86, 56, 36), rot('z', s * -0.25), spec=0.2)   # 콧수염
    cloth = C(206, 76, 62)
    b.E(hc + [0, 0.27, -0.03], (0.33, 0.20, 0.33), cloth, spec=0.1)                           # 두건
    b.E(hc + [0, 0.36, -0.02], (0.27, 0.15, 0.27), cloth * 1.05)
    b.B(hc + [0, 0.19, 0.28], (0.28, 0.04, 0.03), C(250, 226, 160), spec=0.2)
    b.cone(hc + [0, 0.15, -0.25], 0.15, 0.05, 0.26, cloth * 0.9, k=0.5, R=rot('x', 0.5))     # 뒤로 늘어진 두건 꼬리
    return b.P


def officer():
    """2 훈련교관: 짙은 청색 군복, 견장과 훈장, 군모, 팔짱."""
    b = Builder()
    navy, navy_d, gold, leather = C(52, 84, 152), C(32, 52, 100), C(240, 196, 84), C(96, 64, 44)
    legs_and_feet(b, C(44, 60, 96), C(46, 40, 44))
    torso(b, navy, navy_d, gold, w=1.12, belt=False)
    b.group()
    b.E((0, 1.50, 0), (0.30, 0.055, 0.225), leather, spec=0.25); b.E((0, 1.50, 0.225), (0.07, 0.06, 0.03), gold, spec=0.9)
    b.seg((-0.27, 2.17, 0.07), (0.20, 1.42, 0.14), 0.034, 0.034, leather, n=3, spec=0.2)      # 대각선 가죽 띠
    for s in (-1, 1):
        b.E((s * 0.33, 2.19, 0.0), (0.12, 0.04, 0.10), gold, spec=0.7)                          # 견장
        for k in range(3): b.E((s * 0.33, 2.15 - k * 0.0, 0.0 + 0.04 * (k - 1)), (0.10, 0.015, 0.012), navy_d)
    for k in range(4): b.E((0, 2.08 - k * 0.14, 0.18), (0.026, 0.026, 0.014), gold, spec=0.9)   # 단추
    b.E((-0.17, 1.98, 0.17), (0.05, 0.05, 0.02), C(224, 70, 70), spec=0.7)                       # 훈장
    b.E((-0.17, 1.98, 0.185), (0.026, 0.026, 0.012), gold, spec=0.9)
    b.B((-0.17, 2.06, 0.16), (0.025, 0.04, 0.008), C(224, 70, 70))
    arms(b, navy, gold, pose='fold', sleeve=0.11)
    head(b, C(56, 44, 40), C(60, 40, 30), brow=0.22)
    hc = np.array([0, 2.52, 0.0])
    rh.hair_cap(b, C(48, 38, 36), C(86, 72, 66))
    b.group()
    b.E(hc + [0, 0.20, 0.0], (0.35, 0.20, 0.35), navy_d, spec=0.2)                             # 군모 윗부분
    b.cone(hc + [0, 0.10, 0.0], 0.355, 0.30, 0.14, navy, k=1.0, spec=0.15)
    b.B(hc + [0, 0.115, 0.28], (0.27, 0.025, 0.12), C(30, 28, 36), spec=0.5)                   # 챙
    b.E(hc + [0, 0.20, 0.355], (0.075, 0.075, 0.02), gold, spec=0.9)                            # 모표
    b.E(hc + [0, 0.20, 0.368], (0.035, 0.035, 0.012), C(224, 70, 70), spec=0.7)
    return b.P


def herbalist():
    """3 약초꾼 무: 밀짚모자(넓은 챙), 회갈색 수염, 갈색 조끼, 약초 바구니."""
    b = Builder()
    tunic, vest, apron = C(150, 170, 110), C(120, 82, 54), C(222, 208, 166)
    legs_and_feet(b, C(106, 90, 66), C(88, 62, 44))
    torso(b, tunic, vest, C(204, 164, 80), w=1.04)
    b.group()
    for s in (-1, 1): b.E((s * 0.20, 1.98, 0.11), (0.12, 0.30, 0.09), vest, rot('z', -s * 0.05), spec=0.1)
    b.E((0, 1.30, 0.17), (0.20, 0.26, 0.05), apron, spec=0.05)                                  # 앞치마
    arms(b, tunic, C(212, 196, 150), pose='hold', sleeve=0.10)
    b.group()                                                                                   # 약초 바구니
    bc = np.array([0.43, 1.72, 0.30])
    b.cone(bc + [0, -0.14, 0], 0.15, 0.20, 0.28, C(190, 140, 80), k=1.0, spec=0.1)
    b.E(bc + [0, 0.15, 0], (0.20, 0.02, 0.20), C(150, 106, 56), spec=0.1)
    for dx, dz, col in ((-0.07, 0.04, C(96, 190, 96)), (0.06, -0.03, C(120, 210, 110)), (0.0, 0.07, C(224, 90, 90)), (0.08, 0.07, C(236, 196, 80))):
        b.E(bc + [dx, 0.25, dz], (0.075, 0.12, 0.05), col, rot('z', dx * 3), spec=0.1)
    head(b, C(136, 126, 110), C(70, 50, 36), brow=-0.05)
    hc = np.array([0, 2.52, 0.0])
    b.group(); b.E(hc + [0, -0.17, 0.2], (0.18, 0.12, 0.10), C(150, 140, 126), spec=0.1); b.cone(hc + [0, -0.30, 0.2], 0.11, 0.17, 0.20, C(150, 140, 126), k=0.5, spec=0.1)
    rh.hair_cap(b, C(150, 140, 126), C(190, 182, 168), front=False)
    b.group()
    b.cone(hc + [0, 0.22, 0.0], 0.58, 0.22, 0.26, C(226, 190, 104), k=1.0, spec=0.1)          # 밀짚모자
    b.E(hc + [0, 0.22, 0.0], (0.58, 0.02, 0.58), C(200, 160, 80), spec=0.1)
    b.E(hc + [0, 0.48, 0.0], (0.23, 0.07, 0.23), C(226, 190, 104), spec=0.1)
    b.E(hc + [0, 0.30, 0.0], (0.31, 0.035, 0.31), C(196, 80, 70))                                # 모자 끈
    return b.P


def keeper():
    """4 대나무 숲지기 린: 여성, 푸른 초록 한복풍 상의와 치마, 묶은 머리에 대나무 비녀, 대나무 순 한 줌."""
    b = Builder()
    top, skirt, trim, hair = C(104, 188, 140), C(54, 126, 104), C(250, 232, 170), C(58, 40, 36)
    legs_and_feet(b, C(236, 232, 214), C(110, 78, 56))
    b.group()
    b.cone((0, 0.34, 0), 0.50, 0.26, 1.10, skirt, k=0.74, spec=0.1)                            # 치마
    for k in range(3): b.E((0, 0.40 + k * 0.30, 0.0), (0.46 - k * 0.07, 0.014, 0.34 - k * 0.05), trim, spec=0.2)
    torso(b, top, skirt, trim, w=0.94, belt=False)
    b.group()
    b.E((0, 1.64, 0), (0.22, 0.045, 0.17), C(236, 120, 110), spec=0.3)                          # 붉은 고름 띠
    b.seg((0.0, 1.70, 0.17), (0.07, 1.30, 0.19), 0.025, 0.02, C(236, 120, 110), n=2)
    b.E((0, 2.04, 0.15), (0.18, 0.03, 0.05), trim, rot('z', 0.0))
    arms(b, top, trim, pose='hold', sleeve=0.10)
    b.group()                                                                                   # 손에 쥔 대나무 순
    for dx, h in ((-0.03, 0.40), (0.0, 0.52), (0.03, 0.34)):
        b.seg((0.43 + dx, 1.82, 0.30), (0.43 + dx * 1.6, 1.82 + h, 0.30), 0.028, 0.02, C(120, 190, 90), n=3, spec=0.4)
        b.E((0.43 + dx * 1.6, 1.82 + h * 0.5, 0.30), (0.04, 0.012, 0.04), C(70, 130, 60))
    head(b, hair, C(70, 120, 90), brow=0.0)
    hair_back(b, hair, long=0.55, bun=True, lite=C(110, 82, 70))
    b.group(); hc = np.array([0, 2.52, 0.0])
    b.seg(hc + [-0.22, 0.30, -0.08], hc + [0.26, 0.40, -0.08], 0.022, 0.022, C(130, 200, 90), n=3, spec=0.5)   # 대나무 비녀
    b.E(hc + [0.27, 0.40, -0.08], (0.035, 0.035, 0.035), C(250, 220, 120), spec=0.8)
    for s in (-1, 1): b.E(hc + [s * 0.20, 0.10, 0.24], (0.04, 0.04, 0.03), C(250, 200, 190), emis=False)
    return b.P


def craftsman():
    """5 죽공예 장인 죽봉: 머리띠, 팔 걷은 갈색 작업복, 앞치마, 대나무 소쿠리와 피리."""
    b = Builder()
    shirt, apron, strap, bam = C(172, 128, 84), C(116, 86, 56), C(206, 70, 56), C(150, 196, 96)
    legs_and_feet(b, C(94, 82, 66), C(76, 54, 40))
    torso(b, shirt, apron, C(214, 168, 80), w=1.10)
    b.group(); b.B((0, 1.60, 0.17), (0.23, 0.36, 0.05), apron, spec=0.05); b.E((0, 2.06, 0.17), (0.20, 0.05, 0.06), apron)
    for s in (-1, 1): b.seg((s * 0.20, 2.08, 0.17), (s * 0.30, 2.20, 0.03), 0.02, 0.02, apron)
    arms(b, shirt, C(236, 224, 190), pose='hold', sleeve=0.115)
    b.group()                                                                                   # 손에 든 대나무 피리
    b.seg((0.30, 1.86, 0.30), (0.60, 1.76, 0.30), 0.030, 0.030, bam, n=4, spec=0.5)
    for dx in (0.38, 0.46, 0.54): b.E((dx, 1.83 - (dx - 0.3) * 0.33, 0.30), (0.01, 0.034, 0.034), C(70, 120, 56))
    b.group()                                                                                   # 허리춤 대나무 소쿠리
    b.cone((-0.34, 1.20, 0.10), 0.17, 0.22, 0.30, bam, k=1.0, spec=0.3)
    for k in range(4): b.E((-0.34, 1.26 + k * 0.07, 0.10), (0.20, 0.008, 0.20), C(104, 150, 70))
    head(b, C(60, 44, 36), C(70, 50, 36), brow=0.12)
    hc = np.array([0, 2.52, 0.0])
    rh.hair_cap(b, C(58, 44, 40), C(100, 78, 64))
    b.group()
    b.E(hc + [0, 0.10, 0.0], (0.33, 0.045, 0.33), strap, spec=0.1)                              # 머리띠
    b.seg(hc + [0.22, 0.10, -0.2], hc + [0.34, -0.16, -0.30], 0.03, 0.02, strap, n=2)
    b.seg(hc + [0.24, 0.08, -0.22], hc + [0.18, -0.20, -0.34], 0.03, 0.02, strap, n=2)
    for s in (-1, 1): b.E(hc + [s * 0.12, -0.14, 0.24], (0.07, 0.06, 0.04), C(70, 52, 44), spec=0.1)   # 짧은 수염 자국
    return b.P


def pandakeeper():
    """6 판다 돌보미 담: 판다 모자(흰 머리 + 검은 귀), 크림색 상의에 초록 앞치마, 대나무 잎 묶음과 먹이 그릇."""
    b = Builder()
    cream, green, green_d, black = C(246, 238, 214), C(96, 176, 112), C(58, 120, 78), C(48, 44, 52)
    legs_and_feet(b, C(70, 80, 92), C(82, 60, 46))
    torso(b, cream, green_d, C(236, 196, 90), w=1.02)
    b.group(); b.B((0, 1.62, 0.17), (0.22, 0.38, 0.05), green, spec=0.05); b.E((0, 2.04, 0.17), (0.18, 0.05, 0.06), green)
    for s in (-1, 1): b.seg((s * 0.18, 2.06, 0.17), (s * 0.30, 2.20, 0.03), 0.02, 0.02, green_d)
    b.E((0, 1.74, 0.23), (0.07, 0.07, 0.02), C(250, 250, 250))                                 # 앞치마 주머니의 판다 얼굴
    for s in (-1, 1): b.E((s * 0.05, 1.795, 0.235), (0.025, 0.025, 0.012), black)
    arms(b, cream, black, pose='hold', sleeve=0.10)
    b.group()                                                                                   # 손에 든 먹이 그릇과 대나무 잎
    bc = np.array([0.43, 1.74, 0.30])
    b.cone(bc + [0, -0.10, 0], 0.11, 0.16, 0.14, C(206, 150, 90), k=1.0, spec=0.1)
    b.E(bc + [0, 0.05, 0], (0.16, 0.02, 0.16), C(236, 214, 150))
    for dx, dz in ((-0.05, 0.02), (0.05, -0.02), (0.0, 0.05)):
        b.E(bc + [dx, 0.10, dz], (0.05, 0.075, 0.04), C(120, 196, 96), rot('z', dx * 5), spec=0.2)
    head(b, C(92, 62, 44), C(80, 60, 44), brow=0.0)
    hc = np.array([0, 2.52, 0.0])
    rh.hair_cap(b, C(92, 62, 44), C(140, 104, 80))
    b.group()
    b.E(hc + [0, 0.20, -0.02], (0.34, 0.20, 0.34), C(250, 250, 252), spec=0.2)                # 판다 모자
    for s in (-1, 1):
        b.E(hc + [s * 0.24, 0.40, -0.02], (0.10, 0.10, 0.06), black, spec=0.1)                # 검은 귀
    return b.P


MAKERS = [elder, merchant, officer, herbalist, keeper, craftsman, pandakeeper]


def render_one(prims):
    R = rh.raster(prims, 0.0)
    return rh.shade(R, np.isfinite(R['depth']))


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else '.'
    os.makedirs(out, exist_ok=True)
    only = [int(a) for a in sys.argv[2:]]
    for i, mk in enumerate(MAKERS):
        if only and i not in only: continue
        img = render_one(mk())
        im = img
        im.save(os.path.join(out, 'npc_%d.png' % i))
        a = np.asarray(im)[..., 3]
        prims = mk()                                                                            # 초상: 머리/어깨로 확대한 그림(대화창, 퀘스트 창용)
        pxu0, feet0 = rh.PXU, rh.FEET_Y
        zoom = 2.3
        rh.PXU = pxu0 * zoom
        rh.FEET_Y = 0.40 + 2.45 * 0.883 * (rh.PXU / rh.N)
        render_one(prims).save(os.path.join(out, 'npc_%d_face.png' % i))
        rh.PXU, rh.FEET_Y = pxu0, feet0
        print(i, mk.__name__, 'clipped' if (a[0].any() or a[-1].any() or a[:, 0].any() or a[:, -1].any()) else 'ok', im.size)


if __name__ == '__main__':
    main()
