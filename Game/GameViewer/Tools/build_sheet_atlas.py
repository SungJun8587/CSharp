#!/usr/bin/env python3
"""build_sheet_atlas.py : 에셋 시트(atlas_source/art_sheet.png)와 남길 소품(atlas_source/props_kept.png)에서 맵 아틀라스를 만든다.
  python Tools/build_sheet_atlas.py [출력 폴더]      (기본: GameData/Maps -> Atlas.png, Atlas.json)
- 어디를 어떤 이름으로 자를지는 sheet_atlas_manifest.py. 바닥(타일)은 가운데와 반쯤 굴린 복사본을 창 함수로 섞어 이어 붙여도 티 나지 않는 128x128 로 만든다.
- 나머지는 투명 배경 스프라이트로, 예전 그림과 비슷한 월드 크기가 되도록 종류별 배율(SCALE)로 키운다(미리 곱한 알파로 줄이고 키워 테두리가 번지지 않게).
- 맵이 부르는 옛 이름(tree_s1 등)은 그대로 두고 그림만 바뀐다. 같은 그림에 이름이 여러 개면 Atlas.json 에서 같은 칸을 가리킨다.
필요: numpy, pillow, scipy."""
import json, os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sheet_atlas_manifest as M

SRC = os.path.join(HERE, "atlas_source")
ATLAS_W, GAP, TILE = 1024, 2, 128


