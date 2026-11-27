#!/usr/bin/env python3
# AddBambooArt.py : Sketchfab "Bamboo"(glTF) 모델을 존 1 지도용 그림 3장(bamboo_a/b/c)으로 구워 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddBambooArt.py <glTF 폴더(scene.gltf, scene.bin, textures)> <Maps 폴더>      (필요: numpy, pillow)
#   "Bamboo" by 1-3D.com (https://sketchfab.com/1-3D.com), CC-BY-SA-4.0. 이 그림은 그 모델의 변형이므로 같은 CC-BY-SA-4.0 이다(GameData\Maps\BAMBOO_CREDITS.txt).
# 정사영, 위에서 22도 내려다본 시점, 1 월드 단위 = 24 픽셀(MakeZone1Art.py 와 같다). 그림자는 지도 그리기 코드가 따로 드리우므로 그리지 않는다.
# 기존 그림은 그대로 두고 아래쪽 빈 곳에만 그린다. 다시 실행하면 이전에 덧붙인 대나무는 지우고 다시 그린다.
import json, math, os, struct, sys
import numpy as np
from PIL import Image

PPU, SS = 24, 2
NEW = ["bamboo_a", "bamboo_b", "bamboo_c"]
# 한 그루(통째 한 덩어리)를 y 축으로 돌려 몇 개 겹쳐 빽빽한 대숲 한 덩이로 만든다: (돌림 rad, 높이, 가로 이동, 앞뒤 이동(음수 = 뒤쪽), 월드 단위)
CLUMPS = {
    "bamboo_a": [(0.7, 10.6, -2.3, -0.9), (5.6, 11.2, 2.4, -0.7), (0.0, 11.8, 0.0, 0.4)],
    "bamboo_b": [(1.1, 10.0, -1.3, -0.5), (0.2, 11.0, 1.4, 0.3)],
    "bamboo_c": [(0.4, 6.6, -0.8, -0.2), (3.0, 5.6, 1.0, 0.3)],
}
TINT = np.array([0.86, 1.0, 0.80], np.float32)                           # 사진 질감이 누런 편이라 지도의 초록에 맞춘다
PITCH = math.radians(22)
LIGHT = np.array([-0.43553, 0.72590, 0.53233])

def load(gdir):
    g = json.load(open(os.path.join(gdir, "scene.gltf"), encoding="utf-8"))
    buf = open(os.path.join(gdir, g["buffers"][0]["uri"]), "rb").read()
    def acc(i):
        a = g["accessors"][i]; bv = g["bufferViews"][a["bufferView"]]
        n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3}[a["type"]]; dt = {5126: np.float32, 5125: np.uint32, 5123: np.uint16}[a["componentType"]]
        off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
        return np.frombuffer(buf, dt, a["count"] * n, off).reshape(a["count"], n).astype(np.float64 if dt == np.float32 else np.int64)
    P, N, U, I = [], [], [], []; base = 0
    for m in g["meshes"]:
        for p in m["primitives"]:
            a = p["attributes"]; pos = acc(a["POSITION"]); P.append(pos); N.append(acc(a["NORMAL"])); U.append(acc(a["TEXCOORD_0"])); I.append(acc(p["indices"]).reshape(-1, 3) + base); base += len(pos)
    P = np.concatenate(P); N = np.concatenate(N); U = np.concatenate(U); I = np.concatenate(I)
    # Sketchfab 루트 행렬: (x, y, z) -> (x, z, -y)  (z 위쪽 -> y 위쪽)
    P = np.stack([P[:, 0], P[:, 2], -P[:, 1]], 1); N = np.stack([N[:, 0], N[:, 2], -N[:, 1]], 1)
    tex = np.asarray(Image.open(os.path.join(gdir, "textures", "Leaves_baseColor.jpeg")).convert("RGB"))
    return P, N, U, I, tex

