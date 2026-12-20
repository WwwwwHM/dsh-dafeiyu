# -*- coding: utf-8 -*-
"""生成大肥鱼农夫外观的自定义像素素材（女仆装 + 鲸鳍兽耳 + 蓝渐变长发 + 鲸鱼尾）：
   - fish_hair.png   16x96 三方向发型（自上而下：正面 down / 侧面 right / 背面 up）
                     注意原版 FarmerRenderer 的取图顺序：facing 2(down)→第 1 带(0..31)，facing 1(right)→第 2 带(32..63)，
                     facing 0(up)→第 3 带(64..95)；左向由第 2 带水平翻转。这里直接按游戏取图顺序存放！
   - fish_shirt.png  8x32 四方向上衣（自上而下：背面 / 右侧 / 左侧 / 正面），白围裙 + 蓝蝴蝶结 + 水手女仆上衣
   - fish_tail.png   24x80 四方向鲸鱼尾（自上而下：正面 / 右侧 / 背面 / 左侧），由 FishTailRenderer 用 Harmony 画在农夫身后
   输出到 Dafeiyu.Stardew/assets/ 并生成按游戏实际偏移与层级合成的放大预览图。
用法：python scripts/make_fish_sprites.py
"""
from __future__ import annotations
import json
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
MOD_ASSETS = ROOT / "Dafeiyu.Stardew" / "assets"
PREVIEW_DIR = Path(r"E:\Cache\Temp\opencode\dafeiyu-stardew\texprev")

# 冷白瓷肌（3x1 调色板，依次：暗部/中间色/高光），写进 skinColors 的第 1 号肤色行（仅鱼鱼自己用这个肤色）
SKIN_TONE_INDEX = 1
SKIN_TONE = [
    (166, 112, 136, 255),   # 暗部（代替原版的深酒红勾线）
    (242, 203, 204, 255),   # 中间阴影
    (255, 236, 230, 255),   # 高光：白皙偏暖的白皮肤
]

PALETTE = {
    ".": (0, 0, 0, 0),
    # 头发：深海蓝 → 亮蓝 → 青蓝渐变
    "k": (24, 28, 64, 255),      # 深靛轮廓
    "D": (28, 38, 86, 255),      # 最暗发
    "d": (36, 58, 124, 255),     # 暗发
    "B": (50, 92, 188, 255),     # 主蓝
    "b": (72, 130, 226, 255),    # 亮蓝
    "C": (96, 168, 240, 255),    # 青蓝
    "L": (168, 222, 254, 255),   # 高光
    "T": (66, 184, 232, 255),    # 发梢水青
    "t": (126, 226, 250, 255),   # 发梢亮青
    # 女仆发带 / 围裙 / 领子
    "W": (255, 255, 255, 255),   # 纯白
    "w": (222, 232, 250, 255),   # 白阴影
    "g": (162, 184, 226, 255),   # 白深阴影 / 描边
    # 鳍耳
    "F": (50, 104, 198, 255),    # 鳍外缘
    "f": (112, 176, 240, 255),   # 鳍中段
    "e": (206, 240, 252, 255),   # 鳍内侧高光
    # 腮红
    "p": (255, 172, 188, 255),
    # 深蓝女仆裙
    "K": (20, 24, 56, 255),      # 裙轮廓
    "N": (34, 44, 96, 255),      # 深蓝裙
    "n": (54, 74, 146, 255),     # 裙亮部
    # 蝴蝶结 / 金边
    "R": (34, 64, 150, 255),
    "S": (56, 114, 222, 255),
    "s": (116, 172, 248, 255),
    "Y": (248, 208, 112, 255),
}

