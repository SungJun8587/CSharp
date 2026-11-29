#!/usr/bin/env python3
# AddKoreanNatureArt.py : 나무/바위/풀 스프라이트 시트(배경이 밝은 회색 한 가지인 한 장짜리 그림)에서 개별 스프라이트를 잘라 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddKoreanNatureArt.py <시트.jpg> <Maps 폴더>      (필요: numpy, pillow, scipy)
# 존 2 맵이 쓰는 이름: 소나무 pine_k1..k8, 단풍나무 tree_k1..k8, 덤불/풀 bush_k1..k5, 바위 rock_k1..k5 (이름 앞부분이 그리기 코드의 바람 흔들림 규칙과 같다).
# 시트의 그림은 칸 번호(위에서 아래, 왼쪽에서 오른쪽)가 아니라 좌표(x, y, 너비, 높이)로 고른다: 시트가 바뀌면 SHEET_PARTS 의 좌표만 고친다.
# 배경(가장자리에서 이어진 배경색)과 시트에 구워진 바닥 그림자는 지운다(그림자는 지도 그리기 코드가 따로 드리운다). 나무는 잎 사이로 비치는 배경도 지운다.
# 기존 그림은 그대로 두고 빈 곳에만 그린다(다른 스크립트가 덧붙인 그림도 그대로). 다시 실행하면 이전에 덧붙인 같은 이름의 그림은 지우고 다시 그린다. 1 월드 단위 = 24 픽셀.
import json, os, sys
import numpy as np
import scipy.ndimage as nd
from PIL import Image

BG = np.array([219, 219, 209], float)          # 시트 배경색(시트마다 다르면 cut 의 bg 인자로 준다)
PPU = 24
# 이름 -> (x, y, w, h, 종류, 배율).  종류: tree(잎 사이 배경도 지움) / rock / bush
SHEET_PARTS = {
    # 소나무(굽은 소나무 형태)
    "pine_k1": (666, 30, 183, 188, "tree", 1.15), "pine_k2": (858, 34, 175, 183, "tree", 1.15), "pine_k3": (1050, 72, 94, 141, "tree", 1.2),
    "pine_k4": (664, 228, 180, 163, "tree", 1.15), "pine_k5": (858, 230, 149, 163, "tree", 1.2), "pine_k6": (1021, 241, 124, 145, "tree", 1.2),
    "pine_k7": (1163, 230, 150, 163, "tree", 1.15),
    # 단풍나무(붉은 것, 주황색 것)
    "tree_k1": (1153, 45, 167, 175, "tree", 1.25),
    "tree_k2": (34, 349, 198, 202, "tree", 1.15), "tree_k3": (237, 362, 166, 190, "tree", 1.2), "tree_k4": (409, 359, 199, 192, "tree", 1.15),
    "tree_k5": (50, 550, 165, 189, "tree", 1.2), "tree_k6": (229, 575, 107, 151, "tree", 1.25), "tree_k7": (347, 556, 143, 172, "tree", 1.2),
    "tree_k8": (504, 594, 83, 130, "tree", 1.25),
    # 덤불과 풀
    "bush_k1": (692, 418, 87, 74, "bush", 1.2), "bush_k2": (797, 419, 95, 79, "bush", 1.2), "bush_k3": (907, 424, 105, 80, "bush", 1.0),
    "bush_k4": (691, 491, 135, 89, "bush", 1.0), "bush_k5": (840, 505, 91, 69, "bush", 1.2),
    # 바위
    "rock_k1": (1062, 443, 102, 88, "rock", 1.0), "rock_k2": (1184, 409, 143, 127, "rock", 0.95), "rock_k3": (709, 642, 126, 77, "rock", 1.0),
    "rock_k4": (869, 583, 206, 147, "rock", 0.9), "rock_k5": (1092, 539, 251, 196, "rock", 0.85),
}
NEW = list(SHEET_PARTS)


