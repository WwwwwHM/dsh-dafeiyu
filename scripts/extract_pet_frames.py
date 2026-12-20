#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把 dsh-pet 的透明 WebM（VP9 alpha）解码成桌宠用的「雪碧图 + frames.json」。

每个动画输出一张雪碧图（desktop_pet/assets/frames/<动画名>.png，10 列网格），
frames.json 记录每个动画的裁剪框、在舞台里的偏移、帧数、fps、列数等。

用法：
    python scripts/extract_pet_frames.py                 # 重新生成 desktop_pet/assets/frames/
    python scripts/extract_pet_frames.py --fps 12 --scale 0.75 --only 待机呼吸休闲 东张西望

依赖：imageio-ffmpeg（自带 ffmpeg）、numpy、Pillow。
webm 来源目录：优先 desktop_pet/assets/webm，其次本机 dsh-pet 插件目录。
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

import numpy as np
from PIL import Image

try:
    import imageio_ffmpeg
except Exception as exc:  # pragma: no cover
    print("需要 imageio-ffmpeg：python -m pip install imageio-ffmpeg", exc)
    sys.exit(1)

ROOT = Path(__file__).resolve().parent.parent
WEBM_DIRS = [
    ROOT / "desktop_pet" / "assets" / "webm",
    Path(os.environ.get("USERPROFILE", str(Path.home())))
    / ".dsh" / "profiles" / "desktop" / "node_modules" / "dsh-pet" / "assets" / "webm",
]
OUT_DIR = ROOT / "desktop_pet" / "assets" / "frames"

# ---- 与 dsh-pet config.jsonc 一致的动画池（动作菜单 / 随机链 / 事件动画全部用得到）----
POOLS: dict[str, list[str]] = {
    "idle": ["待机呼吸休闲"],
    "turn": ["东张西望"],
    "drag": ["被鼠标拖拽悬空反馈"],
    "clicks": [
        "点击回应-开心跃动", "点击回应-害羞惊讶", "点击回应-傲娇生气",
        "点击回应-挠痒咯咯笑", "点击回应-元气挥手",
    ],
    "impacts": ["碰撞回应-眩晕扶额"],
    "moves": ["螃蟹走路", "原地漂浮踏步", "原地左转奔跑"],
    "小动作": [
        "悠闲哼歌", "超大伸懒腰", "原地敲击桌面互动", "原地重力下蹲压缩", "哈欠连天",
        "原地小憩沉眠", "女仆屈膝礼仪", "被吓一跳", "小幅度原地360度旋转展示",
        "偷吃零食被抓住", "用鲸鱼尾巴拍打地面", "打瞌睡被惊醒", "照镜子", "整体换装试色",
        "轻快记录", "写代码", "摇扇纳凉", "晨间刷牙",
    ],
    "玩耍": [
        "原地专心玩魔方", "原地蹲下玩玩具汽车", "鲸鱼吐泡泡特效", "原地跳跃抓碎头顶物品",
        "玩游戏气急败坏", "玩水枪", "小提琴演奏", "蓝鲸现世", "优雅女仆舞", "轻快摇摆舞",
        "可爱宅舞", "吹气球", "动物环绕", "放风筝", "拆礼物", "变鸽子", "扑克魔术",
        "抽陀螺", "吹笛子", "蝴蝶蜜蜂环绕头顶开花", "撸猫", "凭空生花", "骑木马",
        "三球抛接", "踢毽子", "下五子棋", "荡秋千",
    ],
    "吃什么": [
        "吃白饭", "大口吃零食", "吃Token", "吃早餐", "吃午餐", "吃晚餐", "吃冰淇淋融化",
        "吃大闸蟹", "吃糖葫芦", "吃长寿面", "吃西瓜", "涮火锅",
    ],
    "时节": [
        "被落叶淹没", "中秋赏月吃月饼", "堆雪人", "放烟花", "吃粽子", "吃年糕", "吃青团",
        "吃腊八粥", "吃重阳糕", "收红包", "写福字", "穿针乞巧", "舞狮头", "讨糖南瓜灯",
        "插茱萸赏菊", "放河灯", "萌化小幽灵", "装点圣诞树", "放孔明灯", "吃汤圆", "吃饺子",
    ],
    "文字": ["是啊，吃什么", "深度思考碎碎念"],
    "whisper": ["碎碎念-擦桌碎碎念", "碎碎念-发呆碎碎念", "碎碎念-对屏碎碎念"],
    "workStatus": [
        "工作状态-思考冒泡", "工作状态-忙碌点按", "工作状态-清点归档",
        "工作状态-原地踱步张望", "工作状态-雀跃庆祝", "工作状态-垂头叹气冒汗",
    ],
    "sleep": ["睡觉-开始", "睡觉-循环", "睡觉-起来"],
    "baifan": ["开心小跑", "侧身急躁跑", "期待开饭", "吃饭·碗饭", "吃饭团"],
}

