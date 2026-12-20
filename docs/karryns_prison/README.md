# Karryn's Prison v1.3.0.55 + DLC · 只读逆向知识库

本目录由 `scripts/karryns_prison_analyze.py` 生成，仅用于**个人单机游戏的路线规划与收集参考**，不包含游戏资源、图片、音频或对话全文，也没有修改游戏文件与存档。

## 分析结论先说重点

1. **当前版本没有启用的 CG 画廊。** `www/js/plugins/RecollectionMode.js` 虽然存在，但 `RecollectionMode` **不在 `plugins.js` 启用的 170 个插件里**；它内部那张 65 项旧回想表用的 switch 301–364 已经和本版本 DLC/Descension 的真实用途冲突（如 301=DLC Gym、308=Descension Run、319=Descension Difficulty Picked，362 两项共用）。所以旧表不能当全 CG 清单。
2. 当前版本真正可验证的「全收集」= **6 个结局**（4 Bad End + Good End + Happy Slut End）+ **可收集头衔（`_obtainedTitles`）** + 各敌人/职业/事件演出。
3. 现有存档里 **Good End 和 Happy Slut End 已出现，Bad End A–D 四个都还没有**（合并 8 个存档文件的结果；详见 `save_audit.md`）。
4. 旧存档中已有大量头衔/事件计数，说明不必重打全部内容；优先补 4 个 Bad End 与缺失的头衔/场景条件即可。

## 本目录文件

| 文件 | 用途 |
| --- | --- |
| `endings.md` | 6 个结局的精确条件、判定优先级、收集路线和代码证据索引 |
| `cg_checklist.md` / `cg_checklist.json` | 100 项全事件/全 CG 里程碑清单（含解锁条件、title/switch 证据、当前存档完成状态） |
| `save_audit.md` | 现有存档只读审计：结局标记、头衔数量、关键计数器、缺失项 |

## 游戏数据结构速查（只读）

- `www/data`: 79 张地图 `Map001~Map079`、350 个 CommonEvent、330 个 Troop 队伍。
- `www/js/plugins.js`: 启用 170 个插件；`www/js/plugins/` 目录共有 230 个 JS（其中 60 个未启用）。
- `RecollectionMode.js`：存在但未启用，属于历史残留/编号冲突，**不要当 CG 表**。
- `www/save/file1~8.rpgsave`：LZString Base64 + JsonEx 序列化；`switches._data.@a` 是开关数组、`variables._data.@a` 是变量数组；Karryn 的已获得头衔在 `actors._data.@a[1]._obtainedTitles.@a`。
- `System.json` 里的 switches 301–320 名称可证明 301+ 已被 DLC/Descension 占用；`RemtairyPrison.js` 的 switch/变量常量可与存档编号一一对应。

## 用法建议

- 由于旧表不可靠，以本清单作为「全 CG/全事件里程碑」的收集参考。
- 现阶段最缺的是 4 个 Bad End，路线见 `endings.md` 第三节；每次尝试前先手动备份 `www/save`。
- 清单中「敌人类型演出」11 项没有单独 title/switch 证据，需要人工确认；其余带 title/switch 的项可由存档只读校验。
- 避免把 `RecollectionMode.js` 的旧 65 项当作目标，它的 switch 编号已过期。

## 免责声明

本工具只读取你本机已安装的游戏文件用于个人路线研究，不提供游戏本体、资源提取或破解；请不要分发游戏文件、修改后的副本或任何受版权保护的内容。
