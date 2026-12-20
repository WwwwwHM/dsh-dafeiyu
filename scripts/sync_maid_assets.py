#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""从本机 dsh-pet 插件同步「蓝毛小女仆」素材到桌宠资源目录（desktop_pet/assets/webm 与 img）。

同步完成后如果动画有更新，再运行 `python scripts/extract_pet_frames.py` 重新生成桌宠的 PNG 帧序列。

用法：
    python scripts/sync_maid_assets.py [dsh-pet 包目录]

默认包目录：%USERPROFILE%/.dsh/profiles/desktop/node_modules/dsh-pet
依赖：Pillow（仅生成 maid.png / avatar.png 时需要）
"""
from __future__ import annotations

import os
import shutil
import sys
from collections import deque
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "desktop_pet" / "assets" / "webm"
IMG_DIR = ROOT / "desktop_pet" / "assets" / "img"
DEFAULT_PACKAGE = Path(os.environ.get("USERPROFILE", str(Path.home()))) / ".dsh" / "profiles" / "desktop" / "node_modules" / "dsh-pet"

# dsh-pet 动画名 -> 面板里使用的英文文件名
WEBM_MAP = {
    "待机呼吸休闲.webm": "idle.webm",
    "大口吃零食.webm": "feed.webm",
    "吃饭·碗饭.webm": "meal.webm",
    "期待开饭.webm": "expect.webm",
    "点击回应-开心跃动.webm": "happy.webm",
    "点击回应-害羞惊讶.webm": "shy.webm",
    "点击回应-挠痒咯咯笑.webm": "giggle.webm",
    "点击回应-元气挥手.webm": "wave.webm",
    "玩游戏气急败坏.webm": "combat.webm",
    "优雅女仆舞.webm": "dance.webm",
    "原地敲击桌面互动.webm": "tap.webm",
    "工作状态-思考冒泡.webm": "think.webm",
    "睡觉-开始.webm": "sleep_start.webm",
    "睡觉-循环.webm": "sleep_loop.webm",
    "睡觉-起来.webm": "sleep_end.webm",
}


def copy_webm(package: Path) -> None:
    """复制 dsh-pet 的全部 webm（中文原文件名，桌宠抽帧与动作菜单都按原名引用）。"""
    webm_dir = package / "assets" / "webm"
    copied = 0
    for src in sorted(webm_dir.glob("*.webm")):
        shutil.copyfile(src, OUT_DIR / src.name)
        copied += 1
    notice = webm_dir / "NOTICE.txt"
    if notice.exists():
        shutil.copyfile(notice, OUT_DIR / "NOTICE.txt")
    print(f"[ok] 已同步 {copied} 个 webm 动画到 {OUT_DIR}")


def copy_extra_assets(package: Path) -> None:
    """同步表情包（assets/memes）与点击音效（assets/sound/click-duck.wav，缩放到 0.5 音量）。"""
    assets = ROOT / "desktop_pet" / "assets"
    memes_src = package / "assets" / "memes"
    memes_dst = assets / "memes"
    if memes_src.is_dir():
        memes_dst.mkdir(parents=True, exist_ok=True)
        count = 0
        for src in sorted(memes_src.glob("*.png")):
            shutil.copyfile(src, memes_dst / src.name)
            count += 1
        print(f"[ok] 已同步 {count} 张表情包到 {memes_dst}")
    sound_src = package / "assets" / "sound" / "click-duck.wav"
    sound_dst = assets / "sound" / "click-duck.wav"
    if sound_src.exists():
        import struct
        import wave
        sound_dst.parent.mkdir(parents=True, exist_ok=True)
        with wave.open(str(sound_src), "rb") as w:
            params = w.getparams()
            frames = w.readframes(w.getnframes())
        if params.sampwidth == 2:
            samples = struct.unpack("<%dh" % (len(frames) // 2), frames)
            frames = struct.pack("<%dh" % len(samples), *[int(s * 0.5) for s in samples])
        with wave.open(str(sound_dst), "wb") as w:
            w.setparams(params)
            w.writeframes(frames)
        print(f"[ok] 已同步点击音效（0.5 音量）到 {sound_dst}")


def build_static_images(package: Path) -> None:
    try:
        from PIL import Image
    except Exception as exc:  # pragma: no cover
        print(f"[warn] 未安装 Pillow，跳过静态立绘生成：{exc}")
        return
    sheet_path = package / "assets" / "main-character.png"
    if not sheet_path.exists():
        print("[warn] 缺少 main-character.png，跳过静态立绘生成")
        return
    sheet = Image.open(sheet_path).convert("RGB")
    W, H = sheet.size
    left = sheet.crop((0, 0, int(W * 0.37), H))
    lw, lh = left.size
    px = left.load()

    def is_bg(r: int, g: int, b: int) -> bool:
        return r > 236 and g > 236 and b > 236 and max(r, g, b) - min(r, g, b) < 22

    visited = [[False] * lw for _ in range(lh)]
    dq: deque[tuple[int, int]] = deque()
    for x in range(lw):
        for y in (0, lh - 1):
            if is_bg(*px[x, y]):
                visited[y][x] = True
                dq.append((x, y))
    for y in range(lh):
        for x in (0, lw - 1):
            if not visited[y][x] and is_bg(*px[x, y]):
                visited[y][x] = True
                dq.append((x, y))
    while dq:
        x, y = dq.popleft()
        for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
            if 0 <= nx < lw and 0 <= ny < lh and not visited[ny][nx] and is_bg(*px[nx, ny]):
                visited[ny][nx] = True
                dq.append((nx, ny))

    rgba = Image.new("RGBA", (lw, lh), (0, 0, 0, 0))
    rp = rgba.load()
    for y in range(lh):
        for x in range(lw):
            r, g, b = px[x, y]
            if not visited[y][x]:
                rp[x, y] = (r, g, b, 255)
            else:
                edge = any(
                    0 <= nx < lw and 0 <= ny < lh and not visited[ny][nx]
                    for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1))
                )
                if edge:
                    a = max(0, min(255, int((255 - min(r, g, b)) * 1.6)))
                    rp[x, y] = (r, g, b, a)

    bbox = rgba.getbbox()
    if bbox:
        rgba = rgba.crop((max(0, bbox[0] - 12), max(0, bbox[1] - 12), min(lw, bbox[2] + 12), min(lh, bbox[3] + 12)))
    w, h = rgba.size
    scale = min(600 / w, 720 / h)
    rgba = rgba.resize((int(w * scale), int(h * scale)), Image.LANCZOS)
    IMG_DIR.mkdir(parents=True, exist_ok=True)
    rgba.save(IMG_DIR / "maid.png")

    mw, mh = rgba.size
    face = rgba.crop((int(mw * 0.06), int(mh * 0.02), int(mw * 0.94), int(mw * 0.90)))
    face_bg = Image.new("RGBA", face.size, (18, 75, 94, 255))
    face_bg.alpha_composite(face)
    face_bg.resize((160, 160), Image.LANCZOS).convert("RGB").save(IMG_DIR / "avatar.png")
    print("[ok] maid.png / avatar.png 已生成")


def main() -> None:
    package = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_PACKAGE
    if not package.exists():
        print(f"找不到 dsh-pet 目录：{package}")
        sys.exit(1)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    IMG_DIR.mkdir(parents=True, exist_ok=True)
    copy_webm(package)
    copy_extra_assets(package)
    build_static_images(package)
    print(f"完成，素材已输出到：{ROOT / 'desktop_pet' / 'assets'}")
    print("如果动画有更新，请再运行 `python scripts/extract_pet_frames.py` 重新生成桌宠雪碧图（desktop_pet/assets/frames）。")


if __name__ == "__main__":
    main()
