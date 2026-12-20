# -*- coding: utf-8 -*-
"""大肥鱼 Computer Use（参考开源项目 Freefall 的「看屏幕 → 输出命令行指令 → 安全闸门 → 执行 → 再看屏幕」架构）。

特点：
- 屏幕截图（缩放到 1280 宽 JPEG）+ 当前配置的多模态大模型规划；
- 规划模型只输出命令行指令（click / type / press / scroll / drag / open / wait / say / done ...），
  坐标一律使用「截图里的像素坐标」，执行器换算成真实屏幕坐标；
- 安全闸门：危险操作（密码/付款/删除/发送消息/卸载/关机等）暂停并向主人确认（确认 / 取消）；
- 实时停止：接口 /api/computer/stop、对话说「停止电脑操作」、或连按两次 Esc；
- 即时指令（不经过模型）：点击 X Y、输入 xxx、按 ctrl+s、滚动 向下 3、打开 记事本/网址、截屏 等；
- 每步记录耗时（观察 / 模型推理 / 执行）到 data/cu_log.jsonl，状态写到 data/cu_state.json 供桌宠展示。
"""
from __future__ import annotations

import base64
import ctypes
import io
import json
import os
import re
import subprocess
import threading
import time
import webbrowser
from datetime import datetime
from pathlib import Path
from typing import Any, Callable

try:
    from PIL import Image, ImageGrab
except Exception:  # pragma: no cover
    Image = None
    ImageGrab = None

# ---------------------------------------------------------------------------
# Win32 基础
# ---------------------------------------------------------------------------
user32 = ctypes.windll.user32

try:
    # 让坐标以物理像素为准（避免高 DPI 缩放下 SetCursorPos 偏移）
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    try:
        user32.SetProcessDPIAware()
    except Exception:
        pass

MOUSEEVENTF_LEFTDOWN = 0x0002
MOUSEEVENTF_LEFTUP = 0x0004
MOUSEEVENTF_RIGHTDOWN = 0x0008
MOUSEEVENTF_RIGHTUP = 0x0010
MOUSEEVENTF_MIDDLEDOWN = 0x0020
MOUSEEVENTF_MIDDLEUP = 0x0040
MOUSEEVENTF_WHEEL = 0x0800
MOUSEEVENTF_HWHEEL = 0x01000
KEYEVENTF_EXTENDEDKEY = 0x0001
KEYEVENTF_KEYUP = 0x0002
VK_ESCAPE = 0x1B

EXTENDED_VKS = {
    0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x2C, 0x90,
}

VK_MAP: dict[str, int] = {
    "ctrl": 0x11, "control": 0x11, "alt": 0x12, "shift": 0x10, "win": 0x5B, "cmd": 0x5B,
    "meta": 0x5B, "super": 0x5B, "enter": 0x0D, "return": 0x0D, "esc": 0x1B, "escape": 0x1B,
    "tab": 0x09, "space": 0x20, "spacebar": 0x20, "backspace": 0x08, "bksp": 0x08,
    "delete": 0x2E, "del": 0x2E, "insert": 0x2D, "ins": 0x2D, "home": 0x24, "end": 0x23,
    "pageup": 0x21, "pgup": 0x21, "pagedown": 0x22, "pgdn": 0x22, "up": 0x26, "down": 0x28,
    "left": 0x25, "right": 0x27, "arrowup": 0x26, "arrowdown": 0x28, "arrowleft": 0x25,
    "arrowright": 0x27, "capslock": 0x14, "printscreen": 0x2C, "prtsc": 0x2C, "pause": 0x13,
    "volumeup": 0xAF, "volumedown": 0xAE, "volumemute": 0xAD, "plus": 0xBB, "minus": 0xBD,
    "comma": 0xBC, "period": 0xBE, "slash": 0xBF, "backslash": 0xDC, "semicolon": 0xBA,
    "equals": 0xBB, "grave": 0xC0,
    "回车": 0x0D, "空格": 0x20, "退出": 0x1B, "取消": 0x1B, "制表符": 0x09, "删除": 0x2E,
    "退格": 0x08, "上": 0x26, "下": 0x28, "左": 0x25, "右": 0x27,
}
for _i in range(1, 13):
    VK_MAP[f"f{_i}"] = 0x6F + _i
for _ch in "abcdefghijklmnopqrstuvwxyz":
    VK_MAP[_ch] = ord(_ch.upper())
for _d in "0123456789":
    VK_MAP[_d] = ord(_d)


def _vk_for(token: str) -> int:
    t = token.strip().lower()
    if t in VK_MAP:
        return VK_MAP[t]
    if len(t) == 1:
        ch = t.upper()
        if ch.isalnum():
            return ord(ch)
        # 其它符号用 VkKeyScan
        res = user32.VkKeyScanW(ord(t))
        if res != -1:
            return res & 0xFF
    raise ValueError(f"不认识的按键：{token}")


def _key_event(vk: int, up: bool = False) -> None:
    scan = user32.MapVirtualKeyW(vk, 0)
    flags = (KEYEVENTF_EXTENDEDKEY if vk in EXTENDED_VKS else 0) | (KEYEVENTF_KEYUP if up else 0)
    user32.keybd_event(vk, scan, flags, 0)


def _now_iso() -> str:
    return datetime.now().isoformat(timespec="seconds")


def _foreground_info() -> dict:
    try:
        import win32gui

        hwnd = win32gui.GetForegroundWindow()
        title = win32gui.GetWindowText(hwnd) or ""
        cls = win32gui.GetClassName(hwnd) or ""
        rect = None
        try:
            rect = list(win32gui.GetWindowRect(hwnd))
        except Exception:
            rect = None
        # 前台窗口有时是隐藏的辅助窗口（标题为空/很小）：往上找根窗口
        if not title or (rect is not None and (rect[2] - rect[0] < 60 or rect[3] - rect[1] < 40)):
            try:
                root = win32gui.GetAncestor(hwnd, 2)  # GA_ROOT
                if root and root != hwnd:
                    t2 = win32gui.GetWindowText(root) or ""
                    if t2:
                        title = t2
                        cls = win32gui.GetClassName(root) or cls
                        rect = list(win32gui.GetWindowRect(root))
            except Exception:
                pass
        return {"title": title[:120], "class": cls, "rect": rect}
    except Exception:
        return {"title": "", "class": "", "rect": None}


def _list_windows() -> list[str]:
    try:
        import win32gui

        out: list[str] = []

        def _cb(hwnd, _):
            try:
                if win32gui.IsWindowVisible(hwnd):
                    t = (win32gui.GetWindowText(hwnd) or "").strip()
                    if t:
                        r = win32gui.GetWindowRect(hwnd)
                        if r[2] - r[0] > 80 and r[3] - r[1] > 50:
                            out.append(t[:70])
            except Exception:
                pass
            return True

        win32gui.EnumWindows(_cb, None)
        return out[:18]
    except Exception:
        return []


