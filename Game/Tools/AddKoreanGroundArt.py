#!/usr/bin/env python3
# AddKoreanGroundArt.py : 지형 타일 시트(탑뷰 정사각 타일 + 아이소메트릭 타일이 섞인 한 장짜리 그림)에서 바닥 타일 5종을 만들어 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddKoreanGroundArt.py <시트.png> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: tile_k_grass(풀), tile_k_meadow(꽃 핀 풀), tile_k_forest(어두운 풀: 숲 바닥), tile_k_dirt(흙길), tile_k_stone(돌길). 모두 128x128 이고 이음매가 없다.
#   - 탑뷰 타일(풀/흙)은 가장자리(밝은 테두리와 아래쪽 단면 띠)를 잘라 낸 안쪽만 쓴다.
#   - 돌길은 아이소메트릭 자갈돌 타일의 윗면을 탑뷰로 펴서(마름모 -> 정사각, 아핀 변환) 쓴다. 돌 사이 틈은 그대로 남는다.
#   - 이음매 없애기: 그림을 반쯤 밀어 만든 사본과 창 함수(가장자리 0, 가운데 1)로 섞어 위아래/좌우가 같은 값에서 만나게 한다.
# 게임은 타일 한 칸을 32x32 로 줄여 굽고(MapBaker.TilePx) 같은 종류끼리는 섞지 않으므로 이음매가 보이면 격자 선이 생긴다. 그래서 반드시 이음매가 없어야 한다.
# 시트가 바뀌면 TOPDOWN 의 칸 좌표와 ISO_STONE 의 마름모 꼭짓점만 고친다. 마지막 줄에 칸마다 평균색(TileDef.Color 용 0xRRGGBB)을 적는다.
import os, sys
import numpy as np
from PIL import Image
from AddKoreanNatureArt import append_to_atlas

OUT = 128
# 이름 -> (x, y, w, h, 안쪽 여백(왼, 위, 오른, 아래), 밝기 배율, (R,G,B) 색 배율)
TOPDOWN = {
    "tile_k_grass": (6, 5, 161, 144, (12, 12, 12, 16), 1.0, (1.0, 1.0, 1.0)),
    "tile_k_meadow": (686, 5, 165, 145, (12, 12, 12, 16), 1.0, (1.0, 1.0, 1.0)),
    "tile_k_forest": (1203, 6, 162, 142, (12, 12, 12, 16), 0.72, (0.94, 1.0, 0.92)),   # 빽빽한 풀 타일을 어둡게
    "tile_k_dirt": (177, 162, 162, 141, (12, 12, 12, 14), 1.0, (1.0, 1.0, 1.0)),
}
# 아이소메트릭 자갈돌 타일의 윗면: 왼쪽 꼭짓점 L, 위 꼭짓점 T, 아래 꼭짓점 B (시트 좌표), 쓸 부분(u0, u1, v0, v1: 마름모 안의 0..1 위치)
ISO_STONE = {"tile_k_stone": ((8, 381), (110, 314), (103, 441), (0.30, 0.88, 0.30, 0.86))}


def seamless(img):
    a = np.asarray(img.convert("RGB")).astype(float)
    h, w, _ = a.shape
    wx = np.sin(np.pi * (np.arange(w) + 0.5) / w) ** 2
    wy = np.sin(np.pi * (np.arange(h) + 0.5) / h) ** 2
    m = (wy[:, None] * wx[None, :])[..., None]
    shifted = np.roll(np.roll(a, h // 2, axis=0), w // 2, axis=1)
    out = a * m + shifted * (1 - m)
    return Image.fromarray(np.uint8(np.clip(out + 0.5, 0, 255)), "RGB")


def tint(img, bright, rgb):
    a = np.asarray(img).astype(float) * bright * np.array(rgb)
    return Image.fromarray(np.uint8(np.clip(a + 0.5, 0, 255)), "RGB")


def build(sheet):
    out = {}
    for name, (x, y, w, h, (ml, mt, mr, mb), br, rgb) in TOPDOWN.items():
        crop = sheet.crop((x + ml, y + mt, x + w - mr, y + h - mb)).convert("RGB").resize((OUT, OUT), Image.LANCZOS)
        out[name] = tint(seamless(crop), br, rgb)
    for name, (L, T, B, (u0, u1, v0, v1)) in ISO_STONE.items():
        L, T, B = np.array(L, float), np.array(T, float), np.array(B, float)
        eu, ev = T - L, B - L
        a = [(u1 - u0) * eu[0] / OUT, (v1 - v0) * ev[0] / OUT, L[0] + u0 * eu[0] + v0 * ev[0], (u1 - u0) * eu[1] / OUT, (v1 - v0) * ev[1] / OUT, L[1] + u0 * eu[1] + v0 * ev[1]]
        out[name] = seamless(sheet.convert("RGB").transform((OUT, OUT), Image.AFFINE, tuple(a), Image.BICUBIC))
    return out


def main():
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < 2: print(__doc__); return 1
    tiles = build(Image.open(args[0])); maps = args[1]
    if "--preview" in sys.argv:                                              # 각 타일을 3x3 으로 이어 붙여 이음매를 본다
        prev = Image.new("RGB", (OUT * 3 * len(tiles), OUT * 3))
        for i, im in enumerate(tiles.values()):
            for ty in range(3):
                for tx in range(3): prev.paste(im, (i * OUT * 3 + tx * OUT, ty * OUT))
        prev.save(os.path.join(maps, "ground_preview.png"))
    else:
        print("atlas", append_to_atlas({n: im.convert("RGBA") for n, im in tiles.items()}, maps))
    print("colors", {n: "0x%06x" % (int(np.asarray(im).reshape(-1, 3).mean(axis=0)[0]) << 16 | int(np.asarray(im).reshape(-1, 3).mean(axis=0)[1]) << 8 | int(np.asarray(im).reshape(-1, 3).mean(axis=0)[2])) for n, im in tiles.items()})
    return 0


if __name__ == "__main__":
    sys.exit(main())
