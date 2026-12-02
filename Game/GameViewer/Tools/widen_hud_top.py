#!/usr/bin/env python3
"""widen_hud_top.py : Tools/hud_source/hud_top_base.png(2122x199, 오른쪽 알약 다섯 칸이 서로 맞닿은 원본)에서 알약 사이마다 GAP 픽셀의
빈 홈 바탕을 끼워 Assets/hud/hud_top.png(2122 + 4*GAP 너비)를 만든다. 맞닿은 점(금색 매듭)은 위아래 바탕색으로 메워 지운다.
  python Tools/widen_hud_top.py [원본.png] [Assets 폴더]
HudTopFrame.cs 의 ImgW/Pills 좌표는 이 결과(GAP = 16) 기준이다. 필요: numpy, pillow."""
import os, sys
import numpy as np
from PIL import Image

GAP = 16
CUTS = [1210, 1435, 1649, 1860]          # 알약 사이 맞닿은 점의 x(원본 좌표)
Y0, Y1 = 66, 112                          # 알약 몸통 높이 범위(매듭이 있는 줄을 찾는 범위)


def gap_strip(a, xc):
    col = a[:, xc - 1:xc + 2, :].astype(float).mean(axis=1)           # (H, 4) 맞닿은 점 둘레의 한 줄
    r, b = col[:, 0], col[:, 2]
    knot = np.zeros(len(col), bool)
    knot[Y0:Y1] = (r[Y0:Y1] - b[Y0:Y1] > 28) & (col[Y0:Y1, 3] > 128)    # 금색 매듭이 있는 줄
    ys = np.where(knot)[0]
    if len(ys):
        top, bot = ys[0] - 1, ys[-1] + 1
        for y in range(top + 1, bot):                                 # 매듭 줄은 위아래 바탕색을 이어 채운다
            t = (y - top) / float(bot - top)
            col[y] = col[top] * (1 - t) + col[bot] * t
    return np.repeat(col[:, None, :], GAP, axis=1)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "hud_source", "hud_top_base.png")
    dst = os.path.join(sys.argv[2] if len(sys.argv) > 2 else "Assets", "hud"); os.makedirs(dst, exist_ok=True)
    a = np.array(Image.open(src).convert("RGBA"))
    parts, prev = [], 0
    for xc in CUTS:
        parts.append(a[:, prev:xc, :].astype(float)); parts.append(gap_strip(a, xc)); prev = xc
    parts.append(a[:, prev:, :].astype(float))
    out = np.concatenate(parts, axis=1)
    Image.fromarray(np.uint8(np.clip(out, 0, 255)), "RGBA").save(os.path.join(dst, "hud_top.png"), optimize=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