def _cursor_pos() -> tuple[int, int]:
    try:
        import win32api

        x, y = win32api.GetCursorPos()
        return int(x), int(y)
    except Exception:
        pt = (ctypes.c_long * 2)()
        user32.GetCursorPos(ctypes.byref(pt))
        return int(pt[0]), int(pt[1])


def _screen_size() -> tuple[int, int]:
    try:
        import win32api

        return int(win32api.GetSystemMetrics(0)), int(win32api.GetSystemMetrics(1))
    except Exception:
        return int(user32.GetSystemMetrics(0)), int(user32.GetSystemMetrics(1))


def _top_windows() -> dict[int, str]:
    """所有可见的顶层大窗口：hwnd → 标题。"""
    out: dict[int, str] = {}
    try:
        import win32gui

        def _cb(hwnd, _):
            try:
                if win32gui.IsWindowVisible(hwnd):
                    r = win32gui.GetWindowRect(hwnd)
                    if r[2] - r[0] > 60 and r[3] - r[1] > 40:
                        out[int(hwnd)] = win32gui.GetWindowText(hwnd) or ""
            except Exception:
                pass
            return True

        win32gui.EnumWindows(_cb, None)
    except Exception:
        pass
    return out


def _focus_hwnd(hwnd: int) -> bool:
    """把指定窗口切到前台（后台进程用 Alt 轻敲 + AttachThreadInput 解除前台锁）。"""
    try:
        import win32con
        import win32gui

        if win32gui.IsIconic(hwnd):
            win32gui.ShowWindow(hwnd, win32con.SW_RESTORE)
        fg = win32gui.GetForegroundWindow()
        if fg == hwnd:
            return True
        # 轻敲一下 Alt 解除 Windows 前台锁（不会触发菜单）
        _key_event(0x12, False)
        _key_event(0x12, True)
        cur_tid = ctypes.windll.kernel32.GetCurrentThreadId()
        fg_tid = user32.GetWindowThreadProcessId(fg, None) if fg else 0
        tgt_tid = user32.GetWindowThreadProcessId(hwnd, None)
        attached: list[tuple[int, int]] = []
        for tid in (fg_tid, tgt_tid):
            if tid and tid != cur_tid:
                try:
                    if user32.AttachThreadInput(cur_tid, tid, True):
                        attached.append((cur_tid, tid))
                except Exception:
                    pass
        try:
            try:
                win32gui.BringWindowToTop(hwnd)
            except Exception:
                pass
            try:
                win32gui.SetForegroundWindow(hwnd)
            except Exception:
                pass
            try:
                win32gui.SetActiveWindow(hwnd)
            except Exception:
                pass
            try:
                win32gui.SetFocus(hwnd)
            except Exception:
                pass
        finally:
            for a, b in attached:
                try:
                    user32.AttachThreadInput(a, b, False)
                except Exception:
                    pass
        time.sleep(0.12)
        return win32gui.GetForegroundWindow() == hwnd
    except Exception:
        return False


def _focus_window_by_title(needle: str) -> bool:
    needle_low = (needle or "").strip().lower()
    if not needle_low:
        return False
    for h, title in _top_windows().items():
        if needle_low in (title or "").lower():
            if _focus_hwnd(h):
                return True
    return False


# ---------------------------------------------------------------------------
# 屏幕截图
# ---------------------------------------------------------------------------

def capture_screen(max_width: int = 1280, jpeg_quality: int = 72) -> dict:
    """抓取主屏截图并缩放到 max_width 宽（JPEG），返回截图信息 + base64。"""
    if ImageGrab is None:
        raise RuntimeError("PIL.ImageGrab 不可用，无法截图")
    t0 = time.time()
    img = ImageGrab.grab(all_screens=False)
    if img.mode != "RGB":
        img = img.convert("RGB")
    screen_w, screen_h = img.size
    scale = min(1.0, max_width / float(screen_w))
    img_w = max(1, int(round(screen_w * scale)))
    img_h = max(1, int(round(screen_h * scale)))
    small = img if (img_w, img_h) == (screen_w, screen_h) else img.resize((img_w, img_h), Image.BILINEAR)
    buf = io.BytesIO()
    small.save(buf, format="JPEG", quality=jpeg_quality)
    jpeg = buf.getvalue()
    return {
        "jpeg": jpeg,
        "b64": base64.b64encode(jpeg).decode("ascii"),
        "img_w": img_w,
        "img_h": img_h,
        "screen_w": screen_w,
        "screen_h": screen_h,
        "captureMs": int((time.time() - t0) * 1000),
    }


# ---------------------------------------------------------------------------
# 命令解析
# ---------------------------------------------------------------------------

CMD_ALIASES = {
    "move": "move", "移动": "move", "移动鼠标": "move",
    "click": "click", "点击": "click", "单击": "click", "leftclick": "click",
    "double": "double", "dblclick": "double", "双击": "double", "doubleclick": "double",
    "rightclick": "rightclick", "right": "rightclick", "右键": "rightclick", "右键点击": "rightclick",
    "drag": "drag", "拖拽": "drag", "拖动": "drag",
    "scroll": "scroll", "滚动": "scroll", "滚轮": "scroll",
    "type": "type", "输入": "type", "打字": "type",
    "press": "press", "hotkey": "press", "key": "press", "按键": "press", "快捷键": "press",
    "按": "press", "按下": "press", "组合键": "press",
    "wait": "wait", "sleep": "wait", "等待": "wait",
    "open": "open", "打开": "open", "启动": "open",
    "say": "say", "说": "say",
    "done": "done", "finish": "done", "完成": "done", "结束": "done",
    "look": "look", "screenshot": "look", "observe": "look", "观察": "look",
}

# 模型有时会把回答包在 ``` 或编号列表里；解析前先清理
_FENCE_RE = re.compile(r"^```[a-zA-Z]*\s*|\s*```$")


def _strip_quotes(s: str) -> str:
    s = (s or "").strip()
    if len(s) >= 2:
        pairs = {'"': '"', "'": "'", "“": "”", "‘": "’", "「": "」", "『": "』"}
        if s[0] in pairs and s[-1] == pairs[s[0]]:
            return s[1:-1]
    return s


def _first_num(s: str, default: float | None = None) -> float | None:
    m = re.search(r"-?\d+(?:\.\d+)?", s or "")
    return float(m.group(0)) if m else default


