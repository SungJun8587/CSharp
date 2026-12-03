#!/usr/bin/env python3
"""몬스터 3D 모델(Assets/models)을 헤드리스 GL 로 정면에서 찍어 월드맵용 아이콘 PNG 로 만든다.

  - monster_gl_check/gl_check.py 의 render() 를 그대로 쓴다(앱과 같은 셰이더/스키닝). 준비도 같다: dotnet build Tools/monster_gl_check, pip install moderngl pillow numpy
  - 투명 배경에서 몬스터의 윤곽(알파)에 맞춰 잘라 정사각형으로 맞추고, 어두운 테두리를 한 겹 둘러 어떤 지도 위에서도 보이게 한다.
  - 보스(Boss)는 같은 모델에 금색 왕관을 얹는다.
사용법: python3 make_monster_icons.py [몬스터 ID ...]     (생략하면 ZONE_MONSTERS 전부)
결과:   Assets/monstericons/monster_<ID>.png  (96x96, 투명 배경)
"""
import os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, 'monster_gl_check'))
import gl_check as G                                     # EGL 컨텍스트를 만든다

ROOT = G.ROOT
OUT = os.path.join(ROOT, 'Assets', 'monstericons')
MODELS = os.path.join(ROOT, 'Assets', 'models') + os.sep
SIZE = 96
GAIN = {'Blob_GreenBlob': 1.5}          # 어두운 모델은 지도 위에서 묻히지 않게 밝힌다(앱 셰이더의 uGain 과 같은 식)

# 몬스터 ID: (모델, 동작, 초, 보스 여부). 존 1 의 몬스터.
ZONE_MONSTERS = {
    1: ('Blob_GreenBlob', 'Idle', 0.2, False),          # 슬라임
    2: ('Big_Frog', 'Idle', 0.2, False),                # 두꺼비
    3: ('Flying_Goleling', 'Idle', 0.2, False),         # 박쥐
    25: ('Blob_Chicken', 'Idle', 0.2, False),           # 닭 요괴
    26: ('Flying_Pigeon', 'Idle', 0.2, False),          # 전령 비둘기
    101: ('Blob_GreenBlob', 'Idle', 0.2, True),         # 왕 슬라임(보스)
    # 존 2 의 몬스터(월드맵 서식지에 보이는 아이콘). 모델은 Assets/sprites.json 의 template 과 같다.
    5: ('Blob_Mushnub', 'Idle', 0.2, False),            # 독버섯
    14: ('Blob_GreenSpikyBlob', 'Idle', 0.2, False),    # 폭탄 괴물
    27: ('Blob_Pigeon', 'Idle', 0.2, False),            # 들비둘기
    28: ('Blob_Birb', 'Idle', 0.2, False),              # 꼬마 새
    29: ('Blob_PinkBlob', 'Idle', 0.2, False),          # 분홍 슬라임
}


def crown(img):
    """머리 위에 금색 왕관을 그린다(아이콘 크기의 RGBA)."""
    S = 4
    big = Image.new('RGBA', (SIZE * S, SIZE * S), (0, 0, 0, 0))
    d = ImageDraw.Draw(big)
    w, x0, y0 = 40 * S, 28 * S, 3 * S
    pts = [(x0, y0 + 20 * S), (x0, y0 + 4 * S), (x0 + w * .25, y0 + 12 * S), (x0 + w * .5, y0), (x0 + w * .75, y0 + 12 * S), (x0 + w, y0 + 4 * S), (x0 + w, y0 + 20 * S)]
    d.polygon(pts, fill=(255, 200, 60, 255), outline=(60, 36, 8, 255))
    d.line(pts + [pts[0]], fill=(60, 36, 8, 255), width=2 * S, joint='curve')
    for cx, col in ((x0 + w * .5, (230, 70, 70, 255)), (x0 + w * .15, (90, 190, 255, 255)), (x0 + w * .85, (90, 190, 255, 255))):
        d.ellipse((cx - 2.5 * S, y0 + 12 * S, cx + 2.5 * S, y0 + 17 * S), fill=col)
    big = big.resize((SIZE, SIZE), Image.LANCZOS)
    return Image.alpha_composite(img, big)


def make(mid):
    model, role, t, boss = ZONE_MONSTERS[mid]
    a = G.render(MODELS + model + '.gltf', role, t, 0, cell=512, tag='icon' + str(mid), gain=GAIN.get(model, 1.0))          # 미리 곱한 알파, 위 줄부터
    alpha = a[..., 3]
    ys, xs = np.where(alpha > 0.04)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    rgb = np.where(alpha[..., None] > 1e-4, a[..., :3] / np.maximum(alpha[..., None], 1e-4), 0)          # 곱한 알파를 되돌린다
    im = Image.fromarray((np.clip(np.dstack([rgb, alpha]), 0, 1) * 255 + .5).astype(np.uint8), 'RGBA').crop((x0, y0, x1, y1))
    side = max(im.width, im.height)
    pad = int(side * 0.06)
    sq = Image.new('RGBA', (side + 2 * pad, side + 2 * pad), (0, 0, 0, 0))
    sq.paste(im, ((sq.width - im.width) // 2, (sq.height - im.height) // 2 + (pad // 2 if boss else 0)), im)
    inner = SIZE - (14 if boss else 6)
    sq = sq.resize((inner, inner), Image.LANCZOS)
    canvas = Image.new('RGBA', (SIZE, SIZE), (0, 0, 0, 0))
    canvas.paste(sq, ((SIZE - inner) // 2, SIZE - inner - 2), sq)
    # 어두운 테두리(알파를 부풀려 검은색으로)
    al = canvas.getchannel('A')
    ring = al.filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(0.8))
    edge = Image.new('RGBA', (SIZE, SIZE), (14, 14, 20, 0)); edge.putalpha(ring.point(lambda v: min(255, int(v * 0.9))))
    canvas = Image.alpha_composite(edge, canvas)
    if boss: canvas = crown(canvas)
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, 'monster_%d.png' % mid)
    canvas.save(path)
    return path, canvas


if __name__ == '__main__':
    ids = [int(x) for x in sys.argv[1:]] or sorted(ZONE_MONSTERS)
    tiles = []
    for mid in ids:
        p, im = make(mid); tiles.append(im); print(p)
    sheet = Image.new('RGB', (SIZE * len(tiles), SIZE), (92, 112, 92))
    for i, im in enumerate(tiles): sheet.paste(im, (i * SIZE, 0), im)
    sheet.save('/tmp/ic/sheet.png')
