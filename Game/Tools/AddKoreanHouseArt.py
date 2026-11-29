#!/usr/bin/env python3
# AddKoreanHouseArt.py : 정면에 가까운 시점으로 그린 목조 기와집 그림 두 장(붉은 지붕, 푸른 지붕; 배경이 밝은 한 가지 색)에서 집을 잘라 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddKoreanHouseArt.py <붉은집.png> <푸른집.png> <갈색집.png> <푸른집2.png> <녹색집.png> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: house_k1(붉은 지붕), house_k2(푸른 지붕), house_k3(갈색 지붕, 굴뚝이 오른쪽), house_k4(푸른 지붕, 굴뚝이 오른쪽), house_k5(이끼 낀 녹색 지붕, 굴뚝이 왼쪽). 배경을 지우고 1 월드 단위 = 24 픽셀(가로 약 13.5 단위)이 되게 줄여 놓는다. 그림이 바뀌면 PARTS 의 좌표/배율만 고친다.
import os, sys
import numpy as np
from PIL import Image
from AddKoreanNatureArt import cut, append_to_atlas

SHADOW_PAD = 26          # 그림 아래에 더하는 그림자 여백(픽셀). 템플릿의 PivotY(발 밑 비율)가 이 높이에 맞춰져 있다
SHADOW_ALPHA = 0.62


def ground_shadow(im):
    """집이 땅에 앉아 보이도록 그림 아래에 (1) 넓고 옅은 바닥 그림자, (2) 밑면에 딱 붙는 짙은 접지 그림자, 앞쪽에 (3) 밑면을 가리는 풀잎 띠를 구워 넣는다.
    아래쪽 40 픽셀의 윤곽을 아래/오른쪽으로 밀어 퍼뜨리고 흐려서 깐다. 이미 더한 그림이면 그대로 돌려준다."""
    from scipy.ndimage import gaussian_filter, maximum_filter
    from PIL import ImageDraw
    import random
    if im.height > 272: return im
    im = im.copy()
    arr0 = np.array(im)
    for k in range(7):                                                   # 몸체 밑 7 줄을 깎아 땅에 묻는다(맨 아래 줄일수록 많이)
        arr0[im.height - 1 - k, :, 3] = (arr0[im.height - 1 - k, :, 3] * (k / 7.0)).astype(np.uint8)
    im = Image.fromarray(arr0, "RGBA")
    a = np.array(im)[:, :, 3].astype(np.float32) / 255.0
    h, w = a.shape
    H = h + SHADOW_PAD
    wide = np.zeros((H, w), np.float32); wide[:h][h - 40:] = a[h - 40:]
    wide = np.roll(np.roll(wide, 3, axis=0), 14, axis=1)               # 빛이 왼쪽 위에서 오므로 아래/오른쪽으로
    wide = gaussian_filter(maximum_filter(wide, size=(9, 15)), (6.0, 9.0))
    wide = np.clip(wide * 1.6, 0, 1) * SHADOW_ALPHA
    tight = np.zeros((H, w), np.float32); tight[:h][h - 16:] = a[h - 16:]
    tight = np.roll(tight, 2, axis=0)                                   # 밑면에 붙는 짙은 그림자
    tight = gaussian_filter(maximum_filter(tight, size=(5, 9)), (2.5, 4.0))
    tight = np.clip(tight * 1.8, 0, 1) * 0.78
    sh = 1.0 - (1.0 - wide) * (1.0 - tight)
    out = np.zeros((H, w, 4), np.uint8)
    out[:, :, 3] = (sh * 255).astype(np.uint8)
    canvas = Image.fromarray(out, "RGBA")
    # 흙 둔덕: 밑면 바로 아래/양옆으로 번진 어두운 흙색 띠(집이 흙 위에 놓인 느낌). 집 뒤에 깔린다
    dirt = np.zeros((H, w), np.float32); dirt[:h][h - 8:] = a[h - 8:]
    dirt = np.roll(dirt, 1, axis=0)
    dirt = gaussian_filter(maximum_filter(dirt, size=(5, 13)), (1.6, 3.0))
    dirt = np.clip(dirt * 2.2, 0, 1) * 0.9
    dl = np.zeros((H, w, 4), np.uint8); dl[:, :, 0] = 62; dl[:, :, 1] = 48; dl[:, :, 2] = 30; dl[:, :, 3] = (dirt * 255).astype(np.uint8)
    canvas.alpha_composite(Image.fromarray(dl, "RGBA"))
    # 밑단 어둡히기(주변광 차단): 건물의 아래 18 픽셀을 위에서 아래로 점점 어둡게
    arr = np.array(im).astype(np.float32)
    for k in range(18):
        t = (k + 1) / 18.0
        arr[h - 18 + k, :, :3] *= 1.0 - 0.5 * t * t
    im = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA")
    canvas.alpha_composite(im, (0, 0))
    # 풀잎 띠: 열마다 가장 아래 불투명한 줄에서 풀잎을 솟게 한다(2배로 그려 줄여 부드럽게)
    rnd = random.Random(7)
    S = 3
    layer = Image.new("RGBA", (w * S, H * S), (0, 0, 0, 0)); dr = ImageDraw.Draw(layer)
    greens = [(48, 78, 32), (64, 98, 40), (86, 120, 50), (108, 138, 62)]
    x = 2.0; prev = None
    while x < w - 2:
        ys = np.where(a[:, int(x)] > 0.5)[0]
        if len(ys):
            yb = ys.max()
            if prev is None or abs(yb - prev) <= 5:                    # 옆면의 세로 모서리에는 풀을 세우지 않는다
                bh = rnd.uniform(6.0, 13.0); bw = rnd.uniform(1.3, 2.6); lean = rnd.uniform(-3.0, 3.0)
                by = yb + rnd.uniform(-1.0, 3.0)
                c = rnd.choice(greens)
                dr.polygon([((x - bw) * S, (by + 1) * S), ((x + bw) * S, (by + 1) * S), ((x + lean) * S, (by - bh) * S)], fill=c + (240,))
            prev = yb
        x += rnd.uniform(1.2, 2.6)
    layer = layer.resize((w, H), Image.LANCZOS)
    canvas.alpha_composite(layer)
    return canvas


