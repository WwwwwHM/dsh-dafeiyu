# 结局解锁条件与分支路线（Karryn's Prison v1.3.0.55 + DLC）

> 只读分析自 `www/data` 事件与 `www/js/plugins` 源码；以下结论对应本机 v1.3.0.55。没有修改任何游戏文件或存档。

## 先纠正一个关键点：当前版本没有启用的 CG 画廊

- `www/js/plugins/RecollectionMode.js` 里确实有一张 65 项旧回想表（switch 301–364），但 **`RecollectionMode` 不在 `plugins.js` 的启用列表里**，而且它的 switch 编号已经和当前版本的 DLC/Descension 开关冲突（例如 301=DLC Gym、308=Descension Run、319=Descension Difficulty Picked，362 还一项两用）。
- 所以不能把那张表当作当前版本的「全 CG 清单」，否则会按错开关、把游戏进度误判成 CG 解锁。当前版本的实际收集要素是：**6 个结局 + 各敌人/职业/事件演出 + 可验证的头衔/计数器**。

## 一、结局总览（6 个）

| 结局 | 触发点 | 精确条件（按代码优先级） | 记录开关 / 头衔 |
| --- | --- | --- | --- |
| Good End（普通/非淫乱） | 最终章 EB 走廊「The End」（Map18 ev58）→ 不满足淫乱线 → 传送城堡（Map79 ev131） | `checkHappyEndCondition()` 计算调整后反应值 `< 60`：`score = 0.4×淫乱Lv + 8×max(受虐Lv, 施虐Lv) + 初吻(3)+初次前庭(5)+初次后庭(3)`；若原值 `<100` 且三项初次被动都没有，再 `-10`。 | switch 235 `SEEN_NONSLUT_GOOD_END`；通常同时获得 title 195 Empress Karryn |
| Holy Empress 变体 | 同上（Good End 结算） | Good End 结算时仍是处女，且没有初吻日期/后庭经历。 | title 194 Holy Empress |
| Empress Karryn | Good End 结算 | 非淫乱线通关时获得。 | title 195 |
| Happy Slut End（卡琳结局） | 最终章 EB 走廊「The End」→ 满足淫乱线 → switch 234 ON → 设 switch 119 BITCH_ENDING → 传送城外（Map17 ev63） | `checkHappyEndCondition()` 调整后反应值 `≥ 60`。提升方式：淫乱Lv（每点 0.4）、把受虐Lv或施虐Lv拉高（取较高者×8，二者不叠加）、拿到初吻/初次前庭/初次后庭被动（+3/+5/+3）。 | switch 236 `SEEN_HAPPY_SLUT_END`；过程开关 234 → 119 |
| 免费模式后日谈 / 变体 | 任意结局通关后进入 Free Mode，再次结算 | Free Mode 结算：Happy Life（196）；淫乱Lv≥400 → Pure White Stained Bride（193）；仍是处女 → Technically Virgin Bride（192）。 | title 196/193/192 |
| Incorruptible Pillar | 任意结局通关结算 | 通关时腐败值仍为初始值 `1`（全程零腐败）。 | title 197 |

### 结局判定顺序（原版逻辑）

1. **最终章 EB 走廊（Map18 ev58，switch 174 + 变量 39=3 触发）** 先执行 `Karryn.checkHappyEndCondition()`：
   - `mapReactionScore = 0.4×slutLvl + 8×max(masochismLvl, sadismLvl) + 初次加成`；
   - 如果 `mapReactionScore < 100` 且没有初吻/初次前庭/初次后庭被动，再 `-10`；
   - 调整后 `>= 60` → switch 234 ON（淫乱线）；否则 OFF（城堡普通线）。
2. 若 switch 234 ON：设 switch 119（BITCH_ENDING）ON，传送到 Map17（城外）触发卡琳结局事件 → `seenHappySlutEnd()`（switch 236）。
3. 若 switch 234 OFF：传送到 Map79 Castle，触发城堡结局（Map79 ev131）→ `seenNonslutGoodEnd()`（switch 235）+ `checkForNewTitle(true)` 发放结局头衔。
4. 普通战斗败北通常只触发 H 场景，不直接 Game Over；**Game Over 主要来自**：
   - 休息到次日（CE100）时判定 `Prison.order <= 0` → 调用 CE230 Game Over；
   - 剧情期间与 Yasu 对话（Map19 ev2 第1页，switch 130 开启的剧情段；二段选择里选「放弃」分支），直接调用 CE230（可快速触发坏结局）。

## 二、四个 Bad End 的判定优先级

每次 Game Over 进入 CE230 时执行 `Karryn.checkBadEndCondition()`，按以下顺序**先命中先选**：

| 优先级 | 结局 | 条件 | 记录开关 |
| --- | --- | --- | --- |
| 1（最高） | Bad End D | 持有法令 605 `EDICT_RIOT_SUPPRESSING_TRAINING_FOR_GUARDS`（守卫暴动镇压训练类法令）。 | switch 225 |
| 2 | Bad End C | 第5层处于无政府状态（`Prison.prisonLevelFiveIsAnarchy()`）**且** 败给 Gobriel 次数 `VARIABLE_LOST_TO_GOBRIEL_COUNT_ID(69) > 0`（且无 D 法令）。 | switch 224 |
| 3 | Bad End B | 腐败值 `Prison.corruption >= 30`（且不满足 C/D）。 | switch 223 |
| 4（默认） | Bad End A | 以上都不满足时的默认坏结局。 | switch 222 |

