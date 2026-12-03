# -*- coding: utf-8 -*-
"""
BakeBuildingGround.py : 건물(house_*, shop_*, training_*) 그림이 땅에 떠 보이지 않게 밑동을 Atlas 에 구워 넣는다.
  1) 밑변 위쪽 14픽셀을 어둡게(접지 어둠)  2) 밑변 아래 여백에 짧고 옅은 그림자  3) 밑변을 따라 짧은 풀 뭉치를 겹쳐 딱딱한 경계를 가린다.
  원본은 Tools/atlas_source/building_originals/ 에 처음 한 번 저장하고 항상 거기서 구우므로 여러 번 돌려도 겹쳐 어두워지지 않는다.
  사용: python BakeBuildingGround.py GameData/Maps
"""
import json, math, os, random, sys
import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ORIG = os.path.join(HERE, "atlas_source", "building_originals")
SS = 3
GREENS = [(52, 88, 26), (72, 110, 32), (98, 134, 40), (128, 158, 52)]


def is_building(n): return n.startswith(("house_", "shop_", "training_"))


def bottom_profile(al, thr=128):
    h, w = al.shape
    prof = np.full(w, -1)
    for x in range(w):
        ys = np.where(al[:, x] > thr)[0]
        if len(ys): prof[x] = ys.max()
    return prof


def bake(src, name):
    a = np.array(src).astype(float); h, w = a.shape[:2]
    prof = bottom_profile(a[..., 3])
    ao_h = max(10, int(w * 0.04))
    out = a.copy()
    for x in range(w):
        yb = prof[x]
        if yb < 0: continue
        for y in range(max(0, yb - ao_h), yb + 1):
            t = (y - (yb - ao_h)) / float(ao_h)
            out[y, x, :3] *= 1.0 - 0.36 * (t ** 1.4)
        for y in range(yb + 1, min(h, yb + 1 + max(4, ao_h // 2))):                 # 밑변 아래 여백의 옅은 그림자
            t = (y - yb) / float(max(4, ao_h // 2))
            na = 120 * (1 - t) ** 1.5
            if out[y, x, 3] < na: out[y, x] = [10, 12, 6, na]
    img = Image.fromarray(np.uint8(np.clip(out, 0, 255)), "RGBA")
    rnd = random.Random(hash(name) & 0xffff)
    g = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0)); d = ImageDraw.Draw(g)
    sc = w / 335.0
    x = 2
    while x < w - 2:
        yb = prof[min(w - 1, x)]
        if yb < 0: x += 3; continue
        mid = abs(x / float(w) - 0.5) < 0.17                                       # 문 앞은 성기게
        if rnd.random() < (0.35 if mid else 0.8):
            for _ in range(rnd.randint(3, 5)):
                bx = x + rnd.uniform(-3, 3) * sc; by = min(h - 1, yb + rnd.uniform(0, 2.5))
                ln = rnd.uniform(5, 11) * sc; ang = math.radians(rnd.uniform(-28, 28))
                tx, ty = bx + math.sin(ang) * ln, by - math.cos(ang) * ln
                col = rnd.choice(GREENS) + (255,)
                d.polygon([((bx - 1.1 * sc) * SS, by * SS), ((bx + 1.1 * sc) * SS, by * SS), (tx * SS, ty * SS)], fill=col)
        x += rnd.randint(3, 6)
    g = g.resize((w, h), Image.LANCZOS)
    img.alpha_composite(g)
    return img


def main():
    maps = sys.argv[1]
    jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    sprites = json.load(open(jp, encoding="utf-8-sig"))["Sprites"]
    atlas = Image.open(pp).convert("RGBA"); os.makedirs(ORIG, exist_ok=True); n = 0
    for name, s in sprites.items():
        if not is_building(name): continue
        box = (s["X"], s["Y"], s["X"] + s["W"], s["Y"] + s["H"]); op = os.path.join(ORIG, name + ".png")
        if not os.path.exists(op): atlas.crop(box).save(op)
        src = Image.open(op).convert("RGBA")
        atlas.paste((0, 0, 0, 0), box); atlas.alpha_composite(bake(src, name), (s["X"], s["Y"])); n += 1
    atlas.save(pp); print("baked", n, "buildings")


main()
