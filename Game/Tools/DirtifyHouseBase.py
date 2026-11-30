#!/usr/bin/env python3
# DirtifyHouseBase.py : 마을 집 그림(house_k1..k5) 아래쪽에 구워진 풀을 흙색으로 바꿔 Atlas.png 에 다시 쓴다(풀밭이 아니라 흙바닥 위에 서는 집이다).
#   python DirtifyHouseBase.py <Maps 폴더>      (필요: numpy, pillow, scipy)
# 지붕의 이끼(house_k5 의 녹색 지붕)는 그대로 두려고 그림 높이의 아래 22% 에서만 바꾼다. 풀의 명암(결)은 흙색에 그대로 입힌다. 몇 번을 돌려도 결과가 같다.
import json, os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image

DIRT = np.array([161.0, 138.0, 102.0])      # AddTrainingArt 가 쓰는 그림 속 흙색(중앙값)
GRASS_L = 105.0                             # 풀 색의 평균 밝기(명암을 맞추는 기준)


def fix(tile):
    a = np.array(tile).astype(float); rgb = a[..., :3]; al = a[..., 3] > 40
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    low = np.zeros(al.shape, bool); low[int(al.shape[0] * 0.78):] = True
    green = al & low & (g > b + 14) & (g >= r - 4)
    green = nd.binary_dilation(green, iterations=1) & al & low & (g > b + 6) & (g >= r - 8)   # 풀 가장자리에 남는 연두빛 한 겹
    k = np.clip(rgb.mean(axis=2) / GRASS_L, 0.55, 1.35)[..., None]
    soft = np.where(al[..., None], nd.gaussian_filter(green.astype(float), 0.7)[..., None], 0)
    out = np.dstack([rgb * (1 - soft) + np.clip(DIRT * k, 0, 255) * soft, a[..., 3]])
    return Image.fromarray(np.uint8(np.clip(out, 0, 255)), "RGBA"), int(green.sum())


def main():
    if len(sys.argv) < 2: print(__doc__); return 1
    maps = sys.argv[1]; jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8-sig")); atlas = Image.open(pp).convert("RGBA")
    for n, r in meta["Sprites"].items():
        if not n.startswith("house_"): continue
        box = (r["X"], r["Y"], r["X"] + r["W"], r["Y"] + r["H"])
        tile, cnt = fix(atlas.crop(box)); atlas.paste(tile, box[:2]); print(n, "recolored", cnt)
    atlas.save(pp)
    return 0


if __name__ == "__main__":
    sys.exit(main())
