#!/usr/bin/env python3
"""make_pet_icons_from_art.py : 판다 단계 그림 5장이 가로로 나란히 놓인 투명 배경 PNG를 Assets/petticons 의 160px 아이콘으로 나눈다.
  python Tools/make_pet_icons_from_art.py <카드.png> <초상.png> [Assets 폴더]   (기본: Assets)
  카드.png : 테두리 있는 단계 카드 5장 -> pet_<단계>.png      (판다 창)
  초상.png : 테두리 없는 얼굴 5장      -> portrait_<단계>.png (화면 위 판다 경험치바의 초상 원판)
그림 속 순서는 [초록, 기본, 파랑, 보라, 금] 이고 PetTier.json 단계는 기본=1, 초록=2, 파랑=3, 보라=4, 금=5 이다(별 개수와 같다). 필요: numpy, pillow, scipy.
"""
import os, sys
import numpy as np
from PIL import Image

OUT, PAD = 160, 5
TIER_OF = [2, 1, 3, 4, 5]


def split(a):
    al = a[..., 3].astype(float); w = a.shape[1]
    cols = al.sum(axis=0) > 0
    cuts = [0]
    for k in range(1, 5):                                           # 균등 위치 근처에서 가장 비어 있는 열을 경계로
        c = int(w * k / 5); lo, hi = c - w // 20, c + w // 20
        cuts.append(lo + int(al[:, lo:hi].sum(axis=0).argmin()))
    cuts.append(w)
    return cuts


def fit(sub):
    m = sub[..., 3] > 20; ys, xs = np.where(m)
    c = sub[ys.min():ys.max() + 1, xs.min():xs.max() + 1].astype(np.float64)
    h, w = c.shape[:2]; side = max(h, w)
    sq = np.zeros((side, side, 4)); sq[(side - h) // 2:(side - h) // 2 + h, (side - w) // 2:(side - w) // 2 + w] = c
    sq[..., :3] *= sq[..., 3:4] / 255.0                              # 미리 곱한 알파로 줄여서 테두리에 흰/검은 띠가 번지지 않게
    t = OUT - 2 * PAD
    r = np.stack([np.array(Image.fromarray(np.uint8(np.clip(sq[..., k], 0, 255)), "L").resize((t, t), Image.LANCZOS)).astype(float) for k in range(4)], -1)
    A = r[..., 3:4]; rgb = np.where(A > 0, r[..., :3] / np.maximum(A, 1) * 255, 0)
    o = np.zeros((OUT, OUT, 4)); o[PAD:PAD + t, PAD:PAD + t] = np.concatenate([np.clip(rgb, 0, 255), A], -1)
    return Image.fromarray(np.uint8(o), "RGBA")


def run(src, dst, prefix):
    a = np.array(Image.open(src).convert("RGBA")); cuts = split(a)
    for i in range(5):
        fit(a[:, cuts[i]:cuts[i + 1]]).save(os.path.join(dst, "%s_%d.png" % (prefix, TIER_OF[i])))


def main():
    if len(sys.argv) < 3: print(__doc__); return 1
    dst = os.path.join(sys.argv[3] if len(sys.argv) > 3 else "Assets", "petticons"); os.makedirs(dst, exist_ok=True)
    run(sys.argv[1], dst, "pet"); run(sys.argv[2], dst, "portrait")
    return 0


if __name__ == "__main__":
    sys.exit(main())
