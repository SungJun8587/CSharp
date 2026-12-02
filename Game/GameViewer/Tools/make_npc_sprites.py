#!/usr/bin/env python3
"""make_npc_sprites.py : NPC 일곱 명이 가로로 늘어선 투명 배경 그림 한 장에서 Assets/npcs/npc_<look>.png(전신 400x400)와
npc_<look>_face.png(머리/어깨 초상 400x400)를 만든다. 왼쪽부터 look 0 죽림 노인, 1 상인, 2 교관, 3 약초꾼, 4 숲지기, 5 죽공예 장인, 6 판다 돌보미.
  python Tools/make_npc_sprites.py [Tools/npc_source/npc_sheet.png] [Assets 폴더]
전신: 키(그림 높이)를 SPRITE_H 로 맞추고 발밑을 그림 아래에서 BASELINE 위 가운데에 놓는다(예전 3D 렌더와 같은 규약). 너무 넓은 모습은 너비 기준으로 줄인다.
초상: 머리 윗줄에서 아래로 정사각형(머리 너비 기준)을 잘라 400 에 꽉 채운다. 필요: numpy, scipy, pillow."""
import os, sys
import numpy as np
from PIL import Image
from scipy import ndimage as ndi

N, SZ = 7, 400
SPRITE_H, MAX_W, FEET_Y = 284, 330, 384
SPLIT = [(0, 345), (345, 676), (676, 938), (938, 1267), (1267, None), (None, 2160), (2160, None)]   # 자리표시(아래에서 계산)


def column_runs(fg):
    cols = fg.any(axis=0); runs = []; s = None
    for x, v in enumerate(cols):
        if v and s is None: s = x
        if not v and s is not None: runs.append((s, x)); s = None
    if s is not None: runs.append((s, len(cols)))
    return runs


def split_boxes(fg):
    """떨어진 덩어리를 찾고, 서로 닿은 두 사람(숲지기 | 죽공예 장인)은 열 밀도가 가장 낮은 곳에서 가른다."""
    runs = column_runs(fg)
    while len(runs) < N:
        wide = max(range(len(runs)), key=lambda i: runs[i][1] - runs[i][0]); a, b = runs[wide]
        lo, hi = a + (b - a) // 4, b - (b - a) // 4
        d = fg[:, lo:hi].sum(axis=0); cut = lo + int(np.argmin(d))
        runs[wide:wide + 1] = [(a, cut), (cut, b)]
    return runs[:N]


def crop_person(im, fg, x0, x1):
    sub = fg[:, x0:x1]
    lab, n = ndi.label(sub)                                           # 옆 사람에게서 잘려 들어온 작은 조각은 지운다
    if n > 1:
        area = ndi.sum(sub, lab, range(1, n + 1)); keep = [i + 1 for i, v in enumerate(area) if v >= 0.03 * area.max()]
        drop = sub & ~np.isin(lab, keep)
        if drop.any():
            arr = np.array(im); region = arr[:, x0:x1]; region[drop] = 0; im = Image.fromarray(arr, "RGBA"); sub = sub & ~drop
    ys = np.where(sub.any(axis=1))[0]; xs = np.where(sub.any(axis=0))[0]
    return im.crop((x0 + xs[0], ys[0], x0 + xs[-1] + 1, ys[-1] + 1))


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "npc_source", "npc_sheet.png")
    dst = sys.argv[2] if len(sys.argv) > 2 else "Assets"; dst = os.path.join(dst, "npcs"); os.makedirs(dst, exist_ok=True)
    im = Image.open(src).convert("RGBA")
    a = np.array(im); a[..., 3] = np.where(a[..., 3] >= 240, 255, a[..., 3]); a[..., 3][a[..., 3] <= 2] = 0
    im = Image.fromarray(a, "RGBA"); fg = a[..., 3] > 128
    for look, (x0, x1) in enumerate(split_boxes(fg)):
        p = crop_person(im, fg, x0, x1)
        # 전신
        sc = min(SPRITE_H / p.height, MAX_W / p.width)
        q = p.resize((max(1, round(p.width * sc)), max(1, round(p.height * sc))), Image.LANCZOS)
        canvas = Image.new("RGBA", (SZ, SZ), (0, 0, 0, 0))
        canvas.alpha_composite(q, ((SZ - q.width) // 2, FEET_Y - q.height))
        canvas.save(os.path.join(dst, "npc_%d.png" % look), optimize=True)
        # 초상: 위쪽 절반에서 머리 너비를 잰다
        top = np.array(p)[..., 3][: max(1, int(p.height * 0.5))] > 128
        hx = np.where(top.any(axis=0))[0]; hw = hx[-1] - hx[0] + 1; hc = (hx[0] + hx[-1]) / 2.0
        side = int(max(hw * 1.04, p.height * 0.46))
        pad = int(side * 0.05)
        box = Image.new("RGBA", (side + 2 * pad, side + 2 * pad), (0, 0, 0, 0))
        left = int(round(hc - side / 2.0)) - pad
        box.alpha_composite(p.crop((max(0, left), 0, min(p.width, left + box.width), min(p.height, box.height - pad))), (max(0, -left), pad))
        face = box.crop((pad, 0, pad + side, side)).resize((SZ, SZ), Image.LANCZOS)
        face.save(os.path.join(dst, "npc_%d_face.png" % look), optimize=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
