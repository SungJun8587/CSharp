# -*- coding: utf-8 -*-
"""
AddSummerFlowers.py : Atlas 에 여름 들꽃 그림 flowers_c(노랑), flowers_d(연보라)를 덧붙인다(flowers_b 분홍 꽃의 꽃 색만 돌린 것).
  사용: python AddSummerFlowers.py GameData/Maps   (이미 있으면 지우고 다시 넣는다. 아틀라스 아래에 줄을 늘려 붙인다)
"""
import colorsys, json, os, sys
import numpy as np
from PIL import Image

NEW = ("flowers_c", "flowers_d")


def recolor(img, hue_deg, sat_mul=1.0, val_mul=1.0):
    a = np.array(img.convert("RGBA")).astype(float) / 255.0
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    mx, mn = np.maximum(np.maximum(r, g), b), np.minimum(np.minimum(r, g), b)
    sat = mx - mn
    pink = (sat > 0.22) & (r >= g) & (r >= b * 0.9)            # 분홍/빨강 꽃잎(초록 잎과 줄기는 g 가 가장 커서 빠진다)
    out = a.copy()
    h, w = r.shape
    for y in range(h):
        for x in range(w):
            if not pink[y, x] or a[y, x, 3] < 0.05: continue
            _, s, v = colorsys.rgb_to_hsv(r[y, x], g[y, x], b[y, x])
            nr, ng, nb = colorsys.hsv_to_rgb(hue_deg / 360.0, min(1.0, s * sat_mul), min(1.0, v * val_mul))
            out[y, x, :3] = (nr, ng, nb)
    return Image.fromarray(np.uint8(np.clip(out, 0, 1) * 255), "RGBA")


def main():
    maps = sys.argv[1]
    jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8-sig")); sprites = meta["Sprites"]
    for n in NEW: sprites.pop(n, None)
    base_h = max(r["Y"] + r["H"] for r in sprites.values()) + 2
    atlas = Image.open(pp).convert("RGBA")
    if atlas.size[1] < base_h + 60:
        big = Image.new("RGBA", (atlas.size[0], base_h + 60), (0, 0, 0, 0)); big.alpha_composite(atlas.crop((0, 0, atlas.size[0], min(atlas.size[1], base_h))), (0, 0)); atlas = big
    else:
        atlas.paste((0, 0, 0, 0), (0, base_h, atlas.size[0], atlas.size[1]))
    b = sprites["flowers_b"]; src = atlas.crop((b["X"], b["Y"], b["X"] + b["W"], b["Y"] + b["H"]))
    new = {"flowers_c": recolor(src, 46, 2.2, 1.05), "flowers_d": recolor(src, 262, 1.3, 0.95)}
    x = 2
    for n, im in new.items():
        atlas.alpha_composite(im, (x, base_h)); sprites[n] = {"X": x, "Y": base_h, "W": im.size[0], "H": im.size[1]}; x += im.size[0] + 2
    atlas.save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    print("atlas", atlas.size, "sprites", len(sprites))


main()
