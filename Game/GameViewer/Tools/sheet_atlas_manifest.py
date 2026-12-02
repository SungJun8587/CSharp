# -*- coding: utf-8 -*-
"""sheet_atlas_manifest.py : atlas_source/art_sheet.png(725x2170, 투명 배경 에셋 시트)에서 잘라 낼 그림의 위치와 이름 (build_sheet_atlas.py 가 읽는다).
BOX[이름] = (x0, y0, x1, y1) 시트 좌표. TILES 는 정사각 바닥 그림(이음매 없이 만들어 128x128), 나머지는 투명 배경 스프라이트다."""

TILES = {
    "dirt": (36, 0, 119, 83), "sand_a": (119, 0, 203, 84), "water": (203, 0, 288, 84),
    "grass_brown": (36, 186, 122, 273), "sand_b": (138, 187, 224, 273), "meadow": (225, 198, 312, 278), "meadow_flower": (312, 198, 397, 278),
    "stone_moss": (398, 208, 474, 274), "petal": (131, 277, 204, 343), "cobble": (206, 285, 289, 363),
    "grass_white": (38, 925, 125, 1008), "grass_dark": (272, 918, 363, 1011), "sand_c": (411, 913, 504, 1007), "grass_plain": (515, 925, 602, 1010),
    "cracked": (602, 925, 689, 1008), "leafy": (421, 1816, 507, 1901), "straw": (517, 1818, 601, 1900), "mixed_dark": (603, 1814, 689, 1900),
    "flower_a": (420, 1900, 507, 1981), "flower_b": (509, 1899, 598, 1984), "flower_c": (598, 1899, 682, 1984),
}
BRIDGE_TOP, BRIDGE_BOTTOM = (292, 4, 386, 46), (292, 58, 386, 101)       # 널판 두 줄을 위아래로 이어 다리 바닥으로 쓴다