def parse_command_line(line: str) -> dict | None:
    """把一行命令文本解析成 {'name':..., 'args': {...}, 'line': 原文}；无法识别返回 None。"""
    raw = (line or "").strip()
    raw = _FENCE_RE.sub("", raw).strip()
    raw = re.sub(r"^[\-\*\u2022\s]+", "", raw)
    raw = re.sub(r"^\d+\s*[\.\)、:：]\s*", "", raw)
    if not raw:
        return None
    m = re.match(r"^([A-Za-z_][A-Za-z_0-9]*|[\u4e00-\u9fff]+)\s*(.*)$", raw)
    if not m:
        return None
    tok = m.group(1)
    name = CMD_ALIASES.get(tok.lower()) or CMD_ALIASES.get(tok)
    if not name:
        return None
    rest = (m.group(2) or "").strip()
    low = rest.lower()

    if name == "click":
        nums = [float(x) for x in re.findall(r"-?\d+(?:\.\d+)?", rest)]
        if len(nums) < 2:
            return None
        button = "right" if ("right" in low or "右键" in rest) else ("middle" if ("middle" in low or "中键" in rest) else "left")
        count = 1
        cm = re.search(r"(?:[x×]\s*(\d+)|(\d+)\s*次)", low)
        if cm:
            count = int(cm.group(1) or cm.group(2))
        elif len(nums) >= 3 and float(nums[2]).is_integer() and 1 <= nums[2] <= 5:
            count = int(nums[2])
        return {"name": "click", "args": {"x": nums[0], "y": nums[1], "button": button, "count": max(1, min(count, 5))}, "line": raw}
    if name in ("double", "rightclick"):
        nums = [float(x) for x in re.findall(r"-?\d+(?:\.\d+)?", rest)]
        if len(nums) < 2:
            return None
        return {"name": name, "args": {"x": nums[0], "y": nums[1]}, "line": raw}
    if name == "move":
        nums = [float(x) for x in re.findall(r"-?\d+(?:\.\d+)?", rest)]
        if len(nums) < 2:
            return None
        return {"name": "move", "args": {"x": nums[0], "y": nums[1]}, "line": raw}
    if name == "drag":
        nums = [float(x) for x in re.findall(r"-?\d+(?:\.\d+)?", rest)]
        if len(nums) < 4:
            return None
        button = "right" if ("right" in low or "右键" in rest) else "left"
        return {"name": "drag", "args": {"x1": nums[0], "y1": nums[1], "x2": nums[2], "y2": nums[3], "button": button}, "line": raw}
    if name == "scroll":
        nums = [float(x) for x in re.findall(r"-?\d+(?:\.\d+)?", rest)]
        if len(nums) >= 4:
            return {"name": "scroll", "args": {"x": nums[0], "y": nums[1], "dx": nums[2], "dy": nums[3]}, "line": raw}
        if len(nums) == 2 and any(w in rest for w in ("上", "下", "左", "右", "up", "down", "left", "right")):
            return {"name": "scroll", "args": {"x": None, "y": None, "dx": 0, "dy": parse_scroll_delta(rest, nums[1])}, "line": raw}
        return None
    if name == "type":
        text = _strip_quotes(rest)
        if not text:
            return None
        return {"name": "type", "args": {"text": text[:2000]}, "line": raw}
    if name == "press":
        combo = _strip_quotes(rest).replace(" ", "")
        if not combo:
            return None
        return {"name": "press", "args": {"combo": combo}, "line": raw}
    if name == "wait":
        ms = _first_num(rest, 300.0) or 300.0
        return {"name": "wait", "args": {"ms": int(max(20, min(15000, ms)))}, "line": raw}
    if name in ("open", "say", "done"):
        text = _strip_quotes(rest) or rest
        return {"name": name, "args": {"text": text[:2000]}, "line": raw}
    if name == "look":
        return {"name": "look", "args": {}, "line": raw}
    return None


def parse_scroll_delta(rest: str, amount: float = 3) -> int:
    """把 '滚动 向下 3' 的方向转成带符号滚轮格数（DY 正数=向上滚）。"""
    s = rest.lower()
    n = int(max(1, min(30, amount)))
    if any(w in s for w in ("向上", "往上", "上", "up")):
        return n
    if any(w in s for w in ("向下", "往下", "下", "down")):
        return -n
    return -n


# ---------------------------------------------------------------------------
# 即时指令 / 任务触发 识别（对话文本 → 命令）
# ---------------------------------------------------------------------------
WIN_APP_ALIASES: dict[str, str] = {
    "记事本": "notepad.exe", "notepad": "notepad.exe",
    "计算器": "calc.exe", "calc": "calc.exe", "calculator": "calc.exe",
    "画图": "mspaint.exe", "画板": "mspaint.exe", "paint": "mspaint.exe", "mspaint": "mspaint.exe",
    "资源管理器": "explorer.exe", "文件资源管理器": "explorer.exe", "explorer": "explorer.exe",
    "命令行": "cmd.exe", "命令提示符": "cmd.exe", "cmd": "cmd.exe",
    "任务管理器": "taskmgr.exe", "taskmgr": "taskmgr.exe", "task manager": "taskmgr.exe",
    "控制面板": "control.exe", "control": "control.exe",
    "设置": "ms-settings:", "settings": "ms-settings:",
    "浏览器": "browser", "browser": "browser",
    "截图工具": "snippingtool.exe", "snippingtool": "snippingtool.exe",
}

_URL_RE = re.compile(r"^https?://", re.I)
_DOMAIN_RE = re.compile(r"^[\w\-]+(\.[\w\-]+)+([/?#].*)?$")
_BROWSER_HINT_RE = re.compile(r"(浏览器|网页|网站|网址|百度|必应|google|bing|chrome|edge|firefox|http://|https://|www\.)", re.I)

_QUESTION_STARTS = ("怎么", "为什么", "啥", "什么", "是", "能", "可以吗", "好用吗", "呢", "吗", "行吗", "有", "在吗")


def detect_instant_request(text: str) -> str | None:
    """识别可以跳过模型的即时指令（屏幕像素坐标），返回命令行或 None。"""
    raw = (text or "").strip().strip("。.!！~～ ")
    if not raw:
        return None
    m = re.match(r"^(?:点击|单击|左键点击|左键)\s*(-?\d+)\s*[,，\s]\s*(-?\d+)$", raw)
    if m:
        return f"click {int(m.group(1))} {int(m.group(2))} left"
    m = re.match(r"^双击\s*(-?\d+)\s*[,，\s]\s*(-?\d+)$", raw)
    if m:
        return f"double {int(m.group(1))} {int(m.group(2))}"
    m = re.match(r"^(?:右键点击|右键)\s*(-?\d+)\s*[,，\s]\s*(-?\d+)$", raw)
    if m:
        return f"rightclick {int(m.group(1))} {int(m.group(2))}"
    m = re.match(r"^(?:移动鼠标到|移动鼠标|移到|移动)\s*(-?\d+)\s*[,，\s]\s*(-?\d+)$", raw)
    if m:
        return f"move {int(m.group(1))} {int(m.group(2))}"
    m = re.match(r"^(?:滚动|滚轮)\s*(向上?|向下?|上|下|左|右|up|down|left|right)?\s*(\d+)?$", raw, re.I)
    if m:
        direction = (m.group(1) or "下").lower()
        n = int(m.group(2) or 3)
        n = max(1, min(30, n))
        cx, cy = _cursor_pos()
        if direction in ("左", "left"):
            return f"scroll {cx} {cy} {-n} 0"
        if direction in ("右", "right"):
            return f"scroll {cx} {cy} {n} 0"
        dy = n if direction in ("上", "向上", "up") else -n
        return f"scroll {cx} {cy} 0 {dy}"
    m = re.match(r"^(?:输入|打字)\s*[:：]?\s*(.+)$", raw, re.S)
    if m:
        txt = m.group(1).strip()
        if txt:
            return 'type ' + json.dumps(txt, ensure_ascii=False)
    m = re.match(r"^(?:按|按下|按键|快捷键|组合键)\s*[:：]?\s*([A-Za-z0-9+\-\._\s]+|[\u4e00-\u9fff]+)$", raw)
    if m:
        combo = m.group(1).strip().replace(" ", "")
        combo = combo.replace("回车", "enter").replace("空格", "space").replace("退出", "esc").replace("取消", "esc").replace("制表符", "tab").replace("删除", "delete")
        if combo:
            return "press " + combo
    m = re.match(r"^(?:打开|启动)\s*[:：]?\s*(.+)$", raw)
    if m:
        target = _strip_quotes(m.group(1).strip())
        low = target.lower()
        if target in WIN_APP_ALIASES or low in WIN_APP_ALIASES or _URL_RE.match(target) or _DOMAIN_RE.match(low):
            return "open " + json.dumps(target, ensure_ascii=False)
    return None


