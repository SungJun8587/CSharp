#!/usr/bin/env python3
# AddZone1Props.py : 기존 Atlas.png/Atlas.json 에 소품 그림(울타리, 그루터기, 통나무, 버섯, 풀숲, 통, 가로등, 모닥불)을 덧붙인다.
#   python AddZone1Props.py <Maps 폴더>          (필요: pillow, numpy. MakeZone1Art.py 와 같은 폴더에서 실행)
# 기존 그림은 그대로 두고 아래쪽 빈 곳에만 그린다. 다시 실행해도 같은 결과(이전에 덧붙인 소품은 지우고 다시 그린다).
import json, math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
import MakeZone1Art as A

SS = A.SS
NEW = ["fence_h", "stump", "log", "mushrooms", "tuft", "barrel", "lamp", "campfire"]

def P(v): return v * SS

def make_fence():
    w, h = 120 * SS, 54 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.9, w * 0.46, h * 0.06, 100)
    d = ImageDraw.Draw(img)
    for y in (0.40, 0.62):                                                                            # 가로대
        d.rectangle([w * 0.02, h * y, w * 0.98, h * (y + 0.12)], fill=(150, 108, 64, 255), outline=(60, 38, 20, 255), width=SS)
        d.line([(w * 0.02, h * (y + 0.03)), (w * 0.98, h * (y + 0.03))], fill=(190, 148, 94, 255), width=SS)
    for x in (0.08, 0.5, 0.92):                                                                        # 말뚝
        d.rectangle([w * (x - 0.035), h * 0.22, w * (x + 0.035), h * 0.92], fill=(126, 88, 52, 255), outline=(52, 32, 18, 255), width=SS)
        d.polygon([(w * (x - 0.035), h * 0.22), (w * x, h * 0.14), (w * (x + 0.035), h * 0.22)], fill=(170, 128, 80, 255), outline=(52, 32, 18, 255))
    return A.finish(img)

def make_stump():
    w, h = 60 * SS, 48 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.86, w * 0.40, h * 0.10, 110)
    d = ImageDraw.Draw(img)
    d.rectangle([w * 0.18, h * 0.38, w * 0.82, h * 0.84], fill=(104, 70, 42, 255))
    d.ellipse([w * 0.14, h * 0.72, w * 0.86, h * 0.95], fill=(104, 70, 42, 255))
    for i in range(5): d.line([(w * (0.26 + i * 0.12), h * 0.45), (w * (0.24 + i * 0.12), h * 0.86)], fill=(70, 46, 28, 200), width=SS)
    d.ellipse([w * 0.14, h * 0.20, w * 0.86, h * 0.56], fill=(196, 154, 100, 255), outline=(72, 46, 26, 255), width=SS)
    for r in (0.8, 0.56, 0.32): d.ellipse([w * (0.5 - 0.36 * r), h * (0.38 - 0.18 * r), w * (0.5 + 0.36 * r), h * (0.38 + 0.18 * r)], outline=(140, 100, 60, 255), width=SS)
    d.ellipse([w * 0.22, h * 0.78, w * 0.40, h * 0.90], fill=(76, 128, 52, 230))                      # 이끼
    return A.finish(img)

def make_log():
    w, h = 96 * SS, 48 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.84, w * 0.44, h * 0.09, 110)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([w * 0.06, h * 0.28, w * 0.90, h * 0.84], radius=h * 0.26, fill=(110, 74, 44, 255), outline=(56, 36, 20, 255), width=SS)
    for y in (0.40, 0.52, 0.64, 0.74): d.line([(w * 0.14, h * y), (w * 0.84, h * y)], fill=(76, 50, 30, 200), width=SS)
    d.line([(w * 0.14, h * 0.33), (w * 0.84, h * 0.33)], fill=(160, 118, 76, 200), width=SS)
    d.ellipse([w * 0.78, h * 0.28, w * 0.98, h * 0.84], fill=(196, 154, 100, 255), outline=(56, 36, 20, 255), width=SS)       # 잘린 단면
    d.ellipse([w * 0.84, h * 0.44, w * 0.92, h * 0.68], outline=(140, 100, 60, 255), width=SS)
    d.ellipse([w * 0.20, h * 0.20, w * 0.44, h * 0.40], fill=(76, 128, 52, 230))
    return A.finish(img)

