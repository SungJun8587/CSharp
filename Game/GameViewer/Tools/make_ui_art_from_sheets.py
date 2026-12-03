#!/usr/bin/env python3
"""make_ui_art_from_sheets.py : 새 UI 그림 두 장에서 게임이 쓰는 파일을 만든다.
  python Tools/make_ui_art_from_sheets.py [Tools/ui_source 폴더] [Assets 폴더]
  1) icon_sheet.png (아이콘 23개: 영웅 방패, 칼 둘, 월계관, 하트, 보석, 장식 화살, 칼, 방패, 날개 신발, 별, 초승달, 십자, 조준, 소용돌이,
     스킬 5개, 해골, 엑스 해골, 별 폭발, 방패)에서 글자 앞 아이콘 시트 Assets/ui/glyphs.png(칸 번호는 UiGlyph)와 스킬 아이콘
     Assets/skillicons/skill_{1,2,3,7,17}.png(강타, 회전베기, 정밀사격, 전투 함성, 수호의 방패)를 만든다. 시트에 없는 아이콘(물약, 안내, 스킬, 계급,
     경험치, 가방)은 Tools/make_glyph_icons.py 가 그린 것을 그대로 둔다.
  2) button_sheet.png (강철 단추 "정렬", 금빛 단추 "30/30 확장")에서 단추 바탕만 3조각(왼쪽 끝 | 가운데 늘리는 줄 | 오른쪽 끝)으로 잘라
     Assets/ui/btn_steel.png, btn_gold.png 를 만들고(글자/아이콘은 코드가 얹는다), 단추 안의 목록/확장 아이콘은 glyphs.png 18, 19 번 칸에 넣는다.
필요: numpy, scipy, pillow."""
import os, sys
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage as ndi

CELL, COLS = 64, 8
GLYPH_OF = {6: 0, 7: 1, 10: 2, 12: 3, 9: 4, 8: 5, 11: 6, 13: 7, 3: 8, 4: 9, 19: 10, 20: 11, 21: 12, 22: 13, 1: 14, 2: 15, 0: 24}     # 정렬된 아이콘 번호 -> 칸 번호
SKILL_OF = {14: 1, 15: 2, 16: 3, 17: 7, 18: 17}                                                          # 스킬 5개 -> 스킬 번호
BTN_H, CAP, BAND = 96, 100, 60                                                                           # 단추 3조각의 높이, 원본 끝 조각 폭, 가운데 줄 폭


def on_white(im):
    a = np.array(im.convert("RGBA")).astype(float); al = a[..., 3:4] / 255.0
    return a[..., :3] * al + 255 * (1 - al)


def cut(im, mask, box, pad=3):
    x0, y0, x1, y1 = box
    m = Image.fromarray(np.uint8(ndi.binary_erosion(mask[y0:y1, x0:x1], iterations=1) * 255)).filter(ImageFilter.GaussianBlur(0.9))     # 흰 테두리가 남지 않게 한 칸 깎는다
    arr = np.array(im.convert("RGBA")); arr[..., 3] = 255
    rgb = Image.fromarray(arr[y0:y1, x0:x1])
    out = rgb.convert("RGBA"); out.putalpha(m)
    return out


def fit(im, size):
    s = min(size / im.width, size / im.height)
    return im.resize((max(1, round(im.width * s)), max(1, round(im.height * s))), Image.LANCZOS)