def cut(sheet, rect, kind, scale, bg=None):
    """종류: tree(잎 사이 배경도 지움) / stall(기둥 사이로 비치는 배경도 지움) / bush / rock / prop."""
    BGc = BG if bg is None else np.array(bg, float)
    x, y, w, h = rect
    pad = 8
    X0, Y0 = max(0, x - pad), max(0, y - pad)
    crop = sheet.crop((X0, Y0, min(sheet.width, x + w + pad), min(sheet.height, y + h))).convert("RGB")   # 아래는 여백 없이 자른다(아래에 붙어 있는 다른 그림이 들어오지 않게)
    a = np.array(crop).astype(float)
    dist = np.abs(a - BGc).max(axis=2)
    bgish = dist < 22
    lab, _ = nd.label(bgish)
    border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    outside = np.isin(lab, list(border))
    if kind == "tree":                                                      # 잎 사이로 비치는 배경(밝고 색이 없는 점)과 그 가장자리 한 겹을 지운다
        m = a.mean(axis=2); c = a.max(axis=2) - a.min(axis=2)
        light = (m > 165) & (c < 36)
        outside |= light | (nd.binary_dilation(light, iterations=1) & (m > 135) & (c < 46))
    if kind == "stall":                                                     # 기둥/차양 사이로 비치는 배경: 배경색에 가까운 닫힌 덩어리 중 어느 정도 큰 것만 지운다
        gl, gn = nd.label((dist < 16) & ~outside)
        for gi in range(1, gn + 1):
            if (gl == gi).sum() >= 40: outside |= gl == gi
    fg = ~outside
    lab2, n2 = nd.label(nd.binary_opening(fg, iterations=1))
    if n2 > 1:
        sizes = nd.sum(fg, lab2, range(1, n2 + 1)); fg = lab2 == (1 + int(np.argmax(sizes)))
    else:
        fg = lab2 > 0
    fg = nd.binary_fill_holes(fg) if kind in ("rock", "bush", "prop") else fg

    # 구워진 바닥 그림자: 배경에 바로 닿은(윤곽선이 없는) 납작한 회색 덩어리
    bright = a.mean(axis=2)
    chroma = a.max(axis=2) - a.min(axis=2)
    gray = nd.gaussian_filter(bright, 1.0)
    grad = np.hypot(nd.sobel(gray, 0), nd.sobel(gray, 1))
    cand = fg & (bright > 105) & (chroma < 48) & (grad < 26)
    near_out = nd.binary_dilation(outside, iterations=5) & fg              # 그림자 가장자리는 배경과 섞여 기울기가 커서 몇 픽셀 안쪽까지 본다
    seed = near_out & cand
    labc, nc = nd.label(cand)
    shadow = np.zeros_like(fg)
    H = fg.shape[0]
    ys, xs = np.nonzero(fg)
    top, bot = ys.min(), ys.max()
    for i in set(np.unique(labc[seed])) - {0}:
        comp = labc == i
        cy = np.nonzero(comp)[0].mean()
        if cy > top + (bot - top) * 0.55 and comp.sum() > 60:               # 아래쪽에 있고 어느 정도 큰 덩어리만
            shadow |= comp
    shadow = nd.binary_dilation(shadow, iterations=4) & fg & (bright > 95) & (chroma < 56)
    if kind in ("tree", "bush", "stall"):                                   # 밑동 둘레에 남은 회색 조각(줄기, 풀, 천막은 색이 있다)
        low = np.zeros_like(fg); low[int(top + (bot - top) * 0.72):] = True
        shadow |= fg & low & (chroma < 30) & (bright > 95) & (bright < 190) & (grad < 40)
        if kind == "bush":                                                  # 풀 무더기는 발치의 회색 치마가 넓다
            low2 = np.zeros_like(fg); low2[int(top + (bot - top) * 0.5):] = True
            shadow |= fg & low2 & (chroma < 36) & (bright > 90) & (bright < 205)
    fg2 = fg & ~shadow
    lab3, n3 = nd.label(nd.binary_opening(fg2, iterations=1))
    if n3 > 1:
        sizes = nd.sum(fg2, lab3, range(1, n3 + 1)); fg2 = lab3 == (1 + int(np.argmax(sizes)))
    else:
        fg2 = lab3 > 0

    core = nd.binary_erosion(fg2, iterations=1)                             # 가장자리 한 겹은 배경색이 섞여 있어 버린다
    alpha = np.clip(nd.gaussian_filter(core.astype(float), 0.7) * 1.25, 0, 1)
    idx = nd.distance_transform_edt(~core, return_distances=False, return_indices=True)
    rgb = np.where(core[..., None], a, a[idx[0], idx[1]])                   # 바깥 색은 가장 가까운 안쪽 색으로(배경 번짐 제거)
    out = Image.fromarray(np.uint8(np.clip(rgb, 0, 255)), "RGB").convert("RGBA")
    out.putalpha(Image.fromarray(np.uint8(alpha * 255)))
    bbox = out.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    out = out.crop(bbox)
    if scale != 1.0:
        out = out.resize((max(1, int(out.width * scale)), max(1, int(out.height * scale))), Image.LANCZOS)
    return out