def detect_request(text: str) -> dict | None:
    """对话文本 → 电脑操作请求。返回 {'kind': 'instant'|'screenshot'|'task', ...} 或 None。"""
    raw = (text or "").strip()
    if not raw:
        return None
    body = raw.strip("。.!！~～ ")

    # 1) 即时指令
    inst = detect_instant_request(raw)
    if inst:
        return {"kind": "instant", "command": inst, "source": raw}

    # 2) 截屏
    if re.match(r"^(?:截屏|截图|截个屏|屏幕截图|截一张图|截个图)$", body):
        return {"kind": "screenshot"}
    if re.match(r"^(?:帮我|给我|请)?(?:截屏|截图|截个屏|截一张图|截个图)(?:吧|一下|保存.*)?$", body):
        return {"kind": "screenshot"}

    # 3) 显式前缀：电脑：任务 / 操作电脑 xxx / 用电脑 xxx / 在电脑上 xxx
    task: str | None = None
    _prefix_patterns = (
        r"^(?:电脑|计算机|computer)\s*[:：]\s*(.+)$",
        r"^(?:请|帮我|麻烦)?(?:用|操作|控制|使用)(?:一下)?电脑\s*[:：,，]?\s*(.+)$",
        r"^(?:请|帮我|麻烦)?在电脑上\s*[:：,，]?\s*(.+)$",
        r"^电脑(?:帮我|来|去)?\s*[:：,，]\s*(.+)$",
        r"^电脑((?:打开|点击|输入|按|滚动|搜索|查一?下?|写|看|截|把|给|在|登|关|播放|下载|复制|粘贴|创建|新建|保存|发送|帮).*)$",
    )
    for pat in _prefix_patterns:
        m = re.match(pat, raw, re.I)
        if m:
            rest = (m.group(1) or "").strip()
            if rest and not rest.startswith(_QUESTION_STARTS):
                task = rest
            break

    if task is None:
        # 4) 常见电脑任务触发词
        if re.match(r"^(?:请|帮我|麻烦)?(?:打开|访问|用浏览器|打开浏览器|在浏览器里?|上网)\s*.+", raw) and (
            _BROWSER_HINT_RE.search(raw) or raw.startswith("打开浏览器") or raw.startswith("用浏览器")
        ):
            task = raw
        elif re.search(r"(浏览器|百度|谷歌|google|bing)", raw, re.I) and re.search(r"(搜索|搜一下|查一下|搜|查找|打开网页|下载|播放|登录|访问)", raw, re.I) and not raw.startswith(_QUESTION_STARTS):
            task = raw
        elif re.match(r"^(?:帮我|请|麻烦)?(?:上网搜|上网搜索|百度一下|谷歌一下|google一下|用浏览器搜)\s*[:：]?\s*(.+)$", raw, re.I):
            task = raw
        elif re.match(r"^(?:帮我|请|麻烦)?(?:看看|看一下|看下|看看现在|看看当前)?(?:屏幕上|屏幕里|桌面上的?)(?:有什么|显示的是什么|是什么|有啥|都有啥)", raw) or re.match(
            r"^(?:看看|看一下|看下|看看现在|观察一下)(?:现在)?(?:的)?屏幕$", body
        ):
            task = raw + "（只需要用一句话描述当前屏幕上的主要内容，不要执行点击或键盘操作）"

    if task:
        task = task.strip()
        if not task.startswith("电脑") and raw.startswith("电脑"):
            pass
        return {"kind": "task", "task": task}
    return None


# ---------------------------------------------------------------------------
# 安全闸门
# ---------------------------------------------------------------------------
RISKY_PATTERNS = [
    r"密码|password|passwd|口令",
    r"删除|删掉|delete\s+file|format\s+[a-z]:|rm\s+-rf|清空回收站|shift\s*\+\s*delete",
    r"付款|支付|转账|购买|下单|pay\b|checkout|purchase|place\s+order",
    r"卸载|uninstall",
    r"关机|shutdown|重启|reboot",
    r"发送邮件|send\s+email|发送消息|send\s+message|发布|publish|提交订单",
]


def is_risky(cmd: dict) -> bool:
    if cmd["name"] in ("say", "done", "look", "move", "wait", "scroll"):
        return False
    text = " ".join(str(v) for v in cmd["args"].values())
    return any(re.search(p, text, re.I) for p in RISKY_PATTERNS)


def describe_command(cmd: dict) -> str:
    n = cmd["name"]
    a = cmd["args"]
    if n == "click":
        return f"点击 ({a['x']:.0f},{a['y']:.0f}) {a['button']} ×{a['count']}"
    if n == "double":
        return f"双击 ({a['x']:.0f},{a['y']:.0f})"
    if n == "rightclick":
        return f"右键 ({a['x']:.0f},{a['y']:.0f})"
    if n == "move":
        return f"移动鼠标 ({a['x']:.0f},{a['y']:.0f})"
    if n == "drag":
        return f"拖拽 ({a['x1']:.0f},{a['y1']:.0f}) → ({a['x2']:.0f},{a['y2']:.0f})"
    if n == "scroll":
        return f"滚动 ({a['dx']:.0f},{a['dy']:.0f})"
    if n == "type":
        t = a["text"].replace("\n", " ")
        return f"输入「{t[:24]}{'…' if len(t) > 24 else ''}」"
    if n == "press":
        return f"按键 {a['combo']}"
    if n == "wait":
        return f"等待 {a['ms']} 毫秒"
    if n == "open":
        return f"打开「{a['text'][:40]}」"
    if n == "say":
        return f"说话：{a['text'][:40]}"
    if n == "done":
        return f"完成：{a['text'][:40]}"
    return n


