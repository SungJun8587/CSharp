#!/usr/bin/env python3
# AddSpringArt.py : 존 1 의 봄 그림을 Atlas.png/Atlas.json 에 넣는다. 존 1 이 예전에 쓰던 그림(REMOVE)은 아틀라스에서 지운다.
#   python AddSpringArt.py <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
#   원본: spring_ground_source.png(바닥 타일 6장, 3x2) / spring_trees_source.png(봄 나무와 덤불이 위쪽, 겨울 나무는 아래쪽: 쓰지 않는다)
# 바닥: tile_s_grass(햇볕 든 풀) tile_s_meadow(꽃 핀 풀) tile_s_forest(어두운 풀 + 맨땅) tile_s_dirt(흙) tile_s_stone(이끼 낀 돌길) tile_s_petal(꽃잎 떨어진 숲 바닥). 모두 128x128, 이음매 없음.
# 나무/덤불: tree_s1..s6(큰 나무: 연두 잎 4, 분홍 꽃 2), bush_s1..s7. 이름 앞부분이 그리기 코드의 바람 흔들림 규칙(tree_/bush_)과 같다. 1 월드 단위 = 24 픽셀.
# 배경은 흰색 한 가지: 가장자리에서 이어진 흰색만 지우므로 나무 속의 흰 꽃은 남는다.
import os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from AddKoreanNatureArt import append_to_atlas
from AddKoreanGroundArt import seamless
import json

HERE = os.path.dirname(os.path.abspath(__file__))
# 존 1 이 예전에 쓰던 그림: 둥근 나무/소나무/덤불/바위(rock_a..c)와 옛 바닥 타일 8장. 존 2 는 쓰지 않는다(tile_k_*, *_k* 를 쓴다).
REMOVE = ["tree_a", "tree_b", "tree_c", "pine_a", "pine_b", "bush_a", "bush_b", "rock_a", "rock_b", "rock_c",
          "tile_grass", "tile_meadow", "tile_forest", "tile_dirt", "tile_stone", "tile_sand", "tile_water", "tile_bridge"]

# 바닥 타일: 시트의 칸(가로 3, 세로 2)을 안쪽 여백 14 만 남기고 가운데 정사각형으로 자른다.
TILE_COLS = [(13, 397), (408, 792), (803, 1186)]; TILE_ROWS = [(25, 441), (454, 850)]
TILES = ["tile_s_grass", "tile_s_meadow", "tile_s_forest", "tile_s_dirt", "tile_s_stone", "tile_s_petal"]
OUT = 128

# 이름 -> (x, y, w, h, 배율). 사각형이 그대로 잘라 내는 경계다(붙어 있는 이웃 그림은 경계로 나눈다).
SPRITES = {
    "tree_s1": (0, 50, 152, 152, 1.0), "tree_s2": (150, 25, 166, 175, 1.0), "tree_s3": (316, 0, 184, 188, 1.0),
    "tree_s4": (0, 226, 137, 168, 1.0), "tree_s5": (137, 206, 170, 186, 1.0), "tree_s6": (128, 394, 168, 172, 1.0),
    "bush_s1": (10, 581, 93, 84, 1.0), "bush_s2": (24, 688, 89, 71, 1.0), "bush_s3": (138, 682, 109, 73, 1.0),
    "bush_s4": (408, 652, 76, 52, 1.0), "bush_s5": (408, 706, 76, 56, 1.0),
    "bush_s6": (276, 510, 124, 115, 1.0), "bush_s7": (400, 508, 112, 120, 1.0),
}


THIN = set()      # 가는 가지 그림을 넣을 때: 가지 사이의 틈이 좁아 열기(opening)로 막으면 흰 배경이 남는다