BOX = {
    # 나무
    "tree_lime": (33, 84, 138, 189), "tree_pink": (135, 80, 246, 187), "tree_whitebl": (243, 100, 333, 199), "tree_green_a": (333, 107, 421, 199),
    "tree_green_b": (420, 113, 504, 191), "tree_bloom_a": (388, 0, 509, 117), "tree_bloom_b": (505, 0, 621, 116), "tree_teal": (295, 282, 389, 393),
    "tree_leafy": (34, 1010, 128, 1135), "tree_big_g": (33, 1438, 138, 1580), "tree_lime2": (137, 1440, 236, 1580), "tree_birch_bl": (236, 1445, 328, 1577),
    "tree_big_r": (530, 1448, 668, 1582), "tree_col_l": (435, 1695, 545, 1817), "tree_col_r": (565, 1690, 672, 1817),
    "tree_olive": (36, 738, 147, 843), "tree_tall": (433, 745, 545, 856), "tree_small": (602, 735, 691, 834), "tree_small2": (592, 631, 684, 738),
    "bonsai_a": (439, 497, 565, 632), "bonsai_b": (343, 629, 470, 754), "bonsai_c": (297, 748, 424, 868),
    # 가을 나무
    "maple_gold_s": (440, 379, 529, 499), "maple_red_big": (529, 374, 685, 512), "maple_gold": (204, 597, 342, 729), "maple_red_b": (563, 504, 690, 633),
    "maple_red_c": (36, 609, 193, 743), "maple_orange_a": (469, 628, 596, 750), "maple_orange_b": (181, 727, 289, 841), "maple_red_s": (141, 837, 227, 934),
    # 대나무
    "bamboo_a": (35, 455, 200, 613), "bamboo_b": (202, 455, 334, 600), "bamboo_c": (334, 453, 444, 553),
    # 바위
    "rock_s": (576, 146, 629, 204), "rock_cone": (349, 550, 436, 633), "rock_a": (41, 841, 146, 921), "rock_b": (427, 856, 522, 915), "rock_c": (544, 834, 680, 928),
    # 덤불
    "bush_limetree": (518, 113, 562, 154), "bush_whitefl": (561, 112, 601, 151), "bush_yellow": (508, 150, 577, 206), "bush_flower": (633, 127, 690, 181),
    "bush_lime": (475, 207, 543, 261), "bush_white2": (570, 204, 632, 256), "bush_white3": (34, 271, 117, 337), "bush_wide": (588, 277, 664, 324),
    "bush_p1": (401, 280, 445, 324), "bush_p2": (394, 324, 447, 377), "bush_p3": (449, 277, 503, 322), "bush_p4": (449, 322, 503, 382),
    "bush_p5": (509, 275, 573, 322), "bush_p6": (509, 322, 573, 380), "bush_tree_s": (223, 843, 297, 905), "bush_round": (502, 1983, 591, 2070), "bush_round2": (592, 2065, 686, 2156),
    # 집, 가판, 마당
    "house_green": (129, 990, 332, 1149), "house_red": (337, 1005, 553, 1156), "house_blue_a": (32, 1146, 256, 1303), "house_orange": (255, 1150, 473, 1305),
    "house_blue_b": (465, 1145, 689, 1302), "stall_cloth": (555, 1007, 690, 1137), "stall_brown": (35, 1305, 188, 1442), "stall_yellow": (196, 1306, 345, 1448),
    "stall_striped": (361, 1305, 504, 1449), "stall_purple": (520, 1307, 673, 1445), "stall_tan": (356, 1441, 522, 1572),
    "yard_a": (32, 1580, 434, 1826), "yard_b": (19, 1817, 420, 2075),
    # 소품
    "lamp": (44, 336, 87, 397), "bench": (89, 347, 130, 390), "bench_bush": (127, 344, 166, 388), "brazier": (40, 395, 100, 448), "fence": (99, 397, 167, 431),
    "firebarrel": (166, 388, 216, 439), "notice": (216, 389, 264, 433), "banner": (267, 383, 306, 432), "potions": (307, 401, 374, 433), "signboard": (382, 373, 440, 452),
    "crate": (584, 337, 621, 375), "flower_w": (619, 340, 653, 373), "flower_p": (653, 340, 690, 375), "wall_a": (645, 0, 683, 128), "wall_b": (644, 194, 683, 290),
}

# ---- 이름 붙이기 -------------------------------------------------------------------------------------------------------------
# 지도 코드(Zone1Map/Zone2Map 등)가 부르는 이름 -> 그림. 같은 그림에 이름이 여러 개 붙을 수 있다(Atlas.json 의 칸이 같다).
TILE_NAMES = {
    "tile_s_grass": "grass_plain", "tile_s_meadow": "grass_white", "tile_s_dirt": "dirt", "tile_s_stone": "cobble", "tile_s_forest": "grass_dark", "tile_s_petal": "petal",
    "tile_k_sand": "sand_a", "tile_k_water": "water",
    "tile_u_grass": "meadow", "tile_u_meadow": "flower_b", "tile_u_trail": "sand_b", "tile_u_dirt": "straw", "tile_u_stone": "cracked", "tile_u_forest": "mixed_dark",
    # 이름을 부르는 곳이 아직 없는 바닥(에디터 팔레트용)
    "tile_n_grass_brown": "grass_brown", "tile_n_sand": "sand_c", "tile_n_stone_moss": "stone_moss", "tile_n_meadow_flower": "meadow_flower",
    "tile_n_leafy": "leafy", "tile_n_flower_a": "flower_a", "tile_n_flower_c": "flower_c",
}
# (이름 -> 그림, 배율 종류). 배율 종류는 SCALE 의 키: 월드에서 예전 그림과 비슷한 크기로 보이도록 키운다.
SPRITE_NAMES = {}
def _add(prefix, arts, kind, first=1):
    for i, a in enumerate(arts): SPRITE_NAMES["%s%d" % (prefix, first + i)] = (a, kind)