# ---------------------------------------------------------------------------
# 提示词（参考 Freefall：每轮看最新截图，输出一行一条命令）
# ---------------------------------------------------------------------------
PLANNER_SYSTEM_PROMPT = """你是「大肥鱼」的电脑操作代理（Computer Use），参考 Freefall 的工作方式：
看最新屏幕截图 → 输出命令行指令 → 系统逐条执行 → 系统自动再截图给你下一轮，直到你输出 done。

运行环境：Windows 电脑。每轮给你的截图已缩放到 {img_w}x{img_h}，你写的所有坐标必须是这张截图的像素坐标（左上角 0,0），
执行器会自动按比例换算到真实屏幕（{screen_w}x{screen_h}）。
截图里可能有一个蓝发小女仆桌面宠物（就是大肥鱼自己，通常在右下角）、以及聊天窗口等；请忽略桌宠，只操作与任务相关的窗口。
你只能输出命令，一行一条；不要输出解释、编号、Markdown 或代码块。

可用命令（严格按格式）：
move X Y
click X Y [left|right|middle] [xN]
double X Y
rightclick X Y
drag X1 Y1 X2 Y2
scroll X Y DX DY            （滚轮格数：DY 正数向上滚、负数向下滚；DX 正数向右）
type "要输入的文字"           （支持中文，系统用剪贴板粘贴到当前焦点处）
press 组合键                  （如 press enter、press ctrl+s、press alt+tab、press ctrl+shift+esc）
wait 毫秒                     （如 wait 800，界面加载时用）
open "应用名或网址或路径"      （如 open "notepad"、open "https://www.bing.com"、open "calc"）
say "给主人看的简短进度"
done "任务完成总结"

规则：
1. 每轮输出 1~4 条命令；执行后系统会自动把新截图发给你，不需要写任何“截图/观察”命令。
2. 点击前先对照截图确认目标像素位置。需要往输入框打字：先 click 输入框坐标，再 type "文字"。提交/回车用 press enter。
3. 打开已知应用或网址优先用 open "..."（比点开始菜单可靠）；比如 open "notepad" 打开记事本。
4. 界面还在加载或刚打开应用时，输出 wait 800，下一轮再看截图。
5. 安全：如果下一步需要输入密码、付款、转账、删除文件、卸载、关机、发送消息/邮件或提交重要订单，请先不要执行，改为输出 say "..." 说明原因，或 done "..." 说明无法继续。普通“确定/下一步/保存”等弹窗可以直接操作来完成主人明确要求的任务。
6. 如果任务只是让主人“看看屏幕上有什么/描述屏幕”，不要执行任何点击或键盘操作，直接 done "用一两句话描述屏幕上的主要内容"。
7. 最多 {max_steps} 步。任务完成或确实无法完成时输出：done "简短总结做了什么/结果如何"。
8. 如果某一步执行失败（命令反馈里有错误），想清楚原因再试别的办法，不要原样重复。"""