# ============ 头发：正面（down，png 第 1 带 0..31）16x32 ============
# 游戏里 hair 图层从 cell y+1 开始画：png 第 r 行显示在 cell 第 r+1 行。
# 所以脸部开口在 png 第 11..14 行（对应 cell 第 12..15 行，眼睛在 cell 12..13 行）。
HAIR_DOWN = [
    "................",  # 0
    "..........k.....",  # 1  小呆毛
    ".........bLk....",  # 2
    "...W.W.WW.W.W...",  # 3  发带花边（）
    ".gWWWwWWWWwWWWg.",  # 4  白色女仆发带
    "..wWwWwWWwWwWw..",  # 5  发带下沿荷叶边
    ".kBBLLBBBBLLBBk.",  # 6  头顶
    ".kBBbLBBBBLbBBk.",  # 7
    ".kBbbBBBBBBbbBk.",  # 8
    ".kBbBBDBBBDBbBk.",  # 9  刘海分缝
    ".kBBDBbBBbBDBBk.",  # 10 刘海下沿
    ".kBBb......bBBk.",  # 11 脸（cell 12 行）：中间 6 列留空给眼睛
    ".kBbb......bbBk.",  # 12 脸（cell 13 行）
    ".kBbp......pbBk.",  # 13 脸（cell 14 行）：腮红
    ".kBb........bBk.",  # 14 下巴两侧
    ".kBb........bBk.",  # 15 两侧鬓发/长发
    ".kBb........bBk.",  # 16
    ".kBb........bBk.",  # 17
    ".kBb........bBk.",  # 18
    ".kBC........CBk.",  # 19 两侧长发开始向青蓝渐变
    ".kCt........tCk.",  # 20
    ".kCtKNWWWWnKtCk.",  # 21 腰线（cell 22 行）：两侧发缕 + 白围裙腰带（盖住原版露腰缝）
    ".ktCKNWWWWnKCtk.",  # 22 围裙继续
    ".ktKNnWWWWnNKtk.",  # 23 裙摆开始外扩，发梢点在裙边
    "..KNNnWWWWnNNK..",  # 24 深蓝裙 + 白围裙
    "..KNNnWwwWnNNK..",  # 25 围裙阴影
    ".KNNNNnWWnNNNNK.",  # 26 裙摆加宽
    ".KNNNnWwwWnNNNK.",  # 27
    ".KNNWWwWWwWWwNK.",  # 28 白色荷叶边裙摆
    "..KWWwWWWWwWWK..",  # 29 白色花边下沿（cell 30 行）
    "................",  # 30 露出小皮鞋
    "................",  # 31
]

# ============ 头发：背面（up，png 第 3 带 64..95）16x32 ============
HAIR_UP = [
    "................",  # 0
    "..........k.....",  # 1
    ".........bLk....",  # 2
    "...W.W.WW.W.W...",  # 3
    ".gWWWwWWWWwWWWg.",  # 4
    "..wWwWwWWwWwWw..",  # 5
    ".kBBLLBBBBLLBBk.",  # 6
    ".kBBbBBBBBBbBBk.",  # 7
    "kBBbBBBBBBBBbBBk",  # 8  后脑勺 + 宽发
    "kBBBBBBBBBBBBBBk",  # 9
    "kBBbBBBBBBBBbBBk",  # 10
    "kBbBBBBBBBBBBbBk",  # 11
    "kBbBBBBBBBBBBbBk",  # 12
    "kBbBBBBBBBBBBbBk",  # 13
    "kBBbBBBBBBBBbBBk",  # 14
    "kBBbBBBBBBBBbBBk",  # 15
    "kBBbBBBBBBBBbBBk",  # 16
    ".kBBBBBBBBBBBBk.",  # 17
    ".kBbBBBBBBBBbBk.",  # 18
    ".kBbBWWBBWWBbBk.",  # 19 腰后白色蝴蝶结（上沿）
    ".kBBWWSssSWWBBk.",  # 20 白色蝴蝶结 + 蓝色结心
    ".kBBwwRssRwwBBk.",  # 21 蝴蝶结阴影
    ".kBBBBBBBBBBBBk.",  # 22
    "..kBbBBBBBBbBk..",  # 23
    "..kBbBBBBBBbBk..",  # 24
    "..kBCBBBBBBCBk..",  # 25 长发渐变成水青
    "..kCtBBBBBBtCk..",  # 26
    ".KNNNttBBttNNNK.",  # 27 背后露出的深蓝裙 + 中间发梢
    ".KNWwWWttWWwWNK.",  # 28 白色荷叶边裙摆 + 发梢尖
    "..KWWwWWWWwWWK..",  # 29 白色花边下沿（cell 30 行）
    "................",  # 30 露出小皮鞋
    "................",  # 31
]