## 三、收集全部结局的推荐路线（省时间）

> 你现有存档里 **Good End 标记出现在：file4.rpgsave、file5.rpgsave；Happy Slut End 标记出现在：file1.rpgsave、file2.rpgsave、file3.rpgsave、file4.rpgsave、file5.rpgsave、file6.rpgsave、file7.rpgsave**（只读审计见 `save_audit.md`）。四个 Bad End 标记目前在所有存档里都未出现。下面是补齐路线：

1. **先备份 `www/save` 整个目录**（只复制，不改游戏）。
2. **Bad End A**：任意普通周目，让腐败值保持在 `<30`；避免持有法令 605、不要在第5层无政府时败给 Gobriel；把 Order 降到 `<=0` 后回办公室/床铺休息进入次日触发 Game Over。
   - 用 Yasu 剧情分支触发 Game Over 也可以，但四坏结局仍按当时状态判定；要拿 A 仍需保证上述条件都不满足。
3. **Bad End B**：同一周目把腐败值推到 `>=30`（不要在此时持有法令 605；如进度已到第5层无政府则不要败给 Gobriel），再把 Order 降到 0 休息触发 Game Over。
4. **Bad End C**：推进到第5层并让其处于无政府状态，故意败给 Gobriel 至少 1 次（记录败给 Gobriel 计数=1+），确保未持有法令 605，再把 Order 降到 0 休息触发 Game Over。
5. **Bad End D**：在办公室法令树里点出法令 605（守卫暴动镇压训练，和 `EDICT_HARSHER_PUNISHMENTS_FOR_RIOTERS`、`EDICT_NEGOTIATE_WITH_SUBJUGATED_INMATES` 三选一互斥），之后任意方式让 Order 归零并休息触发 Game Over，D 优先级最高。
6. **两个好结局**：你已有 Good End（file4.rpgsave、file5.rpgsave）与 Happy Slut End（file1.rpgsave、file2.rpgsave、file3.rpgsave、file4.rpgsave、file5.rpgsave、file6.rpgsave、file7.rpgsave）的存档记录，通常无需重打；若想在一周目内看两个，可在最终章 EB 走廊触发 The End 之前备份存档，但两条线由累积状态（淫乱Lv / 受虐或施虐等级 / 初次被动）决定，**不能只靠最后一个选项切换**——最简单是低淫乱值完成普通线（Good End / 可顺便拿 Holy Empress），然后 NG+ 走高淫乱/高受虐或施虐路线（Happy Slut End）。
7. **特殊变体**：
   - Holy Empress（title 194）：普通线结算时仍是处女且无初吻/后庭经历；可与 Good End 同周目。
   - Incorruptible Pillar（title 197）：通关时腐败值保持 1（全程不涨腐败）。
   - Free Mode 后日谈：通关后自由模式结算时按淫乱Lv/处女状态发 Happy Life / Pure White Stained Bride / Technically Virgin Bride。

## 四、代码证据索引

| 逻辑 | 文件 / 位置 | 说明 |
| --- | --- | --- |
| happy end 判定 | `RemtairyKarrynPassives.js` L1441-1453（`checkHappyEndCondition`） | 阈值常量在 `RemtairyReactionScore.js` L17-19：`VAR_DEF_RS_LV1_REQ=40`、`LV2=100`、`LV3=210`；判定阈值为 `LV1+20=60` |
| 反应值计算 | `RemtairyReactionScore.js` L499-515、L233-245 | `getMapReactionScore = 0.4×slutLvl + 8×max(maso,sad) + 3/5/3 初次被动加成` |
| bad end 判定 | `RemtairyKarrynPassives.js` L1455-1474（`checkBadEndCondition`） | D 法令 > C（第5层无政府+Gobriel败北>0）> B（腐败≥30）> A |
| Game Over 来源 | `CommonEvents.json` CE100、CE230；`Map019.json` ev2（Yasu） | CE100：休息到次日且 `order<=0` → CE230；Yasu 剧情选择分支 → CE230 |
| 最终章走向 | `Map018.json` ev58 page2（L385-435 附近） | switch 234 ON → switch 119 ON → 传送 Map17；否则传送 Map79 |
| Happy Slut End 记录 | `Map017.json` ev63 page1；`RemtairyPrison.js` L1325-1330 | `seenHappySlutEnd()` → switch 236 |
| Good End 记录 | `Map079.json` ev131；`RemtairyPrison.js` L1319-1324 | `seenNonslutGoodEnd()` → switch 235 |
| 结局头衔/变体 | `RemtairyKarrynTitles.js` L443-498、L1142-1146 | 191–197 结局/后日谈头衔；191 Seaman Captain 涵盖 11 类敌人 |
| 旧画廊插件（未启用） | `www/js/plugins.js` / `RecollectionMode.js` | `RecollectionMode` 不在启用列表；switch 301–364 与 DLC/Descension 冲突，禁止直接当 CG 清单 |
