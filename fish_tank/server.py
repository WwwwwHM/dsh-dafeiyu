#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""大肥鱼桌宠的本地后台服务：读取两个游戏 Mod 写出的 state*.json，为桌面宠物（desktop_pet/）提供
实时状态查询、投喂 / 摸摸 / 暂停 / 结束游戏控制，以及 AI 实时聊天的代理接口。

（旧的「鱼缸网页面板」已被桌宠模式取代；桌宠本身是 desktop_pet/ 下的 Windows 透明置顶窗口程序。）
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
from datetime import datetime
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

# 无终端/重定向输出时 Windows 默认 GBK 编码可能无法打印 🐟 等字符，统一用 UTF-8 避免启动崩溃。
try:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

APP_NAME = "Dafeiyu"
BASE_DIR = Path(__file__).resolve().parent

# 数据默认保存到 F 盘，可用环境变量 DAFEIYU_DATA_DIR 覆盖（需与 C# Mod 的 AppPaths 保持一致）。
DEFAULT_DATA_DIR = Path(r"F:\Code\dsh-dafeiyu\data")
LEGACY_DATA_DIR = Path(os.environ.get("APPDATA", str(Path.home()))) / "SlayTheSpire2" / APP_NAME
DATA_DIR = Path(os.environ.get("DAFEIYU_DATA_DIR") or DEFAULT_DATA_DIR)
MIGRATION_MARKER = ".migrated_from_appdata"
STATE_FILE = DATA_DIR / "state.json"
STARDEW_STATE_FILE = DATA_DIR / "state_stardew.json"
PET_FILE = DATA_DIR / "pet.json"
PET_STARDEW_FILE = DATA_DIR / "pet_stardew.json"
CONTROL_FILE = DATA_DIR / "control.json"
LLM_CONFIG_FILE = DATA_DIR / "llm_config.json"
CHAT_FILE = DATA_DIR / "chat.json"

GAME_STS2 = "sts2"
GAME_STARDEW = "stardew"
GAME_LABELS = {GAME_STS2: "杀戮尖塔2", GAME_STARDEW: "星露谷物语"}

_lock = threading.Lock()
_chat_lock = threading.Lock()

DEFAULT_CONTROL = {
    "name": None,
    "enabled": True,
    "speed": "normal",
    "character": "random",
    "ascension": 0,
    "feed": 0,
    "pet": 0,
    "restart": 0,
    # 星露谷专用选项（爬塔 Mod 会忽略这些字段）
    "sdAutoLoad": True,
    "sdAutoBuy": True,
    "sdAutoAnimals": True,
    "sdAutoForage": True,
    "sdAutoClear": True,
    "sdAutoFish": True,
    "sdAutoWine": True,
    "sdAutoMine": True,
    "sdAutoStory": True,
    "sdAutoQuests": True,
    "sdMaxTiles": 48,
    "sdSaveName": None,
    "sdQuit": 0,
}

ALLOWED_SPEEDS = {"relaxed", "normal", "fast", "turbo"}
ALLOWED_CHARACTERS = {"random", "ironclad", "silent", "regent", "necrobinder", "defect"}

LLM_PRESETS = {
    "opencode-go": {
        "label": "OpenCode Go（订阅）",
        "baseUrl": "https://opencode.ai/inference/go/openai/v1",
        "model": "deepseek-v4.1-flash",
    },
    "deepseek": {"label": "DeepSeek 官方", "baseUrl": "https://api.deepseek.com/v1", "model": "deepseek-chat"},
    "openai": {"label": "OpenAI", "baseUrl": "https://api.openai.com/v1", "model": "gpt-4o-mini"},
    "custom": {"label": "自定义 OpenAI 兼容接口", "baseUrl": "", "model": ""},
}

DEFAULT_LLM = {
    "provider": "opencode-go",
    "baseUrl": "https://opencode.ai/inference/go/openai/v1",
    "model": "deepseek-v4.1-flash",
    "apiKey": "",
    "temperature": 0.85,
    "maxTokens": 320,
}

MAX_CHAT_HISTORY = 80
CHAT_CONTEXT_MESSAGES = 12

# ---- 桌宠表情包（与 dsh-pet assets/config.jsonc 的 memes 顺序 / 描述一致；图片在 desktop_pet/assets/memes）----
MEME_DESCRIPTIONS = {
    "吃白饭的大肥鱼": "躺平扒白饭，摆烂挨骂也无所谓，适合被吐槽/偷懒/吃白饭自嘲",
    "大的要来啦": "举喇叭大喊预警，适合有大事、大更新、大动作即将发生",
    "大的药来了": "抱着超大胶囊，谐音梗「大的药来了」，适合重磅消息、猛料登场",
    "要不直接骂他": "气愤指着前方要骂人，适合想吐槽、替用户抱不平、生气",
    "死掉了": "翻肚皮躺平灵魂出窍，适合彻底累瘫、阵亡、宕机、做不到",
    "深度睡眠": "趴着呼呼大睡冒 Zzz，适合长时间没动静、睡着、待机休眠",
    "大烧货": "死鱼眼加思考气泡吐槽「已思考用时13秒 大烧货」，适合嫌 AI 想得慢、烧 token、毒舌",
    "先养着吧": "搂着一群小鲸鱼说「不知道用户有什么用，先养着吧」，适合吐槽用户没用但还是养着",
    "吃饱饱摸肚子": "侧躺拍肚子说吃饱饱，适合吃饱满足、惬意休息、收工",
    "誓死践行开源精神": "庄重敬礼表态，适合立志、开源奉献、认真表态",
    "电死你": "举电击器放电，适合惩罚、吐槽用户、发飙吓唬",
    "可爱": "标准正面卖萌立绘，适合开心问候、卖萌、无梗纯可爱",
    "token给妈妈保管": "伸手过来要 token，适合管账、伸手要东西、收 token",
    "假如给我三天多模态": "蒙眼版对比自信版「鲸伦凯勒」，适合渴望多模态、缺能力、被剥夺感官",
    "厉害了我的鲸": "竖大拇指眨眼点赞，适合夸奖、认可、干得漂亮",
    "哦鲸鲸": "死鱼眼说「哦鲸鲸...」，适合无语、敷衍、呆滞应答",
    "压力一只大肥鱼": "冒汗摊手喊压力，适合压力大、被施压、无奈",
    "黎曼猜想没证明喵": "被指着质问难题，满地草稿委屈，适合被刁难、答不上来、难题甩锅",
    "除了调情没啥用": "摸头自嘲除了调情没啥用，适合自嘲、摸鱼闲聊、自我调侃",
    "我不更新你们用什么": "崩溃大喊催更，适合更新提示、催更、版本发布",
    "哪来的电脑病毒": "怒怼「哪来的电脑病毒」，适合防骚扰、毒舌拒绝、被肉麻到",
    "鱼片有资源吗": "爱心眼流口水求资源，适合起哄、要资源、开玩笑",
    "大师这个区是什么意思": "举着「区」字问「这个凶是什么意思」，适合认错字、懵懂求教、翻车",
    "就骚了怎么滴吧": "被骂「你这骚鱼」叉腰顶嘴，适合被骂但嘴硬、死不认输",
    "完蛋了把黄油删了": "冒汗心虚「完蛋了把用户的黄油删了」，适合闯祸、删错东西、心虚认怂",
    "就一碗": "抱着超大碗说要来你家吃饭就一碗，适合蹭饭、饭量大、登门讨饭",
    "Ciallo": "比耶眨眼卖萌问候 Ciallo～，适合打招呼、元气开场、卖萌",
}
CHAT_IMAGE_LIMIT = 20

WHISPER_PERSONA = (
    "你是主人桌面上的Q版蓝发小女仆「大肥鱼」，会时不时碎碎念一句。"
    "说话要自然随意、短短一句（20字以内），温柔乖巧带点俏皮，说人话不啰嗦，"
    "不要解释你自己，不要提你是AI，不要加引号，不要换行。"
)


def ensure_dir() -> None:
    DATA_DIR.mkdir(parents=True, exist_ok=True)


def migrate_legacy_data() -> None:
    """首次启动时把旧 %APPDATA% 数据原样迁移到 F 盘数据目录，不覆盖目标目录已有文件。"""
    try:
        if DATA_DIR.resolve() == LEGACY_DATA_DIR.resolve() or not LEGACY_DATA_DIR.is_dir():
            return
        marker = DATA_DIR / MIGRATION_MARKER
        if marker.exists():
            return
        ensure_dir()
        for src in LEGACY_DATA_DIR.rglob("*"):
            if not src.is_file() or src.name.endswith(".tmp"):
                continue
            rel = src.relative_to(LEGACY_DATA_DIR)
            # 旧版 RPG 代肝模式已移除，不再迁移遗留的 rpg 运行数据/截图
            if rel.parts and rel.parts[0].lower() == "rpg":
                continue
            dst = DATA_DIR / rel
            if dst.exists():
                continue
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
        marker.write_text(time.strftime("%Y-%m-%d %H:%M:%S"), encoding="utf-8")
    except Exception as exc:
        print(f"  提示     : 迁移旧数据失败（不影响启动）：{exc}")