# ============ 头发：侧面（right，png 第 2 带 32..63；左向由游戏水平翻转）16x32 ============
# 面朝右：后脑勺长发在左，脸在右（眼睛在 cell col 7..10）
HAIR_SIDE = [
    "................",  # 0
    ".....k..........",  # 1  呆毛
    "....bLk.........",  # 2
    "...W.W.WW.W.W...",  # 3  发带花边
    ".gWWWwWWWWwWWWg.",  # 4  白色女仆发带
    "..wWwWwWWwWwWw..",  # 5  荷叶边
    ".kBBLLBBBBLLBBk.",  # 6  头顶
    ".kBBbBBBBBBbBBk.",  # 7
    ".FkBBbBBBBBBbBk.",  # 8  鳍耳（后脑左侧）
    "fFkBBbBBBBBBbBk.",  # 9
    ".fkBBBBBBBBBBbBk",  # 10 刘海顶部（cell 11 行）
    ".kBbBB......bBk.",  # 11 脸（cell 12 行）：后面长发 + 前面刘海，中间留空给眼睛
    ".kBbB.......bBk.",  # 12 脸（cell 13 行）
    ".kBbBB......bBk.",  # 13 脸颊（cell 14 行）
    ".kBbBB......bBk.",  # 14 下巴（cell 15 行）
    ".kBbBB......bBk.",  # 15 长发
    ".kBbBB......bBk.",  # 16
    ".kBbBB......bBk.",  # 17
    ".kBbBB......bBk.",  # 18
    ".kBCCB......bBk.",  # 19 渐变
    ".kBCCC......CBk.",  # 20
    ".kBCtKNNWWWWtCk.",  # 21 腰线：后面长发 + 深蓝裙 + 前面白围裙
    ".kBCtKNNWWwWtCk.",  # 22
    ".kCtKNNnWWWWntk.",  # 23 裙摆外扩
    "..KNNnWWWWnNNK..",  # 24
    "..KNNnWwwWnNNK..",  # 25
    ".KNNNNnWWnNNNNK.",  # 26
    ".KNNNnWwwWnNNNK.",  # 27
    ".KNNWWwWWwWWwNK.",  # 28 白色荷叶边裙摆
    "..KWWwWWWWwWWK..",  # 29 白色花边下沿（cell 30 行）
    "................",  # 30 露出小皮鞋
    "................",  # 31
]

# ============ 上衣：8x8 四方向（自上而下：up / right / left / down） ============
# 注意：原版 ApplySleeveColor 会取 SHIRT_UP 左列 (col 0, row 2/3/4) 作为袖子三档明暗色，
# 所以 SHIRT_UP 的 col0 行的颜色 = 白泡泡袖的亮/中/暗。
SHIRT_UP = [
    "KNnnnnK.",  # row0 后领
    "WwWWWWw.",  # row1
    "WWnnNNww",  # row2  [col0]=W: 白泡泡袖亮
    "wWnnnNWK",  # row3  [col0]=w: 白袖子中
    "gKnWWnKg",  # row4  [col0]=g: 白袖子暗；腰后白蝴蝶结
    "nWnWWnwn",  # row5
    "nNWWWWNn",  # row6
    "KNNNNNNK",  # row7
]
SHIRT_RIGHT = [
    ".KnnnnK.",
    ".nWwWWn.",
    "nWnnNNWw",
    "nWnnnNWw",
    "nNnnWWWn",  # 侧身：白围裙在右前
    "nNnnWWWn",
    "KNnWWWnK",
    "KNNNNNNK",
]
SHIRT_LEFT = ["".join(reversed(r)) for r in SHIRT_RIGHT]
SHIRT_DOWN = [
    ".KWWWWK.",  # row0 白领子
    "KWnnnnWK",  # row1 深蓝领口
    "KWSssSWK",  # row2 蓝蝴蝶结
    "KWnYYnWK",  # row3 金色结
    "nKWWWWKn",  # row4 白围裙胸片
    "nNWWWWwn",  # row5
    "KNnWWnNK",  # row6
    "KNNNNNNK",  # row7 深蓝裙边
]