def cut(arr, box):
    """상자 안에서 가장 큰 덩어리(와 그 안에 든 떨어진 조각)만 남기고, 옆 그림에서 넘어온 조각은 지운다."""
    x0, y0, x1, y1 = box
    c = arr[y0:y1, x0:x1].copy()
    al = c[..., 3]
    seed = nd.binary_opening(al > 60, iterations=2)                    # 가는 다리로 이어진 이웃 조각을 떼어 낸다
    lab, n = nd.label(seed, structure=np.ones((3, 3)))
    ar = nd.sum(seed, lab, range(1, n + 1))
    big = int(np.argmax(ar)) + 1
    ys, xs = np.where(lab == big); bx0, bx1, by0, by1 = xs.min(), xs.max(), ys.min(), ys.max()
    keep = [big]
    for i in range(1, n + 1):
        if i == big or ar[i - 1] < ar[big - 1] * 0.12: continue
        cy, cx = nd.center_of_mass(lab == i)
        if bx0 <= cx <= bx1 and by0 <= cy <= by1: keep.append(i)
    km = nd.binary_dilation(np.isin(lab, keep), iterations=5) & (al > 8)
    c[~km] = 0
    ys, xs = np.where(c[..., 3] > 8)
    return c[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def resize(c, f):
    h, w = c.shape[:2]; nw, nh = max(1, round(w * f)), max(1, round(h * f))
    p = c.astype(np.float64); p[..., :3] *= p[..., 3:4] / 255.0
    ch = [np.array(Image.fromarray(np.uint8(np.clip(p[..., k], 0, 255)), "L").resize((nw, nh), Image.LANCZOS)).astype(float) for k in range(4)]
    r = np.stack(ch, -1); a = r[..., 3:4]
    rgb = np.where(a > 0, r[..., :3] / np.maximum(a, 1) * 255, 0)
    out = Image.fromarray(np.uint8(np.clip(np.concatenate([rgb, a], -1), 0, 255)), "RGBA")
    if f > 1.05: out = out.filter(ImageFilter.UnsharpMask(radius=1.2, percent=45, threshold=2))   # 키울 때 흐려진 윤곽을 조금 살린다
    return out


def trim_border(t):
    """그림 가장자리의 어두운/밝은 테두리 줄을 깎아 낸다(줄마다 평균 밝기가 가운데 값에서 크게 벗어나면 테두리로 본다)."""
    t = t.astype(float)
    def lines(m):
        med = np.median(m); lo, hi = 3, 0
        while lo < len(m) // 4 and abs(m[lo] - med) > 0.07 * med: lo += 1
        while hi < len(m) // 4 and abs(m[-1 - hi] - med) > 0.07 * med: hi += 1
        return lo + 1, max(hi, 3) + 1
    r0, r1 = lines(t.mean(axis=(1, 2))); c0, c1 = lines(t.mean(axis=(0, 2)))
    return t[r0:t.shape[0] - r1, c0:t.shape[1] - c1]


def seamless(c):
    """정사각 바닥 그림 -> 128x128, 반쯤 굴린 복사본과 섞어 서로 이어 붙여도 이음매가 없게 한다."""
    im = Image.fromarray(np.uint8(c[..., :3])).resize((TILE, TILE), Image.LANCZOS)
    t = np.array(im).astype(float); r = np.roll(np.roll(t, TILE // 2, 0), TILE // 2, 1)
    u = (np.arange(TILE) + 0.5) / TILE; w1 = np.clip(1 - np.abs(2 * u - 1) * 1.15 + 0.15, 0, 1)   # 가운데 1, 가장자리 0 (가운데는 넓게 원본 유지)
    w = np.outer(w1, w1)[..., None]; out = t * w + r * (1 - w)
    return Image.fromarray(np.uint8(np.clip(out, 0, 255))).convert("RGBA")


def main():
    out_dir = sys.argv[1] if len(sys.argv) > 1 else os.path.normpath(os.path.join(HERE, "..", "..", "GameData", "Maps"))
    sheet = np.array(Image.open(os.path.join(SRC, "art_sheet.png")).convert("RGBA"))
    art = {}                                                           # 그림 이름 -> (이미지, 종류)
    tiles = {}
    for n, (x0, y0, x1, y1) in M.TILES.items():
        tiles[n] = seamless(trim_border(sheet[y0:y1, x0:x1, :3]))
    bt, bb = M.BRIDGE_TOP, M.BRIDGE_BOTTOM
    plank = np.concatenate([sheet[bt[1]:bt[3], bt[0]:bt[2]], sheet[bb[1]:bb[3], bb[0]:bb[2]]], 0)
    tiles["bridge"] = Image.fromarray(np.uint8(plank[..., :3])).resize((TILE, TILE), Image.LANCZOS).convert("RGBA")
    sprites = {}                                                       # 이름 -> 이미지
    for name, tn in M.TILE_NAMES.items(): sprites[name] = tiles[tn]
    sprites["tile_k_bridge"] = tiles["bridge"]
    cache = {}
    for name, (a, kind) in M.SPRITE_NAMES.items():
        if (a, kind) not in cache: cache[(a, kind)] = resize(cut(sheet, M.BOX[a]), M.SCALE[kind])
        sprites[name] = cache[(a, kind)]
    kept = Image.open(os.path.join(SRC, "props_kept.png")).convert("RGBA")
    kj = json.load(open(os.path.join(SRC, "props_kept.json"), encoding="utf-8"))["Sprites"]
    for n in M.KEPT:
        r = kj[n]; sprites[n] = kept.crop((r["X"], r["Y"], r["X"] + r["W"], r["Y"] + r["H"]))
    uniq = {}                                                          # 같은 이미지 객체는 한 칸만 쓴다
    for name, im in sprites.items(): uniq.setdefault(id(im), im)
    order = sorted(uniq.values(), key=lambda im: (-im.height, -im.width))
    pos = {}; x = y = rowh = 0
    for im in order:
        if x + im.width > ATLAS_W: x = 0; y += rowh + GAP; rowh = 0
        pos[id(im)] = (x, y); x += im.width + GAP; rowh = max(rowh, im.height)
    H = y + rowh
    canvas = Image.new("RGBA", (ATLAS_W, H), (0, 0, 0, 0))
    for im in order: canvas.paste(im, pos[id(im)])
    os.makedirs(out_dir, exist_ok=True)
    canvas.save(os.path.join(out_dir, "Atlas.png"), optimize=True)
    meta = {n: {"X": pos[id(im)][0], "Y": pos[id(im)][1], "W": im.width, "H": im.height} for n, im in sorted(sprites.items())}
    with open(os.path.join(out_dir, "Atlas.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"Image": "Atlas.png", "Sprites": meta}, f, indent=2, ensure_ascii=False); f.write("\n")
    print("atlas %dx%d, %d names, %d images" % (ATLAS_W, H, len(meta), len(order)))
    for n, im in tiles.items(): pass
    avg = {}
    for name, tn in list(M.TILE_NAMES.items()) + [("tile_k_bridge", "bridge")]:
        a = np.array(tiles[tn])[..., :3].reshape(-1, 3).mean(0); avg[name] = "0x%02x%02x%02x" % tuple(int(v) for v in a)
    print("tile average colors:", avg)


if __name__ == "__main__":
    main()
