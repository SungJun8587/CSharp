#!/usr/bin/env python3
# convert_panda.py : Sketchfab glTF(정적 메시 + baseColor 텍스처)를 GameViewer 의 .pmesh + .jpg 로 바꾼다.
#   필요: python3, numpy, Pillow (pip install numpy pillow). 결과(.pmesh/.jpg)는 이미 Assets\pandas 에 들어 있어 평소에는 돌릴 필요가 없다.
#   사용: python3 convert_panda.py <gltf 폴더> <출력 이름(경로 없이)> <출력 폴더> [--yaw 도] [--neck y비율] [--blend y비율] [--tex 크기]
#   .pmesh(리틀 엔디안): "PNDA" u32 버전(1) u32 정점수 u32 인덱스수 f32 목 피벗 y,z f32 앞쪽 z   정점[ f32 x,y,z, nx,ny,nz, u,v, 머리가중치 ] u32 인덱스[]
#   좌표: 발바닥 y=0, 몸(초록이 아닌 부분) 높이 1.0, xz 는 몸 중심이 원점, 앞쪽이 +z.
import sys, json, struct, math, os, argparse
import numpy as np
from PIL import Image

CT = {5126: np.float32, 5123: np.uint16, 5125: np.uint32, 5121: np.uint8}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}

def load_gltf(d):
    g = json.load(open(os.path.join(d, "scene.gltf")))
    buf = open(os.path.join(d, "scene.bin"), "rb").read()
    def acc(i):
        a = g["accessors"][i]; bv = g["bufferViews"][a["bufferView"]]
        n = NC[a["type"]]; dt = np.dtype(CT[a["componentType"]]); off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
        st = bv.get("byteStride", 0) or n * dt.itemsize
        return np.ndarray((a["count"], n), dt, buf, off, (st, dt.itemsize)).copy()
    def mat(n):
        if "matrix" in n: return np.array(n["matrix"], float).reshape(4, 4).T
        return np.eye(4)
    P, N, U, I = [], [], [], []; tex = None
    def walk(i, W):
        nonlocal tex
        n = g["nodes"][i]; W = W @ mat(n)
        if "mesh" in n:
            for p in g["meshes"][n["mesh"]]["primitives"]:
                at = p["attributes"]; base = sum(len(x) for x in P)
                pos = acc(at["POSITION"]).astype(float); nor = acc(at["NORMAL"]).astype(float)
                P.append((np.c_[pos, np.ones(len(pos))] @ W.T)[:, :3]); N.append(nor @ W[:3, :3].T); U.append(acc(at["TEXCOORD_0"]).astype(float))
                I.append(acc(p["indices"]).astype(np.int64).reshape(-1, 3) + base)
                m = g["materials"][p.get("material", 0)]; ti = m["pbrMetallicRoughness"]["baseColorTexture"]["index"]
                tex = os.path.join(d, g["images"][g["textures"][ti]["source"]]["uri"])
        for c in n.get("children", []): walk(c, W)
    for r in g["scenes"][0]["nodes"]: walk(r, np.eye(4))
    return np.vstack(P), np.vstack(N), np.vstack(U), np.vstack(I), tex

