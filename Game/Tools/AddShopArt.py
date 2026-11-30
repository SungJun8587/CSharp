#!/usr/bin/env python3
# AddShopArt.py : 상점 가판(노점) 스프라이트 시트(배경이 흰색 한 가지인 한 장짜리 그림, shops_source.png)에서 6종을 잘라 Atlas.png/Atlas.json 에 덧붙이고,
# 예전 노점 stall_k1..k6 은 아틀라스에서 지운다(칸을 비우고 Atlas.json 에서 뺀다).
#   python AddShopArt.py <시트.png> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: shop_produce(채소), shop_alchemy(물약/약초), shop_general(잡화/지도), shop_armory(무기/방어구), shop_tavern(초가 주점), shop_cloth(천/옷).
# 6종은 같은 배율(0.6)로 줄여 서로의 크기 차이가 그림 그대로 남는다. 1 월드 단위 = 24 픽셀이므로 가로 약 10~11 단위가 된다(집 13.8 x 12.2 보다 작다).
# 시트가 바뀌면 SHEET_PARTS 의 좌표(x, y, 너비, 높이)만 고친다. 배경과 바닥에 구워진 그림자는 지운다(AddKoreanNatureArt.cut 의 stall 종류).
import json, os, sys
import numpy as np
from PIL import Image
from AddKoreanNatureArt import cut, append_to_atlas

SCALE = 0.6
SHEET_PARTS = {
    "shop_produce": (20, 10, 430, 385, "stall", SCALE),
    "shop_alchemy": (480, 8, 400, 388, "stall", SCALE),
    "shop_general": (14, 405, 440, 382, "stall", SCALE),
    "shop_armory": (470, 398, 420, 396, "stall", SCALE),
    "shop_tavern": (28, 798, 412, 380, "stall", SCALE),
    "shop_cloth": (474, 806, 416, 386, "stall", SCALE),
}
OLD = ["stall_k1", "stall_k2", "stall_k3", "stall_k4", "stall_k5", "stall_k6"]


def remove_old(maps):
    jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8-sig")); arr = np.array(Image.open(pp).convert("RGBA"))
    gone = [n for n in OLD if n in meta["Sprites"]]
    for n in gone:
        r = meta["Sprites"].pop(n); arr[r["Y"]:r["Y"] + r["H"], r["X"]:r["X"] + r["W"]] = 0
    Image.fromarray(arr).save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    return gone


def main():
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < 2: print(__doc__); return 1
    sheet = Image.open(args[0]).convert("RGB"); maps = args[1]
    bg = np.median(np.array(sheet.crop((0, 0, 30, 30))).reshape(-1, 3), axis=0)
    sprites = {n: cut(sheet, (x, y, w, h), k, s, bg) for n, (x, y, w, h, k, s) in SHEET_PARTS.items()}
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (900, 760), (86, 128, 70, 255)); px = py = 4; rh = 0
        for n, im in sprites.items():
            if px + im.width > 890: px = 4; py += rh + 4; rh = 0
            prev.alpha_composite(im, (px, py)); px += im.width + 4; rh = max(rh, im.height)
        prev.convert("RGB").save(os.path.join(maps, "shop_preview.png")); print("preview", {n: im.size for n, im in sprites.items()})
        return 0
    print("removed", remove_old(maps))
    print("atlas", append_to_atlas(sprites, maps), "sprites", len(sprites))
    return 0


if __name__ == "__main__":
    sys.exit(main())