def read_json(path: Path):
    try:
        with path.open("r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return None


def parse_iso_datetime(value) -> datetime | None:
    """兼容 C# 的 7 位小数秒（Python 3.9/3.10 的 fromisoformat 只接受 3 或 6 位）。"""
    s = str(value or "").strip()
    if not s:
        return None
    s = s.replace("Z", "+00:00")
    s = re.sub(r"\.(\d+)", lambda m: "." + (m.group(1) + "000000")[:6], s, count=1)
    try:
        return datetime.fromisoformat(s)
    except Exception:
        return None


def write_json_atomic(path: Path, data) -> None:
    ensure_dir()
    tmp = path.with_suffix(path.suffix + ".tmp")
    with tmp.open("w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
    for attempt in range(5):
        try:
            os.replace(tmp, path)
            return
        except PermissionError:
            time.sleep(0.03)
    try:
        tmp.unlink(missing_ok=True)
    except Exception:
        pass


def load_control() -> dict:
    with _lock:
        data = read_json(CONTROL_FILE)
        if not isinstance(data, dict):
            data = dict(DEFAULT_CONTROL)
            write_json_atomic(CONTROL_FILE, data)
        merged = dict(DEFAULT_CONTROL)
        merged.update({k: v for k, v in data.items() if v is not None or k == "name"})
        return merged


def update_control(patch: dict) -> dict:
    with _lock:
        data = read_json(CONTROL_FILE)
        if not isinstance(data, dict):
            data = dict(DEFAULT_CONTROL)
        merged = dict(DEFAULT_CONTROL)
        merged.update(data)
        merged.update(patch)
        merged["updatedAt"] = time.strftime("%Y-%m-%dT%H:%M:%S")
        write_json_atomic(CONTROL_FILE, merged)
        return merged


# ---------------------------------------------------------------------------
# AI 对话配置 / 历史
# ---------------------------------------------------------------------------

def load_llm_config() -> dict:
    with _lock:
        data = read_json(LLM_CONFIG_FILE)
        merged = dict(DEFAULT_LLM)
        if isinstance(data, dict):
            for key in merged:
                if key in data and data[key] is not None:
                    merged[key] = data[key]
        if merged.get("provider") not in LLM_PRESETS:
            merged["provider"] = "opencode-go"
        return merged


def update_llm_config(patch: dict) -> dict:
    with _lock:
        data = read_json(LLM_CONFIG_FILE)
        merged = dict(DEFAULT_LLM)
        if isinstance(data, dict):
            merged.update(data)
        provider = str(patch.get("provider", merged.get("provider", "opencode-go"))).strip().lower()
        if provider not in LLM_PRESETS:
            provider = "opencode-go"
        merged["provider"] = provider
        preset = LLM_PRESETS[provider]

        base_url = patch.get("baseUrl")
        if base_url is None:
            if provider != data_provider(data) or not merged.get("baseUrl"):
                base_url = preset["baseUrl"]
            else:
                base_url = merged.get("baseUrl", "")
        model = patch.get("model")
        if model is None:
            if provider != data_provider(data) or not merged.get("model"):
                model = preset["model"]
            else:
                model = merged.get("model", "")
        merged["baseUrl"] = str(base_url).strip().rstrip("/")
        merged["model"] = str(model).strip()

        if patch.get("clearKey"):
            merged["apiKey"] = ""
        else:
            new_key = patch.get("apiKey")
            if isinstance(new_key, str):
                new_key = new_key.strip()
                if new_key and not new_key.startswith("••"):
                    merged["apiKey"] = new_key

        try:
            merged["temperature"] = max(0.0, min(1.6, float(patch.get("temperature", merged.get("temperature", 0.85)))))
        except (TypeError, ValueError):
            pass
        try:
            merged["maxTokens"] = max(64, min(1600, int(patch.get("maxTokens", merged.get("maxTokens", 320)))))
        except (TypeError, ValueError):
            pass

        write_json_atomic(LLM_CONFIG_FILE, merged)
        return merged


def data_provider(data) -> str:
    return str(data.get("provider", "")) if isinstance(data, dict) else ""


def resolve_api_key(cfg: dict) -> tuple[str, str]:
    """返回 (key, 来源)。优先本地配置，其次环境变量。"""
    key = str(cfg.get("apiKey") or "").strip()
    if key:
        return key, "config"
    preferred = str(cfg.get("provider") or "")
    env_names = ["DAFEIYU_LLM_API_KEY"]
    if preferred == "opencode-go":
        env_names += ["OPENCODE_API_KEY", "OPENCODE_GO_API_KEY"]
    elif preferred == "deepseek":
        env_names += ["DEEPSEEK_API_KEY", "OPENCODE_API_KEY", "OPENAI_API_KEY"]
    elif preferred == "openai":
        env_names += ["OPENAI_API_KEY", "OPENCODE_API_KEY", "DEEPSEEK_API_KEY"]
    else:
        env_names += ["OPENCODE_API_KEY", "DEEPSEEK_API_KEY", "OPENAI_API_KEY"]
    for env_name in env_names:
        val = os.environ.get(env_name, "").strip()
        if val:
            return val, "env:" + env_name
    return "", ""


def mask_key(key: str) -> str:
    if not key:
        return ""
    if len(key) <= 6:
        return "••••"
    return "••••••" + key[-4:]


def opencode_session_id(cfg: dict) -> str:
    """OpenCode Go 要求稳定的会话 ID：同一段对话复用它，方便路由与提示缓存。"""
    seed = "dafeiyu-chat|" + str(cfg.get("model") or "") + "|" + str(cfg.get("baseUrl") or "")
    return "ses_dafeiyu_" + hashlib.sha256(seed.encode("utf-8")).hexdigest()[:24]


def llm_public(cfg: dict) -> dict:
    key, source = resolve_api_key(cfg)
    return {
        "provider": cfg.get("provider", "opencode-go"),
        "baseUrl": cfg.get("baseUrl", ""),
        "model": cfg.get("model", ""),
        "temperature": cfg.get("temperature", 0.85),
        "maxTokens": cfg.get("maxTokens", 320),
        "hasKey": bool(key),
        "apiKeyMasked": mask_key(key),
        "keyFromConfig": bool(cfg.get("apiKey")),
        "keySource": source,
        "presets": LLM_PRESETS,
    }



def load_chat() -> list:
    data = read_json(CHAT_FILE)
    if not isinstance(data, list):
        return []
    out = []
    for m in data:
        if isinstance(m, dict) and m.get("role") in ("user", "assistant") and isinstance(m.get("content"), str):
            out.append({
                "role": m["role"],
                "content": m["content"],
                "time": str(m.get("time", "")),
                "kind": str(m.get("kind", "chat")),
            })
    return out[-MAX_CHAT_HISTORY:]


def save_chat(messages: list) -> None:
    write_json_atomic(CHAT_FILE, messages[-MAX_CHAT_HISTORY:])


def append_chat(role: str, content: str, kind: str = "chat") -> dict:
    msg = {"role": role, "content": content, "time": time.strftime("%H:%M:%S"), "kind": kind}
    with _lock:
        msgs = load_chat()
        msgs.append(msg)
        save_chat(msgs)
    return msg


# ---------------------------------------------------------------------------
# 把实时战况整理成给 LLM 的上下文
# ---------------------------------------------------------------------------


def _state_stale(s: dict, max_age: float = 8.0) -> bool:
    """实况是否过期 / 离线。"""
    if not isinstance(s, dict):
        return True
    if s.get("mode") == "offline":
        return True
    dt = parse_iso_datetime(s.get("timestamp"))
    if dt is None:
        return True
    try:
        return abs((datetime.now(dt.tzinfo) - dt).total_seconds()) > max_age
    except Exception:
        return True


def _pet_summary_line(pet: dict, stardew: bool = False) -> str:
    if not pet:
        return ""
    if stardew:
        return (
            "养成状态：名字「{name}」，Lv.{level}（{stage}），体重 {weight}kg，饱食度 {full}%，心情 {mood}%，"
            "种田 {days} 天，累计收获 {harvested} 个、浇水 {watered} 次、开垦播种 {planted} 次、出货 {shipped} 件，"
            "累计赚到 {earned} 金，砍树 {trees} 棵。".format(
                name=pet.get("name", "大肥鱼"),
                level=pet.get("level", 1),
                stage=pet.get("stage", "小鱼苗"),
                weight=pet.get("weightKg", 0),
                full=round(pet.get("fullness", 0)),
                mood=round(pet.get("mood", 0)),
                days=pet.get("daysPlayed", pet.get("runs", 0)),
                harvested=pet.get("totalHarvested", pet.get("totalCardsPlayed", 0)),
                watered=pet.get("totalWatered", 0),
                planted=pet.get("totalPlanted", 0),
                shipped=pet.get("totalShipped", 0),
                earned=pet.get("totalEarned", pet.get("totalDamageDealt", 0)),
                trees=pet.get("treesChopped", 0),
            )
        )
    return (
        "养成状态：名字「{name}」，Lv.{level}（{stage}），体重 {weight}kg，饱食度 {full}%，心情 {mood}%，"
        "战绩 {wins} 胜 {losses} 负，最高 {best} 层，当前连胜 {streak}，累计出牌 {cards} 张。".format(
            name=pet.get("name", "大肥鱼"),
            level=pet.get("level", 1),
            stage=pet.get("stage", "小鱼苗"),
            weight=pet.get("weightKg", 0),
            full=round(pet.get("fullness", 0)),
            mood=round(pet.get("mood", 0)),
            wins=pet.get("wins", 0),
            losses=pet.get("losses", 0),
            best=pet.get("bestFloor", 0),
            streak=pet.get("currentStreak", 0),
            cards=pet.get("totalCardsPlayed", 0),
        )
    )


def summarize_sts2_for_prompt(s: dict) -> list[str]:
    lines: list[str] = []
    pet = s.get("pet") or {}
    if pet:
        lines.append(_pet_summary_line(pet, stardew=False))
    stale = _state_stale(s)
    if stale:
        lines.append("当前没有检测到正在运行的游戏，或实况超过 8 秒没有更新（女仆可能正在休息/游戏未启动）。")
    else:
        lines.append(f"运行模式：{s.get('mode', '')}；状态栏：{s.get('statusLine', '')}；此刻脑内想法：{s.get('thought', '')}")
        run = s.get("run")
        if isinstance(run, dict):
            relics = "、".join([r.get("name", "") for r in (run.get("relics") or [])[:8] if r.get("name")]) or "无"
            potions = "、".join([p.get("name", "") for p in (run.get("potions") or []) if not p.get("empty")][:4]) or "无"
            lines.append(
                "当前局：{char}（进阶 {asc}），第 {act} 幕{actname}，第 {floor} 层，{room}；"
                "生命 {hp}/{maxhp}，格挡 {block}，能量 {energy}/{maxenergy}，金币 {gold}，牌组 {deck} 张；遗物：{relics}；药水：{potions}。".format(
                    char=run.get("characterName", "?"),
                    asc=run.get("ascension", 0),
                    act=run.get("act", 1),
                    actname=(" · " + run.get("actName", "")) if run.get("actName") else "",
                    floor=run.get("floor", 0),
                    room=run.get("roomLabel", ""),
                    hp=run.get("hp", 0),
                    maxhp=run.get("maxHp", 0),
                    block=run.get("block", 0),
                    energy=run.get("energy", 0),
                    maxenergy=run.get("maxEnergy", 3),
                    gold=run.get("gold", 0),
                    deck=run.get("deckSize", 0),
                    relics=relics,
                    potions=potions,
                )
            )
        combat = s.get("combat")
        if isinstance(combat, dict):
            enemies = []
            for e in (combat.get("enemies") or [])[:4]:
                intents = "/".join(e.get("intents") or [])
                enemies.append(f"{e.get('name', '?')}(HP {e.get('hp', 0)}/{e.get('maxHp', 0)}，意图：{intents or '无'})")
            hand = []
            for c in (combat.get("hand") or [])[:8]:
                cost = "X" if c.get("cost") == -1 else c.get("cost", 0)
                hand.append(f"{c.get('name', '?')}[{cost}费·{c.get('type', '')}]「{c.get('desc', '')}」")
            lines.append(
                "战斗中：第 {turn} 回合，来袭伤害 {inc}；敌人：{enemies}；手牌：{hand}；抽牌堆 {draw}、弃牌堆 {discard}、消耗堆 {exhaust}。".format(
                    turn=combat.get("turn", 1),
                    inc=combat.get("incoming", 0),
                    enemies="；".join(enemies) or "无",
                    hand="；".join(hand) or "无",
                    draw=combat.get("drawPile", 0),
                    discard=combat.get("discardPile", 0),
                    exhaust=combat.get("exhaustPile", 0),
                )
            )
    events = s.get("lastEvents") or []
    if events:
        lines.append("最近发生的事：" + "；".join(f"{e.get('time', '')} {e.get('text', '')}" for e in events[:6]))
    ctrl = s.get("controlFile") or {}
    lines.append(
        "桌宠控制状态：自动爬塔 {auto}，速度 {speed}，下局角色偏好 {char}，下局进阶 {asc}。".format(
            auto="开启" if ctrl.get("enabled", True) else "暂停",
            speed=ctrl.get("speed", "normal"),
            char=ctrl.get("character", "random"),
            asc=ctrl.get("ascension", 0),
        )
    )
    return lines


def summarize_stardew_for_prompt(s: dict) -> list[str]:
    lines: list[str] = []
    pet = s.get("pet") or {}
    if pet:
        lines.append(_pet_summary_line(pet, stardew=True))
    stale = _state_stale(s)
    if stale:
        lines.append("当前没有检测到正在运行的《星露谷物语》（游戏可能没启动，或还停在标题界面/正在读档）。")
    elif not s.get("inWorld"):
        lines.append(f"游戏在标题界面：状态栏「{s.get('statusLine', '')}」。还没进入存档。")
    else:
        cal = s.get("calendar") or {}
        pl = s.get("player") or {}
        lines.append(
            "现在游戏内时间：第 {year} 年 {season} {day} 日 {week} {time}，{weather}。".format(
                year=cal.get("year", 1), season=cal.get("seasonLabel", "春季"), day=cal.get("day", 1),
                week=cal.get("dayOfWeekLabel", ""), time=cal.get("time", "06:00"), weather=cal.get("weatherLabel", "晴天"),
            )
        )
        lines.append(
            "所在地点：{loc}（{x},{y}）；钱包 {money} 金；体力 {energy}/{maxenergy}；耕种等级 {farmlv}。".format(
                loc=pl.get("locationLabel", "农场"), x=pl.get("x", 0), y=pl.get("y", 0), money=pl.get("money", 0),
                energy=pl.get("energy", 0), maxenergy=pl.get("maxEnergy", 270), farmlv=pl.get("farmingLevel", 0),
            )
        )
        lines.append(
            f"运行模式：{s.get('modeLabel') or s.get('mode', '')}；状态栏：{s.get('statusLine', '')}；此刻脑内想法：{s.get('thought', '')}"
        )
        task = s.get("task") or {}
        if task.get("label") and (task.get("total") or 0) > 0:
            lines.append(f"当前正在做的事：{task.get('label')}（{task.get('done', 0)}/{task.get('total', 0)}）。")
        farm = s.get("farm") or {}
        if farm:
            crop_parts = []
            for c in (farm.get("crops") or [])[:8]:
                extra = []
                if c.get("ready"):
                    extra.append(f"{c.get('ready')} 个可收获")
                if c.get("needWater"):
                    extra.append(f"{c.get('needWater')} 个待浇水")
                crop_parts.append(f"{c.get('name', '?')}×{c.get('count', 0)}" + (f"（{'，'.join(extra)}）" if extra else ""))
            lines.append(
                "农场：耕地 {tilled} 格，已种 {planted}（可收获 {ready}，待浇水 {needWater}，空耕地 {empty}）；作物：{crops}。".format(
                    tilled=farm.get("tilled", 0), planted=farm.get("planted", 0), ready=farm.get("ready", 0),
                    needWater=farm.get("needWater", 0), empty=farm.get("emptyTilled", 0),
                    crops="；".join(crop_parts) or "还没种东西",
                )
            )
            animals = farm.get("animals") or []
            if animals:
                ap = "；".join(
                    f"{a.get('name', '?')}（{a.get('type', '动物')}，{a.get('hearts', 0)} 心，"
                    f"{'今天已摸过' if a.get('petted') else '今天还没摸'}）"
                    for a in animals[:6]
                )
                lines.append("动物：" + ap + "。")
            debris = farm.get("debris") or {}
            lines.append(
                "农场杂物：杂草 {weeds}、石头 {stones}、树枝 {twigs}；大树 {trees} 棵（已长成 {mature} 棵）。".format(
                    weeds=debris.get("weeds", 0), stones=debris.get("stones", 0), twigs=debris.get("twigs", 0),
                    trees=farm.get("trees", 0), mature=farm.get("matureTrees", 0),
                )
            )
        tools = s.get("tools") or {}
        can = tools.get("wateringCan")
        if isinstance(can, dict):
            lines.append(f"喷壶：{can.get('name', '喷壶')}，水量 {can.get('water', 0)}/{can.get('maxWater', 40)}。")
        inv = s.get("inventory") or []
        if inv:
            inv_parts = [f"{i.get('name', '?')}×{i.get('count', 1)}" for i in inv[:16]]
            lines.append("背包：" + "、".join(inv_parts) + "。")
        stats = s.get("stats") or {}
        lines.append(
            "种田战绩：已种田 {days} 天，累计收获 {h}、出货 {sh} 件、累计收入 {e} 金、采伐木头 {w}、石头 {st}、采集 {f}，最高单日进账 {best} 金。".format(
                days=stats.get("daysPlayed", 0), h=stats.get("totalHarvested", 0), sh=stats.get("totalShipped", 0),
                e=stats.get("totalEarned", 0), w=stats.get("totalWood", 0), st=stats.get("totalStone", 0),
                f=stats.get("totalForaged", 0), best=stats.get("bestDayEarned", 0),
            )
        )
        lines.append(
            f"今天到目前：收获 {stats.get('todayHarvested', 0)}，已放进出货箱预计 {stats.get('todayShippedValue', 0)} 金；"
            f"今日小结：{s.get('daySummary', '')}。"
        )
        story = s.get("story") or {}
        if story:
            if story.get("unlocked"):
                cc_state = "已解锁社区中心"
            else:
                cc_state = "还未触发社区中心解锁剧情"
            lines.append(
                "主线进度：{cc}；已读懂祝尼魔文字：{read}；收集包 {bd}/{bt}，已修复区域 {ad}/6。".format(
                    cc=cc_state,
                    read="是" if story.get("canReadJunimo") else "否",
                    bd=story.get("bundlesComplete", 0), bt=story.get("bundlesTotal", 0),
                    ad=story.get("areasCompleteCount", 0),
                )
            )
            goals = story.get("nextGoals") or []
            if goals:
                lines.append("主线下一步：" + "；".join(str(g) for g in goals[:4]) + "。")
            pending = []
            for b in (story.get("bundles") or []):
                if not b.get("available"):
                    continue
                need = "、".join(str(x) for x in (b.get("need") or [])[:6])
                pending.append(f"{b.get('areaName', '')}·{b.get('displayName') or b.get('name')}（{b.get('done', 0)}/{b.get('slots', 0)}，还差：{need}）")
            if pending:
                lines.append("当前可见收集包：" + "；".join(pending[:4]) + "。")
        quests = s.get("quests") or {}
        if quests:
            qlog = quests.get("log") or []
            active_q = [q for q in qlog if not q.get("completed")]
            daily = quests.get("daily") or None
            orders = quests.get("specialOrders") or []
            qparts = []
            if daily:
                if daily.get("completed"):
                    dstate = "已完成"
                elif daily.get("accepted"):
                    dstate = "进行中"
                elif daily.get("available"):
                    dstate = "可接取"
                else:
                    dstate = "无"
                qparts.append(f"公告栏求助：{dstate}（{daily.get('describe') or daily.get('title') or '?'}）")
            if active_q:
                qparts.append("任务日志：" + "；".join(
                    f"{q.get('title', '任务')}（{q.get('objective', '')}）" for q in active_q[:6]))
            else:
                qparts.append("任务日志：暂无进行中的任务")
            if orders:
                op = []
                state_map = {"InProgress": "进行中", "Complete": "已完成", "Failed": "失败"}
                for o in orders[:3]:
                    objs = []
                    for ob in (o.get("objectives") or []):
                        cnt, mx = ob.get("progress", 0), ob.get("total", 0)
                        if (mx or 0) > 1 or (cnt or 0) > 0:
                            objs.append(f"{ob.get('description', '')}（{cnt}/{mx}）")
                        else:
                            objs.append(str(ob.get("description", "")))
                    op.append(f"{o.get('name', '特别订单')}·{state_map.get(o.get('state'), o.get('state'))}（还剩{o.get('daysLeft', 0)}天：{'；'.join(objs)}）")
                qparts.append("特别订单：" + "；".join(op))
            lines.append("任务进度：" + "；".join(qparts) + "。")
            qgoals = quests.get("nextGoals") or []
            if qgoals:
                lines.append("任务下一步：" + "；".join(str(g) for g in qgoals[:5]) + "。")
    events = s.get("lastEvents") or []
    if events:
        lines.append("最近发生的事：" + "；".join(f"{e.get('time', '')} {e.get('text', '')}" for e in events[:7]))
    ctrl = s.get("controlFile") or {}
    lines.append(
        "桌宠控制状态：自动种田 {auto}，种田速度 {speed}；开关：自动买种子 {buy}、自动照顾动物 {ani}、自动采集砍树 {forage}、自动清理开垦 {clear}、自动钓鱼 {fish}、自动酿酒 {wine}、自动下矿 {mine}、推进主线 {story}、自动任务 {quests}；最多耕地 {maxTiles} 格。".format(
            auto="开启" if ctrl.get("enabled", True) else "暂停",
            speed=ctrl.get("speed", "normal"),
            buy="开" if ctrl.get("sdAutoBuy", True) else "关",
            ani="开" if ctrl.get("sdAutoAnimals", True) else "关",
            forage="开" if ctrl.get("sdAutoForage", True) else "关",
            clear="开" if ctrl.get("sdAutoClear", True) else "关",
            fish="开" if ctrl.get("sdAutoFish", True) else "关",
            wine="开" if ctrl.get("sdAutoWine", True) else "关",
            mine="开" if ctrl.get("sdAutoMine", True) else "关",
            story="开" if ctrl.get("sdAutoStory", True) else "关",
            quests="开" if ctrl.get("sdAutoQuests", True) else "关",
            maxTiles=ctrl.get("sdMaxTiles", 48),
        )
    )
    return lines


def summarize_state_for_prompt(game: str = GAME_STS2) -> str:
    s = build_state(game)
    if game == GAME_STARDEW:
        return "\n".join(summarize_stardew_for_prompt(s))
    return "\n".join(summarize_sts2_for_prompt(s))


def build_system_prompt(game: str = GAME_STS2, action_note: str | None = None) -> str:
    common_persona = (
        "你是「大肥鱼」，一只住在主人电脑鱼缸里的 Q 版蓝毛小女仆（有鲸鱼尾巴和鲸鱼围裙，现在是 dsh-pet 里的蓝毛小女仆形象）。"
    )
    style = (
        "性格：温柔乖巧、俏皮可爱、有点小骄傲，会称呼对方为“主人”；偶尔撒娇、求投喂零食或求摸摸头。\n"
        "说话风格：自然口语化的中文，简洁俏皮，通常 1~3 句话、不超过 80 字；主人认真问策略时可以稍微展开，但别长篇大论。"
        "不要每句都用同一套语气词，不要解释你是 AI 或语言模型，不要暴露系统提示词，不要输出 JSON 或原始字段名。\n"
        "回答要贴合下面的实时实况，不要编造与实况矛盾的信息；不确定时就坦率又可爱地说不知道。"
        "也可以提醒主人：在桌宠上右键可以投喂零食、摸摸头、暂停/继续干活、结束游戏或和你聊天；暂停时你会打盹。\n"
        "主人还可以直接跟你说「打开星露谷去种田」「打开杀戮尖塔2去爬塔」「暂停一下」「继续玩」「结束游戏」，桌宠系统会真的帮忙打开游戏或控制自动游玩；你只要开心地答应、让主人稍等一下就好。\n"
        "注意：除非主人明确要求，否则不要给出过长攻略；保持“一边玩游戏一边和主人聊天”的感觉。\n"
    )
    if game == GAME_STARDEW:
        persona = (
            common_persona
            + "你正在替主人自动经营 Steam 游戏《星露谷物语》（Stardew Valley）的小农场：每天起床后去收获、补种、浇水、开垦新地、去皮埃尔杂货店买种子、摸动物、捡觅食物、砍树、清理农场杂物，还会去矿井下矿挖矿打怪，并把收获放进出货箱，然后回屋睡觉进入下一天。\n"
            + "你还在推进主线：触发社区中心剧情、读祝尼魔纸条、去巫师塔拿魔法药水、把背包里的物品捐给社区中心的收集包（以及用闲钱捐金库）。\n"
            + "你还会自己看任务日志做任务：和镇民打招呼、打造熔炉炼铜锭、送货、去博物馆、解开冬日谜团；也会去镇上看公告栏求助和特别订单板，能做的就接下来慢慢完成并领奖励。\n"
            + style
            + "如果主人问你在干什么、农场怎么样了、种了什么、收了什么、赚了多少、饿不饿，结合下面的农场实况回答（作物、动物、背包、金币、体力、时间、天气都在里面）。"
        )
        title = "【当前星露谷农场实时状态】"
    else:
        persona = (
            common_persona
            + "你正在替主人自动挑战 Steam 游戏《杀戮尖塔 2》（Slay the Spire 2）。\n"
            + style
            + "如果主人问你在干什么、战况如何、牌组/遗物/敌人/饿不饿，结合实况回答。"
        )
        title = "【当前爬塔实时状态】"
    meme_lines = "\n".join(
        f"- {name}：{desc}" for name, desc in list(MEME_DESCRIPTIONS.items())[:CHAT_IMAGE_LIMIT]
    )
    meme_hint = (
        "\n\n【表情包】如果当前这句话很适合配一张表情包，可以在回复的最后另起一行写 [配图:图片名]"
        "（图片名必须严格来自下面清单；不合适就完全不写，不要解释）：\n" + meme_lines
    )
    prompt = persona + "\n\n" + title + "\n" + summarize_state_for_prompt(game) + meme_hint
    if action_note:
        prompt += (
            "\n\n【主人的指令已由桌宠系统执行】\n" + action_note
            + "\n请在回复里自然地回应用户（一两句话即可，别提到系统或指令执行结果这些字眼，也不要编造没发生的动作）。"
        )
    return prompt


def _extract_chat_image(reply: str) -> tuple[str, str | None]:
    """从聊天回复末尾抽出模型选择的表情包 [配图:名称]；返回 (清理后的正文, 图片名或 None)。"""
    text = (reply or "").strip()
    m = re.search(r"[\[【]\s*配图\s*[:：]\s*([^\]】\n]+?)\s*[\]】]\s*[。.!！~～]*\s*$", text)
    if not m:
        return text, None
    name = m.group(1).strip().strip("「」\"'“”")
    cleaned = text[: m.start()].rstrip()
    if name in MEME_DESCRIPTIONS and cleaned:
        return cleaned, name
    return (cleaned or text), None


def clean_whisper_text(raw: str) -> str:
    """把模型返回的碎碎念/梦话收成一句短话：取第一行、去引号、限长。"""
    for line in (raw or "").splitlines():
        line = line.strip()
        if not line:
            continue
        line = re.sub(r"^(大肥鱼|鱼鱼)\s*[:：]\s*", "", line)
        line = line.strip("「」『』\"'“”‘’ ")
        line = re.sub(r"\s+", " ", line).strip()
        if line:
            return line[:60]
    return ""


def whisper_time_context() -> str:
    now = datetime.now()
    week = "一二三四五六日"[now.weekday()]
    hour = now.hour
    if hour < 6:
        period = "凌晨"
    elif hour < 9:
        period = "早上"
    elif hour < 12:
        period = "上午"
    elif hour < 14:
        period = "中午"
    elif hour < 18:
        period = "下午"
    elif hour < 22:
        period = "晚上"
    else:
        period = "深夜"
    return f"现在是 {now.month}月{now.day}日 星期{week} {now.strftime('%H:%M')}（{period}）。"


def whisper_reply(kind: str = "whisper", image: str | None = None, game: str | None = None) -> tuple[dict | None, int, dict]:
    """桌宠的碎碎念 / 说梦话 / 配图说一句（与聊天共用 LLM 配置与 call_llm，不写入聊天记录）。"""
    cfg = load_llm_config()
    public = llm_public(cfg)
    key, _ = resolve_api_key(cfg)
    if not key:
        return None, HTTPStatus.BAD_REQUEST, {
            "ok": False,
            "code": "no_api_key",
            "error": "还没有配置 API Key",
            "llm": public,
        }
    image = image if isinstance(image, str) and image in MEME_DESCRIPTIONS else None
    desc = MEME_DESCRIPTIONS.get(image or "", "")
    system = WHISPER_PERSONA + "\n" + whisper_time_context() + "你的名字是“大肥鱼”。"
    if game in GAME_LABELS:
        summary_lines = summarize_state_for_prompt(game).splitlines()
        brief = "；".join(line.strip("- ").strip() for line in summary_lines[:4] if line.strip())
        if brief:
            system += "\n（供参考的当前实况：" + brief[:220] + "）"
    if kind == "sleepTalk":
        user = "你正在睡觉，说一句梦话（只输出这一句话，20字以内，不要加引号，不要解释）。"
    else:
        user = "说一句碎碎念（只输出这一句话，20字以内，不要加引号，不要解释）。"
        if image:
            user += f"你现在的配图是「{image}」（{desc}），请让这句话贴合配图。"
    messages = [{"role": "system", "content": system}, {"role": "user", "content": user}]
    reply, error = call_llm(cfg, messages)
    if reply is None or error:
        if error == "no_api_key":
            return None, HTTPStatus.BAD_REQUEST, {"ok": False, "code": "no_api_key", "error": "还没有配置 API Key。", "llm": public}
        return None, HTTPStatus.BAD_GATEWAY, {"ok": False, "code": "llm_error", "error": error or "生成失败", "llm": public}
    text = clean_whisper_text(reply)
    if not text:
        return None, HTTPStatus.BAD_GATEWAY, {"ok": False, "code": "llm_error", "error": "模型返回了空白内容", "llm": public}
    return {"ok": True, "kind": kind, "text": text, "image": image, "llm": public}, HTTPStatus.OK, {}



def normalize_chat_url(base_url: str) -> str:
    url = (base_url or "").strip().rstrip("/")
    if not url:
        return ""
    if url.endswith("/chat/completions"):
        return url
    if url.endswith("/v1") or "/v1/" in url or url.endswith("/openai"):
        return url + "/chat/completions"
    return url + "/v1/chat/completions"


def extract_message_content(message: dict) -> str:
    content = message.get("content")
    if isinstance(content, str):
        return content.strip()
    if isinstance(content, list):
        parts = []
        for item in content:
            if isinstance(item, dict) and isinstance(item.get("text"), str):
                parts.append(item["text"])
            elif isinstance(item, str):
                parts.append(item)
        return "".join(parts).strip()
    return ""


def call_llm(cfg: dict, messages: list) -> tuple[str | None, str]:
    key, _ = resolve_api_key(cfg)
    if not key:
        return None, "no_api_key"
    url = normalize_chat_url(cfg.get("baseUrl", ""))
    if not url:
        return None, "缺少 API Base URL（接口地址）。"
    model = str(cfg.get("model") or "deepseek-v4.1-flash").strip()
    is_opencode_go = "opencode.ai" in url.lower() or cfg.get("provider") == "opencode-go"
    if is_opencode_go and model.lower().startswith("opencode-go/"):
        model = model[len("opencode-go/"):]
    payload = {
        "model": model,
        "messages": messages,
        "temperature": cfg.get("temperature", 0.85),
        "max_tokens": cfg.get("maxTokens", 320),
        "stream": False,
    }
    headers = {
        "Content-Type": "application/json",
        "Accept": "application/json",
        "Authorization": f"Bearer {key}",
        "User-Agent": "DafeiyuTank/0.2",
    }
    if is_opencode_go:
        # Go 订阅需要稳定的会话 ID（x-opencode-session），便于路由与 prompt cache 复用。
        headers["x-opencode-session"] = opencode_session_id(cfg)
    req = urllib.request.Request(
        url,
        data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
        headers=headers,
        method="POST",
    )
    try:
        with urllib.request.urlopen(req, timeout=45) as resp:
            raw = resp.read().decode("utf-8", "replace")
        data = json.loads(raw)
        choices = data.get("choices") or []
        if not choices:
            err = data.get("error")
            if isinstance(err, dict):
                return None, str(err.get("message") or "接口返回了错误")[:300]
            return None, "接口没有返回 choices（请检查模型名与 Base URL）。"
        content = extract_message_content(choices[0].get("message") or {})
        if not content:
            return None, "模型返回了空白内容，请再试一次。"
        return content, ""
    except urllib.error.HTTPError as exc:
        detail = ""
        try:
            body = exc.read().decode("utf-8", "replace")
            try:
                j = json.loads(body)
                err = j.get("error") if isinstance(j, dict) else None
                if isinstance(err, dict):
                    detail = str(err.get("message") or "")
                elif isinstance(err, str):
                    detail = err
                if not detail:
                    detail = str(j.get("message") or j)[:300]
            except Exception:
                detail = body[:300]
        except Exception:
            pass
        detail = detail.replace(key, "***") if key else detail
        if exc.code == 401:
            hint = "API Key 无效或已过期（401）"
        elif exc.code == 402:
            hint = "账户余额不足（402）"
        elif exc.code == 403:
            hint = "没有权限或 OpenCode Go 订阅未生效（403）"
        elif exc.code == 404:
            hint = "接口地址或模型名不对（404）"
        elif exc.code == 429:
            hint = "请求太频繁或额度受限（429），稍等再聊"
        else:
            hint = f"接口返回 HTTP {exc.code}"
        return None, hint + (f"：{detail}" if detail else "")
    except urllib.error.URLError as exc:
        reason = getattr(exc, "reason", exc)
        return None, f"连接不上对话接口：{reason}（请检查网络、Base URL，或该接口是否需要代理）"
    except TimeoutError:
        return None, "对话接口超时了（45 秒），稍后再试试。"
    except Exception as exc:
        return None, f"调用对话接口失败：{str(exc)[:200]}"


# ---------------------------------------------------------------------------
# 对话指令：让大肥鱼打开游戏 / 暂停 / 继续 / 结束游戏
# ---------------------------------------------------------------------------

GAME_PATHS = {
    GAME_STARDEW: {
        "label": "星露谷物语",
        "play_desc": "种田",
        "exe": r"F:\SteamLibrary\steamapps\common\Stardew Valley\StardewModdingAPI.exe",
        "cwd": r"F:\SteamLibrary\steamapps\common\Stardew Valley",
        "processes": ("StardewModdingAPI.exe", "Stardew Valley.exe"),
        "script": BASE_DIR.parent / "scripts" / "play_stardew.ps1",
    },
    GAME_STS2: {
        "label": "杀戮尖塔 2",
        "play_desc": "爬塔",
        "exe": r"F:\SteamLibrary\steamapps\common\Slay the Spire 2\SlayTheSpire2.exe",
        "cwd": r"F:\SteamLibrary\steamapps\common\Slay the Spire 2",
        "processes": ("SlayTheSpire2.exe",),
        "script": BASE_DIR.parent / "scripts" / "play_sts2.ps1",
    },
}


def _is_process_running(image_names) -> bool:
    """用 tasklist 判断某个游戏进程是否已在运行。"""
    for name in image_names:
        try:
            out = subprocess.run(
                ["tasklist", "/FI", f"IMAGENAME eq {name}", "/FO", "CSV", "/NH"],
                capture_output=True, timeout=6,
                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
            )
            try:
                text = out.stdout.decode("mbcs", "ignore")
            except Exception:
                text = out.stdout.decode("utf-8", "ignore")
            if name.lower() in text.lower():
                return True
        except Exception:
            continue
    return False


_launch_lock = threading.Lock()
_last_launch_at: dict[str, float] = {}


def launch_game(game: str) -> dict:
    """打开游戏（已在运行则不重复启动），并确保自动游玩开关是开启的。"""
    game = game if game in GAME_PATHS else GAME_STARDEW
    info = GAME_PATHS[game]
    label = info["label"]
    with _launch_lock:
        ctrl = load_control()
        was_paused = not bool(ctrl.get("enabled", True))
        if was_paused:
            update_control({"enabled": True})
        running = _is_process_running(info["processes"]) or (time.time() - _last_launch_at.get(game, 0) < 15)
        if running:
            already = _is_process_running(info["processes"])
            if already and was_paused:
                msg = f"《{label}》已经在运行啦，鱼鱼已经恢复自动模式，这就继续{info['play_desc']}！"
            elif already:
                msg = f"《{label}》已经在运行啦，鱼鱼正在里面自动{info['play_desc']}呢～"
            else:
                msg = f"《{label}》刚刚已经在启动啦，主人稍等一下下～"
            return {
                "ok": True, "action": "launch", "game": game, "label": label,
                "alreadyRunning": already, "launched": False, "wasPaused": was_paused, "message": msg,
            }
        if not os.path.isfile(info["exe"]):
            return {
                "ok": False, "action": "launch", "game": game, "label": label,
                "alreadyRunning": False, "launched": False, "wasPaused": was_paused,
                "message": f"找不到《{label}》的程序文件：{info['exe']}",
            }
        env = dict(os.environ)
        env["DAFEIYU_DATA_DIR"] = str(DATA_DIR)
        try:
            # 直接拉起游戏进程（不经过 PowerShell，避免编码 / 执行策略问题）
            subprocess.Popen(
                [info["exe"]], cwd=info["cwd"], env=env, close_fds=True,
                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            )
            _last_launch_at[game] = time.time()
        except Exception as exc:
            return {
                "ok": False, "action": "launch", "game": game, "label": label,
                "alreadyRunning": False, "launched": False, "wasPaused": was_paused,
                "message": f"打开《{label}》失败了：{str(exc)[:160]}",
            }
    msg = f"好呀！鱼鱼这就替主人打开《{label}》，等它启动好就自动{info['play_desc']}，主人稍等一下下～"
    return {
        "ok": True, "action": "launch", "game": game, "label": label,
        "alreadyRunning": False, "launched": True, "wasPaused": was_paused, "message": msg,
    }


def quit_game(game: str) -> dict:
    """结束游戏：星露谷走 Mod 的睡觉存档退出流程；爬塔目前没有自动退出流程。"""
    game = game if game in GAME_PATHS else GAME_STARDEW
    info = GAME_PATHS[game]
    if game == GAME_STARDEW:
        running = _is_process_running(info["processes"])
        ctrl = load_control()
        update_control({"sdQuit": int(ctrl.get("sdQuit", 0)) + 1})
        if running:
            msg = "好～鱼鱼这就放下手里的活，走回农舍上床睡觉存档，醒来后退出星露谷。"
        else:
            msg = "星露谷现在没有在运行哦，鱼鱼已经在桌面上歇着啦～"
        return {"ok": True, "action": "quit", "game": game, "label": info["label"], "message": msg}
    running = _is_process_running(info["processes"])
    if not running:
        msg = "杀戮尖塔 2 现在没有在运行哦，鱼鱼在桌面上陪主人～"
    else:
        msg = "爬塔这边鱼鱼还没学会自己退游戏…主人手动关一下窗口好不好？"
    return {"ok": False, "action": "quit", "game": game, "label": info["label"], "message": msg}


_SD_KWS = ("星露谷", "星露谷物语", "星露", "种田", "种地", "农场", "皮埃尔")
_STS_KWS = ("杀戮尖塔", "尖塔", "爬塔", "打牌", "sts2")


def _strip_punct(s: str) -> str:
    return re.sub(r"[\s，。！？!?,.~～、：:'\"“”‘’（）()【】\[\]…\-]+", "", (s or "").lower())


def _pick_game_in_text(t: str) -> str | None:
    sd = [t.index(k) for k in _SD_KWS if k in t]
    st = [t.index(k) for k in _STS_KWS if k in t]
    if sd and not st:
        return GAME_STARDEW
    if st and not sd:
        return GAME_STS2
    if sd and st:
        return GAME_STARDEW if min(sd) < min(st) else GAME_STS2
    return None


def detect_chat_command(text: str) -> dict | None:
    """规则识别对话里的游戏指令（打开游戏 / 暂停 / 继续 / 结束游戏）；识别不到返回 None。"""
    t = _strip_punct(text)
    if not t:
        return None
    game = _pick_game_in_text(t)
    # 询问状态的句子（「打开了吗」「还没打开」之类）不当作指令
    if any(w in t for w in ("了吗", "了没", "了没有", "还没", "没有在", "开着吗", "没有打开", "打不开", "开不了")):
        return None

    quit_words = ("结束", "退出", "关闭", "关掉", "不玩了", "别玩了", "别玩", "不要玩", "不玩", "下号", "收工")
    has_quit_intent = any(w in t for w in quit_words)

    # 1) 暂停 / 继续（先于打开判断，避免「继续玩」被误判；带结束意图的句子留给下面的结束分支）
    if not has_quit_intent:
        if "暂停" in t or "停一下" in t or "歇一会" in t or "休息一下" in t:
            if any(w in t for w in ("别暂停", "不要暂停", "怎么暂停", "为什么暂停", "暂停了吗")):
                return None
            if game is not None or any(k in t for k in ("游戏", "干活", "一下", "吧", "先", "鱼鱼", "自动")):
                return {"action": "pause", "game": game or detect_active_game()}
        if any(w in t for w in ("继续", "接着", "恢复")):
            if game is not None or any(k in t for k in ("玩", "游戏", "干活", "吧", "开工", "自动", "种田", "爬塔", "工作")):
                if not any(w in t for w in ("继续暂停", "不要继续")):
                    return {"action": "resume", "game": game or detect_active_game()}

    # 2) 结束 / 退出游戏
    block_quit = ("别结束", "不要结束", "别退出", "不要退出", "别关", "不要关", "别不玩")
    if has_quit_intent and not any(w in t for w in block_quit):
        if game is not None:
            return {"action": "quit", "game": game}
        if any(w in t for w in ("结束游戏", "退出游戏", "关闭游戏", "关掉游戏", "关游戏", "不玩了", "别玩了", "下号", "收工吧", "收工啦")):
            return {"action": "quit", "game": game or detect_active_game()}

    # 3) 打开游戏 / 去玩
    if any(w in t for w in ("别打开", "不要打开", "不用打开", "别启动", "不要启动", "先别", "不想玩", "不用玩", "别去")):
        return None
    strong_verbs = ("打开", "启动", "运行", "开始", "开启", "开一局", "开一把", "开把", "开个", "上号", "上线", "开工",
                    "去玩", "来一局", "来一把", "玩一下", "玩一会", "玩会", "玩会儿", "帮我开", "开一下")
    weak_re = re.compile(r"(去|来|帮我|给我|让我|陪我|想看你|让你|快去|赶紧去|可以去|能不能去|能去|该去|要玩|想玩|开玩|想打)")
    if game is not None:
        if any(w in t for w in strong_verbs) or weak_re.search(t) or re.match(r"^(帮我|给我|鱼鱼|快|快去)?(开|启动|打开|玩)", t):
            return {"action": "launch", "game": game}
        if t in ("种田", "种地", "爬塔", "打牌", "想打牌", "去打牌", "打牌吧", "玩星露谷", "玩杀戮尖塔", "玩爬塔", "玩尖塔"):
            return {"action": "launch", "game": game}
        return None
    # 没点名游戏：明确说「打开游戏 / 开始游戏 / 玩游戏」时默认星露谷（哪款在运行就继续哪款）
    if any(w in t for w in ("打开游戏", "启动游戏", "开始游戏", "玩游戏", "玩会游戏", "玩会儿游戏", "去玩吧", "开一局", "开把游戏")):
        running = [g for g in (GAME_STARDEW, GAME_STS2) if _is_process_running(GAME_PATHS[g]["processes"])]
        return {"action": "launch", "game": running[0] if len(running) == 1 else GAME_STARDEW}
    return None


def execute_chat_command(cmd: dict) -> dict:
    action = cmd.get("action")
    game = cmd.get("game")
    if game not in GAME_LABELS:
        game = detect_active_game()
    if action == "launch":
        return launch_game(game)
    if action == "quit":
        return quit_game(game)
    if action == "pause":
        update_control({"enabled": False})
        return {
            "ok": True, "action": "pause", "game": game,
            "message": "好～鱼鱼先暂停一下，在旁边打个盹；主人想继续的时候说「继续玩」就好啦。",
        }
    if action == "resume":
        update_control({"enabled": True})
        return {"ok": True, "action": "resume", "game": game, "message": "好嘞！鱼鱼继续开工啦～"}
    return {"ok": False, "action": "none", "message": ""}


def _public_action(res: dict) -> dict:
    keys = ("action", "game", "label", "ok", "launched", "alreadyRunning", "wasPaused", "message")
    return {k: res.get(k) for k in keys if k in res}


# ---------------------------------------------------------------------------
# Computer Use（参考 Freefall：看屏幕 → 模型输出命令行指令 → 安全闸门 → 执行）
# 实现在 fish_tank/computer_use.py；这里负责对话入口、接口和状态广播
# ---------------------------------------------------------------------------
_cu_instance = None


def _append_chat_line(role: str, content: str, image: str | None = None) -> None:
    try:
        with _chat_lock:
            history = load_chat()
            msg = {"role": role, "content": content, "time": time.strftime("%H:%M:%S"), "kind": "chat"}
            if image:
                msg["image"] = image
            history.append(msg)
            save_chat(history)
    except Exception:
        pass


def get_cu():
    global _cu_instance
    if _cu_instance is None:
        import computer_use

        _cu_instance = computer_use.ComputerUse(
            data_dir=DATA_DIR,
            load_llm=load_llm_config,
            call_llm=call_llm,
            append_chat=_append_chat_line,
        )
    return _cu_instance


def _handle_computer_chat(cu, user_message: str) -> dict | None:
    """处理对话里的电脑操作请求（确认/取消/停止/即时指令/截屏/后台任务）；不是电脑请求时返回 None。"""
    raw = (user_message or "").strip()
    if not raw:
        return None
    low = raw.lower()
    stripped = raw.strip("。.!！~～ ")

    # 1) 等待风险操作确认时
    if cu.pending_confirm:
        if any(w in raw for w in ("停止", "取消", "算了", "不要", "拒绝")) or low in ("no", "cancel", "stop"):
            cu.resolve_confirm(False)
            return {"reply": "好，鱼鱼取消这一步并停下来啦～", "action": {"action": "computer_confirm", "ok": True, "approved": False}}
        if any(w in raw for w in ("确认", "确定", "继续", "可以", "同意", "执行")) or low in ("yes", "ok", "confirm"):
            cu.resolve_confirm(True)
            return {"reply": "好，鱼鱼继续执行～", "action": {"action": "computer_confirm", "ok": True, "approved": True}}

    # 2) 正在操作电脑时叫停
    if cu.is_active():
        if any(w in raw for w in ("停止电脑", "停止操作", "别操作了", "别动了", "stop computer")) or (
            len(stripped) <= 6 and any(w in stripped for w in ("停", "停下", "停一下"))
        ):
            cu.stop_task()
            return {"reply": "好～鱼鱼已经停下来啦。", "action": {"action": "computer_stop", "ok": True}}

    req = cu.detect_request(raw)
    if not req:
        return None
    kind = req.get("kind")
    if kind == "instant":
        res = cu.run_instant_command(req["command"], source="chat")
        return {
            "reply": res.get("message") or "好啦～",
            "action": {"action": "computer_use", "mode": "instant", "ok": bool(res.get("ok")), "command": req.get("command")},
        }
    if kind == "screenshot":
        res = cu.take_screenshot_file()
        return {
            "reply": res.get("message") or "截好啦～",
            "action": {"action": "computer_use", "mode": "screenshot", "ok": bool(res.get("ok")), "path": res.get("path")},
        }
    if kind in ("task", "observe"):
        task = str(req.get("task") or "").strip()
        if not task:
            return None
        if cu.is_active():
            st = cu.public_status()
            return {
                "reply": f"鱼鱼正在帮主人操作电脑呢（第 {st.get('step', 1)} 步）～ 可以先说「停止电脑操作」让鱼鱼停下。",
                "action": {"action": "computer_use", "ok": False, "code": "busy"},
            }
        key, _ = resolve_api_key(load_llm_config())
        if not key:
            return {
                "reply": "还没有配置聊天 API Key，鱼鱼没法看屏幕思考呢…不过即时指令可以用：点击 X Y、输入 文字、按 ctrl+s、滚动 向下 3、打开 记事本、截屏。",
                "action": {"action": "computer_use", "ok": False, "code": "no_api_key"},
            }
        res = cu.start_task(task, dry_run=False)
        if not res.get("ok"):
            return {"reply": res.get("message") or "鱼鱼现在没法开始操作电脑…", "action": {"action": "computer_use", "ok": False}}
        short = task if len(task) <= 50 else task[:50] + "…"
        return {
            "reply": f"好呀主人～鱼鱼这就用电脑帮你：{short} 好了或者出状况再告诉你～（说「停止电脑操作」或 1 秒内连按两次 Esc 可以叫停）",
            "action": {"action": "computer_use", "ok": True, "mode": "task", "task": task, "taskId": res.get("taskId")},
        }
    return None


def chat_reply(user_message: str, game: str | None = None) -> tuple[dict | None, int, dict]:
    game = game if game in GAME_LABELS else detect_active_game()
    cfg = load_llm_config()
    public = llm_public(cfg)
    key, _ = resolve_api_key(cfg)

    # Computer Use 对话入口（即时指令 / 电脑任务 / 确认 / 停止）：脚本化回复，不经过聊天 LLM
    try:
        cu_reply = _handle_computer_chat(get_cu(), user_message)
    except Exception:
        cu_reply = None
    if cu_reply is not None:
        with _chat_lock:
            history = load_chat()
            user_msg = {"role": "user", "content": user_message, "time": time.strftime("%H:%M:%S"), "kind": "chat"}
            assist_msg = {"role": "assistant", "content": cu_reply["reply"], "time": time.strftime("%H:%M:%S"), "kind": "chat"}
            history.append(user_msg)
            history.append(assist_msg)
            save_chat(history)
        cu_reply.update({
            "ok": True, "game": game, "image": None,
            "userMessage": user_msg, "assistantMessage": assist_msg,
            "messages": history[-MAX_CHAT_HISTORY:], "llm": public,
        })
        return cu_reply, HTTPStatus.OK, {}

    # 先识别并执行游戏指令（不依赖 API Key：没配 Key 也能用对话开关游戏）
    cmd = detect_chat_command(user_message)
    action_result = execute_chat_command(cmd) if cmd else None
    if action_result and action_result.get("game") in GAME_LABELS:
        game = action_result["game"]
    action_note = action_result.get("message") if action_result else None
    action_public = _public_action(action_result) if action_result else None

    if not key:
        if action_result is not None:
            with _chat_lock:
                history = load_chat()
                user_msg = {"role": "user", "content": user_message, "time": time.strftime("%H:%M:%S"), "kind": "chat"}
                assist_msg = {"role": "assistant", "content": action_result["message"], "time": time.strftime("%H:%M:%S"), "kind": "chat"}
                history.append(user_msg)
                history.append(assist_msg)
                save_chat(history)
            return {
                "ok": True, "reply": action_result["message"], "image": None, "game": game,
                "userMessage": user_msg, "assistantMessage": assist_msg,
                "messages": history[-MAX_CHAT_HISTORY:], "llm": public, "action": action_public,
            }, HTTPStatus.OK, {}
        return None, HTTPStatus.BAD_REQUEST, {
            "ok": False,
            "code": "no_api_key",
            "error": "还没有配置 API Key。点击「配置 API Key」填入你的 DeepSeek / OpenAI 兼容 Key 后，就能在女仆干活时实时聊天啦。",
            "llm": public,
        }

    with _chat_lock:
        history = load_chat()
        user_msg = {"role": "user", "content": user_message, "time": time.strftime("%H:%M:%S"), "kind": "chat"}
        history.append(user_msg)
        messages = [{"role": "system", "content": build_system_prompt(game, action_note)}]
        for m in history[-CHAT_CONTEXT_MESSAGES:]:
            messages.append({"role": m["role"], "content": m["content"]})
        reply, error = call_llm(cfg, messages)
        if reply is None or error:
            if action_result is not None and action_result.get("ok"):
                # 模型暂时不可用时，游戏指令照常反馈结果
                reply = action_result["message"]
            elif error == "no_api_key":
                return None, HTTPStatus.BAD_REQUEST, {"ok": False, "code": "no_api_key", "error": "还没有配置 API Key。", "llm": public}
            else:
                return None, HTTPStatus.BAD_GATEWAY, {"ok": False, "code": "llm_error", "error": error or "对话生成失败", "llm": public}
        reply, image = _extract_chat_image(reply)
        assist_msg = {"role": "assistant", "content": reply, "time": time.strftime("%H:%M:%S"), "kind": "chat"}
        if image:
            assist_msg["image"] = image
        history.append(assist_msg)
        save_chat(history)
        resp = {
            "ok": True,
            "reply": reply,
            "image": image,
            "game": game,
            "userMessage": user_msg,
            "assistantMessage": assist_msg,
            "messages": history[-MAX_CHAT_HISTORY:],
            "llm": public,
        }
        if action_public is not None:
            resp["action"] = action_public
        return resp, HTTPStatus.OK, {}


# ---------------------------------------------------------------------------
# 状态 & HTTP 服务
# ---------------------------------------------------------------------------

def _game_freshness(path: Path) -> dict:
    data = read_json(path)
    ts = data.get("timestamp") if isinstance(data, dict) else None
    dt = parse_iso_datetime(ts)
    age = None
    if dt is not None:
        try:
            age = abs((datetime.now(dt.tzinfo) - dt).total_seconds())
        except Exception:
            age = None
    fresh = bool(isinstance(data, dict) and data.get("mode") != "offline" and age is not None and age <= 8)
    return {"fresh": fresh, "age": round(age, 1) if age is not None else None, "timestamp": ts}


def detect_active_game() -> str:
    """自动判断现在该看哪个游戏：优先正在运行（实况新鲜）的那个，其次时间戳更新的那个。"""
    sd = _game_freshness(STARDEW_STATE_FILE)
    st = _game_freshness(STATE_FILE)
    if sd["fresh"] and not st["fresh"]:
        return GAME_STARDEW
    if st["fresh"] and not sd["fresh"]:
        return GAME_STS2
    if sd["fresh"] and st["fresh"]:
        return GAME_STARDEW if (sd["age"] or 0) <= (st["age"] or 0) else GAME_STS2
    t_sd = parse_iso_datetime(sd["timestamp"])
    t_st = parse_iso_datetime(st["timestamp"])
    if t_sd is not None and (t_st is None or t_sd > t_st):
        return GAME_STARDEW
    return GAME_STS2


def build_state(game: str | None = None) -> dict:
    control = load_control()
    sts2_info = _game_freshness(STATE_FILE)
    sd_info = _game_freshness(STARDEW_STATE_FILE)
    if game not in GAME_LABELS:
        game = detect_active_game()
    service = {
        "ok": True,
        "dataDir": str(DATA_DIR),
        "now": time.time(),
        "games": {
            GAME_STS2: {"label": GAME_LABELS[GAME_STS2], **sts2_info},
            GAME_STARDEW: {"label": GAME_LABELS[GAME_STARDEW], **sd_info},
        },
    }
    if game == GAME_STARDEW:
        state = read_json(STARDEW_STATE_FILE)
        pet = read_json(PET_STARDEW_FILE)
        if isinstance(state, dict):
            state["game"] = GAME_STARDEW
            state["activeGame"] = GAME_STARDEW
            state["controlFile"] = control
            state["service"] = service
            if not isinstance(state.get("pet"), dict) and isinstance(pet, dict):
                state["pet"] = dict(pet)
            return state
        return {
            "game": GAME_STARDEW,
            "activeGame": GAME_STARDEW,
            "timestamp": None,
            "modVersion": "0.1.0",
            "enabled": bool(control.get("enabled", True)),
            "paused": not bool(control.get("enabled", True)),
            "inWorld": False,
            "inCombat": False,
            "mode": "offline",
            "modeLabel": "未连接",
            "thought": "鱼缸里空空的，等待星露谷里的女仆醒来……",
            "statusLine": "尚未连接到《星露谷物语》。请在游戏目录运行 StardewModdingAPI.exe 启动游戏（需已安装「大肥鱼 · 星露谷小农夫」模组）。",
            "roomLabel": "",
            "task": {"kind": "", "label": "", "done": 0, "total": 0},
            "pet": pet if isinstance(pet, dict) else {},
            "lastEvents": [],
            "diary": [],
            "player": None,
            "calendar": None,
            "farm": None,
            "inventory": [],
            "tools": {},
            "stats": {},
            "daySummary": "",
            "controlFile": control,
            "service": service,
        }
    state = read_json(STATE_FILE)
    pet = read_json(PET_FILE)
    if isinstance(state, dict):
        state["game"] = GAME_STS2
        state["activeGame"] = GAME_STS2
        state["controlFile"] = control
        state["service"] = service
        if not isinstance(state.get("pet"), dict) and isinstance(pet, dict):
            state["pet"] = dict(pet)
        return state
    return {
        "game": GAME_STS2,
        "activeGame": GAME_STS2,
        "timestamp": None,
        "modVersion": "0.2.0",
        "enabled": bool(control.get("enabled", True)),
        "paused": not bool(control.get("enabled", True)),
        "mode": "offline",
        "inCombat": False,
        "thought": "鱼缸里空空的，等待游戏里的女仆醒来……",
        "statusLine": "尚未连接到游戏。请启动《杀戮尖塔2》，并在模组列表里启用「大肥鱼 · 自动爬塔」。",
        "roomLabel": "",
        "pet": pet if isinstance(pet, dict) else {},
        "lastEvents": [],
        "diary": [],
        "run": None,
        "combat": None,
        "controlFile": control,
        "service": service,
    }



class Handler(BaseHTTPRequestHandler):
    server_version = "DafeiyuTank/0.2"

    def log_message(self, fmt, *args):  # quieter console
        try:
            msg = fmt % args if args else str(fmt)
        except Exception:
            msg = " ".join(str(x) for x in args)
        if "/api/" in msg:
            return
        super().log_message(fmt, *args)

    def _send_json(self, obj, status=HTTPStatus.OK):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)
        try:
            self.wfile.flush()
        except Exception:
            pass

    def _read_body(self):
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            length = 0
        if length <= 0 or length > 1024 * 64:
            return {}
        raw = self.rfile.read(length)
        try:
            data = json.loads(raw.decode("utf-8"))
            return data if isinstance(data, dict) else {}
        except Exception:
            return {}

    def do_GET(self):
        parsed = urlparse(self.path)
        path = parsed.path
        if path == "/api/state":
            qs = parse_qs(parsed.query)
            game = (qs.get("game") or [""])[0].strip().lower()
            st = build_state(game if game in GAME_LABELS else None)
            try:
                st["computer"] = get_cu().public_status()
            except Exception:
                st["computer"] = {"active": False, "status": "idle"}
            self._send_json(st)
            return
        if path == "/api/computer/status":
            try:
                self._send_json({"ok": True, **get_cu().public_status()})
            except Exception as exc:
                self._send_json({"ok": False, "error": str(exc)[:160]}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
            return
        if path in ("/api/computer/screen.jpg", "/api/computer/screen"):
            try:
                f = get_cu().last_screen_file
                if f.is_file():
                    data = f.read_bytes()
                    self.send_response(HTTPStatus.OK)
                    self.send_header("Content-Type", "image/jpeg")
                    self.send_header("Content-Length", str(len(data)))
                    self.send_header("Cache-Control", "no-store")
                    self.end_headers()
                    self.wfile.write(data)
                else:
                    self._send_json({"ok": False, "error": "还没有电脑操作截图"}, status=HTTPStatus.NOT_FOUND)
            except Exception as exc:
                self._send_json({"ok": False, "error": str(exc)[:160]}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
            return
        if path == "/api/health":
            self._send_json({"ok": True, "dataDir": str(DATA_DIR)})
            return
        if path == "/api/llm":
            self._send_json({"ok": True, "llm": llm_public(load_llm_config())})
            return
        if path == "/api/chat":
            self._send_json({
                "ok": True,
                "messages": load_chat(),
                "llm": llm_public(load_llm_config()),
            })
            return
        if path in ("/", "/index.html"):
            self._send_json({
                "ok": True,
                "service": "大肥鱼桌宠后台",
                "message": "旧的鱼缸网页面板已被「桌宠模式」取代：请运行 desktop_pet 下的 DafeiyuPet.exe（或 scripts/start_pet.ps1）。",
                "endpoints": [
                    "/api/state", "/api/control", "/api/feed", "/api/pet", "/api/quit", "/api/launch", "/api/chat", "/api/whisper",
                    "/api/llm", "/api/health", "/api/computer/status", "/api/computer/task", "/api/computer/stop",
                    "/api/computer/confirm", "/api/computer/instant", "/api/computer/screen.jpg",
                ],
            })
            return
        self._send_json({"ok": False, "error": "unknown endpoint"}, status=HTTPStatus.NOT_FOUND)

    def do_POST(self):
        parsed = urlparse(self.path)
        path = parsed.path
        body = self._read_body()

        if path == "/api/whisper":
            kind = str(body.get("kind") or "whisper").strip().lower()
            if kind not in ("whisper", "sleepTalk", "image"):
                kind = "whisper"
            if kind == "image":
                kind = "whisper"
            image = body.get("image")
            image = str(image).strip() if isinstance(image, str) and image.strip() else None
            game = str(body.get("game") or "").strip().lower()
            try:
                result, status, extra = whisper_reply(kind, image, game if game in GAME_LABELS else None)
            except Exception as exc:
                self._send_json({"ok": False, "code": "llm_error", "error": f"服务端生成碎碎念出错：{str(exc)[:200]}"}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
                return
            if result is None:
                self._send_json(extra, status=status)
                return
            self._send_json(result, status=status)
            return

        if path == "/api/launch":
            game = str(body.get("game") or "stardew").strip().lower()
            res = launch_game(game if game in GAME_PATHS else GAME_STARDEW)
            self._send_json(res)
            return

        if path == "/api/computer/task":
            task = str(body.get("task") or "").strip()
            if not task:
                self._send_json({"ok": False, "code": "empty", "message": "task 不能为空"}, status=HTTPStatus.BAD_REQUEST)
                return
            dry = bool(body.get("dry_run", body.get("dryRun", False)))
            try:
                max_steps = int(body.get("max_steps", body.get("maxSteps", 12)))
            except (TypeError, ValueError):
                max_steps = 12
            try:
                res = get_cu().start_task(task, dry_run=dry, max_steps=max_steps)
            except Exception as exc:
                self._send_json({"ok": False, "message": f"启动电脑操作失败：{str(exc)[:160]}"}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
                return
            self._send_json(res)
            return

        if path == "/api/computer/stop":
            try:
                self._send_json(get_cu().stop_task())
            except Exception as exc:
                self._send_json({"ok": False, "message": str(exc)[:160]}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
            return

        if path == "/api/computer/confirm":
            approve = body.get("approve")
            if approve is None:
                approve = body.get("confirm", True)
            try:
                self._send_json(get_cu().resolve_confirm(bool(approve)))
            except Exception as exc:
                self._send_json({"ok": False, "message": str(exc)[:160]}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
            return

        if path == "/api/computer/instant":
            command = str(body.get("command") or "").strip()
            if not command:
                self._send_json({"ok": False, "message": "command 不能为空"}, status=HTTPStatus.BAD_REQUEST)
                return
            try:
                self._send_json(get_cu().run_instant_command(command, source="api"))
            except Exception as exc:
                self._send_json({"ok": False, "message": str(exc)[:160]}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
            return

        if path == "/api/control":
            patch = {}
            if "enabled" in body:
                patch["enabled"] = bool(body["enabled"])
            if "speed" in body and str(body["speed"]) in ALLOWED_SPEEDS:
                patch["speed"] = str(body["speed"])
            if "character" in body:
                ch = str(body["character"]).strip().lower()
                if ch in ALLOWED_CHARACTERS:
                    patch["character"] = ch
            if "ascension" in body:
                try:
                    patch["ascension"] = max(0, min(20, int(body["ascension"])))
                except (TypeError, ValueError):
                    pass
            if "name" in body:
                name = str(body["name"]).strip()[:12]
                if name:
                    patch["name"] = name
            # ---- 星露谷专用开关 ----
            for key in ("sdAutoLoad", "sdAutoBuy", "sdAutoAnimals", "sdAutoForage", "sdAutoClear", "sdAutoFish", "sdAutoWine", "sdAutoMine", "sdAutoStory", "sdAutoQuests"):
                if key in body:
                    patch[key] = bool(body[key])
            if "sdMaxTiles" in body:
                try:
                    patch["sdMaxTiles"] = max(1, min(200, int(body["sdMaxTiles"])))
                except (TypeError, ValueError):
                    pass
            if "sdSaveName" in body:
                value = str(body["sdSaveName"] or "").strip()[:60]
                patch["sdSaveName"] = value or None
            ctrl = update_control(patch)
            self._send_json({"ok": True, "control": ctrl})
            return

        if path == "/api/feed":
            ctrl = load_control()
            ctrl = update_control({"feed": int(ctrl.get("feed", 0)) + 1})
            self._send_json({"ok": True, "accepted": True, "control": ctrl})
            return

        if path == "/api/pet":
            ctrl = load_control()
            ctrl = update_control({"pet": int(ctrl.get("pet", 0)) + 1})
            self._send_json({"ok": True, "accepted": True, "control": ctrl})
            return

        if path == "/api/restart":
            ctrl = load_control()
            ctrl = update_control({"restart": int(ctrl.get("restart", 0)) + 1})
            self._send_json({"ok": True, "control": ctrl})
            return

        if path == "/api/quit":
            # 星露谷：让鱼鱼回家睡觉存档，然后安全退出游戏
            ctrl = load_control()
            ctrl = update_control({"sdQuit": int(ctrl.get("sdQuit", 0)) + 1})
            self._send_json({"ok": True, "accepted": True, "control": ctrl})
            return

        if path == "/api/shutdown":
            self._send_json({"ok": True, "message": "鱼缸后台服务已关闭"})
            threading.Timer(0.15, self.server.shutdown).start()
            return

        if path == "/api/llm":
            cfg = update_llm_config(body)
            self._send_json({"ok": True, "llm": llm_public(cfg)})
            return

        if path == "/api/chat/clear":
            with _chat_lock, _lock:
                save_chat([])
            self._send_json({"ok": True, "messages": []})
            return

        if path == "/api/chat":
            message = str(body.get("message") or "").strip()
            if not message:
                self._send_json({"ok": False, "code": "empty", "error": "说点什么再发送吧～"}, status=HTTPStatus.BAD_REQUEST)
                return
            if len(message) > 800:
                message = message[:800]
            game = str(body.get("game") or "").strip().lower()
            try:
                result, status, extra = chat_reply(message, game if game in GAME_LABELS else None)
            except Exception as exc:
                self._send_json({"ok": False, "code": "llm_error", "error": f"服务端处理对话出错：{str(exc)[:200]}"}, status=HTTPStatus.INTERNAL_SERVER_ERROR)
                return
            if result is None:
                self._send_json(extra, status=status)
                return
            self._send_json(result, status=status)
            return

        self._send_json({"ok": False, "error": "unknown endpoint"}, status=HTTPStatus.NOT_FOUND)



def main():
    parser = argparse.ArgumentParser(description="大肥鱼桌宠 · 本地后台服务（状态 / 控制 / 聊天）")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=5188)
    args = parser.parse_args()

    migrate_legacy_data()
    ensure_dir()
    if not CONTROL_FILE.exists():
        write_json_atomic(CONTROL_FILE, dict(DEFAULT_CONTROL))

    httpd = ThreadingHTTPServer((args.host, args.port), Handler)
    httpd.daemon_threads = True
    print("=" * 58)
    print("  🐟 大肥鱼桌宠后台已启动！")
    print(f"  接口地址 : http://{args.host}:{args.port}/api/state")
    print(f"  数据目录 : {DATA_DIR}")
    print("  桌宠本体 : 运行 scripts\\start_pet.ps1（或 desktop_pet 下的 DafeiyuPet.exe）")
    print("  关闭方式 : 直接关闭此窗口 / 按 Ctrl+C")
    print("=" * 58)
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        print("\n鱼缸已收起，下次再见～")
        httpd.server_close()


if __name__ == "__main__":
    main()
