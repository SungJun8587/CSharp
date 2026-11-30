#!/usr/bin/env python3
# AddSummerArt.py : 존 2 의 여름 그림을 Atlas.png/Atlas.json 에 덧붙인다(기존 그림은 아틀라스에서 지우지 않는다).
#   python AddSummerArt.py <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
#   원본: summer_ground_source.png(바닥 타일 6장, 3x2) / summer_trees_source.png(여름 나무와 덤불: 흰 배경)
# 바닥: tile_u_grass(풀) tile_u_meadow(꽃 핀 풀) tile_u_trail(풀 섞인 흙길) tile_u_dirt(마른 흙) tile_u_stone(이끼 낀 돌길) tile_u_forest(어두운 숲 바닥). 모두 128x128, 이음매 없음.
# 나무/덤불: tree_u1..u10(큰 활엽수), bush_u1..u10(덤불). 이름 앞부분이 그리기 코드의 바람 흔들림 규칙(tree_/bush_)과 같다. 1 월드 단위 = 24 픽셀.
import os, sys
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import AddSpringArt as sp
from AddKoreanNatureArt import append_to_atlas

HERE = os.path.dirname(os.path.abspath(__file__))
sp.TILES[:] = ["tile_u_grass", "tile_u_meadow", "tile_u_trail", "tile_u_dirt", "tile_u_stone", "tile_u_forest"]

# 이름 -> (x, y, w, h, 배율). 나무는 세 줄(3 + 3 + 4)로 놓여 있고 줄마다 빈 세로 틈으로 나눈다.
SPRITES = {
    "tree_u1": (0, 0, 152, 214, 1.0), "tree_u2": (153, 0, 163, 214, 1.0), "tree_u3": (318, 0, 194, 214, 1.0),
    "tree_u4": (0, 224, 181, 241, 1.0), "tree_u5": (184, 224, 154, 241, 1.0), "tree_u6": (341, 224, 160, 241, 1.0),
    "tree_u7": (0, 485, 121, 203, 1.0), "tree_u8": (126, 485, 128, 203, 1.0), "tree_u9": (254, 485, 133, 203, 1.0), "tree_u10": (389, 485, 123, 203, 1.0),
    "bush_u1": (0, 1179, 170, 162, 0.8), "bush_u2": (176, 1170, 166, 172, 0.8), "bush_u3": (338, 1100, 174, 168, 0.8),
    "bush_u4": (8, 1407, 106, 91, 0.9), "bush_u5": (129, 1406, 103, 92, 0.9), "bush_u6": (248, 1417, 92, 81, 0.9), "bush_u7": (355, 1385, 137, 114, 0.9),
    "bush_u8": (5, 1568, 86, 76, 0.9), "bush_u9": (101, 1568, 91, 77, 0.9), "bush_u10": (203, 1568, 93, 76, 0.9),
}


def defringe(im):
    """가장자리 5 픽셀 안의 희끄무레한 점(잎 사이로 보이던 흰 배경)을 투명하게 한다. 안쪽(흰 자작나무 줄기 등)은 건드리지 않는다."""
    import scipy.ndimage as nd
    a = np.array(im.convert("RGBA")); rgb = a[..., :3].astype(int); al = a[..., 3] > 24
    ring = al & ~nd.binary_erosion(al, iterations=5)
    mn, mx = rgb.min(axis=2), rgb.max(axis=2)
    bad = ring & (mn >= 218) & (mx - mn <= 26)
    bad = nd.binary_dilation(bad, iterations=1) & ring & (mn >= 200)
    al2 = al & ~bad
    lab, n = nd.label(al2)
    if n > 1:
        sizes = nd.sum(al2, lab, range(1, n + 1)); al2 = lab == (1 + int(np.argmax(sizes)))
    alpha = np.clip(nd.gaussian_filter(nd.binary_erosion(al2, iterations=1).astype(float), 0.7) * 1.25, 0, 1)
    idx = nd.distance_transform_edt(~al2, return_distances=False, return_indices=True)
    out_rgb = np.where(al2[..., None], rgb, rgb[idx[0], idx[1]])
    # 안쪽에 남은 작은 흰 점(흰 배경이 잎 사이에 갇힌 것)은 가까운 잎/줄기 색으로 메운다
    spot = al2 & (out_rgb.min(axis=2) >= 226) & (out_rgb.max(axis=2) - out_rgb.min(axis=2) <= 18)
    sl, sn = nd.label(nd.binary_dilation(spot, iterations=1))
    if sn:
        sz = nd.sum(spot, sl, range(1, sn + 1)); small = np.isin(sl, [i + 1 for i, v in enumerate(sz) if v <= 160]) & nd.binary_dilation(spot, iterations=1)
        ok = al2 & ~small; j = nd.distance_transform_edt(~ok, return_distances=False, return_indices=True)
        out_rgb = np.where(small[..., None], out_rgb[j[0], j[1]], out_rgb)
    out = Image.fromarray(np.uint8(out_rgb), "RGB").convert("RGBA"); out.putalpha(Image.fromarray(np.uint8(alpha * 255)))
    return out.crop(out.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox())


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if not args: print(__doc__); return 1
    maps = args[0]
    ground = Image.open(os.path.join(HERE, "summer_ground_source.png")); trees = Image.open(os.path.join(HERE, "summer_trees_source.png"))
    tiles = sp.make_tiles(ground)
    sprites = {n: defringe(sp.cut(trees, (x, y, w, h), s)) for n, (x, y, w, h, s) in SPRITES.items()}
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (1700, 900), (40, 70, 40, 255)); px = py = 4; rh = 0
        for n, im in list(sprites.items()) + list(tiles.items()):
            if px + im.width > 1690: px = 4; py += rh + 4; rh = 0
            prev.alpha_composite(im, (px, py)); px += im.width + 6; rh = max(rh, im.height)
        prev.convert("RGB").save(os.path.join(maps, "summer_preview.png")); print("preview", prev.size)
        return 0
    allnew = dict(sprites); allnew.update(tiles)
    print("atlas", append_to_atlas(allnew, maps), "added", len(allnew))
    cols = {n: "0x%02x%02x%02x" % tuple(int(v) for v in np.asarray(im.convert("RGB")).reshape(-1, 3).mean(axis=0)) for n, im in tiles.items()}
    print("colors", cols)
    return 0


if __name__ == "__main__":
    sys.exit(main())
