#!/usr/bin/env python3
# AddKoreanPropArt.py : 장터 노점과 항아리 스프라이트 시트(배경이 밝은 회색 한 가지인 한 장짜리 그림)에서 개별 스프라이트를 잘라 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddKoreanPropArt.py <시트.jpg> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: 노점 stall_k1..k6, 항아리 jar_k1..k9. 배경과 바닥에 구워진 그림자는 지우고(기둥 사이로 비치는 배경도 지운다), 1 월드 단위 = 24 픽셀이 되게 줄여 놓는다.
# 사람(영웅 약 2 단위)이 서 있는 크기에 맞춘 배율이다: 노점은 가로 4~5 단위, 항아리는 1.5~2.5 단위. 좌표(x, y, 너비, 높이)로 고른다: 시트가 바뀌면 SHEET_PARTS 만 고친다.
import os, sys
import numpy as np
from PIL import Image
from AddKoreanNatureArt import cut, append_to_atlas

SHEET_PARTS = {
    "stall_k1": (54, 20, 223, 208, "stall", 0.5),          # 초가 지붕 천 가게
    "stall_k2": (328, 34, 172, 181, "stall", 0.5), "stall_k3": (506, 26, 155, 179, "stall", 0.5), "stall_k4": (719, 35, 166, 170, "stall", 0.5),
    "stall_k5": (886, 34, 172, 178, "stall", 0.5), "stall_k6": (1105, 32, 220, 185, "stall", 0.5),
    "jar_k1": (64, 250, 100, 90, "prop", 0.4), "jar_k2": (196, 255, 101, 85, "prop", 0.4), "jar_k3": (331, 255, 99, 89, "prop", 0.4),
    "jar_k4": (472, 249, 112, 95, "prop", 0.4), "jar_k5": (620, 248, 133, 112, "prop", 0.4), "jar_k6": (787, 259, 71, 81, "prop", 0.4),
    "jar_k7": (900, 253, 108, 98, "prop", 0.4), "jar_k8": (1040, 259, 105, 86, "prop", 0.4), "jar_k9": (1174, 247, 157, 120, "prop", 0.4),
}


def main():
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < 2: print(__doc__); return 1
    sheet = Image.open(args[0]); maps = args[1]
    bg = np.median(np.array(sheet.convert("RGB").crop((0, 0, 30, 30))).reshape(-1, 3), axis=0)
    sprites = {n: cut(sheet, (x, y, w, h), k, s, bg) for n, (x, y, w, h, k, s) in SHEET_PARTS.items()}
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (900, 420), (86, 128, 70, 255)); px = py = 4; rh = 0
        for n, im in sprites.items():
            im2 = im.resize((im.width * 2, im.height * 2), Image.LANCZOS)
            if px + im2.width > 890: px = 4; py += rh + 4; rh = 0
            prev.alpha_composite(im2, (px, py)); px += im2.width + 4; rh = max(rh, im2.height)
        prev.convert("RGB").save(os.path.join(maps, "prop_preview.png")); print("preview", {n: im.size for n, im in sprites.items()})
        return 0
    print("atlas", append_to_atlas(sprites, maps), "sprites", len(sprites))
    return 0


if __name__ == "__main__":
    sys.exit(main())