def make_mushrooms():
    w, h = 40 * SS, 32 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    for cx, cy, s in ((0.32, 0.86, 1.0), (0.66, 0.92, 0.72), (0.82, 0.78, 0.5)):
        sw = w * 0.07 * s
        d.rectangle([w * cx - sw, h * (cy - 0.34 * s), w * cx + sw, h * cy], fill=(238, 228, 206, 255), outline=(120, 100, 80, 255))
        rx, ry = w * 0.20 * s, h * 0.20 * s; ty = h * (cy - 0.34 * s)
        d.pieslice([w * cx - rx, ty - ry, w * cx + rx, ty + ry], 180, 360, fill=(198, 52, 44, 255), outline=(96, 24, 22, 255))
        for k in (-0.5, 0.1, 0.55): d.ellipse([w * cx + rx * k - 2, ty - ry * 0.65 - 1, w * cx + rx * k + 2, ty - ry * 0.65 + 2], fill=(250, 240, 230, 255))
    return A.finish(img)

def make_tuft():
    w, h = 44 * SS, 36 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    for i in range(11):
        x = w * (0.14 + 0.72 * i / 10) + A.rng.uniform(-2, 2); top = h * A.rng.uniform(0.12, 0.45); lean = A.rng.uniform(-w * 0.12, w * 0.12)
        g = int(A.rng.uniform(112, 168)); col = (int(g * 0.46), g, int(g * 0.34), 255)
        d.polygon([(x - 2.5 * SS, h * 0.95), (x + lean, top), (x + 2.5 * SS, h * 0.95)], fill=col)
    return A.finish(img)

def make_barrel():
    w, h = 40 * SS, 56 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.92, w * 0.40, h * 0.06, 115)
    d = ImageDraw.Draw(img)
    d.ellipse([w * 0.08, h * 0.70, w * 0.92, h * 0.96], fill=(120, 80, 46, 255), outline=(50, 32, 18, 255), width=SS)
    d.rectangle([w * 0.08, h * 0.22, w * 0.92, h * 0.83], fill=(138, 94, 54, 255))
    d.line([(w * 0.08, h * 0.22), (w * 0.08, h * 0.83)], fill=(50, 32, 18, 255), width=SS); d.line([(w * 0.92, h * 0.22), (w * 0.92, h * 0.83)], fill=(50, 32, 18, 255), width=SS)
    for i in range(1, 5): d.line([(w * (0.08 + 0.84 * i / 5), h * 0.24), (w * (0.08 + 0.84 * i / 5), h * 0.85)], fill=(96, 64, 36, 255), width=SS)
    for y in (0.34, 0.72): d.rectangle([w * 0.06, h * y, w * 0.94, h * (y + 0.07)], fill=(84, 84, 92, 255), outline=(40, 40, 46, 255))
    d.ellipse([w * 0.08, h * 0.10, w * 0.92, h * 0.36], fill=(176, 132, 82, 255), outline=(50, 32, 18, 255), width=SS)
    d.ellipse([w * 0.20, h * 0.15, w * 0.80, h * 0.31], outline=(120, 84, 50, 255), width=SS)
    return A.finish(img)

def make_lamp():
    w, h = 36 * SS, 110 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.95, w * 0.30, h * 0.025, 110)
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0)); ImageDraw.Draw(glow).ellipse([w * 0.0, h * 0.05, w * 1.0, h * 0.32], fill=(255, 210, 120, 110))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(5 * SS)))
    d = ImageDraw.Draw(img)
    d.rectangle([w * 0.44, h * 0.26, w * 0.56, h * 0.96], fill=(70, 62, 58, 255), outline=(30, 26, 24, 255), width=SS)
    d.rectangle([w * 0.34, h * 0.88, w * 0.66, h * 0.96], fill=(84, 76, 70, 255), outline=(30, 26, 24, 255), width=SS)
    d.polygon([(w * 0.24, h * 0.12), (w * 0.5, h * 0.04), (w * 0.76, h * 0.12)], fill=(58, 52, 50, 255), outline=(26, 22, 20, 255))
    d.rectangle([w * 0.30, h * 0.12, w * 0.70, h * 0.27], fill=(255, 216, 130, 255), outline=(60, 50, 40, 255), width=SS)
    d.rectangle([w * 0.42, h * 0.12, w * 0.58, h * 0.27], fill=(255, 244, 200, 255))
    return A.finish(img)