def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("src"); ap.add_argument("name"); ap.add_argument("out")
    ap.add_argument("--yaw", type=float, default=0.0, help="앞쪽을 +z 로 맞추려고 y 축으로 돌리는 각도(도)")
    ap.add_argument("--neck", type=float, default=-1, help="머리가 시작하는 높이(몸 높이 비율). 음수면 몸통이 가장 잘록한 곳")
    ap.add_argument("--blend", type=float, default=0.06, help="목 부드러운 구간의 절반 폭(몸 높이 비율)")
    ap.add_argument("--tex", type=int, default=1024)
    ap.add_argument("--debug", default="", help="점검용 npz 를 이 폴더에 남긴다")
    ap.add_argument("--drop-loose", type=int, default=0, help="이 정점 수 이하의 떨어진 조각(떠다니는 잎 등)을 지운다")
    a = ap.parse_args()
    P, N, U, I, texpath = load_gltf(a.src)
    img = Image.open(texpath).convert("RGB")
    # 초록(대나무/잎) 정점 판정: 텍스처의 그 UV 위치 색
    arr = np.asarray(img).astype(int); h, w = arr.shape[:2]
    px = arr[np.clip(((1 - U[:, 1] % 1) * (h - 1)).astype(int), 0, h - 1), np.clip(((U[:, 0] % 1) * (w - 1)).astype(int), 0, w - 1)] if False else arr[np.clip(((U[:, 1] % 1) * (h - 1)).astype(int), 0, h - 1), np.clip(((U[:, 0] % 1) * (w - 1)).astype(int), 0, w - 1)]
    green = (px[:, 1] > px[:, 0] + 12) & (px[:, 1] > px[:, 2] + 12)
    # 앞쪽 맞춤
    ya = math.radians(a.yaw); c, s = math.cos(ya), math.sin(ya)
    R = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
    P = P @ R.T; N = N @ R.T
    if a.drop_loose > 0:   # 떠다니는 작은 조각 제거(위치 용접 후 연결 요소)
        key = np.round(P * 1e4).astype(np.int64); _, inv = np.unique(key, axis=0, return_inverse=True); inv = inv.ravel()
        par = np.arange(inv.max() + 1)
        def f(x):
            while par[x] != x: par[x] = par[par[x]]; x = par[x]
            return x
        for t in I:
            r0 = f(inv[t[0]]); par[f(inv[t[1]])] = r0; par[f(inv[t[2]])] = f(r0)
        lab = np.array([f(inv[i]) for i in range(len(P))]); ul, cnt = np.unique(lab, return_counts=True)
        small = set(ul[cnt <= a.drop_loose]); keep = np.array([l not in small for l in lab])
        remap = -np.ones(len(P), int); remap[keep] = np.arange(keep.sum())
        tk = keep[I].all(axis=1); I = remap[I[tk]]; P, N, U, green = P[keep], N[keep], U[keep], green[keep]
        print("떠다니는 조각 제거: 정점", (~keep).sum())
    body = ~green
    y0 = P[body, 1].min(); H = P[body, 1].max() - y0
    cx = (P[body, 0].min() + P[body, 0].max()) / 2; cz = (P[body, 2].min() + P[body, 2].max()) / 2
    P = (P - np.array([cx, y0, cz])) / H
    # 목 높이: 몸통 폭 프로필의 가장 잘록한 곳(0.45..0.85 H)
    ys = P[body, 1]; prof = []
    for k in np.arange(0.40, 0.90, 0.01):
        m = body & (P[:, 1] > k) & (P[:, 1] < k + 0.03)
        prof.append((k, (P[m, 0].max() - P[m, 0].min()) if m.sum() > 5 else 9))
    for k, wd in prof[::5]: print("  y=%.2f width=%.3f" % (k, wd))
    neck = a.neck if a.neck >= 0 else min(prof, key=lambda t: t[1])[0] + 0.015
    wgt = smoothstep(neck - a.blend, neck + a.blend, P[:, 1])
    m = body & (np.abs(P[:, 1] - neck) < 0.03); nz = float(P[m, 2].mean()) if m.sum() else 0.0
    print("높이(원본) %.3f  목 y=%.3f z=%.3f  정점 %d 삼각형 %d 초록 %d" % (H, neck, nz, len(P), len(I), green.sum()))
    os.makedirs(a.out, exist_ok=True)
    with open(os.path.join(a.out, a.name + ".pmesh"), "wb") as f:
        f.write(b"PNDA"); f.write(struct.pack("<III", 1, len(P), I.size)); f.write(struct.pack("<fff", neck, nz, float(P[body, 2].max())))
        vb = np.c_[P, N, U, wgt].astype("<f4"); f.write(vb.tobytes()); f.write(I.astype("<u4").tobytes())
    img = img.resize((a.tex, a.tex), Image.LANCZOS) if img.size[0] > a.tex else img
    img.save(os.path.join(a.out, a.name + ".jpg"), quality=90, optimize=True)
    if a.debug: np.savez(os.path.join(a.debug, a.name + "_dbg.npz"), P=P, N=N, U=U, I=I, w=wgt, green=green, neck=neck)
main()