_add("tree_s", ["tree_lime", "tree_pink", "tree_green_a", "tree_green_b", "tree_whitebl", "tree_bloom_a"], "tree")
_add("tree_u", ["tree_big_g", "tree_big_r", "tree_col_l", "tree_col_r", "tree_leafy", "tree_lime2", "tree_birch_bl", "tree_bloom_b", "tree_teal", "tree_green_a"], "tree")
_add("tree_a", ["maple_gold_s", "maple_red_big", "maple_gold", "maple_red_b", "maple_red_c", "maple_orange_a", "maple_orange_b", "maple_red_s"], "tree")
_add("pine_k", ["bonsai_a", "bonsai_b", "bonsai_c", "tree_tall", "tree_small", "tree_small2", "tree_olive"], "pine")
_add("bush_s", ["bush_flower", "bush_white2", "bush_wide", "bush_white3", "bush_lime", "bush_whitefl", "bush_yellow"], "bush")
_add("bush_u", ["bush_p1", "bush_p2", "bush_p3", "bush_p4", "bush_p5", "bush_p6", "bush_tree_s", "bush_round", "bush_round2", "bush_limetree"], "bush")
_add("bush_k", ["bush_yellow", "bush_white2", "bush_lime", "bush_white3", "bush_wide"], "bush")
_add("rock_k", ["rock_s", "rock_b", "rock_cone", "rock_a", "rock_c"], "rock")
_add("house_k", ["house_red", "house_orange", "house_blue_a", "house_blue_b", "house_green"], "house")
_add("bamboo_", ["bamboo_a", "bamboo_b", "bamboo_c"], "bamboo", 0)
SPRITE_NAMES["bamboo_a"] = ("bamboo_a", "bamboo"); SPRITE_NAMES["bamboo_b"] = ("bamboo_b", "bamboo"); SPRITE_NAMES["bamboo_c"] = ("bamboo_c", "bamboo")
for k in ("bamboo_0", "bamboo_1", "bamboo_2"): SPRITE_NAMES.pop(k, None)
SPRITE_NAMES.update({
    "shop_alchemy": ("stall_purple", "stall"), "shop_armory": ("stall_brown", "stall"), "shop_cloth": ("stall_cloth", "stall"),
    "shop_general": ("stall_tan", "stall"), "shop_produce": ("stall_striped", "stall"), "shop_tavern": ("stall_yellow", "stall"),
    "training_yard": ("yard_a", "yard"), "training_camp": ("yard_b", "yard"),
    "lamp": ("lamp", "lamp"), "fence_h": ("fence", "fence"), "campfire": ("firebarrel", "campfire"), "crate": ("crate", "crate"),
    "flowers_a": ("flower_w", "flowers"), "flowers_b": ("flower_p", "flowers"), "sign": ("signboard", "sign"),
    # 이름을 부르는 곳이 아직 없는 소품
    "prop_bench": ("bench", "fence"), "prop_bench_bush": ("bench_bush", "bush"), "prop_brazier": ("brazier", "lamp"), "prop_notice": ("notice", "crate"),
    "prop_banner": ("banner", "lamp"), "prop_potions": ("potions", "flowers"), "wall_stone_a": ("wall_a", "tree"), "wall_stone_b": ("wall_b", "tree"),
})
SCALE = {"tree": 1.5, "pine": 1.4, "bush": 1.6, "rock": 1.3, "house": 1.55, "stall": 1.55, "yard": 1.45, "bamboo": 1.45, "lamp": 1.8, "fence": 1.75,
         "campfire": 1.2, "crate": 1.3, "flowers": 1.4, "sign": 0.95}
# 새 시트에 짝이 없어 기존 그림을 그대로 남기는 소품(props_kept.png)
KEPT = ["barrel", "well", "log", "stump", "mushrooms", "tuft"] + ["jar_k%d" % i for i in range(1, 10)]