def cut(sheet, rect, scale, thin=False):
    x, y, w, h = rect
    a = np.array(sheet.crop((x, y, x + w, y + h)).convert("RGB")).astype(float)
    mn, mx = a.min(axis=2), a.max(axis=2)
    bgish = (mn >= 234) & (mx - mn <= 14)
    big = bgish if thin else nd.binary_opening(bgish, iterations=2)                              # 1~2 픽셀 틈으로는 배경이 새어 들지 않는다
    lab, _ = nd.label(big)
    border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    outside = np.isin(lab, list(border))
    outside |= nd.binary_dilation(outside, iterations=2) & bgish              # 가장자리의 흰 테두리 한 겹
    outside |= nd.binary_dilation(outside, iterations=3) & (mn >= 224) & (mx - mn <= 22)   # 그 바깥쪽에 남은 희끄무레한 점
    fg = ~outside
    lab2, n2 = nd.label(nd.binary_opening(fg, iterations=1))
    if n2 > 1:
        sizes = nd.sum(fg, lab2, range(1, n2 + 1)); keep = [i + 1 for i, s in enumerate(sizes) if s >= 0.04 * max(sizes)]   # 큰 덩어리(몸통과 수관, 떨어진 꽃잎 무리는 버린다)
        fg = np.isin(lab2, keep)
    else:
        fg = lab2 > 0
    fg = nd.binary_fill_holes(fg) if False else fg
    core = nd.binary_erosion(fg, iterations=1)
    alpha = np.clip(nd.gaussian_filter(core.astype(float), 0.7) * 1.25, 0, 1)
    idx = nd.distance_transform_edt(~core, return_distances=False, return_indices=True)
    rgb = np.where(core[..., None], a, a[idx[0], idx[1]])
    out = Image.fromarray(np.uint8(np.clip(rgb, 0, 255)), "RGB").convert("RGBA")
    out.putalpha(Image.fromarray(np.uint8(alpha * 255)))
    out = out.crop(out.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox())
    if scale != 1.0: out = out.resize((max(1, int(out.width * scale)), max(1, int(out.height * scale))), Image.LANCZOS)
    return out


def make_tiles(sheet):
    res = {}
    M = 14
    for i, n in enumerate(TILES):
        cx0, cx1 = TILE_COLS[i % 3]; ry0, ry1 = TILE_ROWS[i // 3]
        x0, x1, y0, y1 = cx0 + M, cx1 - M, ry0 + M, ry1 - M
        s = min(x1 - x0, y1 - y0); cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
        crop = sheet.crop((cx - s // 2, cy - s // 2, cx - s // 2 + s, cy - s // 2 + s)).convert("RGB").resize((OUT, OUT), Image.LANCZOS)
        res[n] = seamless(crop).convert("RGBA")
    return res


def remove_from_atlas(maps, names):
    jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8-sig")); rects = meta["Sprites"]
    arr = np.array(Image.open(pp).convert("RGBA")); gone = []
    for n in names:
        r = rects.pop(n, None)
        if r: arr[r["Y"]:r["Y"] + r["H"], r["X"]:r["X"] + r["W"]] = 0; gone.append(n)
    Image.fromarray(arr).save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    return gone


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if not args: print(__doc__); return 1
    maps = args[0]
    ground = Image.open(os.path.join(HERE, "spring_ground_source.png")); trees = Image.open(os.path.join(HERE, "spring_trees_source.png"))
    tiles = make_tiles(ground)
    sprites = {n: cut(trees, (x, y, w, h), s, n in THIN) for n, (x, y, w, h, s) in SPRITES.items()}
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (1700, 900), (40, 70, 40, 255)); px = py = 4; rh = 0
        for n, im in list(sprites.items()) + list(tiles.items()):
            if px + im.width > 1690: px = 4; py += rh + 4; rh = 0
            prev.alpha_composite(im, (px, py)); px += im.width + 6; rh = max(rh, im.height)
        prev.convert("RGB").save(os.path.join(maps, "spring_preview.png")); print("preview", prev.size)
        return 0
    print("removed", remove_from_atlas(maps, REMOVE))
    allnew = dict(sprites); allnew.update(tiles)
    print("atlas", append_to_atlas(allnew, maps), "added", len(allnew))
    cols = {n: "0x%02x%02x%02x" % tuple(int(v) for v in np.asarray(im.convert("RGB")).reshape(-1, 3).mean(axis=0)) for n, im in tiles.items()}
    print("colors", cols)
    return 0


if __name__ == "__main__":
    sys.exit(main())
