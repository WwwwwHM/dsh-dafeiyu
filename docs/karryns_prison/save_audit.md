# 现有存档只读审计（`www/save/file*.rpgsave`）

> 读取方式：LZString 解压后只读 JSON；**没有写入或修改任何存档文件**。

## 汇总（所有存档合并口径）

| 项目 | 出现的存档 | 结论 |
| --- | --- | --- |
| Good End（switch 235） | file4.rpgsave, file5.rpgsave | 已出现 |
| Happy Slut End（switch 236） | file1.rpgsave, file2.rpgsave, file3.rpgsave, file4.rpgsave, file5.rpgsave, file6.rpgsave, file7.rpgsave | 已出现 |
| Bad End A（switch 222） | 无 | **缺失** |
| Bad End B（switch 223） | 无 | **缺失** |
| Bad End C（switch 224） | 无 | **缺失** |
| Bad End D（switch 225） | 无 | **缺失** |
| 已获得头衔总数（去重） | 56 个 | 仅统计 `_obtainedTitles` 为 true 的 title ID |

**清单审计：35 / 100 项已有存档证据；其余 65 项未发现证据（其中没有 title/switch 的敌人类型项需要人工确认）。**

## 每个存档的状态

| 存档 | 通关数 | 周目数 | 天数 | Order | 腐败 | 坏结局 | Good | Happy | Free | 头衔数 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| file1.rpgsave | 1 | 0 | 44 | 99 | 67 | — | — | ✅ | ✅ | 50 |
| file2.rpgsave | 1 | 0 | 28 | 99 | 40 | — | — | ✅ | — | 39 |
| file3.rpgsave | 1 | 1 | 30 | 93 | 1 | — | — | ✅ | — | 40 |
| file4.rpgsave | 2 | 1 | 11 | 100 | 2 | — | ✅ | ✅ | — | 41 |
| file5.rpgsave | 2 | 1 | 11 | 100 | 2 | — | ✅ | ✅ | — | 41 |
| file6.rpgsave | 1 | 1 | 28 | 60 | 1 | — | — | ✅ | — | 39 |
| file7.rpgsave | 1 | 1 | 6 | 97 | 1 | — | — | ✅ | — | 41 |
| file8.rpgsave | 0 | 0 | 1 | 60 | 1 | — | — | — | — | 3 |

## 关键计数器（按存档）

| 存档 | 酒吧声望 | 前台(满意/名声/恶名) | 公厕声望 | 脱衣舞声望 | 健身房声望 | 败北计数(Tonkin/Cargill/Aron/Noinim/Gobriel/Yasu) | Descension |
| --- | --- | --- | --- | --- | --- | --- | --- |
| file1.rpgsave | 11 | 11/3/15 | 10 | 18 | 15 | 0/0/0/0/0/0 | 0 |
| file2.rpgsave | 2 | 6/3/2 | 2 | 3 | 3 | 0/0/0/0/0/0 | 1 |
| file3.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 0 |
| file4.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 0 |
| file5.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 1 |
| file6.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 0 |
| file7.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 1 |
| file8.rpgsave | 0 | 5/3/0 | 0 | 0 | 0 | 0/0/0/0/0/0 | 0 |

## 缺失的清单项（存档无证据）

- [结局] Bad End A（默认坏结局） — 有 title/switch 证据但存档里尚未获得
- [结局] Bad End B（腐败≥30） — 有 title/switch 证据但存档里尚未获得
- [结局] Bad End C（第5层无政府+败给Gobriel） — 有 title/switch 证据但存档里尚未获得
- [结局] Bad End D（法令605） — 有 title/switch 证据但存档里尚未获得
- [结局] 结局变体：Incorruptible Pillar（全程零腐败） — 有 title/switch 证据但存档里尚未获得
- [结局] 自由模式变体：Pure White Stained Bride — 有 title/switch 证据但存档里尚未获得
- [结局] 自由模式变体：Technically Virgin Bride — 有 title/switch 证据但存档里尚未获得
- [BOSS战] 最终战：Yasu Final — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：囚犯系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：暴徒系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：哥布林系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：书呆子系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：盗贼系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：史莱姆系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：蜥蜴人系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：兽人系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：狼人系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：雪怪系敌人 — 需人工确认（无 title/switch 证据）
- [敌人类型演出] 战斗败北/互动演出：流浪汉系敌人 — 需人工确认（无 title/switch 证据）
- [酒吧女招待] 女招待：清醒完成值班 ≥10 次 — 有 title/switch 证据但存档里尚未获得
- [酒吧女招待] 女招待：正确踢击 ≥40 次 — 有 title/switch 证据但存档里尚未获得
- [酒吧女招待] 女招待：值班 ≥20 次 — 有 title/switch 证据但存档里尚未获得
- [酒吧女招待] 女招待：喝醉 ≥10 次 — 有 title/switch 证据但存档里尚未获得
- [酒吧女招待] 女招待：酒吧声望 ≥30 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：握手人数 ≥42 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：初吻对象是访客 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：值班 ≥20 次 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：访客吞咽量 ≥420 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：处理文件 ≥150 页 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：握手同时发生关系 ≥15 人 — 有 title/switch 证据但存档里尚未获得
- [前台接待] 前台：满意度/名声/恶名均 ≥30 — 有 title/switch 证据但存档里尚未获得
- [公厕/Glory Hole] 守卫 Maid：一天服务五处守卫 — 有 title/switch 证据但存档里尚未获得
- [公厕/Glory Hole] 公厕：声望 ≥30 — 有 title/switch 证据但存档里尚未获得
- [公厕/Glory Hole] 公厕：Bathroom Queen — 有 title/switch 证据但存档里尚未获得
- [公厕/Glory Hole] 公厕：累计休息 ≥99 回合 — 有 title/switch 证据但存档里尚未获得
- [脱衣舞娘] 脱衣舞娘：值班 ≥20 次 — 有 title/switch 证据但存档里尚未获得
- [脱衣舞娘] 脱衣舞娘：完成整场 12 分钟表演 — 有 title/switch 证据但存档里尚未获得
- [脱衣舞娘] 脱衣舞娘：单场避孕套 ≥16 — 有 title/switch 证据但存档里尚未获得
- [脱衣舞娘] 脱衣舞娘：俱乐部声望 ≥30 — 有 title/switch 证据但存档里尚未获得
- [脱衣舞娘] 脱衣舞娘：满员 VIP 场景 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：健身房声望 ≥30 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：只拉下短裤 ≥10 次 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：给正常建议 ≥30 次 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：给另一类建议 ≥30 次 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：值班 ≥20 次 — 有 title/switch 证据但存档里尚未获得
- [健身房教练（DLC）] 教练：单班憋忍计数 ≥7 — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：亲吻 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：凝视 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：抚弄 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：手部 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：口部 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：臀部 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：足部 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：胸部 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：前庭 II — 有 title/switch 证据但存档里尚未获得
- [性技CG里程碑] 性技 CG：后庭 II — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension：Brother 剧本（Warden 或更高） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension：Failed 剧本（Warden 或更高） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension：Quest 剧本（Warden 或更高） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension：Emblem 剧本（Warden 或更高） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension：Mindset 剧本（Warden 或更高） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension 困难：D2（Prisoner 难度） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension 困难：D3（Prisoner 难度） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension 困难：D4（Prisoner 难度） — 有 title/switch 证据但存档里尚未获得
- [DLC/Descension挑战] Descension 困难：D5（Prisoner 难度） — 有 title/switch 证据但存档里尚未获得