# ============ 鲸鱼尾：24x20 画布（down / up / right；left 由 right 镜像） ============
# 尾巴由 FishTailRenderer 画在农夫身后（base 层之下），根部和身体重叠的部分会被挡住，
# 露出来的是身侧/身后的尾柄和尾鳍。
# 侧面视角（面朝右）：鲸鱼尾从腰后自然垂下、沿身后（左侧）垂到裙摆下方，尾鳍在底部向两侧展开成两瓣。
# 这是放在 24x20 画布 (3,8) 处的 11x12 局部图（农夫 cell 左上在画布偏移 (-8,14)）：
#   列 idx0..10 对应 cell x = idx - 5（-5..+5）；行 r=0..11 对应 cell y = 22 + r（22..33）。
# x<=0 的部分在身体轮廓左侧露出；x>=1 的尾根被身体挡住，形成“从腰后长出、垂在身后”的效果。
TAIL_SIDE_GRID = [
    "......kdBk.",  # cell y22：尾根（藏在身体后面）
    "....kdBbk..",  # y23 从腰后探出
    "...kBbbk...",  # y24
    "...kBbBk...",  # y25
    "...kCbbk...",  # y26
    "..kCbbk....",  # y27 向后（左）弯一点
    "..kCbBk....",  # y28
    "..ktLbk....",  # y29 接近底部开始变水青
    ".kCttLbBk..",  # y30 尾鳍开始展开
    "ktLbbBBtk..",  # y31 尾鳍最宽（在裙摆下方）
    "ktL...Ltk..",  # y32 两瓣之间的 V 形缺口
    "kt.....tk..",  # y33 鳍尖
]
TAIL_DOWN = [
    "........................",  # 0
    "............kk...kk.....",  # 1
    "...........kLLk.kLtk....",  # 2
    "..........kLbBkkbBBk....",  # 3
    "..........kLBbBBBBbBk...",  # 4
    "...........kbBBBBbBBk...",  # 5
    "............kkbBBBBk....",  # 6
    "....kk........kBBbk.....",  # 7
    "...kBbk......kbBBk......",  # 8
    "..kBbBkkkkkkkbBBk.......",  # 9
    "..kBBbBBBBBBBBbk........",  # 10
    "...kkbBBBBBBbkk.........",  # 11
    ".....kkkkkkk............",  # 12
    "........................",  # 13
    "........................",  # 14
    "........................",  # 15
    "........................",  # 16
    "........................",  # 17
    "........................",  # 18
    "........................",  # 19
]
TAIL_UP = [
    "........................",  # 0
    "............kk...kk.....",  # 1
    "...........kLLk.kLtk....",  # 2
    "..........kLbBkkbBBk....",  # 3
    "..........kLBbBBBBbBk...",  # 4
    "...........kbBBBBbBBk...",  # 5
    "............kkbBBBBk....",  # 6
    "....kk........kBBbk.....",  # 7
    "...kBbk......kbBBk......",  # 8
    "..kBbBkkkkkkkbBBk.......",  # 9
    "..kBBbBBBBBBBBbk........",  # 10
    "...kkbBBBBBBbkk.........",  # 11
    ".....kkkkkkk............",  # 12
    "........................",  # 13
    "........................",  # 14
    "........................",  # 15
    "........................",  # 16
    "........................",  # 17
    "........................",  # 18
    "........................",  # 19
]