# 循环播放的动画（其余按单次；运行时仍可自行指定是否循环）
LOOPS = {"待机呼吸休闲", "睡觉-循环", "工作状态-忙碌点按", "工作状态-思考冒泡",
         "工作状态-清点归档", "工作状态-原地踱步张望"}


def all_anim_names() -> list[str]:
    seen: list[str] = []
    for names in POOLS.values():
        for n in names:
            if n not in seen:
                seen.append(n)
    return seen


def find_webm(name: str) -> Path | None:
    for d in WEBM_DIRS:
        p = d / f"{name}.webm"
        if p.is_file():
            return p
    return None


def decode_rgba(ffmpeg: str, webm: Path, fps: int, width: int = 640, height: int = 360) -> np.ndarray:
    cmd = [
        ffmpeg, "-v", "error", "-c:v", "libvpx-vp9", "-i", str(webm),
        "-vf", f"fps={fps}", "-pix_fmt", "rgba", "-f", "rawvideo", "-",
    ]
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    frame_bytes = width * height * 4
    n = len(raw) // frame_bytes
    if n == 0:
        raise RuntimeError(f"解码失败：{webm.name}")
    return np.frombuffer(raw[: n * frame_bytes], dtype=np.uint8).reshape((n, height, width, 4))


def alpha_bbox(frames: np.ndarray, threshold: int = 16) -> tuple[int, int, int, int]:
    """所有帧 alpha>threshold 的并集包围盒 (x0, y0, x1, y1)。"""
    h, w = frames.shape[1], frames.shape[2]
    alpha = frames[:, :, :, 3]
    mask = alpha.max(axis=0) > threshold
    if not mask.any():
        return (0, 0, w, h)
    ys, xs = np.where(mask)
    return (int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--fps", type=int, default=12)
    parser.add_argument("--scale", type=float, default=0.75)
    parser.add_argument("--pad", type=int, default=2)
    parser.add_argument("--cols", type=int, default=10)
    parser.add_argument("--compress", type=int, default=6)
    parser.add_argument("--only", nargs="*", default=None, help="只抽这些动画（调试用，会保留其它已有雪碧图）")
    parser.add_argument("--skip-existing", action="store_true", help="跳过已存在的雪碧图（断点续跑）")
    args = parser.parse_args()

    ffmpeg = imageio_ffmpeg.get_ffmpeg_exe()
    names = args.only if args.only else all_anim_names()
    if not args.only and not args.skip_existing:
        if OUT_DIR.exists():
            shutil.rmtree(OUT_DIR)
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    meta_path = OUT_DIR / "frames.json"
    old_meta = None
    if (args.only or args.skip_existing) and meta_path.is_file():
        try:
            old_meta = json.loads(meta_path.read_text(encoding="utf-8"))
        except Exception:
            old_meta = None

    W, H = 640, 360
    anims: dict[str, dict] = {}
    if old_meta and args.skip_existing:
        anims.update(old_meta.get("anims", {}))

    # 先算全局包围盒：抽帧时逐个动画算自己的 bbox；为了让 offsets 一致，需要先知道所有动画的 bbox。
    # 两遍太慢，这里先把每个动画的裁剪帧写进雪碧图，并记下它自己的 bbox；最后统一算 global，只影响 ox/oy。
    pending: list[tuple[str, int, int, int, int, list[str]]] = []
    t_start = time.time()
    done = 0
    for name in names:
        if args.skip_existing and old_meta and name in old_meta.get("anims", {}) and (OUT_DIR / f"{name}.png").is_file():
            a = old_meta["anims"][name]
            pending.append((name, a["x"], a["y"], a["w"], a["h"], a.get("_cells", [])))
            continue
        webm = find_webm(name)
        if webm is None:
            print(f"[跳过] 找不到 {name}.webm")
            continue
        t0 = time.time()
        frames = decode_rgba(ffmpeg, webm, args.fps)
        x0, y0, x1, y1 = alpha_bbox(frames)
        x0 = max(0, x0 - args.pad)
        y0 = max(0, y0 - args.pad)
        x1 = min(W, x1 + args.pad)
        y1 = min(H, y1 + args.pad)
        cw, ch = x1 - x0, y1 - y0
        ow = max(1, int(round(cw * args.scale)))
        oh = max(1, int(round(ch * args.scale)))
        count = int(frames.shape[0])
        cols = max(1, min(args.cols, count))
        rows = (count + cols - 1) // cols
        sheet = Image.new("RGBA", (cols * ow, rows * oh), (0, 0, 0, 0))
        for i in range(count):
            img = Image.fromarray(frames[i], mode="RGBA").crop((x0, y0, x1, y1))
            if (ow, oh) != (cw, ch):
                img = img.resize((ow, oh), Image.LANCZOS)
            sheet.paste(img, ((i % cols) * ow, (i // cols) * oh))
        sheet_path = OUT_DIR / f"{name}.png"
        sheet.save(sheet_path, compress_level=args.compress)
        anims[name] = {
            "loop": name in LOOPS,
            "fps": args.fps,
            "count": count,
            "cols": cols,
            "rows": rows,
            "x": x0, "y": y0, "w": cw, "h": ch,
            "ow": ow, "oh": oh,
            "sheet": sheet_path.name,
        }
        pending.append((name, x0, y0, cw, ch, []))
        done += 1
        print(f"  [{done:3d}/{len(names)}] {name}  {count} 帧  {count/args.fps:.1f}s  "
              f"bbox=({x0},{y0},{cw},{ch}) -> {ow}x{oh}  {sheet_path.stat().st_size//1024}KB  "
              f"{time.time()-t0:.1f}s", flush=True)

    if not pending:
        print("没有可提取的动画")
        sys.exit(1)

    # 全局并集包围盒（含 padding），所有动画共用一块舞台
    gx0 = max(0, min(p[1] for p in pending) - args.pad)
    gy0 = max(0, min(p[2] for p in pending) - args.pad)
    gx1 = min(W, max(p[1] + p[3] for p in pending) + args.pad)
    gy1 = min(H, max(p[2] + p[4] for p in pending) + args.pad)
    for name, x0, y0, cw, ch, _ in pending:
        if name not in anims:
            continue
        a = anims[name]
        a["ox"] = int(round((x0 - gx0) * args.scale))
        a["oy"] = int(round((y0 - gy0) * args.scale))
    meta = {
        "fps": args.fps,
        "scale": args.scale,
        "srcWidth": W,
        "srcHeight": H,
        "global": {"x": gx0, "y": gy0, "w": gx1 - gx0, "h": gy1 - gy0},
        "anims": anims,
    }
    meta_path.write_text(json.dumps(meta, ensure_ascii=False, indent=1), encoding="utf-8")
    total_bytes = sum((OUT_DIR / a["sheet"]).stat().st_size for a in anims.values() if (OUT_DIR / a["sheet"]).is_file())
    gw = int(round((gx1 - gx0) * args.scale))
    gh = int(round((gy1 - gy0) * args.scale))
    print(f"完成：{len(anims)} 个动画，总大小 {total_bytes / 1024 / 1024:.1f} MB，用时 {time.time()-t_start:.0f}s")
    print(f"舞台尺寸：{gw}x{gh}（原始 640x360 的 global bbox = {meta['global']}）")


if __name__ == "__main__":
    main()