def append_to_atlas(sprites, maps):
    """sprites({이름: RGBA 그림})를 Atlas 의 빈 곳에 덧붙인다. 같은 이름이 이미 있으면 그 칸을 비우고 다시 놓는다(다른 그림은 그대로).
    빈 곳 찾기: 높은 것부터, 위에서 아래/왼쪽에서 오른쪽으로 훑어 처음으로 다른 그림과 겹치지 않는 자리(사이 2 픽셀)에 놓는다. 같은 입력이면 같은 자리다."""
    jp, pp = os.path.join(maps, "Atlas.json"), os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8-sig")); rects = meta["Sprites"]
    atlas = Image.open(pp).convert("RGBA")
    arr = np.array(atlas)
    for n in sprites:                                                         # 이전에 덧붙인 것은 지운다(칸을 비운다)
        r = rects.pop(n, None)
        if r: arr[r["Y"]:r["Y"] + r["H"], r["X"]:r["X"] + r["W"]] = 0
    W = atlas.width
    H = max(atlas.height, 64)
    gap = 2
    def occupancy(h):
        occ = np.zeros((h, W), np.uint8)
        for r in rects.values(): occ[max(0, r["Y"] - gap):min(h, r["Y"] + r["H"] + gap), max(0, r["X"] - gap):min(W, r["X"] + r["W"] + gap)] = 1
        return occ
    placed = []
    for name, im in sorted(sprites.items(), key=lambda kv: (-kv[1].size[1], kv[0])):
        iw, ih = im.size
        while True:
            occ = occupancy(H)
            sat = np.pad(occ.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
            found = None
            for y in range(0, H - ih + 1, 2):
                for x in range(0, W - iw + 1, 2):
                    if sat[y + ih, x + iw] - sat[y, x + iw] - sat[y + ih, x] + sat[y, x] == 0: found = (x, y); break
                if found: break
            if found: break
            H *= 2                                                            # 자리가 없으면 아래로 늘린다
        x, y = found
        rects[name] = {"X": x, "Y": y, "W": iw, "H": ih}
        placed.append((name, im, x, y))
    bottom = max(r["Y"] + r["H"] for r in rects.values()) + 2
    H = 1
    while H < bottom: H *= 2
    canvas = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    canvas.alpha_composite(Image.fromarray(arr[:H]) if arr.shape[0] >= H else Image.fromarray(np.pad(arr, ((0, H - arr.shape[0]), (0, 0), (0, 0)))), (0, 0))
    for name, im, px, py in placed: canvas.alpha_composite(im, (px, py))
    canvas.save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    return canvas.size


def main():
    if len(sys.argv) < 3: print(__doc__); return 1
    sheet = Image.open(sys.argv[1]); maps = sys.argv[2]
    sprites = {n: cut(sheet, (x, y, w, h), k, s) for n, (x, y, w, h, k, s) in SHEET_PARTS.items()}
    if len(sys.argv) > 3 and sys.argv[3] == "--preview":
        prev = Image.new("RGBA", (1600, 1400), (58, 96, 52, 255)); px = py = 4; rh = 0
        for n, im in sprites.items():
            if px + im.width > 1590: px = 4; py += rh + 4; rh = 0
            prev.alpha_composite(im, (px, py)); px += im.width + 4; rh = max(rh, im.height)
        prev.convert("RGB").save(os.path.join(maps, "korean_preview.png")); print("preview", prev.size)
        return 0
    print("atlas", append_to_atlas(sprites, maps), "sprites", len(sprites))
    return 0


if __name__ == "__main__":
    sys.exit(main())