# ---------------------------------------------------------------------------
# Computer Use 核心
# ---------------------------------------------------------------------------
class ComputerUse:
    def __init__(self, data_dir: Path, load_llm: Callable[[], dict], call_llm: Callable[[dict, list], tuple[str | None, str]],
                 append_chat: Callable[[str, str], None] | None = None, max_width: int = 1280):
        self.data_dir = Path(data_dir)
        self.cu_dir = self.data_dir / "cu"
        self.cu_dir.mkdir(parents=True, exist_ok=True)
        self.state_file = self.data_dir / "cu_state.json"
        self.log_file = self.data_dir / "cu_log.jsonl"
        self.last_screen_file = self.cu_dir / "last_screen.jpg"
        self.load_llm = load_llm
        self.call_llm = call_llm
        self.append_chat = append_chat
        self.max_width = max_width
        self._lock = threading.RLock()
        self._thread: threading.Thread | None = None
        self._abort = threading.Event()
        self._confirm_event = threading.Event()
        self._confirm_ok = False
        self._pending_confirm: str | None = None
        self._cancel_note: str | None = None
        self._ignore_esc_until = 0.0
        self._monitor_stop = threading.Event()
        self._last_frame: dict | None = None
        self._state = self._load_state()

    # ---- 状态持久化 ----
    def _default_state(self) -> dict:
        return {
            "active": False, "status": "idle", "task": "", "step": 0, "maxSteps": 0,
            "message": "", "lastCommand": "", "dryRun": False, "doneCount": 0,
            "lastResult": "", "history": [], "startedAt": None, "updatedAt": _now_iso(),
        }

    def _load_state(self) -> dict:
        st = self._default_state()
        try:
            if self.state_file.is_file():
                old = json.loads(self.state_file.read_text(encoding="utf-8"))
                if isinstance(old, dict):
                    for k in ("doneCount", "lastResult", "message"):
                        if k in old:
                            st[k] = old[k]
                    st["active"] = False
                    st["status"] = "idle"
        except Exception:
            pass
        return st

    def _save_state(self) -> None:
        try:
            st = dict(self._state)
            st["updatedAt"] = _now_iso()
            self._state = st
            tmp = self.state_file.with_suffix(".json.tmp")
            tmp.write_text(json.dumps(st, ensure_ascii=False, indent=1), encoding="utf-8")
            tmp.replace(self.state_file)
        except Exception:
            pass

    def _update(self, **kwargs: Any) -> None:
        with self._lock:
            self._state.update(kwargs)
            self._save_state()

    def _log_step(self, record: dict) -> None:
        try:
            rec = {"ts": _now_iso(), **record}
            with self._lock:
                with self.log_file.open("a", encoding="utf-8") as f:
                    f.write(json.dumps(rec, ensure_ascii=False) + "\n")
        except Exception:
            pass

    # ---- 对外状态 ----
    def detect_request(self, text: str) -> dict | None:
        return detect_request(text)

    def detect_instant_request(self, text: str) -> str | None:
        return detect_instant_request(text)

    def is_active(self) -> bool:
        return bool(self._state.get("active")) and self._thread is not None and self._thread.is_alive()

    @property
    def pending_confirm(self) -> str | None:
        return self._pending_confirm if self.is_active() else None

    def public_status(self) -> dict:
        with self._lock:
            st = dict(self._state)
        st["history"] = list(st.get("history") or [])[-10:]
        st["pendingConfirm"] = self._pending_confirm if self.is_active() else None
        st["active"] = bool(self.is_active())
        return st

    # ---- 启动 / 停止 / 确认 ----
    def start_task(self, task: str, dry_run: bool = False, max_steps: int = 12) -> dict:
        task = (task or "").strip()[:600]
        if not task:
            return {"ok": False, "message": "任务内容是空的哦～"}
        with self._lock:
            if self.is_active():
                return {"ok": False, "code": "busy", "message": "鱼鱼正在操作电脑呢，先等这一步做完，或者说「停止电脑操作」叫停。"}
            self._abort.clear()
            self._confirm_event.clear()
            self._confirm_ok = False
            self._pending_confirm = None
            self._state.update({
                "active": True, "status": "running", "task": task, "step": 0, "maxSteps": max(1, min(25, int(max_steps))),
                "message": "准备开始电脑操作…", "lastCommand": "", "dryRun": bool(dry_run), "history": [],
                "startedAt": _now_iso(), "lastResult": "",
            })
            self._save_state()
            self._monitor_stop.clear()
            self._thread = threading.Thread(target=self._run_task_wrapper, args=(task, bool(dry_run), max_steps), daemon=True, name="dafeiyu-computer-use")
            self._thread.start()
        return {"ok": True, "taskId": str(int(time.time())), "task": task, "message": "开始电脑操作"}

    def stop_task(self) -> dict:
        if not self.is_active():
            return {"ok": True, "message": "现在没有在操作电脑哦"}
        self._abort.set()
        self._confirm_ok = False
        self._confirm_event.set()
        self._update(message="主人叫停了，鱼鱼停下来啦～")
        return {"ok": True, "message": "收到，正在停止电脑操作"}

    def resolve_confirm(self, approve: bool) -> dict:
        if not self._pending_confirm:
            return {"ok": False, "message": "现在没有等待确认的操作哦"}
        self._confirm_ok = bool(approve)
        if not approve:
            self._cancel_note = "好，鱼鱼取消这一步并停下来啦～"
            self._abort.set()
        self._confirm_event.set()
        return {"ok": True, "message": "好，鱼鱼继续执行～" if approve else "好，鱼鱼取消这一步并停下来啦～"}

    def _run_task_wrapper(self, task: str, dry_run: bool, max_steps: int) -> None:
        self._monitor_stop.clear()
        mon = threading.Thread(target=self._esc_monitor, daemon=True, name="dafeiyu-cu-esc")
        mon.start()
        final = ""
        status = "done"
        try:
            final = self._run_task(task, dry_run, max_steps) or "鱼鱼把电脑操作做完啦～"
            if self._abort.is_set():
                status = "stopped"
                if not final.startswith(("已停止", "主人叫停", "好，鱼鱼取消")):
                    final = "主人叫停了，鱼鱼已经停下来啦～"
        except Exception as exc:  # noqa: BLE001
            status = "error"
            final = f"呜…鱼鱼操作电脑时出错了：{str(exc)[:160]}"
        finally:
            self._monitor_stop.set()
            self._pending_confirm = None
            with self._lock:
                done_count = int(self._state.get("doneCount") or 0) + 1
                self._state.update({
                    "active": False, "status": status, "message": final, "lastResult": final,
                    "doneCount": done_count, "lastCommand": "",
                })
                self._save_state()
            if self.append_chat is not None:
                try:
                    self.append_chat("assistant", final)
                except Exception:
                    pass
            self._log_step({"kind": "finish", "task": task, "status": status, "message": final, "dryRun": dry_run})

    def _esc_monitor(self) -> None:
        """连按两次 Esc（1 秒内）停止一切——参考 Freefall 的紧急停止。"""
        presses: list[float] = []
        while not self._monitor_stop.is_set():
            try:
                if time.time() >= self._ignore_esc_until and (user32.GetAsyncKeyState(VK_ESCAPE) & 1):
                    now = time.time()
                    presses = [t for t in presses if now - t <= 1.0] + [now]
                    if len(presses) >= 2:
                        self._abort.set()
                        self._confirm_ok = False
                        self._confirm_event.set()
                        return
            except Exception:
                pass
            time.sleep(0.04)

    def _sleep(self, ms: int) -> None:
        end = time.time() + max(0, ms) / 1000.0
        while time.time() < end and not self._abort.is_set():
            time.sleep(min(0.05, max(0.0, end - time.time())))

    # ---- 主循环 ----
    def _run_task(self, task: str, dry_run: bool, max_steps: int) -> str:
        cfg = dict(self.load_llm() or {})
        cfg["temperature"] = 0.15
        cfg["maxTokens"] = 700
        history: list[str] = []
        last_say = ""
        done_msg: str | None = None
        step = 0
        max_steps = max(1, min(25, int(max_steps)))

        for step in range(1, max_steps + 1):
            if self._abort.is_set():
                break
            frame = self._observe()
            self._update(step=step, status="running", message="正在看屏幕想办法…")
            messages = self._build_messages(task, step, max_steps, frame, history)
            t_inf = time.time()
            reply, err = self.call_llm(cfg, messages)
            infer_ms = int((time.time() - t_inf) * 1000)
            if self._abort.is_set():
                break
            if reply is None or err:
                self._log_step({"kind": "infer_error", "step": step, "task": task, "error": (err or "模型没有返回内容")[:200], "inferMs": infer_ms})
                return "唔…鱼鱼看屏幕时遇到问题：" + ((err or "模型没有返回内容")[:120])
            lines = self._parse_reply_lines(reply)
            if not lines:
                history.append(f"（上一轮回复没有可识别的命令：{reply.strip()[:60]}）")
                self._sleep(350)
                continue
            executed_any = False
            for idx, line in enumerate(lines):
                if self._abort.is_set():
                    break
                cmd = parse_command_line(line)
                if cmd is None:
                    history.append(f"无法识别的命令：{line[:60]}")
                    continue
                name = cmd["name"]
                if name == "say":
                    last_say = cmd["args"]["text"]
                    self._update(message=last_say)
                    history.append(f"say：{last_say}")
                    continue
                if name == "done":
                    done_msg = (cmd["args"]["text"] or "完成啦").strip() or "完成啦"
                    break
                if name == "look":
                    break
                # 安全闸门
                if is_risky(cmd):
                    ok = self._await_confirm(cmd, step)
                    if not ok:
                        continue
                self._update(lastCommand=line, message=self._progress_text(cmd, last_say))
                t_act = time.time()
                res = self._execute(cmd, dry_run=dry_run)
                act_ms = int((time.time() - t_act) * 1000)
                executed_any = True
                self._log_step({
                    "kind": "step", "step": step, "task": task, "command": line, "ok": bool(res.get("ok")),
                    "result": str(res.get("message") or "")[:200], "obsMs": frame.get("captureMs") if idx == 0 else 0,
                    "inferMs": infer_ms if idx == 0 else 0, "actMs": act_ms, "dryRun": dry_run,
                })
                history.append(f"{line}  ⇒  {res.get('message') or ('成功' if res.get('ok') else '失败')}")
                if not res.get("ok"):
                    # 执行失败也交给模型下一轮判断
                    if res.get("fatal"):
                        return str(res.get("message") or "执行失败")
                if name != "wait":
                    self._sleep(220)
                elif dry_run:
                    self._sleep(60)
            if done_msg is not None:
                break
            if not executed_any and not self._abort.is_set():
                self._sleep(300)
            # 更新状态里的历史，供桌宠/接口查询
            self._update(history=history[-20:], message=last_say or "正在想下一步…")
        if self._abort.is_set():
            if getattr(self, "_cancel_note", None):
                note = self._cancel_note
                self._cancel_note = None
                return note
            return "主人叫停了，鱼鱼已经停下来啦～"
        if done_msg is not None:
            self._update(history=history[-20:])
            return done_msg
        self._update(history=history[-20:])
        return f"唔…鱼鱼试了 {max_steps} 步还没做完，先停下来了。主人可以再给鱼鱼更具体的指令～"

    def _build_messages(self, task: str, step: int, max_steps: int, frame: dict, history: list[str]) -> list[dict]:
        fg = _foreground_info()
        wins = _list_windows()
        recent = history[-12:]
        hist_text = "\n".join("- " + h[:220] for h in recent) if recent else "（还没有执行任何命令）"
        sys_prompt = PLANNER_SYSTEM_PROMPT.format(
            img_w=frame["img_w"], img_h=frame["img_h"], screen_w=frame["screen_w"], screen_h=frame["screen_h"], max_steps=max_steps,
        )
        user_text = (
            f"【任务】{task}\n"
            f"【进度】第 {step}/{max_steps} 步 · 截图尺寸 {frame['img_w']}x{frame['img_h']}（真实屏幕 {frame['screen_w']}x{frame['screen_h']}）\n"
            f"【当前前台窗口】{fg.get('title') or '（未知）'}（{fg.get('class') or ''}）\n"
            f"【可见窗口】{' / '.join(wins[:12]) if wins else '（无）'}\n"
            f"【最近执行记录】\n{hist_text}\n\n"
            f"请根据截图输出下一步命令（一行一条）；完成或做不了就输出 done \"简短总结\"。"
        )
        data_url = "data:image/jpeg;base64," + frame["b64"]
        return [
            {"role": "system", "content": sys_prompt},
            {"role": "user", "content": [
                {"type": "text", "text": user_text},
                {"type": "image_url", "image_url": {"url": data_url}},
            ]},
        ]

    def _parse_reply_lines(self, reply: str) -> list[str]:
        text = (reply or "").replace("\r\n", "\n").replace("\r", "\n")
        # 去掉 ``` 包裹行
        lines: list[str] = []
        in_fence = False
        for raw in text.split("\n"):
            s = raw.strip()
            if s.startswith("```"):
                in_fence = not in_fence
                continue
            s = re.sub(r"^[\-\*\u2022]\s*", "", s)
            s = re.sub(r"^\d+\s*[\.\)、:：]\s*", "", s)
            if not s:
                continue
            cmd = parse_command_line(s)
            if cmd is not None:
                lines.append(s)
            elif lines:
                # 非命令的说明文字停止解析（避免把解释误当命令）
                continue
            else:
                continue
        return lines[:8]

    def _progress_text(self, cmd: dict, last_say: str) -> str:
        d = describe_command(cmd)
        return (last_say + " · " if last_say and len(last_say) <= 18 else "") + d

    def _await_confirm(self, cmd: dict, step: int) -> bool:
        line = cmd["line"]
        self._confirm_ok = False
        self._confirm_event.clear()
        self._pending_confirm = line
        self._update(status="waiting_confirm", message=f"有个可能危险的操作，先问问主人：{describe_command(cmd)}")
        if self.append_chat is not None:
            try:
                self.append_chat("assistant", f"🛑 鱼鱼准备执行一条可能有风险的操作：{line}\n确认要让鱼鱼执行就回复「确认」；回复「取消」就停下来。")
            except Exception:
                pass
        while not self._confirm_event.wait(0.2):
            if self._abort.is_set():
                break
        approved = bool(self._confirm_ok) and not self._abort.is_set()
        self._pending_confirm = None
        self._update(status="running")
        self._log_step({"kind": "confirm", "step": step, "command": line, "approved": approved})
        return approved

    def _observe(self) -> dict:
        frame = capture_screen(max_width=self.max_width)
        self._last_frame = frame
        try:
            self.last_screen_file.write_bytes(frame["jpeg"])
        except Exception:
            pass
        return frame

    # ---- 坐标换算 & 执行 ----
    def _map_point(self, x: float, y: float, frame: dict | None = None) -> tuple[int, int]:
        f = frame or self._last_frame
        if f:
            sw, sh = f["screen_w"], f["screen_h"]
            iw, ih = f["img_w"], f["img_h"]
            sx = x * sw / float(iw) if iw else x
            sy = y * sh / float(ih) if ih else y
        else:
            sx, sy = x, y
        sw, sh = _screen_size()
        return int(round(max(0, min(sw - 1, sx)))), int(round(max(0, min(sh - 1, sy))))

    def _execute(self, cmd: dict, dry_run: bool = False, screenshot_coords: bool = True) -> dict:
        name = cmd["name"]
        a = cmd["args"]

        def mp(x: float, y: float) -> tuple[int, int]:
            if not screenshot_coords:
                sw, sh = _screen_size()
                return int(round(max(0, min(sw - 1, x)))), int(round(max(0, min(sh - 1, y))))
            return self._map_point(x, y)

        if name in ("say", "done", "look"):
            return {"ok": True, "message": describe_command(cmd)}
        if dry_run:
            return {"ok": True, "message": "（演练）" + describe_command(cmd)}
        try:
            if name == "move":
                sx, sy = mp(a["x"], a["y"])
                user32.SetCursorPos(sx, sy)
                time.sleep(0.04)
                return {"ok": True, "message": f"已移动鼠标到 ({sx},{sy})"}
            if name in ("click", "double", "rightclick"):
                sx, sy = mp(a["x"], a["y"])
                if name == "double":
                    button, count = "left", 2
                elif name == "rightclick":
                    button, count = "right", 1
                else:
                    button, count = a.get("button", "left"), int(a.get("count", 1))
                down, up = {
                    "left": (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
                    "right": (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
                    "middle": (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
                }.get(button, (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP))
                user32.SetCursorPos(sx, sy)
                time.sleep(0.05)
                for _ in range(max(1, min(count, 5))):
                    user32.mouse_event(down, 0, 0, 0, 0)
                    time.sleep(0.035)
                    user32.mouse_event(up, 0, 0, 0, 0)
                    time.sleep(0.06)
                verb = {"left": "点击", "right": "右键", "middle": "中键"}.get(button, "点击")
                return {"ok": True, "message": f"已{verb} ({sx},{sy})" + (f" ×{count}" if count > 1 else "")}
            if name == "drag":
                x1, y1 = mp(a["x1"], a["y1"])
                x2, y2 = mp(a["x2"], a["y2"])
                button = a.get("button", "left")
                down, up = (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP) if button == "left" else (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP)
                user32.SetCursorPos(x1, y1)
                time.sleep(0.06)
                user32.mouse_event(down, 0, 0, 0, 0)
                steps = 18
                for i in range(1, steps + 1):
                    if self._abort.is_set():
                        break
                    user32.SetCursorPos(int(x1 + (x2 - x1) * i / steps), int(y1 + (y2 - y1) * i / steps))
                    time.sleep(0.02)
                user32.mouse_event(up, 0, 0, 0, 0)
                return {"ok": True, "message": f"已拖拽 ({x1},{y1})→({x2},{y2})"}
            if name == "scroll":
                if a.get("x") is not None and a.get("y") is not None:
                    sx, sy = mp(a["x"], a["y"])
                    user32.SetCursorPos(sx, sy)
                    time.sleep(0.03)
                dx, dy = int(round(a.get("dx", 0))), int(round(a.get("dy", 0)))
                dx = max(-30, min(30, dx))
                dy = max(-30, min(30, dy))
                if dx == 0 and dy == 0:
                    dy = -3
                for _ in range(abs(dy)):
                    user32.mouse_event(MOUSEEVENTF_WHEEL, 0, 0, (120 if dy > 0 else -120) & 0xFFFFFFFF, 0)
                    time.sleep(0.03)
                for _ in range(abs(dx)):
                    user32.mouse_event(MOUSEEVENTF_HWHEEL, 0, 0, (120 if dx > 0 else -120) & 0xFFFFFFFF, 0)
                    time.sleep(0.03)
                return {"ok": True, "message": f"已滚动 dx={dx} dy={dy}"}
            if name == "type":
                text = str(a.get("text") or "")
                if not text:
                    return {"ok": False, "message": "没有要输入的文字"}
                self._paste_text(text)
                return {"ok": True, "message": f"已输入 {len(text)} 个字"}
            if name == "press":
                self._send_combo(a["combo"])
                return {"ok": True, "message": f"已按键 {a['combo']}"}
            if name == "wait":
                self._sleep(int(a.get("ms") or 300))
                return {"ok": True, "message": f"已等待 {a.get('ms')} 毫秒"}
            if name == "open":
                return self.open_target(a["text"])
            return {"ok": False, "message": f"不支持的命令：{name}"}
        except Exception as exc:  # noqa: BLE001
            return {"ok": False, "message": f"执行失败：{str(exc)[:120]}"}

    def _paste_text(self, text: str) -> None:
        """把文字放进剪贴板并用 Ctrl+V 粘贴（比逐字符敲键盘更可靠，支持中文）。"""
        import win32clipboard
        import win32con

        ok = False
        for _ in range(12):
            try:
                win32clipboard.OpenClipboard()
                ok = True
                break
            except Exception:
                time.sleep(0.03)
        if not ok:
            raise RuntimeError("剪贴板被占用，无法粘贴文字")
        try:
            win32clipboard.EmptyClipboard()
            win32clipboard.SetClipboardData(win32con.CF_UNICODETEXT, text)
        finally:
            win32clipboard.CloseClipboard()
        time.sleep(0.06)
        self._send_combo("ctrl+v")
        time.sleep(0.08)

    def _send_combo(self, combo: str) -> None:
        parts = [p.strip() for p in re.split(r"\+", combo.replace(" ", "")) if p.strip()]
        if not parts:
            raise ValueError("按键为空")
        vks = [_vk_for(p) for p in parts]
        if VK_ESCAPE in vks:
            self._ignore_esc_until = time.time() + 0.8
        try:
            for vk in vks:
                _key_event(vk, up=False)
                time.sleep(0.025)
        finally:
            for vk in reversed(vks):
                _key_event(vk, up=True)
                time.sleep(0.02)

    def _focus_launched(self, before: set[int], hint: str = "") -> None:
        """打开应用后把它带到前台（否则后台进程启动的窗口可能被别的窗口压住，键入会落到前台窗口）。"""
        deadline = time.time() + 2.2
        while time.time() < deadline:
            cur = _top_windows()
            news = [h for h in cur if h not in before and cur.get(h)]
            if news:
                # 优先标题较长（真正的主窗口）
                news.sort(key=lambda h: -len(cur.get(h) or ""))
                if _focus_hwnd(news[0]):
                    return
                break
            time.sleep(0.12)
        if hint:
            _focus_window_by_title(hint)

    def open_target(self, target: str) -> dict:
        t = (target or "").strip().strip('"').strip("'")
        if not t:
            return {"ok": False, "message": "要打开什么呀？"}
        low = t.lower()
        before = set(_top_windows().keys())
        try:
            alias = WIN_APP_ALIASES.get(t) or WIN_APP_ALIASES.get(low)
            if alias == "browser":
                webbrowser.open("https://www.bing.com")
                time.sleep(0.5)
                return {"ok": True, "message": "已打开默认浏览器"}
            if alias:
                if alias.startswith("ms-settings"):
                    os.startfile(alias)
                    hint = "设置"
                else:
                    subprocess.Popen([alias], creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                    hint = alias.replace(".exe", "")
                self._focus_launched(before, hint)
                return {"ok": True, "message": f"已打开 {t}"}
            if _URL_RE.match(t):
                webbrowser.open(t)
                time.sleep(0.3)
                return {"ok": True, "message": f"已打开网址 {t[:60]}"}
            if _DOMAIN_RE.match(low) and not os.path.exists(t):
                webbrowser.open("https://" + t)
                time.sleep(0.3)
                return {"ok": True, "message": f"已打开网址 https://{t[:60]}"}
            if os.path.exists(t):
                os.startfile(t)
                base = Path(t).name
                self._focus_launched(before, base)
                # 浏览器打开本地网页等不一定有新窗口，按标题找不到就算了
                return {"ok": True, "message": f"已打开 {t}"}
            # 让 Windows shell 按 App Paths / 默认关联打开
            subprocess.Popen(["cmd", "/c", "start", "", t], creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            self._focus_launched(before, t)
            return {"ok": True, "message": f"已尝试打开 {t}"}
        except Exception as exc:  # noqa: BLE001
            return {"ok": False, "message": f"打开 {t} 失败：{str(exc)[:80]}"}

    # ---- 即时指令 / 截屏 ----
    def run_instant_command(self, command: str, source: str = "chat") -> dict:
        cmd = parse_command_line(command)
        if cmd is None:
            return {"ok": False, "message": f"鱼鱼没看懂这条电脑指令：{command[:40]}"}
        if cmd["name"] in ("done", "say", "look"):
            return {"ok": False, "message": "这条指令不能单独即时执行哦～"}
        if is_risky(cmd):
            return {"ok": False, "message": f"「{describe_command(cmd)}」可能涉及风险操作，鱼鱼不敢直接做哦～ 可以用「电脑：…」让鱼鱼一步步确认着来。"}
        t0 = time.time()
        res = self._execute(cmd, dry_run=False, screenshot_coords=False)
        ms = int((time.time() - t0) * 1000)
        self._log_step({"kind": "instant", "source": source, "command": command, "ok": bool(res.get("ok")), "result": str(res.get("message") or "")[:200], "actMs": ms})
        msg = str(res.get("message") or ("好啦～" if res.get("ok") else "失败啦"))
        return {"ok": bool(res.get("ok")), "message": msg, "command": command}

    def take_screenshot_file(self) -> dict:
        if ImageGrab is None:
            return {"ok": False, "message": "截图组件不可用…"}
        try:
            img = ImageGrab.grab(all_screens=False)
            ts = datetime.now().strftime("%Y%m%d_%H%M%S")
            path = self.cu_dir / f"screenshot_{ts}.png"
            img.save(path)
            try:
                self.last_screen_file.write_bytes(capture_screen(max_width=self.max_width)["jpeg"])
            except Exception:
                pass
            fg = _foreground_info()
            return {"ok": True, "path": str(path), "message": f"截好啦！保存在 {path}（当前窗口：{fg.get('title') or '未知'}）"}
        except Exception as exc:  # noqa: BLE001
            return {"ok": False, "message": f"截图失败：{str(exc)[:100]}"}
