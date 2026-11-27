#!/usr/bin/env python3
# make_limbs.py : 앉은 판다 메시(panda_play.pmesh + .jpg)에서 팔 둘/다리 둘을 가려 내어 .limbs 파일을 만든다.
#   필요: python3, numpy, scipy, Pillow.  결과(.limbs)는 이미 Assets\pandas 에 들어 있어 평소에는 돌릴 필요가 없다.
#   사용: python3 make_limbs.py <Assets\pandas 폴더> [이름(기본 panda_play)]
#   .limbs(리틀 엔디안): "PLMB" u32 버전(1) u32 정점수 / f32 관절 4개 x (x,y,z) / u8 팔다리 번호[정점수] / u8 가중치[정점수](0..255 = 0..1)
#   팔다리 번호: 0 몸/머리, 1 팔(x<0), 2 팔(x>0), 3 다리(x<0), 4 다리(x>0). 관절은 모델 좌표(몸 높이 1.0, 앞쪽 +z)에서 x 축을 도는 회전의 중심.
#   가르는 법: 텍스처가 검은 털인 정점 중 어깨 높이의 앞쪽 바깥은 팔, 발 높이의 앞쪽 바깥은 다리. 가까이 붙은 나머지(발바닥 분홍 등)도 포함한다.
#   가중치는 관절에서 멀어질수록 0 -> 1 로 오르는 짧은 구간이라, 팔다리를 돌려도 몸과 이어진 곳이 찢어지지 않는다.
import sys, struct, os
import numpy as np
from PIL import Image
from scipy.spatial import cKDTree

PIVOTS = {1: (-0.20, 0.43, 0.03), 2: (0.20, 0.43, 0.03), 3: (-0.19, 0.12, 0.05), 4: (0.19, 0.12, 0.05)}

def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)

def main():
    d = sys.argv[1]; name = sys.argv[2] if len(sys.argv) > 2 else "panda_play"
    raw = open(os.path.join(d, name + ".pmesh"), "rb").read()
    nv, ni = struct.unpack_from("<II", raw, 8)
    V = np.frombuffer(raw, np.float32, nv * 9, 28).reshape(nv, 9).astype(float)
    tex = np.asarray(Image.open(os.path.join(d, name + ".jpg")).convert("RGB")); h, w = tex.shape[:2]
    P = V[:, :3]; X, Y, Z = P[:, 0], P[:, 1], P[:, 2]
    lum = tex[np.clip((V[:, 7] % 1) * (h - 1), 0, h - 1).astype(int), np.clip((V[:, 6] % 1) * (w - 1), 0, w - 1).astype(int)].astype(float).mean(1)
    body = V[:, 8] < 0.5; dark = lum < 95
    lab = np.zeros(nv, int)
    arm = dark & body & (Y > 0.22) & (Y < 0.5) & (np.abs(X) > 0.10) & (Z > -0.04)
    leg = dark & body & (Y <= 0.24) & (np.abs(X) > 0.08) & (Z > -0.02)
    lab[arm & (X < 0)] = 1; lab[arm & (X > 0)] = 2; lab[leg & (X < 0)] = 3; lab[leg & (X > 0)] = 4
    boxes = {1: (Y > 0.2) & (Y < 0.5) & (X < -0.08) & (Z > -0.05) & body, 2: (Y > 0.2) & (Y < 0.5) & (X > 0.08) & (Z > -0.05) & body,
             3: (Y < 0.27) & (X < -0.06) & (Z > -0.04) & body, 4: (Y < 0.27) & (X > 0.06) & (Z > -0.04) & body}
    out = lab.copy()
    for k in (1, 2, 3, 4):
        src = np.where(lab == k)[0]; dist, _ = cKDTree(P[src]).query(P)
        out[(dist < 0.022) & (lab == 0) & boxes[k]] = k
    wt = np.zeros(nv)
    for k in (1, 2): wt[out == k] = smooth(0.0, 1.0, (0.47 - Y) / 0.05)[out == k]       # 팔: 어깨에서 아래로
    for k in (3, 4): wt[out == k] = smooth(0.0, 1.0, (Z - 0.0) / 0.06)[out == k]         # 다리: 엉덩이에서 앞으로
    with open(os.path.join(d, name + ".limbs"), "wb") as f:
        f.write(b"PLMB" + struct.pack("<II", 1, nv))
        for k in (1, 2, 3, 4): f.write(struct.pack("<3f", *PIVOTS[k]))
        f.write(out.astype(np.uint8).tobytes()); f.write(np.round(wt * 255).astype(np.uint8).tobytes())
    print("limbs:", {k: int((out == k).sum()) for k in (1, 2, 3, 4)}, "of", nv)

main()