def icons(src, assets, base_sheet):
    im = Image.open(src).convert("RGBA"); w = on_white(im)
    fg = (w.min(axis=2) < 178) | ((w.max(axis=2) - w.min(axis=2)) > 75)             # 아이콘 둘레의 옅은 빛은 빼고 어두운 윤곽부터
    fg = ndi.binary_closing(fg, iterations=2); fg = ndi.binary_fill_holes(fg); fg = ndi.binary_opening(fg, iterations=3)
    lab, n = ndi.label(fg); objs = ndi.find_objects(lab); areas = ndi.sum(fg, lab, range(1, n + 1))
    comps = [(objs[i], lab == i + 1) for i in range(n) if areas[i] > 3000]
    comps.sort(key=lambda t: (t[0][0].start // 130, t[0][1].start))
    assert len(comps) == 23, len(comps)
    sheet = base_sheet
    for idx, (o, m) in enumerate(comps):
        box = (o[1].start, o[0].start, o[1].stop, o[0].stop)
        piece = cut(im, m, box)
        if idx in GLYPH_OF:
            g = GLYPH_OF[idx]; small = fit(piece, CELL - 2)
            cell = Image.new("RGBA", (CELL, CELL), (0, 0, 0, 0)); cell.alpha_composite(small, ((CELL - small.width) // 2, (CELL - small.height) // 2))
            sheet.paste((0, 0, 0, 0), ((g % COLS) * CELL, (g // COLS) * CELL, (g % COLS) * CELL + CELL, (g // COLS) * CELL + CELL)); sheet.alpha_composite(cell, ((g % COLS) * CELL, (g // COLS) * CELL))
        if idx in SKILL_OF:
            os.makedirs(os.path.join(assets, "skillicons"), exist_ok=True)
            fit(piece, 120).resize((128, 128), Image.LANCZOS) if False else None
            tile = Image.new("RGBA", (128, 128), (0, 0, 0, 0)); sm = fit(piece, 126); tile.alpha_composite(sm, ((128 - sm.width) // 2, (128 - sm.height) // 2))
            tile.save(os.path.join(assets, "skillicons", "skill_%d.png" % SKILL_OF[idx]), optimize=True)
    return sheet


def heal(strip, name):
    """단추 그림 안쪽의 구멍/푸른 티끌(배경 제거 때 남은 것)을 둘레 색으로 메운다."""
    a = np.array(strip).astype(float); al = a[..., 3] > 100
    solid = ndi.binary_fill_holes(al)
    bad = solid & ~al
    if name == "gold": bad |= solid & (a[..., 2] > a[..., 0] * 0.8)
    bad = ndi.binary_dilation(bad, iterations=1) & solid
    idx = ndi.distance_transform_edt(bad, return_distances=False, return_indices=True)
    good = ~bad
    out = a.copy()
    for ch in range(3): out[..., ch] = np.where(bad, a[..., ch][idx[0], idx[1]], a[..., ch])
    out[..., 3] = np.where(bad, 255, a[..., 3])
    return Image.fromarray(np.uint8(out), "RGBA")


def buttons(src, assets, sheet):
    im = Image.open(src).convert("RGBA"); w = on_white(im)
    fg = ndi.binary_opening(w.min(axis=2) < 190, iterations=3)
    specs = {"steel": (88, 154, 975, 565, (470, 530), (260, 450)), "gold": (1025, 154, 2086, 565, (1290, 350 + 1000), (1135, 1280))}
    specs["gold"] = (1025, 154, 2086, 565, (1290, 1350), (1135, 1280))
    full = None
    for name, (x0, y0, x1, y1, band, icon) in specs.items():
        piece = cut(im, fg, (x0, y0, x1, y1))
        s = BTN_H / float(piece.height)
        left = piece.crop((0, 0, CAP, piece.height)); right = piece.crop((piece.width - CAP, 0, piece.width, piece.height))
        mid = piece.crop((band[0] - x0, 0, band[1] - x0, piece.height))
        parts = [p.resize((max(1, round(p.width * s)), BTN_H), Image.LANCZOS) for p in (left, mid, right)]
        col = np.median(np.array(mid.resize((mid.width, BTN_H), Image.LANCZOS)).astype(float), axis=1)          # 가운데 줄은 여러 열의 중앙값 한 줄(글자/티끌이 섞이지 않게)
        parts[1] = Image.fromarray(np.uint8(np.repeat(col[:, None, :], 14, axis=1)), "RGBA")
        strip = Image.new("RGBA", (sum(p.width for p in parts), BTN_H), (0, 0, 0, 0)); x = 0
        for p in parts: strip.paste(p, (x, 0)); x += p.width
        if name == "gold": strip = heal(strip, name)
        strip.save(os.path.join(assets, "ui", "btn_%s.png" % name), optimize=True)
        # 단추 안 아이콘(밝은 줄): 목록(강철), 확장 화살표(금빛)
        ic = im.crop((icon[0], y0 + 100, icon[1], y0 + 300)); ia = on_white(ic); lum = ia.mean(axis=2)
        ib = ia.astype(int)
        mask = lum > 200 if name == "steel" else ((ib[..., 2] > 55) & (ib[..., 0] > 200))
        mask = ndi.binary_opening(mask, iterations=1)
        ys, xs = np.where(mask)
        if len(xs):
            bx = (xs.min(), ys.min(), xs.max() + 1, ys.max() + 1)
            icut = Image.fromarray(np.uint8(ia)).convert("RGBA"); icut.putalpha(Image.fromarray(np.uint8(ndi.binary_dilation(mask, iterations=1) * 255)).filter(ImageFilter.GaussianBlur(0.8)))
            icut = icut.crop(bx); small = fit(icut, CELL - 6); g = 18 if name == "steel" else 19
            cell = Image.new("RGBA", (CELL, CELL), (0, 0, 0, 0)); cell.alpha_composite(small, ((CELL - small.width) // 2, (CELL - small.height) // 2))
            sheet.paste((0, 0, 0, 0), ((g % COLS) * CELL, (g // COLS) * CELL, (g % COLS) * CELL + CELL, (g // COLS) * CELL + CELL)); sheet.alpha_composite(cell, ((g % COLS) * CELL, (g // COLS) * CELL))
    return sheet


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    srcdir = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "ui_source")
    assets = sys.argv[2] if len(sys.argv) > 2 else "Assets"
    os.makedirs(os.path.join(assets, "ui"), exist_ok=True)
    sys.path.insert(0, here)
    import make_glyph_icons                                                                           # 시트에 없는 아이콘의 바탕 시트
    sys.argv = [sys.argv[0], assets]; make_glyph_icons.main()
    base = Image.open(os.path.join(assets, "ui", "glyphs.png")).convert("RGBA")
    sheet = Image.new("RGBA", (COLS * CELL, 4 * CELL), (0, 0, 0, 0)); sheet.alpha_composite(base, (0, 0))
    sheet = icons(os.path.join(srcdir, "icon_sheet.png"), assets, sheet)
    sheet = buttons(os.path.join(srcdir, "button_sheet.png"), assets, sheet)
    sheet.save(os.path.join(assets, "ui", "glyphs.png"), optimize=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
