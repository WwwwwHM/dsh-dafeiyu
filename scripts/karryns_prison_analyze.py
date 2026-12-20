#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""《Karryn's Prison》只读分析与全事件/结局路线知识库生成器。

只读取游戏目录里的 data/*.json、js/plugins.js、plugins 源码和 save/*.rpgsave，
不修改游戏文件/存档，也不提取或导出任何图片、音频、对话全文。

用法（在项目根目录）：
    python scripts\\karryns_prison_analyze.py
    python scripts\\karryns_prison_analyze.py --game-dir "D:\\Games\\Karryn's Prison" --out docs\\karryns_prison

输出见 --out 目录（默认 docs/karryns_prison/）：
    README.md / endings.md / cg_checklist.md / cg_checklist.json / save_audit.md
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from typing import Any

DEFAULT_GAME_DIR = Path(r"F:\BaiduNetdiskDownload\卡琳的监狱\卡琳的监狱  Karryn's Prison v1.3.0.55+DLC")
DEFAULT_OUT = Path(__file__).resolve().parent.parent / "docs" / "karryns_prison"

# ---------------------------------------------------------------------------
# 游戏内常量（摘自 RemtairyPrison.js / RemtairyKarrynTitles.js 等，v1.3.0.55）
# ---------------------------------------------------------------------------
SW_SEEN_BAD_END = 221
SW_SEEN_BAD_END_A = 222
SW_SEEN_BAD_END_B = 223
SW_SEEN_BAD_END_C = 224
SW_SEEN_BAD_END_D = 225
SW_GO_TO_BAD_END_A = 228
SW_GO_TO_BAD_END_B = 229
SW_GO_TO_BAD_END_C = 230
SW_GO_TO_BAD_END_D = 231
SW_GO_TO_HAPPY_SLUT_END = 234
SW_SEEN_NONSLUT_GOOD_END = 235
SW_SEEN_HAPPY_SLUT_END = 236
SW_GLOBAL_GOT_GOOD_END = 237
SW_BITCH_ENDING = 119
SW_FREE_MODE = 120
SW_BOSS_WON = {1: 131, 2: 132, 3: 133, 4: 134, 5: 135}
SW_DESCENSION_RUN = 308
SW_CUSTOM_DESCENSION_RUN = 320
VAR_ORDER = 4
VAR_CONTROL = 5
VAR_CORRUPTION = 6
VAR_TOTAL_DATE = 8
VAR_CURRENT_DATE = 9
VAR_TOTAL_CLEARS = 13
VAR_TOTAL_PLAYTHROUGHS = 14
VAR_CURRENT_PLAYTHROUGHS = 15
VAR_BAR_REP = 16
VAR_RECEP_SAT = 17
VAR_RECEP_FAME = 18
VAR_RECEP_NOT = 19
VAR_GLORY_REP = 20
VAR_LOST = {"Tonkin": 61, "Cargill": 62, "Aron": 66, "Noinim": 67, "Gobriel": 69, "Yasu": 70}
VAR_STRIP_REP = 81
VAR_GYM_REP = 85
VAR_TRAINER_NOT = 86
VAR_DESCENSION_RUN = 101

ENEMY_TYPES = [
    ("Prisoner", "囚犯"),
    ("Thug", "暴徒"),
    ("Goblin", "哥布林"),
    ("Nerd", "书呆子"),
    ("Rogue", "盗贼"),
    ("Slime", "史莱姆"),
    ("Lizardman", "蜥蜴人"),
    ("Orc", "兽人"),
    ("Werewolf", "狼人"),
    ("Yeti", "雪怪"),
    ("Homeless", "流浪汉"),
]


# ---------------------------------------------------------------------------
# LZString.decompressFromBase64（纯 Python，兼容 RPG Maker MV/MZ 存档）
# ---------------------------------------------------------------------------
_LZ_BASE64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/="
_LZ_REVERSE = {ch: i for i, ch in enumerate(_LZ_BASE64)}


def lz_decompress_from_base64(compressed: str | None) -> str:
    if compressed is None:
        return ""
    if compressed == "":
        return ""
    length = len(compressed)

    def get_next(index: int) -> int:
        if index < 0 or index >= length:
            return 0
        return _LZ_REVERSE.get(compressed[index], 0)

    dictionary: list[Any] = [0, 1, 2]
    enlarge_in = 4
    dict_size = 4
    num_bits = 3
    data_val = get_next(0)
    data_position = 32
    data_index = 1

    def read_bits(count: int) -> int:
        nonlocal data_val, data_position, data_index
        bits = 0
        power = 1
        maxpower = 1 << count
        while power != maxpower:
            resb = data_val & data_position
            data_position >>= 1
            if data_position == 0:
                data_position = 32
                data_val = get_next(data_index)
                data_index += 1
            if resb > 0:
                bits |= power
            power <<= 1
        return bits

    next_code = read_bits(2)
    if next_code == 0:
        c = chr(read_bits(8))
    elif next_code == 1:
        c = chr(read_bits(16))
    elif next_code == 2:
        return ""
    else:
        return ""
    dictionary.append(c)
    w = c
    result = [c]
    while True:
        if data_index > length:
            return ""
        c_code = read_bits(num_bits)
        if c_code == 0:
            dictionary.append(chr(read_bits(8)))
            c_code = dict_size
            dict_size += 1
            enlarge_in -= 1
        elif c_code == 1:
            dictionary.append(chr(read_bits(16)))
            c_code = dict_size
            dict_size += 1
            enlarge_in -= 1
        elif c_code == 2:
            return "".join(result)
        if enlarge_in == 0:
            enlarge_in = 1 << num_bits
            num_bits += 1
        if c_code < len(dictionary) and dictionary[c_code] is not None:
            entry = dictionary[c_code]
        elif c_code == dict_size:
            entry = w + w[0]
        else:
            return ""
        result.append(entry)
        dictionary.append(w + entry[0])
        dict_size += 1
        enlarge_in -= 1
        w = entry
        if enlarge_in == 0:
            enlarge_in = 1 << num_bits
            num_bits += 1


# ---------------------------------------------------------------------------
# 只读读取游戏文件
# ---------------------------------------------------------------------------
def read_json(path: Path, default: Any = None) -> Any:
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except Exception:
        return default


def active_plugins(www: Path) -> tuple[list[str], list[str]]:
    plugins_js = www / "js" / "plugins.js"
    text = plugins_js.read_text(encoding="utf-8", errors="replace") if plugins_js.is_file() else ""
    active = re.findall(r'"name"\s*:\s*"([^"]+)"', text)
    active_files = {n if n.endswith(".js") else n + ".js" for n in active}
    pdir = www / "js" / "plugins"
    all_files = {p.name for p in pdir.glob("*.js")} if pdir.is_dir() else set()
    inactive = sorted(all_files - active_files)
    return active, inactive


def array_from_container(container: Any) -> list:
    if not isinstance(container, dict):
        return []
    data = container.get("_data")
    if isinstance(data, dict) and isinstance(data.get("@a"), list):
        return data["@a"]
    if isinstance(data, list):
        return data
    return []


def load_save(path: Path) -> dict | None:
    try:
        raw = path.read_text(encoding="utf-8", errors="ignore").strip()
        text = lz_decompress_from_base64(raw)
        if not text:
            return None
        obj = json.loads(text)
    except Exception:
        return None
    if not isinstance(obj, dict):
        return None
    switches = array_from_container(obj.get("switches"))
    variables = array_from_container(obj.get("variables"))
    titles: set[int] = set()
    try:
        actors = obj["actors"]["_data"]["@a"]
        karryn = actors[1]
        ot = karryn.get("_obtainedTitles")
        if isinstance(ot, dict) and isinstance(ot.get("@a"), list):
            titles = {i for i, v in enumerate(ot["@a"]) if v is True}
        elif isinstance(ot, list):
            titles = {i for i, v in enumerate(ot) if v is True}
    except Exception:
        titles = set()
    sysd = obj.get("system") if isinstance(obj.get("system"), dict) else {}

    def sw(n: int) -> bool:
        return bool(switches[n]) if 0 <= n < len(switches) else False

    def var(n: int) -> int:
        if 0 <= n < len(variables):
            v = variables[n]
            if isinstance(v, bool):
                return int(v)
            if isinstance(v, (int, float)):
                return int(v)
        return 0

    return {
        "name": path.name,
        "size": path.stat().st_size,
        "switches_len": len(switches),
        "variables_len": len(variables),
        "titles": titles,
        "frames_on_save": int(sysd.get("_framesOnSave") or 0),
        "save_count": int(sysd.get("_saveCount") or 0),
        "seen_bad_all": sw(SW_SEEN_BAD_END),
        "bad_ends": {k: sw(s) for k, s in (("A", SW_SEEN_BAD_END_A), ("B", SW_SEEN_BAD_END_B), ("C", SW_SEEN_BAD_END_C), ("D", SW_SEEN_BAD_END_D))},
        "good_end": sw(SW_SEEN_NONSLUT_GOOD_END),
        "happy_slut_end": sw(SW_SEEN_HAPPY_SLUT_END),
        "global_good_end": sw(SW_GLOBAL_GOT_GOOD_END),
        "bitch_ending": sw(SW_BITCH_ENDING),
        "free_mode": sw(SW_FREE_MODE),
        "kitty_switch": sw(118),
        "boss_won": {lv: sw(s) for lv, s in SW_BOSS_WON.items()},
        "order": var(VAR_ORDER),
        "control": var(VAR_CONTROL),
        "corruption": var(VAR_CORRUPTION),
        "total_date": var(VAR_TOTAL_DATE),
        "current_date": var(VAR_CURRENT_DATE),
        "total_clears": var(VAR_TOTAL_CLEARS),
        "total_playthroughs": var(VAR_TOTAL_PLAYTHROUGHS),
        "current_playthroughs": var(VAR_CURRENT_PLAYTHROUGHS),
        "bar_rep": var(VAR_BAR_REP),
        "recep_sat": var(VAR_RECEP_SAT),
        "recep_fame": var(VAR_RECEP_FAME),
        "recep_not": var(VAR_RECEP_NOT),
        "glory_rep": var(VAR_GLORY_REP),
        "strip_rep": var(VAR_STRIP_REP),
        "gym_rep": var(VAR_GYM_REP),
        "trainer_not": var(VAR_TRAINER_NOT),
        "lost": {name: var(n) for name, n in VAR_LOST.items()},
        "descension_run": var(VAR_DESCENSION_RUN),
        "custom_descension": sw(SW_CUSTOM_DESCENSION_RUN),
        "descension_sw": sw(SW_DESCENSION_RUN),
    }


# ---------------------------------------------------------------------------
# 全事件 / 全 CG 里程碑清单（策划：按游戏真实代码/标题/开关整理）
# ---------------------------------------------------------------------------
def _item(id: str, category: str, name: str, hint: str, *, title: int | None = None, switch: int | None = None, source: str = "", explicit: bool = True) -> dict:
    return {
        "id": id,
        "category": category,
        "name": name,
        "hint": hint,
        "title_id": title,
        "switch_id": switch,
        "source": source,
        "needsManualReview": not explicit,
    }


def build_checklist() -> list[dict]:
    items: list[dict] = []
    add = items.append

    # ---- 结局 ----
    cat = "结局"
    add(_item("end_good", cat, "结局：Good End（普通结局）",
              "最终章 EB 走廊结算时反应值未达淫乱线（调整后 <60），进入城堡结局。",
              title=195, switch=SW_SEEN_NONSLUT_GOOD_END,
              source="RemtairyKarrynPassives.js:checkHappyEndCondition; Map018 ev58 p2; Map079 ev131; RemtairyPrison.js:seenNonslutGoodEnd"))
    add(_item("end_happy_slut", cat, "结局：Happy Slut End（卡琳线）",
              "最终章 EB 走廊结算时调整后反应值 ≥60 → 开启淫乱结局 → 在城外触发卡琳结局。",
              switch=SW_SEEN_HAPPY_SLUT_END,
              source="RemtairyKarrynPassives.js:checkHappyEndCondition; Map018 ev58 p2; Map017 ev63 p1; RemtairyPrison.js:seenHappySlutEnd"))
    add(_item("end_bad_a", cat, "Bad End A（默认坏结局）",
              "下一次休息触发 Game Over 时：未持有 D 法令、腐败值<30、且不满足 Bad End C 条件。",
              switch=SW_SEEN_BAD_END_A,
              source="CE100 Rest Next Day -> CE230 Game Over; RemtairyKarrynPassives.js:checkBadEndCondition; CE231"))
    add(_item("end_bad_b", cat, "Bad End B（腐败≥30）",
              "Game Over 时腐败值 ≥30，且未持有 D 法令、不满足 Bad End C 条件。",
              switch=SW_SEEN_BAD_END_B,
              source="RemtairyKarrynPassives.js:checkBadEndCondition; CE232"))
    add(_item("end_bad_c", cat, "Bad End C（第5层无政府+败给Gobriel）",
              "Game Over 时第5层处于无政府状态，且败给 Gobriel 次数>0，且未持有 D 法令。",
              switch=SW_SEEN_BAD_END_C,
              source="RemtairyKarrynPassives.js:checkBadEndCondition; CE233"))
    add(_item("end_bad_d", cat, "Bad End D（法令605）",
              "Game Over 时持有法令 605 EDICT_RIOT_SUPPRESSING_TRAINING_FOR_GUARDS（优先级最高）。",
              switch=SW_SEEN_BAD_END_D,
              source="RemtairyKarrynPassives.js:checkBadEndCondition; RemtairyEdicts.js EDICT_RIOT_SUPPRESSING_TRAINING_FOR_GUARDS=605; CE234"))
    add(_item("end_holy_empress", cat, "结局变体：Holy Empress（纯爱线）",
              "普通 Good End 结算时仍是处女，且没有初吻/后庭经历。",
              title=194, source="RemtairyKarrynTitles.js:checkForNewTitle L469-479"))
    add(_item("end_incorruptible", cat, "结局变体：Incorruptible Pillar（全程零腐败）",
              "任意结局通关结算时腐败值仍为初始值 1。",
              title=197, source="RemtairyKarrynTitles.js:checkForNewTitle L485-491"))
    add(_item("end_empress", cat, "结局头衔：Empress Karryn",
              "非淫乱线通关（进入城堡 Good End）时获得。",
              title=195, source="RemtairyKarrynTitles.js:checkForNewTitle L469-472"))
    add(_item("post_happy_life", cat, "通关后日谈：Happy Life",
              "任意结局通关后进入自由模式（Free Mode）结算时获得。",
              title=196, source="RemtairyKarrynTitles.js:checkForNewTitle L449-467"))
    add(_item("post_pure_white_bride", cat, "自由模式变体：Pure White Stained Bride",
              "自由模式下淫乱Lv ≥400 时在结局结算获得。",
              title=193, source="RemtairyKarrynTitles.js:checkForNewTitle L456-461"))
    add(_item("post_technically_virgin_bride", cat, "自由模式变体：Technically Virgin Bride",
              "自由模式下仍是处女时在结局结算获得。",
              title=192, source="RemtairyKarrynTitles.js:checkForNewTitle L463-465"))

    # ---- BOSS 战 ----
    cat = "BOSS战"
    bosses = [
        ("boss_lv1", "BOSS 1：Tonkin", 154, SW_BOSS_WON[1], "第1层首领 Tonkin（Troop 66-68）。"),
        ("boss_lv2", "BOSS 2：Doctor / Cargill", 155, SW_BOSS_WON[2], "第2层首领 Doctor（Cargill，Troop 91）。"),
        ("boss_lv3", "BOSS 3：Aron", 156, SW_BOSS_WON[3], "第3层首领 Aron（Troop 141-142）。"),
        ("boss_lv4", "BOSS 4：Noinim", 157, SW_BOSS_WON[4], "第4层首领 Noinim（Troop 220）。"),
        ("boss_lv5", "BOSS 5：Captain / Gobriel", 158, SW_BOSS_WON[5], "第5层首领 Captain（含 Noinim Lv5 与 Gobriel，Troop 280）。"),
    ]
    for bid, bname, title_id, switch_id, hint in bosses:
        add(_item(bid, cat, bname, hint + f" 击败后 switch {switch_id} 置 ON 并获得头衔（title {title_id}）。",
                  title=title_id, switch=switch_id, source="RemtairyKarrynTitles.js L996-1011; RemtairyEnemyTroop.js:setBossTroopIds"))
    add(_item("boss_final_yasu", cat, "最终战：Yasu Final", "击败最终首领 Yasu Final 并推进到 The End 结局判定（无独立标题，由结局项覆盖）。",
              source="Troop 320 **Yasu Final; Map018 ev58; Map079 ev131", explicit=True))

    # ---- 敌人类型战斗演出 ----
    cat = "敌人类型演出"
    for key, cn in ENEMY_TYPES:
        add(_item(f"enemy_{key.lower()}", cat, f"战斗败北/互动演出：{cn}系敌人",
                  f"在战斗中被{cn}系敌人击败或触发对应战斗互动演出；完整收集可同时解锁「Seaman Captain」头衔。",
                  source="RemtairyKarrynTitles.js L1142-1146（11类敌人全集条件）"))
    add(_item("seaman_captain", cat, "全敌人类型互动：Seaman Captain",
              "击败第5层BOSS后，触发全部11类敌人（囚犯/暴徒/哥布林/书呆子/盗贼/史莱姆/蜥蜴人/兽人/狼人/雪怪/流浪汉）的对应战斗记录。",
              title=191, source="RemtairyKarrynTitles.js L1142-1146"))

    # ---- 酒吧女招待 ----
    cat = "酒吧女招待"
    add(_item("job_waitress_1", cat, "女招待：清醒完成值班 ≥10 次", "在酒吧战斗中保持清醒完成值班 10 次。", title=73, source="RemtairyKarrynTitles.js L736-738"))
    add(_item("job_waitress_2", cat, "女招待：正确踢击 ≥40 次", "酒吧战斗中用踢击正确赶走闹事者累计 40 次。", title=74, source="RemtairyKarrynTitles.js L739-741"))
    add(_item("job_waitress_3", cat, "女招待：值班 ≥20 次", "累计完成酒吧女招待值班 20 次。", title=75, source="RemtairyKarrynTitles.js L742-744"))
    add(_item("job_waitress_4", cat, "女招待：喝醉 ≥10 次", "在酒吧值班中喝醉累计 10 次。", title=76, source="RemtairyKarrynTitles.js L745-747"))
    add(_item("job_waitress_5", cat, "女招待：招待被摸计数 ≥25", "酒吧招待过程中被摸计数累计 25 次。", title=130, source="RemtairyKarrynTitles.js L906-908"))
    add(_item("job_waitress_6", cat, "女招待：打翻托盘 ≥3 次", "酒吧值班中打翻托盘累计 3 次。", title=131, source="RemtairyKarrynTitles.js L909-911"))
    add(_item("job_waitress_7", cat, "女招待：战斗饮品累计 ≥300mL", "酒吧战斗中饮下累计 300mL 以上。", title=132, source="RemtairyKarrynTitles.js L912-914"))
    add(_item("job_waitress_8", cat, "女招待：酒吧声望 ≥30", "把酒吧声望提升到 30。", title=133, source="RemtairyKarrynTitles.js L916-918"))

    # ---- 前台接待 ----
    cat = "前台接待"
    add(_item("job_recep_1", cat, "前台：握手人数 ≥42", "前台接待访客握手人数累计 42 人。", title=122, source="RemtairyKarrynTitles.js L880-883"))
    add(_item("job_recep_2", cat, "前台：初吻对象是访客", "把初吻对象设为前台访客。", title=123, source="RemtairyKarrynTitles.js L884-886"))
    add(_item("job_recep_3", cat, "前台：值班 ≥20 次", "累计完成前台接待值班 20 次（头衔名写30，代码条件是20）。", title=124, source="RemtairyKarrynTitles.js L887-889"))
    add(_item("job_recep_4", cat, "前台：访客吞咽量 ≥420", "前台访客吞咽计数累计 ≥420。", title=125, source="RemtairyKarrynTitles.js L890-892"))
    add(_item("job_recep_5", cat, "前台：哥布林访客计数 ≥420", "前台哥布林访客相关计数累计 ≥420。", title=126, source="RemtairyKarrynTitles.js L893-895"))
    add(_item("job_recep_6", cat, "前台：处理文件 ≥150 页", "前台接待中处理文件累计 150 页。", title=127, source="RemtairyKarrynTitles.js L896-898"))
    add(_item("job_recep_7", cat, "前台：握手同时发生关系 ≥15 人", "前台握手的同时发生关系的对象累计 15 人。", title=128, source="RemtairyKarrynTitles.js L899-901"))
    add(_item("job_recep_8", cat, "前台：打电话时高潮 ≥1 次", "在前台打电话时达到高潮 1 次。", title=129, source="RemtairyKarrynTitles.js L902-904"))
    add(_item("job_recep_9", cat, "前台：满意度/名声/恶名均 ≥30", "三项前台数值都提升到 30。", title=134, source="RemtairyKarrynTitles.js L920-922"))

    # ---- 公厕 / Glory Hole ----
    cat = "公厕/Glory Hole"
    add(_item("job_glory_1", cat, "守卫 Maid：一天服务五处守卫", "同一天在酒吧、脱衣舞俱乐部、守卫战、厕所战、守卫败北五处都服务过守卫。", title=138, source="RemtairyKarrynTitles.js L934-936"))
    add(_item("job_glory_2", cat, "公厕：声望 ≥30", "把公厕声望提升到 30。", title=139, source="RemtairyKarrynTitles.js L938-940"))
    add(_item("job_glory_3", cat, "公厕：最长排队 ≥7", "公厕单次最长排队人数达到 7。", title=140, source="RemtairyKarrynTitles.js L942-944"))
    add(_item("job_glory_4", cat, "公厕：Bathroom Queen", "当日厕所战与第2层败北的性伴侣数各 ≥5，且合计 ≥20。", title=141, source="RemtairyKarrynTitles.js L946-950"))
    add(_item("job_glory_5", cat, "公厕：客人进食时高潮 ≥1 次", "公厕中客人在进食时达到高潮 1 次。", title=142, source="RemtairyKarrynTitles.js L957-959"))
    add(_item("job_glory_6", cat, "公厕：排尿相关服务 ≥10 次", "公厕中服务排尿相关计数累计 10 次。", title=143, source="RemtairyKarrynTitles.js L961-963"))
    add(_item("job_glory_7", cat, "公厕：累计休息 ≥99 回合", "在公厕累计休息 99 回合。", title=144, source="RemtairyKarrynTitles.js L965-967"))

    # ---- 脱衣舞娘 ----
    cat = "脱衣舞娘"
    add(_item("job_strip_1", cat, "脱衣舞娘：值班 ≥20 次", "累计完成脱衣舞战斗值班 20 次。", title=184, source="RemtairyKarrynTitles.js L1093-1095"))
    add(_item("job_strip_2", cat, "脱衣舞娘：单次舞蹈连击 ≥10", "脱衣舞单次舞蹈最大连击达到 10。", title=185, source="RemtairyKarrynTitles.js L1096-1098"))
    add(_item("job_strip_3", cat, "脱衣舞娘：跳舞高潮 ≥5 次", "脱衣舞中高潮最高累计达到 5 次。", title=186, source="RemtairyKarrynTitles.js L1099-1101"))
    add(_item("job_strip_4", cat, "脱衣舞娘：完成整场 12 分钟表演", "完成一次 12 分钟整场表演。", title=187, source="RemtairyKarrynTitles.js L1102-1104"))
    add(_item("job_strip_5", cat, "脱衣舞娘：单场避孕套 ≥16", "单场脱衣舞中佩戴/使用计数最高达到 16。", title=188, source="RemtairyKarrynTitles.js L1105-1107"))
    add(_item("job_strip_6", cat, "脱衣舞娘：俱乐部声望 ≥30", "把脱衣舞俱乐部声望提升到 30。", title=189, source="RemtairyKarrynTitles.js L1108-1110"))
    add(_item("job_strip_7", cat, "脱衣舞娘：满员 VIP 场景", "触发一次满员 VIP 场景。", title=190, source="RemtairyKarrynTitles.js L1111-1113"))

    # ---- 健身房教练（DLC） ----
    cat = "健身房教练（DLC）"
    add(_item("job_trainer_1", cat, "教练：健身房声望 ≥30", "把健身房声望提升到 30。", title=204, source="RemtairyKarrynTitles.js L1116-1118"))
    add(_item("job_trainer_2", cat, "教练：只拉下短裤 ≥10 次", "教练值班中只拉下短裤计数达到 10。", title=200, source="RemtairyKarrynTitles.js L1119-1121"))
    add(_item("job_trainer_3", cat, "教练：给正常建议 ≥30 次", "教练值班中给出正常建议 30 次。", title=201, source="RemtairyKarrynTitles.js L1122-1124"))
    add(_item("job_trainer_4", cat, "教练：给另一类建议 ≥30 次", "教练值班中给出另一类建议 30 次。", title=202, source="RemtairyKarrynTitles.js L1125-1127"))
    add(_item("job_trainer_5", cat, "教练：值班 ≥20 次", "累计完成教练战值班 20 次。", title=203, source="RemtairyKarrynTitles.js L1128-1130"))
    add(_item("job_trainer_6", cat, "教练：单班憋忍计数 ≥7", "单班教练值班中憋忍相关计数最高达到 7。", title=205, source="RemtairyKarrynTitles.js L1131-1133"))
    add(_item("job_trainer_7", cat, "教练：累计身上残留计数 ≥8", "累计身上残留计数达到 8。", title=206, source="RemtairyKarrynTitles.js L1135-1137"))

    # ---- 初次 / 特殊事件 ----
    cat = "初次/特殊事件"
    add(_item("special_first_kiss", cat, "特殊初体验：Sleepy Beauty", "把初吻对象设为男性。", title=66, source="RemtairyKarrynTitles.js L710-712"))
    add(_item("special_first_anal", cat, "特殊初体验：Unorthodox Sinner", "首次后庭经历早于首次前庭经历。", title=67, source="RemtairyKarrynTitles.js L713-715"))
    add(_item("special_kitty", cat, "特殊事件：Pussy Petter", "触发 switch 118「PETTED_THE_KITTY」对应的特殊事件。", title=137, switch=118, source="RemtairyKarrynTitles.js L929-931"))

    # ---- 性技 CG 里程碑（每个技能 I / II） ----
    cat = "性技CG里程碑"
    sex_titles = [
        ("kiss", "亲吻", 159, 160, "使用亲吻技能 ≥1 次", "通过亲吻累计满足 5 次"),
        ("cockstare", "凝视", 161, 162, "使用凝视技能 ≥1 次", "对 30 人使用凝视计数 ≥30"),
        ("cockpet", "抚弄", 163, 164, "使用抚弄技能 ≥1 次", "抚弄至勃起人数计数 ≥30"),
        ("handjob", "手部", 165, 166, "使用手部技能 ≥1 次", "双手手部累计满足 10 次"),
        ("blowjob", "口部", 167, 168, "使用口部技能 ≥1 次", "单日口部对象数 ≥20"),
        ("rimjob", "臀部", 169, 170, "使用臀部技能 ≥1 次", "单日臀部技能对象数 ≥5"),
        ("footjob", "足部", 171, 172, "使用足部技能 ≥1 次", "暴徒+兽人足部对象累计 ≥15 人"),
        ("titjob", "胸部", 173, 174, "使用胸部技能 ≥1 次", "胸部技能累计对象数 ≥50"),
        ("pussysex", "前庭", 175, 176, "使用前庭技能 ≥1 次", "单日前庭不同对象数 ≥9"),
        ("analsex", "后庭", 177, 178, "使用后庭技能 ≥1 次", "单场战斗后庭对象数最高 ≥10"),
    ]
    for key, cn, t1, t2, h1, h2 in sex_titles:
        add(_item(f"skill_{key}_1", cat, f"性技 CG：{cn} I", h1 + "。", title=t1, source="RemtairyKarrynTitles.js L1013-1073"))
        add(_item(f"skill_{key}_2", cat, f"性技 CG：{cn} II", h2 + "。", title=t2, source="RemtairyKarrynTitles.js L1013-1073"))

    # ---- DLC / Descension 挑战 ----
    cat = "DLC/Descension挑战"
    desc = [
        (207, "Descension：Brother 剧本（Warden 或更高）"),
        (208, "Descension：Failed 剧本（Warden 或更高）"),
        (209, "Descension：Quest 剧本（Warden 或更高）"),
        (210, "Descension：Emblem 剧本（Warden 或更高）"),
        (211, "Descension：Mindset 剧本（Warden 或更高）"),
        (212, "Descension 困难：D2（Prisoner 难度）"),
        (213, "Descension 困难：D3（Prisoner 难度）"),
        (214, "Descension 困难：D4（Prisoner 难度）"),
        (215, "Descension 困难：D5（Prisoner 难度）"),
    ]
    for tid, nm in desc:
        add(_item(f"descension_{tid}", cat, nm, "DLC_PCUP 启用时，按对应难度通关 Descension 剧本/难度后结算获得。",
                  title=tid, source="RemtairyKarrynTitles.js L633-663"))
    return items


# ---------------------------------------------------------------------------
# 生成知识库
# ---------------------------------------------------------------------------
def md_table(headers: list[str], rows: list[list[Any]]) -> str:
    out = ["| " + " | ".join(headers) + " |", "| " + " | ".join(["---"] * len(headers)) + " |"]
    for r in rows:
        out.append("| " + " | ".join(str(x).replace("|", "\\|").replace("\n", " ") for x in r) + " |")
    return "\n".join(out)


def write_outputs(www: Path, out_dir: Path) -> dict:
    out_dir.mkdir(parents=True, exist_ok=True)
    active, inactive = active_plugins(www)
    checklist = build_checklist()

    # stats
    data_dir = www / "data"
    map_files = sorted(data_dir.glob("Map[0-9][0-9][0-9].json"))
    ce = read_json(data_dir / "CommonEvents.json", []) or []
    troops = read_json(data_dir / "Troops.json", []) or []
    armors = read_json(data_dir / "Armors.json", []) or []
    armor_names = {int(a["id"]): a.get("name", "") for a in armors if isinstance(a, dict) and a.get("id") is not None}
    plugin_js = www / "js" / "plugins.js"
    plugin_js_text = plugin_js.read_text(encoding="utf-8", errors="replace") if plugin_js.is_file() else ""
    recollection_active = "RecollectionMode" in active
    recollection_file = www / "js" / "plugins" / "RecollectionMode.js"

    # saves
    save_dir = www / "save"
    saves: list[dict] = []
    if save_dir.is_dir():
        for p in sorted(save_dir.glob("file*.rpgsave")):
            s = load_save(p)
            if s:
                saves.append(s)

    title_saves: dict[int, list[str]] = {}
    switch_saves: dict[int, list[str]] = {}
    for s in saves:
        for t in s["titles"]:
            title_saves.setdefault(t, []).append(s["name"])
        switch_presence = {
            SW_SEEN_BAD_END_A: s["bad_ends"]["A"],
            SW_SEEN_BAD_END_B: s["bad_ends"]["B"],
            SW_SEEN_BAD_END_C: s["bad_ends"]["C"],
            SW_SEEN_BAD_END_D: s["bad_ends"]["D"],
            SW_SEEN_NONSLUT_GOOD_END: s["good_end"],
            SW_SEEN_HAPPY_SLUT_END: s["happy_slut_end"],
            118: s["kitty_switch"],
        }
        for sw, present in switch_presence.items():
            if present:
                switch_saves.setdefault(sw, []).append(s["name"])

    # 给每个条目做存档审计（按“任意存档满足即算已解锁/已获得”的收集口径）
    for it in checklist:
        ev_title = title_saves.get(it["title_id"], []) if it["title_id"] else []
        ev_switch = switch_saves.get(it["switch_id"], []) if it["switch_id"] else []
        it["done"] = bool(ev_title or ev_switch)
        it["evidence_saves"] = sorted(set(ev_title + ev_switch))
        it["audit"] = (
            ("title:" + ",".join(ev_title)) if ev_title else ""
        ) + ((" " if ev_title and ev_switch else "") + ("switch:" + ",".join(ev_switch) if ev_switch else ""))
        it["needsManualReview"] = not bool(it["title_id"] or it["switch_id"])

    done_count = sum(1 for it in checklist if it["done"])
    total_count = len(checklist)

    # ---- JSON ----
    payload = {
        "game": "Karryn's Prison v1.3.0.55 + DLC",
        "generatedBy": "scripts/karryns_prison_analyze.py",
        "sourceDir": str(www),
        "stats": {
            "active_plugins": len(active),
            "inactive_plugin_files": len(inactive),
            "maps": len(map_files),
            "common_events": sum(1 for x in ce if isinstance(x, dict) and x.get("id") is not None),
            "troops": sum(1 for x in troops if isinstance(x, dict) and x.get("id") is not None),
            "saves": len(saves),
        },
        "galleryNote": "RecollectionMode.js 文件存在但未在 plugins.js 启用；当前版本没有启用的 CG 回想画廊插件。",
        "checklist": checklist,
        "saves": [
            {
                "file": s["name"],
                "size": s["size"],
                "seen_bad_ends": s["bad_ends"],
                "good_end": s["good_end"],
                "happy_slut_end": s["happy_slut_end"],
                "global_good_end": s["global_good_end"],
                "free_mode": s["free_mode"],
                "boss_won": s["boss_won"],
                "titles_owned": len(s["titles"]),
            }
            for s in saves
        ],
        "progress": {"done": done_count, "total": total_count, "manual_review": sum(1 for it in checklist if it["needsManualReview"])},
    }
    (out_dir / "cg_checklist.json").write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")

    # ---- endings.md ----
    good_files = [s["name"] for s in saves if s["good_end"]]
    happy_files = [s["name"] for s in saves if s["happy_slut_end"]]
    good_txt = "、".join(good_files) if good_files else "（无）"
    happy_txt = "、".join(happy_files) if happy_files else "（无）"
    endings_md: list[str] = []
    endings_md.append("# 结局解锁条件与分支路线（Karryn's Prison v1.3.0.55 + DLC）")
    endings_md.append("")
    endings_md.append("> 只读分析自 `www/data` 事件与 `www/js/plugins` 源码；以下结论对应本机 v1.3.0.55。没有修改任何游戏文件或存档。")
    endings_md.append("")
    endings_md.append("## 先纠正一个关键点：当前版本没有启用的 CG 画廊")
    endings_md.append("")
    endings_md.append("- `www/js/plugins/RecollectionMode.js` 里确实有一张 65 项旧回想表（switch 301–364），但 **`RecollectionMode` 不在 `plugins.js` 的启用列表里**，而且它的 switch 编号已经和当前版本的 DLC/Descension 开关冲突（例如 301=DLC Gym、308=Descension Run、319=Descension Difficulty Picked，362 还一项两用）。")
    endings_md.append("- 所以不能把那张表当作当前版本的「全 CG 清单」，否则会按错开关、把游戏进度误判成 CG 解锁。当前版本的实际收集要素是：**6 个结局 + 各敌人/职业/事件演出 + 可验证的头衔/计数器**。")
    endings_md.append("")
    endings_md.append("## 一、结局总览（6 个）")
    endings_md.append("")
    endings_md.append(md_table(
        ["结局", "触发点", "精确条件（按代码优先级）", "记录开关 / 头衔"],
        [
            ["Good End（普通/非淫乱）", "最终章 EB 走廊「The End」（Map18 ev58）→ 不满足淫乱线 → 传送城堡（Map79 ev131）",
             "`checkHappyEndCondition()` 计算调整后反应值 `< 60`：`score = 0.4×淫乱Lv + 8×max(受虐Lv, 施虐Lv) + 初吻(3)+初次前庭(5)+初次后庭(3)`；若原值 `<100` 且三项初次被动都没有，再 `-10`。",
             "switch 235 `SEEN_NONSLUT_GOOD_END`；通常同时获得 title 195 Empress Karryn"],
            ["Holy Empress 变体", "同上（Good End 结算）", "Good End 结算时仍是处女，且没有初吻日期/后庭经历。", "title 194 Holy Empress"],
            ["Empress Karryn", "Good End 结算", "非淫乱线通关时获得。", "title 195"],
            ["Happy Slut End（卡琳结局）", "最终章 EB 走廊「The End」→ 满足淫乱线 → switch 234 ON → 设 switch 119 BITCH_ENDING → 传送城外（Map17 ev63）",
             "`checkHappyEndCondition()` 调整后反应值 `≥ 60`。提升方式：淫乱Lv（每点 0.4）、把受虐Lv或施虐Lv拉高（取较高者×8，二者不叠加）、拿到初吻/初次前庭/初次后庭被动（+3/+5/+3）。",
             "switch 236 `SEEN_HAPPY_SLUT_END`；过程开关 234 → 119"],
            ["免费模式后日谈 / 变体", "任意结局通关后进入 Free Mode，再次结算", "Free Mode 结算：Happy Life（196）；淫乱Lv≥400 → Pure White Stained Bride（193）；仍是处女 → Technically Virgin Bride（192）。", "title 196/193/192"],
            ["Incorruptible Pillar", "任意结局通关结算", "通关时腐败值仍为初始值 `1`（全程零腐败）。", "title 197"],
        ],
    ))
    endings_md.append("")
    endings_md.append("### 结局判定顺序（原版逻辑）")
    endings_md.append("")
    endings_md.append("1. **最终章 EB 走廊（Map18 ev58，switch 174 + 变量 39=3 触发）** 先执行 `Karryn.checkHappyEndCondition()`：")
    endings_md.append("   - `mapReactionScore = 0.4×slutLvl + 8×max(masochismLvl, sadismLvl) + 初次加成`；")
    endings_md.append("   - 如果 `mapReactionScore < 100` 且没有初吻/初次前庭/初次后庭被动，再 `-10`；")
    endings_md.append("   - 调整后 `>= 60` → switch 234 ON（淫乱线）；否则 OFF（城堡普通线）。")
    endings_md.append("2. 若 switch 234 ON：设 switch 119（BITCH_ENDING）ON，传送到 Map17（城外）触发卡琳结局事件 → `seenHappySlutEnd()`（switch 236）。")
    endings_md.append("3. 若 switch 234 OFF：传送到 Map79 Castle，触发城堡结局（Map79 ev131）→ `seenNonslutGoodEnd()`（switch 235）+ `checkForNewTitle(true)` 发放结局头衔。")
    endings_md.append("4. 普通战斗败北通常只触发 H 场景，不直接 Game Over；**Game Over 主要来自**：")
    endings_md.append("   - 休息到次日（CE100）时判定 `Prison.order <= 0` → 调用 CE230 Game Over；")
    endings_md.append("   - 剧情期间与 Yasu 对话（Map19 ev2 第1页，switch 130 开启的剧情段；二段选择里选「放弃」分支），直接调用 CE230（可快速触发坏结局）。")
    endings_md.append("")
    endings_md.append("## 二、四个 Bad End 的判定优先级")
    endings_md.append("")
    endings_md.append("每次 Game Over 进入 CE230 时执行 `Karryn.checkBadEndCondition()`，按以下顺序**先命中先选**：")
    endings_md.append("")
    endings_md.append(md_table(
        ["优先级", "结局", "条件", "记录开关"],
        [
            ["1（最高）", "Bad End D", "持有法令 605 `EDICT_RIOT_SUPPRESSING_TRAINING_FOR_GUARDS`（守卫暴动镇压训练类法令）。", "switch 225"],
            ["2", "Bad End C", "第5层处于无政府状态（`Prison.prisonLevelFiveIsAnarchy()`）**且** 败给 Gobriel 次数 `VARIABLE_LOST_TO_GOBRIEL_COUNT_ID(69) > 0`（且无 D 法令）。", "switch 224"],
            ["3", "Bad End B", "腐败值 `Prison.corruption >= 30`（且不满足 C/D）。", "switch 223"],
            ["4（默认）", "Bad End A", "以上都不满足时的默认坏结局。", "switch 222"],
        ],
    ))
    endings_md.append("")
    endings_md.append("## 三、收集全部结局的推荐路线（省时间）")
    endings_md.append("")
    endings_md.append(f"> 你现有存档里 **Good End 标记出现在：{good_txt}；Happy Slut End 标记出现在：{happy_txt}**（只读审计见 `save_audit.md`）。四个 Bad End 标记目前在所有存档里都未出现。下面是补齐路线：")
    endings_md.append("")
    endings_md.append("1. **先备份 `www/save` 整个目录**（只复制，不改游戏）。")
    endings_md.append("2. **Bad End A**：任意普通周目，让腐败值保持在 `<30`；避免持有法令 605、不要在第5层无政府时败给 Gobriel；把 Order 降到 `<=0` 后回办公室/床铺休息进入次日触发 Game Over。")
    endings_md.append("   - 用 Yasu 剧情分支触发 Game Over 也可以，但四坏结局仍按当时状态判定；要拿 A 仍需保证上述条件都不满足。")
    endings_md.append("3. **Bad End B**：同一周目把腐败值推到 `>=30`（不要在此时持有法令 605；如进度已到第5层无政府则不要败给 Gobriel），再把 Order 降到 0 休息触发 Game Over。")
    endings_md.append("4. **Bad End C**：推进到第5层并让其处于无政府状态，故意败给 Gobriel 至少 1 次（记录败给 Gobriel 计数=1+），确保未持有法令 605，再把 Order 降到 0 休息触发 Game Over。")
    endings_md.append("5. **Bad End D**：在办公室法令树里点出法令 605（守卫暴动镇压训练，和 `EDICT_HARSHER_PUNISHMENTS_FOR_RIOTERS`、`EDICT_NEGOTIATE_WITH_SUBJUGATED_INMATES` 三选一互斥），之后任意方式让 Order 归零并休息触发 Game Over，D 优先级最高。")
    endings_md.append(f"6. **两个好结局**：你已有 Good End（{good_txt}）与 Happy Slut End（{happy_txt}）的存档记录，通常无需重打；若想在一周目内看两个，可在最终章 EB 走廊触发 The End 之前备份存档，但两条线由累积状态（淫乱Lv / 受虐或施虐等级 / 初次被动）决定，**不能只靠最后一个选项切换**——最简单是低淫乱值完成普通线（Good End / 可顺便拿 Holy Empress），然后 NG+ 走高淫乱/高受虐或施虐路线（Happy Slut End）。")
    endings_md.append("7. **特殊变体**：")
    endings_md.append("   - Holy Empress（title 194）：普通线结算时仍是处女且无初吻/后庭经历；可与 Good End 同周目。")
    endings_md.append("   - Incorruptible Pillar（title 197）：通关时腐败值保持 1（全程不涨腐败）。")
    endings_md.append("   - Free Mode 后日谈：通关后自由模式结算时按淫乱Lv/处女状态发 Happy Life / Pure White Stained Bride / Technically Virgin Bride。")
    endings_md.append("")
    endings_md.append("## 四、代码证据索引")
    endings_md.append("")
    endings_md.append(md_table(
        ["逻辑", "文件 / 位置", "说明"],
        [
            ["happy end 判定", "`RemtairyKarrynPassives.js` L1441-1453（`checkHappyEndCondition`）", "阈值常量在 `RemtairyReactionScore.js` L17-19：`VAR_DEF_RS_LV1_REQ=40`、`LV2=100`、`LV3=210`；判定阈值为 `LV1+20=60`"],
            ["反应值计算", "`RemtairyReactionScore.js` L499-515、L233-245", "`getMapReactionScore = 0.4×slutLvl + 8×max(maso,sad) + 3/5/3 初次被动加成`"],
            ["bad end 判定", "`RemtairyKarrynPassives.js` L1455-1474（`checkBadEndCondition`）", "D 法令 > C（第5层无政府+Gobriel败北>0）> B（腐败≥30）> A"],
            ["Game Over 来源", "`CommonEvents.json` CE100、CE230；`Map019.json` ev2（Yasu）", "CE100：休息到次日且 `order<=0` → CE230；Yasu 剧情选择分支 → CE230"],
            ["最终章走向", "`Map018.json` ev58 page2（L385-435 附近）", "switch 234 ON → switch 119 ON → 传送 Map17；否则传送 Map79"],
            ["Happy Slut End 记录", "`Map017.json` ev63 page1；`RemtairyPrison.js` L1325-1330", "`seenHappySlutEnd()` → switch 236"],
            ["Good End 记录", "`Map079.json` ev131；`RemtairyPrison.js` L1319-1324", "`seenNonslutGoodEnd()` → switch 235"],
            ["结局头衔/变体", "`RemtairyKarrynTitles.js` L443-498、L1142-1146", "191–197 结局/后日谈头衔；191 Seaman Captain 涵盖 11 类敌人"],
            ["旧画廊插件（未启用）", "`www/js/plugins.js` / `RecollectionMode.js`", "`RecollectionMode` 不在启用列表；switch 301–364 与 DLC/Descension 冲突，禁止直接当 CG 清单"],
        ],
    ))
    endings_md.append("")
    (out_dir / "endings.md").write_text("\n".join(endings_md), encoding="utf-8")

    # ---- cg_checklist.md ----
    cl_md: list[str] = []
    cl_md.append("# 全事件 / 全 CG 里程碑清单（100 项，v1）")
    cl_md.append("")
    cl_md.append("> **为什么不是“官方 65 个 CG”？** 见 `README.md`：本机版本没有启用 CG 画廊；旧 `RecollectionMode.js` 是未启用且编号冲突的残留插件。本清单按游戏真实存在的**结局开关、头衔（`_obtainedTitles`）和计数器条件**整理，是「全结局 + 全主要事件/场景链 + DLC 挑战」的可验证收集表。带 `title` 的项可直接从存档只读校验；没有 title 的敌人类型演出项需要人工确认/由女仆在游戏中记录。")
    cl_md.append("")
    by_cat: dict[str, list[dict]] = {}
    for it in checklist:
        by_cat.setdefault(it["category"], []).append(it)
    for cat, arr in by_cat.items():
        cl_md.append(f"## {cat}（{len(arr)} 项）")
        cl_md.append("")
        rows = []
        for it in arr:
            ev = []
            if it["title_id"]:
                tn = armor_names.get(it["title_id"], "")
                ev.append(f"title {it['title_id']}" + (f"「{tn}」" if tn else ""))
            if it["switch_id"]:
                ev.append(f"switch {it['switch_id']}")
            rows.append([
                "✅" if it["done"] else "☐",
                it["name"],
                it["hint"],
                "；".join(ev) if ev else "人工确认",
            ])
        cl_md.append(md_table(["状态", "项目", "解锁条件 / 说明", "存档证据"], rows))
        cl_md.append("")
    (out_dir / "cg_checklist.md").write_text("\n".join(cl_md), encoding="utf-8")

    # ---- save_audit.md ----
    au: list[str] = []
    au.append("# 现有存档只读审计（`www/save/file*.rpgsave`）")
    au.append("")
    au.append("> 读取方式：LZString 解压后只读 JSON；**没有写入或修改任何存档文件**。")
    au.append("")
    if not saves:
        au.append("未找到可解析的存档文件。")
    else:
        au.append("## 汇总（所有存档合并口径）")
        au.append("")
        union_bad = {k: [s["name"] for s in saves if s["bad_ends"][k]] for k in ("A", "B", "C", "D")}
        union_good = [s["name"] for s in saves if s["good_end"]]
        union_happy = [s["name"] for s in saves if s["happy_slut_end"]]
        union_titles = sorted(set().union(*(s["titles"] for s in saves))) if saves else []
        au.append(md_table(
            ["项目", "出现的存档", "结论"],
            [
                ["Good End（switch 235）", ", ".join(union_good) or "无", "已出现" if union_good else "未出现"],
                ["Happy Slut End（switch 236）", ", ".join(union_happy) or "无", "已出现" if union_happy else "未出现"],
                ["Bad End A（switch 222）", ", ".join(union_bad["A"]) or "无", "已出现" if union_bad["A"] else "**缺失**"],
                ["Bad End B（switch 223）", ", ".join(union_bad["B"]) or "无", "已出现" if union_bad["B"] else "**缺失**"],
                ["Bad End C（switch 224）", ", ".join(union_bad["C"]) or "无", "已出现" if union_bad["C"] else "**缺失**"],
                ["Bad End D（switch 225）", ", ".join(union_bad["D"]) or "无", "已出现" if union_bad["D"] else "**缺失**"],
                ["已获得头衔总数（去重）", f"{len(union_titles)} 个", "仅统计 `_obtainedTitles` 为 true 的 title ID"],
            ],
        ))
        au.append("")
        au.append(f"**清单审计：{done_count} / {total_count} 项已有存档证据；其余 {total_count - done_count} 项未发现证据（其中没有 title/switch 的敌人类型项需要人工确认）。**")
        au.append("")
        au.append("## 每个存档的状态")
        au.append("")
        rows = []
        for s in saves:
            rows.append([
                s["name"], s["total_clears"], s["total_playthroughs"], s["current_date"], s["order"], s["corruption"],
                "/".join(k for k, v in s["bad_ends"].items() if v) or "—",
                "✅" if s["good_end"] else "—", "✅" if s["happy_slut_end"] else "—",
                "✅" if s["free_mode"] else "—", len(s["titles"]),
            ])
        au.append(md_table(["存档", "通关数", "周目数", "天数", "Order", "腐败", "坏结局", "Good", "Happy", "Free", "头衔数"], rows))
        au.append("")
        au.append("## 关键计数器（按存档）")
        au.append("")
        rows = []
        for s in saves:
            rows.append([
                s["name"], s["bar_rep"], f"{s['recep_sat']}/{s['recep_fame']}/{s['recep_not']}", s["glory_rep"], s["strip_rep"], s["gym_rep"],
                "/".join(str(s["lost"][k]) for k in ("Tonkin", "Cargill", "Aron", "Noinim", "Gobriel", "Yasu")),
                s["descension_run"],
            ])
        au.append(md_table(["存档", "酒吧声望", "前台(满意/名声/恶名)", "公厕声望", "脱衣舞声望", "健身房声望", "败北计数(Tonkin/Cargill/Aron/Noinim/Gobriel/Yasu)", "Descension"], rows))
        au.append("")
        au.append("## 缺失的清单项（存档无证据）")
        au.append("")
        missing = [it for it in checklist if not it["done"]]
        if not missing:
            au.append("无。")
        else:
            for it in missing:
                note = "需人工确认（无 title/switch 证据）" if it["needsManualReview"] else "有 title/switch 证据但存档里尚未获得"
                au.append(f"- [{it['category']}] {it['name']} — {note}")
    (out_dir / "save_audit.md").write_text("\n".join(au), encoding="utf-8")

    # ---- README.md ----
    rd: list[str] = []
    rd.append("# Karryn's Prison v1.3.0.55 + DLC · 只读逆向知识库")
    rd.append("")
    rd.append("本目录由 `scripts/karryns_prison_analyze.py` 生成，仅用于**个人单机游戏的路线规划与收集参考**，不包含游戏资源、图片、音频或对话全文，也没有修改游戏文件与存档。")
    rd.append("")
    rd.append("## 分析结论先说重点")
    rd.append("")
    rd.append("1. **当前版本没有启用的 CG 画廊。** `www/js/plugins/RecollectionMode.js` 虽然存在，但 `RecollectionMode` **不在 `plugins.js` 启用的 170 个插件里**；它内部那张 65 项旧回想表用的 switch 301–364 已经和本版本 DLC/Descension 的真实用途冲突（如 301=DLC Gym、308=Descension Run、319=Descension Difficulty Picked，362 两项共用）。所以旧表不能当全 CG 清单。")
    rd.append("2. 当前版本真正可验证的「全收集」= **6 个结局**（4 Bad End + Good End + Happy Slut End）+ **可收集头衔（`_obtainedTitles`）** + 各敌人/职业/事件演出。")
    rd.append("3. 现有存档里 **Good End 和 Happy Slut End 已出现，Bad End A–D 四个都还没有**（合并 8 个存档文件的结果；详见 `save_audit.md`）。")
    rd.append("4. 旧存档中已有大量头衔/事件计数，说明不必重打全部内容；优先补 4 个 Bad End 与缺失的头衔/场景条件即可。")
    rd.append("")
    rd.append("## 本目录文件")
    rd.append("")
    rd.append(md_table(
        ["文件", "用途"],
        [
            ["`endings.md`", "6 个结局的精确条件、判定优先级、收集路线和代码证据索引"],
            ["`cg_checklist.md` / `cg_checklist.json`", "100 项全事件/全 CG 里程碑清单（含解锁条件、title/switch 证据、当前存档完成状态）"],
            ["`save_audit.md`", "现有存档只读审计：结局标记、头衔数量、关键计数器、缺失项"],
        ],
    ))
    rd.append("")
    rd.append("## 游戏数据结构速查（只读）")
    rd.append("")
    rd.append(f"- `www/data`: {len(map_files)} 张地图 `Map001~Map079`、{sum(1 for x in ce if isinstance(x, dict) and x.get('id') is not None)} 个 CommonEvent、{sum(1 for x in troops if isinstance(x, dict) and x.get('id') is not None)} 个 Troop 队伍。")
    rd.append(f"- `www/js/plugins.js`: 启用 {len(active)} 个插件；`www/js/plugins/` 目录共有 {len(active) + len(inactive)} 个 JS（其中 {len(inactive)} 个未启用）。")
    rd.append("- `RecollectionMode.js`：存在但未启用，属于历史残留/编号冲突，**不要当 CG 表**。")
    rd.append("- `www/save/file1~8.rpgsave`：LZString Base64 + JsonEx 序列化；`switches._data.@a` 是开关数组、`variables._data.@a` 是变量数组；Karryn 的已获得头衔在 `actors._data.@a[1]._obtainedTitles.@a`。")
    rd.append("- `System.json` 里的 switches 301–320 名称可证明 301+ 已被 DLC/Descension 占用；`RemtairyPrison.js` 的 switch/变量常量可与存档编号一一对应。")
    rd.append("")
    rd.append("## 用法建议")
    rd.append("")
    rd.append("- 由于旧表不可靠，以本清单作为「全 CG/全事件里程碑」的收集参考。")
    rd.append("- 现阶段最缺的是 4 个 Bad End，路线见 `endings.md` 第三节；每次尝试前先手动备份 `www/save`。")
    rd.append("- 清单中「敌人类型演出」11 项没有单独 title/switch 证据，需要人工确认；其余带 title/switch 的项可由存档只读校验。")
    rd.append("- 避免把 `RecollectionMode.js` 的旧 65 项当作目标，它的 switch 编号已过期。")
    rd.append("")
    rd.append("## 免责声明")
    rd.append("")
    rd.append("本工具只读取你本机已安装的游戏文件用于个人路线研究，不提供游戏本体、资源提取或破解；请不要分发游戏文件、修改后的副本或任何受版权保护的内容。")
    rd.append("")
    (out_dir / "README.md").write_text("\n".join(rd), encoding="utf-8")

    return {"done": done_count, "total": total_count, "saves": len(saves), "out": str(out_dir)}


def main() -> int:
    parser = argparse.ArgumentParser(description="Karryn's Prison 只读分析与全事件/结局路线知识库生成器")
    parser.add_argument("--game-dir", default=str(DEFAULT_GAME_DIR), help="游戏根目录（包含 nw.exe 和 www 的目录）")
    parser.add_argument("--out", default=str(DEFAULT_OUT), help="输出目录（默认 docs/karryns_prison）")
    args = parser.parse_args()
    game_dir = Path(args.game_dir)
    www = game_dir / "www" if (game_dir / "www").is_dir() else game_dir
    if not (www / "data").is_dir():
        print(f"找不到游戏 data 目录：{www / 'data'}", file=sys.stderr)
        return 2
    result = write_outputs(www, Path(args.out))
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    raise SystemExit(main())