# ============ 背面视角的鲸鱼尾（叠加在 HAIR_UP 上的 16x10 图层，对应 png 第 22..31 行） ============
# 从腰后白色蝴蝶结下方垂下、中线下摆展开成两瓣尾鳍（左右对称 + 中间 V 形缺口），而不是从身侧伸出来。
# 因为背面头发层（Hair）画在衬衣/裙摆之上、手臂之下，直接叠在头发贴图里就能自然盖在裙子上且不穿模。
TAIL_BACK_OVERLAY = [
    ".....kdBbBk.....",  # image row 22 (cell 23)：尾根从蝴蝶结下方垂下
    ".....kBbbBk.....",  # 23
    ".....kBbCbk.....",  # 24
    ".....kCbCbk.....",  # 25
    "..kCtbbBBbbtCk..",  # 26 尾鳍开始向两侧展开
    ".kCtLbbBBbbLtCk.",  # 27 尾鳍最宽处
    ".ktLbbk..kbbLtk.",  # 28 左右两瓣分开，中间 V 形缺口
    ".ktLbk....kbLtk.",  # 29
    ".ktLk......kLtk.",  # 30 鳍尖渐变到浅水青
    "..kt........tk..",  # 31 尾鳍尖端
]


def band(rows: list[str], w: int) -> Image.Image:
    if w == 16:
        assert len(rows) == 32, (len(rows), rows[:2])
    elif w == 8:
        assert len(rows) == 8, (len(rows), rows[:2])
    im = Image.new("RGBA", (w, len(rows)), (0, 0, 0, 0))
    for y, row in enumerate(rows):
        assert len(row) == w, f"row {y} len {len(row)} != {w}: {row!r}"
        for x, ch in enumerate(row):
            if ch == ".":
                continue
            im.putpixel((x, y), PALETTE[ch])
    return im


def pick(big: Image.Image, x: int, y: int, cw: int, ch: int) -> Image.Image:
    return big.crop((x, y, x + cw, y + ch)).copy()