def shadow_existing(maps):
    """이미 Atlas 에 들어 있는 house_k* 그림에 바닥 그림자를 입힌다(PARTS 원본 그림이 없어도 된다)."""
    import json
    meta = json.load(open(os.path.join(maps, "Atlas.json"), encoding="utf-8-sig")); atlas = Image.open(os.path.join(maps, "Atlas.png")).convert("RGBA")
    sprites = {}
    for n, _ in PARTS:
        r = meta["Sprites"].get(n)
        if r: sprites[n] = ground_shadow(atlas.crop((r["X"], r["Y"], r["X"] + r["W"], r["Y"] + r["H"])))
    print("atlas", append_to_atlas(sprites, maps), "sprites", {n: im.size for n, im in sprites.items()})


PARTS = tuple((n, (60, 40, 1080, 800, "prop", 0.34)) for n in ("house_k1", "house_k2", "house_k3", "house_k4", "house_k5"))


def main():
    if len(sys.argv) == 3 and sys.argv[1] == "--shadow-only": shadow_existing(sys.argv[2]); return 0
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < len(PARTS) + 1: print(__doc__); return 1
    sprites = {}
    for (name, (x, y, w, h, kind, scale)), path in zip(PARTS, args[:len(PARTS)]):
        sheet = Image.open(path)
        bg = np.median(np.array(sheet.convert("RGB").crop((0, 0, 30, 30))).reshape(-1, 3), axis=0)
        sprites[name] = ground_shadow(cut(sheet, (x, y, w, h), kind, scale, bg))
    if "--preview" in sys.argv:
        prev = Image.new("RGBA", (sum(im.width * 2 + 8 for im in sprites.values()), max(im.height for im in sprites.values()) * 2 + 8), (86, 128, 70, 255)); px = 4
        for im in sprites.values(): prev.alpha_composite(im.resize((im.width * 2, im.height * 2), Image.LANCZOS), (px, 4)); px += im.width * 2 + 8
        prev.convert("RGB").save(os.path.join(args[len(PARTS)], "house_preview.png")); print("preview", {n: im.size for n, im in sprites.items()})
        return 0
    print("atlas", append_to_atlas(sprites, args[len(PARTS)]), "sprites", len(sprites))
    return 0


if __name__ == "__main__":
    sys.exit(main())