def make_campfire():
    w, h = 60 * SS, 54 * SS
    img = Image.new("RGBA", (w, h), (0, 0, 0, 0)); A.shadow(img, w * 0.5, h * 0.82, w * 0.44, h * 0.10, 110)
    d = ImageDraw.Draw(img)
    for i in range(9):                                                                                 # 돌 고리
        a = i / 9 * math.pi * 2; cx = w * 0.5 + math.cos(a) * w * 0.34; cy = h * 0.76 + math.sin(a) * h * 0.14
        d.ellipse([cx - w * 0.08, cy - h * 0.08, cx + w * 0.08, cy + h * 0.08], fill=(116, 116, 120, 255), outline=(48, 48, 54, 255), width=SS)
    d.line([(w * 0.26, h * 0.80), (w * 0.74, h * 0.62)], fill=(96, 62, 36, 255), width=4 * SS)
    d.line([(w * 0.74, h * 0.80), (w * 0.26, h * 0.62)], fill=(110, 72, 42, 255), width=4 * SS)
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0)); ImageDraw.Draw(glow).ellipse([w * 0.1, h * 0.2, w * 0.9, h * 0.9], fill=(255, 150, 50, 70))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(6 * SS)))
    d = ImageDraw.Draw(img)
    d.polygon([(w * 0.34, h * 0.70), (w * 0.40, h * 0.40), (w * 0.47, h * 0.52), (w * 0.52, h * 0.16), (w * 0.62, h * 0.50), (w * 0.68, h * 0.38), (w * 0.68, h * 0.70)], fill=(244, 120, 30, 255))
    d.polygon([(w * 0.42, h * 0.70), (w * 0.48, h * 0.48), (w * 0.52, h * 0.34), (w * 0.58, h * 0.50), (w * 0.62, h * 0.70)], fill=(255, 206, 80, 255))
    d.polygon([(w * 0.47, h * 0.70), (w * 0.52, h * 0.52), (w * 0.57, h * 0.70)], fill=(255, 246, 200, 255))
    return A.finish(img)

def main():
    maps = sys.argv[1]
    jp = os.path.join(maps, "Atlas.json"); pp = os.path.join(maps, "Atlas.png")
    meta = json.load(open(jp, encoding="utf-8")); sprites = meta["Sprites"]
    for n in NEW: sprites.pop(n, None)
    base_h = max(r["Y"] + r["H"] for r in sprites.values()) + 2
    atlas = Image.open(pp).convert("RGBA")
    atlas.paste((0, 0, 0, 0), (0, base_h, atlas.size[0], atlas.size[1]))
    new = {"fence_h": make_fence(), "stump": make_stump(), "log": make_log(), "mushrooms": make_mushrooms(), "tuft": make_tuft(), "barrel": make_barrel(), "lamp": make_lamp(), "campfire": make_campfire()}
    x = 2; y = base_h; row = 0
    for n, im in sorted(new.items(), key=lambda kv: -kv[1].size[1]):
        iw, ih = im.size
        if x + iw + 2 > atlas.size[0]: x = 2; y += row + 2; row = 0
        if y + ih > atlas.size[1]: raise SystemExit("atlas is full")
        atlas.alpha_composite(im, (x, y)); sprites[n] = {"X": x, "Y": y, "W": iw, "H": ih}; x += iw + 2; row = max(row, ih)
    atlas.save(pp)
    with open(jp, "w", encoding="utf-8", newline="\n") as f: json.dump(meta, f, indent=2)
    print("added", len(new), "props; atlas", atlas.size, "sprites", len(sprites))

if __name__ == "__main__":
    main()