def main() -> None:
    hair_down = band(HAIR_DOWN, 16)
    hair_side = band(HAIR_SIDE, 16)
    hair_up = band(HAIR_UP, 16)
    # 背面视角鲸鱼尾：叠到背面头发层上（png 第 22..31 行，即 cell 第 23..32 行）
    for i, row in enumerate(TAIL_BACK_OVERLAY):
        assert len(row) == 16, f"TAIL_BACK_OVERLAY row {i} len {len(row)}"
        y = 22 + i
        for x, ch in enumerate(row):
            if ch != ".":
                hair_up.putpixel((x, y), PALETTE[ch])
    # 原版取图顺序：down(0..31) / right(32..63) / up(64..95)
    hair = Image.new("RGBA", (16, 96), (0, 0, 0, 0))
    hair.paste(hair_down, (0, 0))
    hair.paste(hair_side, (0, 32))
    hair.paste(hair_up, (0, 64))

    shirt_up = band(SHIRT_UP, 8)
    shirt_right = band(SHIRT_RIGHT, 8)
    shirt_left = band(SHIRT_LEFT, 8)
    shirt_down = band(SHIRT_DOWN, 8)
    shirt = Image.new("RGBA", (8, 32), (0, 0, 0, 0))
    shirt.paste(shirt_up, (0, 0))
    shirt.paste(shirt_right, (0, 8))
    shirt.paste(shirt_left, (0, 16))
    shirt.paste(shirt_down, (0, 24))

    tail_right = Image.new("RGBA", (24, 20), (0, 0, 0, 0))
    side_grid = band(TAIL_SIDE_GRID, 11)
    assert side_grid.size == (11, 12)
    tail_right.alpha_composite(side_grid, (3, 8))
    tail_left = tail_right.transpose(Image.FLIP_LEFT_RIGHT)
    tail_down = band(TAIL_DOWN, 24)
    tail_up = band(TAIL_UP, 24)
    tail = Image.new("RGBA", (24, 80), (0, 0, 0, 0))
    tail.paste(tail_down, (0, 0))
    tail.paste(tail_right, (0, 20))
    tail.paste(tail_up, (0, 40))
    tail.paste(tail_left, (0, 60))

    MOD_ASSETS.mkdir(parents=True, exist_ok=True)
    hair.save(MOD_ASSETS / "fish_hair.png")
    shirt.save(MOD_ASSETS / "fish_shirt.png")
    tail.save(MOD_ASSETS / "fish_tail.png")
    skin = Image.new("RGBA", (3, 1), (0, 0, 0, 0))
    for sx, col in enumerate(SKIN_TONE):
        skin.putpixel((sx, 0), col)
    skin.save(MOD_ASSETS / "fish_skin.png")
    print("saved", MOD_ASSETS / "fish_hair.png", MOD_ASSETS / "fish_shirt.png", MOD_ASSETS / "fish_tail.png", MOD_ASSETS / "fish_skin.png")

    # ---- 按游戏真实层级与偏移合成预览 ----
    dump = Path(r"F:\Code\dsh-dafeiyu\data\texdump")
    if not (dump / "dims.json").exists():
        print("no texdump, skip preview")
        return
    dims = {x["name"].split("/")[-1]: x for x in json.loads((dump / "dims.json").read_text(encoding="utf-8")) if "file" in x}

    def load(name: str) -> Image.Image:
        info = dims[name]
        return Image.frombytes("RGBA", (info["w"], info["h"]), (dump / info["file"]).read_bytes())

    base = load("farmer_girl_base")
    pants = load("pants")

    def recolor_skin(img: Image.Image) -> Image.Image:
        """把预览里的原版 0 号肤色（深色/中间/高光）换成鱼鱼用的冷白瓷肌。"""
        src = [(107, 0, 58), (224, 107, 101), (249, 174, 137)]
        out = img.copy()
        for y in range(out.height):
            for x in range(out.width):
                r, g, b, a = out.getpixel((x, y))
                if a == 0:
                    continue
                for i, c in enumerate(src):
                    if (r, g, b) == c:
                        out.putpixel((x, y), SKIN_TONE[i])
                        break
        return out

    def tint(img: Image.Image, color: tuple[int, int, int]) -> Image.Image:
        r, g, b, a = img.split()
        r = r.point(lambda v: v * color[0] // 255)
        g = g.point(lambda v: v * color[1] // 255)
        b = b.point(lambda v: v * color[2] // 255)
        return Image.merge("RGBA", (r, g, b, a))

    def compose(facing: str) -> Image.Image:
        """画布 48x40，农夫 16x32 cell 放在 (16,4)。"""
        CW, CH = 48, 40
        OX, OY = 16, 4
        canvas = Image.new("RGBA", (CW, CH), (0, 0, 0, 0))

        def put(img: Image.Image, dx: int, dy: int) -> None:
            layer = Image.new("RGBA", (CW, CH), (0, 0, 0, 0))
            layer.alpha_composite(img, (OX + dx, OY + dy))
            canvas.alpha_composite(layer)

        # 1) 尾巴（在身体后面）：背面视角的尾巴已画在 HAIR_UP 里，居中垂下，不再从身侧伸出
        if facing == "down":
            put(tail.crop((0, 0, 24, 20)), 5, 13)
        elif facing == "right":
            put(tail.crop((0, 20, 24, 40)), -8, 14)
        elif facing == "left":
            put(tail.crop((0, 60, 24, 80)), 0, 14)

        # 2) 身体（idle：down=frame0 / right=frame6 / up=frame12），预览里换成鱼鱼的白皮肤
        if facing == "down":
            put(recolor_skin(pick(base, 0, 0, 16, 32)), 0, 0)
        elif facing == "right":
            put(recolor_skin(pick(base, 0, 32, 16, 32)), 0, 0)
        elif facing == "up":
            put(recolor_skin(pick(base, 0, 64, 16, 32)), 0, 0)
        else:
            put(recolor_skin(pick(base, 0, 32, 16, 32)).transpose(Image.FLIP_LEFT_RIGHT), 0, 0)

        # 3) 长裙（pants 索引 2 女性块，染成深蓝）
        pants_color = (38, 50, 110)
        if facing == "down":
            pr = pick(pants, 480, 0, 16, 32)
        elif facing == "right":
            pr = pick(pants, 480, 32, 16, 32)
        elif facing == "up":
            pr = pick(pants, 480, 64, 16, 32)
        else:
            pr = pick(pants, 480, 32, 16, 32).transpose(Image.FLIP_LEFT_RIGHT)
        put(tint(pr, pants_color), 0, 0)

        # 4) 上衣：8x8 贴到 cell (4,14)
        sh_y = {"down": 24, "right": 8, "up": 0, "left": 16}[facing]
        sh = shirt.crop((0, sh_y, 8, sh_y + 8))
        if facing == "left":
            # 游戏里左向 = 第 3 带(16..23)水平翻转；而 left 带已是 right 的镜像，再翻回去仍是 right，
            # 与“整个右向画面水平镜像”一致，这里直接合成时会用 right 的镜像，不需要额外翻转。
            sh = shirt.crop((0, 8, 8, 16))
        put(sh, 4, 14)

        # 5) 头发：三带顺序 down/right/up，贴到 cell (0,1)
        if facing in ("down", "right", "up"):
            hy = {"down": 0, "right": 32, "up": 64}[facing]
        else:
            hy = 32
        hc = hair.crop((0, hy, 16, hy + 32))
        if facing == "left":
            hc = hc.transpose(Image.FLIP_LEFT_RIGHT)
        put(hc, 0, 1)
        return canvas

    composed = {f: compose(f) for f in ("down", "right", "up", "left")}
    # 左向校验：游戏里左向就是右向整帧水平镜像，这里直接用右向镜像更准确
    right_mirror = Image.new("RGBA", composed["right"].size, (0, 0, 0, 0))
    right_mirror.alpha_composite(composed["right"].transpose(Image.FLIP_LEFT_RIGHT))
    composed["left"] = right_mirror

    # 拼图：4 个方向 + 裁切紧凑显示
    scale = 8
    cell_w, cell_h = 48 * scale, 40 * scale
    pad = 18
    canvas = Image.new("RGBA", (4 * (cell_w + pad) + 20, cell_h + 56), (42, 44, 52, 255))
    dr = ImageDraw.Draw(canvas)
    for i, facing in enumerate(("down", "right", "up", "left")):
        bg = Image.new("RGBA", (48, 40), (84, 128, 86, 255))
        bg.alpha_composite(composed[facing])
        big = bg.resize((cell_w, cell_h), Image.NEAREST)
        x = 10 + i * (cell_w + pad)
        canvas.paste(big, (x, 38))
        dr.text((x + 6, 14), facing, fill=(255, 255, 0, 255))
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    canvas.save(PREVIEW_DIR / "fish_preview.png")
    for facing, comp in composed.items():
        bg = Image.new("RGBA", (48, 40), (84, 128, 86, 255))
        bg.alpha_composite(comp)
        bg.resize((48 * 12, 40 * 12), Image.NEAREST).save(PREVIEW_DIR / f"fish_{facing}.png")
    # 单独导出 16x32 三方向表检查用
    sheet = Image.new("RGBA", (16 * 4, 32 * 3), (60, 60, 60, 255))
    for i, im in enumerate((hair_down, hair_side, hair_up)):
        tmp = Image.new("RGBA", (16, 32), (60, 60, 60, 255))
        tmp.alpha_composite(im)
        sheet.paste(tmp, (i * 16, 0))
    for i, im in enumerate((shirt_up, shirt_right, shirt_left, shirt_down)):
        tmp = Image.new("RGBA", (8, 8), (60, 60, 60, 255))
        tmp.alpha_composite(im)
        sheet.paste(tmp, (i * 8, 34))
    sheet.resize((sheet.width * 6, sheet.height * 6), Image.NEAREST).save(PREVIEW_DIR / "fish_sheet.png")
    print("saved previews to", PREVIEW_DIR)


if __name__ == "__main__":
    main()
