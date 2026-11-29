#!/usr/bin/env python3
# AddKoreanWaterArt.py : 물 타일 시트(강/호수 타일 격자 + 모래/풀/돌 타일 + 다리 두 개)에서 물/모래 바닥 타일과 다리 그림을 만들어 Atlas.png/Atlas.json 에 덧붙인다.
#   python AddKoreanWaterArt.py <시트.png> <Maps 폴더> [--preview]      (필요: numpy, pillow, scipy)
# 이름: tile_k_water(물; 둑이 없는 가운데 칸), tile_k_sand(모래), tile_k_bridge(다리 바닥: 널빤지 다리의 널빤지 부분을 가로 널빤지가 되게 돌린 것),
#       bridge_k1(널빤지 다리), bridge_k2(돌 아치가 있는 나무 다리). 타일은 128x128 이고 이음매가 없다(AddKoreanGroundArt.seamless).
# 다리는 시트에 투명 배경 대신 체크무늬가 구워져 있어서, 가장자리에서 이어진 밝고 채도 낮은 부분을 지우고 가장자리를 부드럽게 한다. 1 월드 단위 = 24 픽셀.
# 시트가 바뀌면 TILES 의 칸 좌표와 BRIDGES 의 상자 좌표만 고친다. 마지막 줄에 타일 평균색(TileDef.Color 용 0xRRGGBB)을 적는다.
import os, sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage as nd
from AddKoreanGroundArt import seamless, OUT
from AddKoreanNatureArt import append_to_atlas

# 이름 -> (x0, y0, x1, y1, 시계 반대 방향 회전 각도) 시트 좌표 (둑/격자선/난간이 없는 안쪽만)
TILES = {"tile_k_water": (127, 146, 245, 264, 0), "tile_k_sand": (1435, 148, 1549, 262, 0), "tile_k_bridge": (2005, 84, 2075, 154, 90)}
# 이름 -> (x0, y0, x1, y1, 배율)
BRIDGES = {"bridge_k1": (1841, 29, 2208, 233, 0.5), "bridge_k2": (2260, 29, 2627, 237, 0.5)}


def cut_bridge(sheet, box, scale):
    x0, y0, x1, y1 = box[:4]
    rgb = np.asarray(sheet.convert("RGB").crop((x0, y0, x1, y1))).astype(int)
    chroma = rgb.max(2) - rgb.min(2)
    light = (chroma < 36) & (rgb.min(2) > 150)                                    # 체크무늬의 흰색/연회색
    light |= (rgb[..., 1] - rgb[..., 0] > 8) & (rgb[..., 1] >= rgb[..., 2]) & (rgb.min(2) > 100) & (chroma < 60)   # 체크무늬 상자 가장자리에 번진 초록
    light = nd.binary_closing(np.pad(light, 3, mode="edge"), iterations=1)[3:-3, 3:-3]      # 가장자리가 깎이지 않게 덧대고 닫는다
    lab, n = nd.label(light)
    edge = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    bg = np.isin(lab, list(edge))
    bg = nd.binary_dilation(bg, iterations=2) & (rgb.min(2) > 110)                # 경계의 밝은 테두리까지
    pure = (chroma < 14) & (rgb.min(2) > 170)                                     # 난간과 널빤지 사이 틈에 보이는 체크무늬 조각
    lab, n = nd.label(pure)
    if n: bg |= np.isin(lab, [i + 1 for i, s in enumerate(nd.sum(pure, lab, range(1, n + 1))) if s >= 8])
    keep = ~bg
    lab, n = nd.label(keep)
    if n > 1:
        sizes = nd.sum(keep, lab, range(1, n + 1)); keep = lab == (1 + int(np.argmax(sizes)))
    alpha = Image.fromarray((keep * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(0.8))
    im = Image.fromarray(rgb.astype(np.uint8), "RGB").convert("RGBA"); im.putalpha(alpha)
    im = im.crop(im.getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox())
    return im.resize((max(1, round(im.width * scale)), max(1, round(im.height * scale))), Image.LANCZOS)


def flatten(img, sigma, strength):
    """이어 붙인 타일에서 큰 밝기/색 기울기를 덜어 낸다(주기 가정): 칸 경계에서 밝기 띠가 생기지 않게 한다."""
    a = np.asarray(img.convert("RGB")).astype(float)
    low = np.stack([nd.gaussian_filter(a[..., c], sigma, mode="wrap") for c in range(3)], -1)
    out = a - (low - a.reshape(-1, 3).mean(axis=0)) * strength
    return Image.fromarray(np.uint8(np.clip(out + 0.5, 0, 255)), "RGB")


def build(sheet):
    out = {}
    for name, box in TILES.items():
        t = sheet.convert("RGB").crop(box[:4])
        if box[4]: t = t.rotate(box[4], expand=True)
        t = seamless(t.resize((OUT, OUT), Image.LANCZOS))
        out[name] = (flatten(t, 14, 0.9) if name != "tile_k_bridge" else t).convert("RGBA")
    for name, box in BRIDGES.items(): out[name] = cut_bridge(sheet, box, box[4])
    return out


def main():
    args = [a for a in sys.argv[1:] if a != "--preview"]
    if len(args) < 2: print(__doc__); return 1
    sprites = build(Image.open(args[0])); maps = args[1]
    if "--preview" in sys.argv:
        prev = Image.new("RGB", (OUT * 9 + 440, OUT * 3), (86, 128, 70)); x = 0
        for n in ("tile_k_water", "tile_k_sand", "tile_k_bridge"):
            for ty in range(3):
                for tx in range(3): prev.paste(sprites[n].convert("RGB"), (x + tx * OUT, ty * OUT))
            x += OUT * 3
        for n in ("bridge_k1", "bridge_k2"):
            im = sprites[n]; prev.paste(im, (x, 10), im); x += im.width + 8
        prev.save(os.path.join(maps, "water_preview.png"))
    else:
        print("atlas", append_to_atlas(sprites, maps))
    print("sizes", {n: im.size for n, im in sprites.items() if n.startswith("bridge")})
    print("colors", {n: "0x%02x%02x%02x" % tuple(int(v) for v in np.asarray(sprites[n].convert("RGB")).reshape(-1, 3).mean(axis=0)) for n in TILES})
    return 0


if __name__ == "__main__":
    sys.exit(main())