def render(P, N, U, I, tex, rot, h_world):
    ymin, ymax = P[:, 1].min(), P[:, 1].max()
    s = h_world * PPU * SS / (ymax - ymin)
    a = rot; ca, sa = math.cos(a), math.sin(a)
    cx = (P[:, 0].min() + P[:, 0].max()) / 2; cz = (P[:, 2].min() + P[:, 2].max()) / 2
    x0 = P[:, 0] - cx; z0 = P[:, 2] - cz; y0 = P[:, 1] - ymin
    X = ca * x0 + sa * z0; Z = -sa * x0 + ca * z0                      # 돌린 모델 좌표(원점 = 바닥 가운데)
    nx = ca * N[:, 0] + sa * N[:, 2]; nz = -sa * N[:, 0] + ca * N[:, 2]; ny = N[:, 1]
    cp, sp = math.cos(PITCH), math.sin(PITCH)                           # 카메라: 앞(+z)에서 위로 22도. 화면 y 아래로 +
    sx = X * s
    sy = -(y0 * cp - Z * sp) * s
    depth = y0 * sp + Z * cp                                              # 클수록 카메라에 가깝다
    pad = 6 * SS
    xmin, xmax = sx.min() - pad, sx.max() + pad; ymn, ymx = sy.min() - pad, sy.max() + pad
    W, H = int(math.ceil(xmax - xmin)), int(math.ceil(ymx - ymn))
    # 바닥 가운데(x=0, 모델 y=0, z=0)가 화면 아래쪽 0.95 높이 근처에 오도록 (PivotY 0.95)
    zb = np.full((H, W), -1e9); col = np.zeros((H, W, 3), np.float32); cov = np.zeros((H, W), bool)
    px = sx - xmin; py = sy - ymn
    th, tw = tex.shape[:2]
    for t in I:
        a_, b_, c_ = t; ax_, ay_, bx_, by_, cx_, cy_ = px[a_], py[a_], px[b_], py[b_], px[c_], py[c_]
        x_lo, x_hi = int(max(0, math.floor(min(ax_, bx_, cx_)))), int(min(W - 1, math.ceil(max(ax_, bx_, cx_))))
        y_lo, y_hi = int(max(0, math.floor(min(ay_, by_, cy_)))), int(min(H - 1, math.ceil(max(ay_, by_, cy_))))
        if x_hi < x_lo or y_hi < y_lo: continue
        den = (by_ - cy_) * (ax_ - cx_) + (cx_ - bx_) * (ay_ - cy_)
        if abs(den) < 1e-9: continue
        gx, gy = np.meshgrid(np.arange(x_lo, x_hi + 1) + 0.5, np.arange(y_lo, y_hi + 1) + 0.5)
        l1 = ((by_ - cy_) * (gx - cx_) + (cx_ - bx_) * (gy - cy_)) / den; l2 = ((cy_ - ay_) * (gx - cx_) + (ax_ - cx_) * (gy - cy_)) / den; l3 = 1 - l1 - l2
        m = (l1 >= -0.001) & (l2 >= -0.001) & (l3 >= -0.001)
        if not m.any(): continue
        d = l1 * depth[a_] + l2 * depth[b_] + l3 * depth[c_]
        zs = zb[y_lo:y_hi + 1, x_lo:x_hi + 1]; m &= d > zs
        if not m.any(): continue
        u = (l1 * U[a_, 0] + l2 * U[b_, 0] + l3 * U[c_, 0])[m] % 1.0; v = (l1 * U[a_, 1] + l2 * U[b_, 1] + l3 * U[c_, 1])[m] % 1.0
        c = tex[np.clip((v * (th - 1)).astype(int), 0, th - 1), np.clip((u * (tw - 1)).astype(int), 0, tw - 1)].astype(np.float32) / 255.0
        n = np.array([(l1 * nx[a_] + l2 * nx[b_] + l3 * nx[c_])[m], (l1 * ny[a_] + l2 * ny[b_] + l3 * ny[c_])[m], (l1 * nz[a_] + l2 * nz[b_] + l3 * nz[c_])[m]]).T
        n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
        # 카메라 쪽(+z, 위로 22도)을 보는 법선만 앞면: 뒷면이면 뒤집는다
        view = np.array([0.0, sp, cp]); fl = (n @ view) < 0; n[fl] *= -1
        lam = np.clip(n @ LIGHT, 0, 1)
        shade = (0.62 + 0.50 * lam)[:, None] * 1.12
        zs[m] = d[m]; zb[y_lo:y_hi + 1, x_lo:x_hi + 1] = zs
        sub = col[y_lo:y_hi + 1, x_lo:x_hi + 1]; sub[m] = np.minimum(c * TINT * shade, 1.0); col[y_lo:y_hi + 1, x_lo:x_hi + 1] = sub
        cv = cov[y_lo:y_hi + 1, x_lo:x_hi + 1]; cv[m] = True; cov[y_lo:y_hi + 1, x_lo:x_hi + 1] = cv
    rgba = np.zeros((H, W, 4), np.uint8); rgba[..., :3] = (col * 255).astype(np.uint8); rgba[..., 3] = np.where(cov, 255, 0)
    # 줄기가 가늘어(1~2 픽셀) 그림 크기로 줄이면 흩어져 보이므로 한 겹 굵게 한다: 빈 픽셀을 상하좌우 이웃의 색으로 채운다
    a = rgba[..., 3] > 0; fill = np.zeros_like(a); src = np.zeros_like(rgba)
    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        sh = np.roll(rgba, (dy, dx), (0, 1)); sa = np.roll(a, (dy, dx), (0, 1)); take = sa & ~a & ~fill
        src[take] = sh[take]; fill |= take
    rgba[fill] = src[fill]
    return Image.fromarray(rgba, "RGBA"), -xmin, -ymn                      # 그림, 바닥 가운데(모델 원점)의 화면 위치(픽셀)

