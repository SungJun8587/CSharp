#!/usr/bin/env python3
"""render_nature.py : Quaternius 'Ultimate Nature Pack'(CC0) OBJ 모델을 2D 스프라이트(Assets/props/<이름>_<번호>.png)로 미리 렌더한다.
존 3D 렌더 비용 없이 기존 Decor(2D 장식) 경로로 그대로 쓰기 위한 도구다. 카메라는 영웅 렌더와 같은 28도 내려다보기.
사용:  python3 render_nature.py <팩의 OBJ 폴더> <출력폴더> [이름 ...]      (소품: Assets/props)
       python3 render_nature.py <팩의 OBJ 폴더> <출력폴더> --trees     (나무: Assets/trees)
의존: numpy, Pillow.   모델 출처/라이선스: LowPoly Models by @Quaternius, CC0 1.0 (Public Domain)
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageFilter

SS = 3                                       # 슈퍼샘플링 배수
ELEV = math.radians(28)
CAM = np.array([0, math.sin(ELEV), math.cos(ELEV)])           # 모델에서 카메라로 향하는 방향(깊이가 클수록 가깝다)
UP = np.array([0, math.cos(ELEV), -math.sin(ELEV)])
LIGHT = np.array([-0.45, 0.8, 0.55]); LIGHT /= np.linalg.norm(LIGHT)
SHC = np.array([0.62, 0.66, 0.82])                             # 그늘 색조(곱)
MAXPX = 168                                                    # 저장 그림의 긴 변
OUTLINE = np.array([30, 36, 26], float)

# 이름 -> (모델 3종, 각도 3종, 색 보정(곱) 또는 None, 풀/잎 같은 양면 재질 여부)
SETS = {
    'nat_rock':       (['Rock_1', 'Rock_3', 'Rock_6'], (1.0, 1.0, 0.90)),
    'nat_rock_moss':  (['Rock_Moss_2', 'Rock_Moss_4', 'Rock_Moss_7'], (1.0, 1.08, 0.90)),
    'nat_bush':       (['Bush_1', 'Bush_2', 'Bush_1'], (1.1, 1.45, 1.0)),
    'nat_berry':      (['BushBerries_1', 'BushBerries_2', 'BushBerries_1'], (1.1, 1.45, 1.0)),
    'nat_flowers':    (['Flowers', 'Flowers', 'Flowers'], None),
    'nat_grass':      (['Grass', 'Grass_2', 'Grass_Short'], (1.3, 1.7, 1.0)),
    'nat_plant':      (['Plant_1', 'Plant_3', 'Plant_5'], (1.15, 1.5, 1.0)),
    'nat_stump':      (['TreeStump', 'TreeStump_Moss', 'TreeStump'], (1.12, 1.1, 1.0)),
    'nat_log':        (['WoodLog', 'WoodLog_Moss', 'WoodLog'], (1.12, 1.1, 1.0)),
}
ANGLES = (25, 140, 255)

# 나무: 모양 12종을 같은 크기 틀(발 밑 = 가운데 아래)에 같은 배율로 그린다. Assets/trees/{000,030,...}.png (sprites.json 의 kind "tree", angles 12)
TREES = ['CommonTree_1', 'CommonTree_2', 'CommonTree_3', 'CommonTree_4', 'CommonTree_5', 'BirchTree_2', 'BirchTree_3', 'BirchTree_4',
         'PineTree_1', 'PineTree_3', 'CommonTree_Autumn_2', 'BirchTree_Autumn_3']
TREE_FRAME = (420, 500, 210, 470, 110)                              # 가로, 세로, 밑동 x, 밑동 y (그림 픽셀), 모델 1 단위당 픽셀
TREE_TINT = (1.12, 1.25, 1.0)


def load_obj(path):
    base = os.path.dirname(path)
    verts, tris, cols = [], [], []
    mats, cur = {}, np.array([0.6, 0.6, 0.6])
    for line in open(path, encoding='utf-8', errors='ignore'):
        t = line.split()
        if not t: continue
        if t[0] == 'mtllib':
            mp = os.path.join(base, t[1])
            if os.path.exists(mp):
                name = None
                for l2 in open(mp, encoding='utf-8', errors='ignore'):
                    s = l2.split()
                    if not s: continue
                    if s[0] == 'newmtl': name = s[1]
                    elif s[0] == 'Kd' and name: mats[name] = np.array([float(s[1]), float(s[2]), float(s[3])])
        elif t[0] == 'usemtl': cur = mats.get(t[1], cur)
        elif t[0] == 'v': verts.append([float(t[1]), float(t[2]), float(t[3])])
        elif t[0] == 'f':
            idx = [int(x.split('/')[0]) - 1 for x in t[1:]]
            for k in range(1, len(idx) - 1):
                tris.append([verts[idx[0]], verts[idx[k]], verts[idx[k + 1]]]); cols.append(cur)
    return np.array(tris, float), np.array(cols, float)


def srgb(c):                                  # Kd 는 선형에 가까운 값이라 화면용으로 살짝 올린다
    return np.clip(c, 0, 1) ** (1 / 2.3)


def rot_y(a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def render(path, yaw_deg, tint=None, hue=0, frame=None):
    T, C = load_obj(path)
    T = T @ rot_y(math.radians(yaw_deg)).T
    if frame is None:
        T[:, :, 1] -= T[:, :, 1].min()                               # 바닥을 y=0 에
        cx = (T[:, :, 0].min() + T[:, :, 0].max()) / 2; cz = (T[:, :, 2].min() + T[:, :, 2].max()) / 2
        T[:, :, 0] -= cx; T[:, :, 2] -= cz
    H = max(T[:, :, 1].max(), 1e-6)
    sx = T @ np.array([1, 0, 0]); sy = T @ UP; dp = T @ CAM
    if frame is None:
        ext = max(sx.max() - sx.min(), sy.max() - sy.min())
        ppu = (MAXPX * SS * 0.92) / ext
        W = int((sx.max() - sx.min()) * ppu) + 8 * SS; Hh = int((sy.max() - sy.min()) * ppu) + 8 * SS
        px = (sx - sx.min()) * ppu + 4 * SS; py = (sy.max() - sy) * ppu + 4 * SS
    else:                                                            # 고정 틀: 모델 원점(줄기 밑동)이 (ox,oy) 에 오고, 크기 비율이 모델마다 같다
        W, Hh, ox, oy, fppu = frame; ppu = fppu * SS; W *= SS; Hh *= SS
        px = sx * ppu + ox * SS; py = oy * SS - sy * ppu
    n = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    ln = np.linalg.norm(n, axis=1, keepdims=True); n = n / np.maximum(ln, 1e-9)
    flip = (n @ CAM) < 0; n[flip] = -n[flip]                          # 양면(풀/잎)을 위해 카메라 쪽으로 돌린다
    lit = np.clip(n @ LIGHT, 0, 1)
    hgt = np.clip(T[:, :, 1].mean(axis=1) / H, 0, 1)
    base = srgb(C)
    if hue:                                                          # 꽃 색 변주: 파란 꽃잎만 다른 색으로 돌린다(줄기의 초록은 그대로)
        petal = base[:, 2] >= base[:, 1] * 0.9
        r, g, b = base[:, 0].copy(), base[:, 1].copy(), base[:, 2].copy()
        base[petal] = np.stack([b, g, r], 1)[petal] if hue == 1 else np.stack([b, r, g], 1)[petal]
    if tint is not None: base = base * np.array(tint)
    shade = (SHC[None, :] + (1 - SHC[None, :]) * lit[:, None]) * (0.78 + 0.22 * hgt[:, None]) * 1.22
    rgb = np.clip(base * shade, 0, 1)
    z = np.full((Hh, W), -1e9); img = np.zeros((Hh, W, 3)); a = np.zeros((Hh, W), bool)
    for i in range(len(T)):
        x = px[i]; y = py[i]
        x0 = max(int(math.floor(x.min())), 0); x1 = min(int(math.ceil(x.max())) + 1, W)
        y0 = max(int(math.floor(y.min())), 0); y1 = min(int(math.ceil(y.max())) + 1, Hh)
        if x1 <= x0 or y1 <= y0: continue
        den = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
        if abs(den) < 1e-9: continue
        gx, gy = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
        w0 = ((y[1] - y[2]) * (gx - x[2]) + (x[2] - x[1]) * (gy - y[2])) / den
        w1 = ((y[2] - y[0]) * (gx - x[2]) + (x[0] - x[2]) * (gy - y[2])) / den
        w2 = 1 - w0 - w1
        m = (w0 >= -1e-4) & (w1 >= -1e-4) & (w2 >= -1e-4)
        if not m.any(): continue
        d = w0 * dp[i, 0] + w1 * dp[i, 1] + w2 * dp[i, 2]
        zs = z[y0:y1, x0:x1]; upd = m & (d > zs)
        zs[upd] = d[upd]
        img[y0:y1, x0:x1][upd] = rgb[i]; a[y0:y1, x0:x1] |= upd
    out = np.zeros((Hh, W, 4), np.uint8)
    out[:, :, :3] = (img * 255).astype(np.uint8); out[:, :, 3] = a * 255
    return Image.fromarray(out, 'RGBA')


def finish(im):
    """슈퍼샘플을 줄이고, 바깥에 어두운 가는 외곽선을 둘러 배경 위에서 또렷하게 한다."""
    w, h = im.size
    im = im.resize((max(1, w // SS), max(1, h // SS)), Image.LANCZOS)
    a = im.getchannel('A')
    grown = a.filter(ImageFilter.MaxFilter(3))
    ol = Image.new('RGBA', im.size, tuple(int(v) for v in OUTLINE) + (0,))
    ol.putalpha(grown.point(lambda v: int(v * 0.85)))
    ol.alpha_composite(im)
    bb = ol.getchannel('A').getbbox()
    return ol.crop(bb)


def main_trees(src, out):
    os.makedirs(out, exist_ok=True)
    n = len(TREES)
    for i, m in enumerate(TREES):
        im = render(os.path.join(src, m + '.obj'), (i * 47) % 360, TREE_TINT, 0, TREE_FRAME)
        w, h = im.size
        im = im.resize((w // SS, h // SS), Image.LANCZOS)
        a = im.getchannel('A'); grown = a.filter(ImageFilter.MaxFilter(3))
        ol = Image.new('RGBA', im.size, tuple(int(v) for v in OUTLINE) + (0,)); ol.putalpha(grown.point(lambda v: int(v * 0.85))); ol.alpha_composite(im)
        ol.save(os.path.join(out, '%03d.png' % round(i * 360 / n)))
        print(m, 'ok', flush=True)


def main():
    src, out = sys.argv[1], sys.argv[2]
    if len(sys.argv) > 3 and sys.argv[3] == '--trees': return main_trees(src, out)
    os.makedirs(out, exist_ok=True)
    only = sys.argv[3:] or list(SETS)
    for name in only:
        models, tint = SETS[name]
        for v, m in enumerate(models):
            finish(render(os.path.join(src, m + '.obj'), ANGLES[v % 3], tint, v if name == 'nat_flowers' else 0)).save(f'{out}/{name}_{v}.png')
        print(name, 'ok', flush=True)


if __name__ == '__main__':
    main()
