#!/usr/bin/env python3
"""make_window_frame.py : 창 틀 그림 한 장(왼쪽 영웅 창 = 별 배지, 오른쪽 가방 창 = 가방 배지; 투명 배경)에서 테두리만 남겨
Assets/ui/window_frame_0.png (별 배지), window_frame_1.png (가방 배지) 를 만든다. 756 x 1018.
  python Tools/make_window_frame.py [Tools/ui_source/window_frames.png] [Assets 폴더]
그림 안에는 탭/칸/패널이 구워져 있으므로 금색 테두리와 푸른 보석만 색으로 골라 남기고(나머지는 투명) 안쪽 바탕은 UI 코드가 칠한다.
뷰어(`App/Render/WindowFrameArt`)가 모서리, 윗줄(가운데 보석), 아랫줄, 옆줄을 잘라 0.5 배로 창 크기에 맞춰 늘려 그린다. 필요: numpy, pillow."""
import os, sys
import numpy as np
from PIL import Image

W, H = 756, 1018


def clean(im):
    a = np.array(im.convert("RGBA")).astype(float)
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    v = a[..., :3].max(axis=2)
    gold = np.clip((r - b - 28) / 40.0, 0, 1) * np.clip((v - 55) / 60.0, 0, 1)
    gem = np.clip((b - r - 60) / 50.0, 0, 1) * np.clip((v - 70) / 60.0, 0, 1)
    m = np.maximum(gold, gem)
    a[..., 3] = al * m
    a[880:972, 540:705, 3] = 0                                         # 그림 아래쪽에 구워진 재화 보석(오른쪽 모서리 조각에 끼어든다)
    return Image.fromarray(np.uint8(np.clip(a, 0, 255)), "RGBA")


def main():
    src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "ui_source", "window_frames.png")
    dst = os.path.join(sys.argv[2] if len(sys.argv) > 2 else "Assets", "ui"); os.makedirs(dst, exist_ok=True)
    im = Image.open(src).convert("RGBA")
    boxes = [(7, 4, 7 + W, 4 + H), (777, 4, 777 + W - 4, 4 + H)]       # 왼쪽 패널 5..765, 오른쪽 패널 775..1531 (너비 756)
    for i, bx in enumerate(boxes):
        p = im.crop(bx)
        if p.width != W: p = p.resize((W, H), Image.LANCZOS) if abs(p.width - W) > 8 else p.crop((0, 0, W, H))
        clean(p).save(os.path.join(dst, "window_frame_%d.png" % i), optimize=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