def main():
    gdir, maps = sys.argv[1], sys.argv[2]
    P, N, U, I, tex = load(gdir)
    jp = os.path.join(maps, "Atlas.json"); pp = os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8")); sprites = meta["Sprites"]
    for n in NEW: sprites.pop(n, None)
    base_h = max(r["Y"] + r["H"] for r in sprites.values()) + 2
    atlas = Image.open(pp).convert("RGBA"); atlas.paste((0, 0, 0, 0), (0, base_h, atlas.size[0], atlas.size[1]))
    x = 2; y = base_h; row = 0; cache = {}
    for n in NEW:
        cw, ch = 16 * PPU * SS, 20 * PPU * SS; canvas = Image.new("RGBA", (cw, ch), (0, 0, 0, 0)); ox, oy = cw // 2, int(ch * 0.85)
        for rot, hh, dx, dz in sorted(CLUMPS[n], key=lambda c: c[3]):          # 뒤쪽부터
            if (rot, hh) not in cache: cache[(rot, hh)] = render(P, N, U, I, tex, rot, hh)
            im, fx, fy = cache[(rot, hh)]
            canvas.alpha_composite(im, (int(ox + dx * PPU * SS - fx), int(oy + dz * PPU * SS * math.sin(PITCH) - fy)))
        bb = canvas.getbbox(); im = canvas.crop(bb)
        w, h = im.size[0] // SS, im.size[1] // SS
        im = im.resize((w, h), Image.LANCZOS)
        if x + w + 2 > atlas.size[0]: x = 2; y += row + 2; row = 0
        if y + h > atlas.size[1]: raise SystemExit("atlas is full")
        atlas.alpha_composite(im, (x, y)); sprites[n] = {"X": x, "Y": y, "W": w, "H": h}; x += w + 2; row = max(row, h)
        print(n, w, h)
    atlas.save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    print("atlas", atlas.size, "sprites", len(sprites))

if __name__ == "__main__":
    main()
