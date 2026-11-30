#!/usr/bin/env python3
# AddTrainingArt.py : 훈련장 그림 두 장(배경이 흰색 한 가지인 큰 그림: 훈련소 건물 + 마당)을 잘라 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddTrainingArt.py <존1 훈련장.png> <존2 훈련소.png> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: training_yard(존 1: 타격 기둥/샌드백/표적/무기 거치대), training_camp(존 2: 방패/창 거치대/횃불/울타리).
# 두 그림은 같은 배율(0.52)이라 건물이 마을 집(house_k*)과 같은 크기가 된다(1 월드 단위 = 24 픽셀, 가로 약 24 단위).
# 그림 바닥에 그려진 풀밭은 흙색으로 바꿔 놓는다: 마을 집이 풀밭 위에 떠 보이지 않게, 흙/돌바닥 위에 놓는 그림이다(돌바닥 조각은 그대로).
# 배경과 바닥 그림자는 AddKoreanNatureArt.cut 의 stall 종류로 지운다.
import os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image
from AddKoreanNatureArt import cut, append_to_atlas

SCALE = 0.52


def dirtify(im):
    a = np.array(im).astype(float); rgb = a[..., :3]; al = a[..., 3] > 40
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    green = al & (g > r + 4) & (g > b + 16) & (r > b + 10)                  # 풀(채도가 높은 황록색). 회색 돌은 채도가 낮아 남는다
    green = nd.binary_closing(green, iterations=1) & al & (g >= r - 4) & (g > b + 14)
    green |= al & ~green & (nd.binary_dilation(green, iterations=2)) & (g > b + 8) & (g >= r - 6)   # 풀 가장자리에 남는 연두빛 한 겹
    dirt = al & (r > g + 10) & (r > b + 25) & (r > 110) & (r < 200) & ~green
    dm = np.median(rgb[dirt], axis=0); gm = np.median(rgb[green], axis=0)
    k = np.clip(rgb.mean(axis=2) / gm.mean(), 0.55, 1.35)[..., None]          # 풀의 명암(결)은 그대로 흙색에 입힌다
    new = np.clip(dm * k, 0, 255)
    soft = np.where(al[..., None], nd.gaussian_filter(green.astype(float), 0.8)[..., None], 0)
    out = np.dstack([rgb * (1 - soft) + new * soft, a[..., 3]])
    return Image.fromarray(np.uint8(np.clip(out, 0, 255)), "RGBA")


def load(path):
    s = Image.open(path).convert("RGB")
    bg = np.median(np.array(s.crop((0, 0, 30, 30))).reshape(-1, 3), axis=0)
    return dirtify(cut(s, (0, 0, s.width, s.height), "stall", SCALE, bg))


def main():
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < 3: print(__doc__); return 1
    sprites = {"training_yard": load(args[0]), "training_camp": load(args[1])}
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (1200, 440), (150, 115, 75, 255)); x = 0
        for im in sprites.values(): prev.alpha_composite(im, (x, 5)); x += im.width + 10
        prev.convert("RGB").save(os.path.join(args[2], "training_preview.png")); return 0
    print("atlas", append_to_atlas(sprites, args[2]), {n: im.size for n, im in sprites.items()})
    return 0


if __name__ == "__main__":
    sys.exit(main())
