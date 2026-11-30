#!/usr/bin/env python3
"""make_pet_icons_from_art.py : 그려 온 판다 단계 카드 그림 5장(별 1~5개, 1024px, 둥근 테두리)을 Assets/petticons/pet_<단계>.png(160px)로 만든다.
  python Tools/make_pet_icons_from_art.py <별1.png> <별2.png> <별3.png> <별4.png> <별5.png> [출력 Assets 폴더]   (기본: Assets)
테두리 바깥의 어두운 네 모서리는 투명하게 한다(테두리의 검은 윤곽선은 남긴다). 필요: numpy, pillow, scipy.
"""
import os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image

OUT = 160


def convert(path):
    im = Image.open(path).convert("RGB"); a = np.array(im).astype(float)
    dark = a.max(axis=2) < 48
    lab, _ = nd.label(dark)
    ids = {lab[0, 0], lab[0, -1], lab[-1, 0], lab[-1, -1]} - {0}
    outside = np.isin(lab, list(ids))
    outside = nd.binary_erosion(outside, iterations=6)                    # 테두리 바깥 윤곽선(검정) 몇 픽셀은 남긴다
    alpha = 1.0 - nd.gaussian_filter(outside.astype(float), 1.2)
    rgba = np.dstack([a, alpha * 255])
    out = Image.fromarray(np.uint8(np.clip(rgba, 0, 255)), "RGBA")
    return out.resize((OUT, OUT), Image.LANCZOS)


def main():
    if len(sys.argv) < 6: print(__doc__); return 1
    dst = os.path.join(sys.argv[6] if len(sys.argv) > 6 else "Assets", "petticons"); os.makedirs(dst, exist_ok=True)
    for i in range(5):
        convert(sys.argv[1 + i]).save(os.path.join(dst, "pet_%d.png" % (i + 1)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
