# 大肥鱼 · 蓝毛小女仆桌宠 🐟

养一条会自己玩 Steam 游戏的「大肥鱼」桌宠——她的形象来自 **dsh-pet 插件里的蓝毛小女仆**（[PC2005-cloud/dsh-pet](https://github.com/PC2005-cloud/dsh-pet)，MIT License；完整素材来源与引用见下文[「蓝毛小女仆素材说明与素材引用」](#-蓝毛小女仆素材说明与素材引用)）。
她会**一直置顶在屏幕上（压在你的游戏窗口上面）**，一边替你自动玩游戏，一边冒出实时气泡、陪你聊天：

- 🗼 **《杀戮尖塔 2》（Slay the Spire 2）**：自动打牌、选牌、走图、闯关；
- 🌱 **《星露谷物语》（Stardew Valley）**：自动读档、开垦、买种子、播种、浇水、收获、砍树采集、清杂物、照顾动物、**下矿挖矿打怪**、**推进社区中心主线（祝尼魔收集包）**、**自动做任务（任务日志 / 打造熔炉炼铜锭 / 和镇民打招呼 / 博物馆 / 冬日谜团 / 公告栏求助 / 特别订单）**、出货、睡觉进入下一天。

> v0.4.0 起已**舍弃旧的「鱼缸网页面板」**，改为 **桌宠模式**：一个无边框、逐像素透明、始终置顶、不抢游戏焦点的桌面宠物窗口（`desktop_pet/`），旧的网页前端已移除；`fish_tank/server.py` 保留为桌宠的本地后台（状态、控制、聊天）。

项目组成：

| 部分 | 位置 | 说明 |
| --- | --- | --- |
| 桌宠本体（C# WinForms，.NET 9） | `desktop_pet/` | 透明置顶桌宠：蓝毛小女仆动画（从 webm 预抽的 PNG 帧序列）、实时气泡、左键摸摸、拖拽、右键菜单（投喂 / 摸摸 / 暂停 / 结束游戏 / 聊天 / 复位 / 退出）、小聊天输入框 |
| 桌宠后台（Python，零第三方依赖） | `fish_tank/server.py` | `http://127.0.0.1:5188` 的本地 JSON 服务：读取两个 Mod 的状态文件、转发投喂/暂停/结束游戏等控制、代理 AI 实时聊天（桌宠启动时会自动把它拉起来） |
| 爬塔 Mod（C#，游戏内） | `Dafeiyu/` | 在《杀戮尖塔 2》里自动打牌、选牌、走图、闯关的「鱼脑」；实况写入 `data/state.json`，读取 `data/control.json` |
| 独立爬塔 Mod（C#，游戏内，Steam 创意工坊） | `SpireAutoPlay/` | 从 `Dafeiyu/` 拆出的纯《杀戮尖塔 2》自动爬塔 Mod（不含大肥鱼 / 桌宠 / 投喂内容），工坊物品 `3859516332`「尖塔全自动爬塔 · Spire AutoPlay」；数据目录默认 `%LOCALAPPDATA%\SpireAutoPlay\` |
| 星露谷 Mod（C#，SMAPI） | `Dafeiyu.Stardew/` | 在《星露谷物语》里自动当小农夫的「鱼脑」；实况写入 `data/state_stardew.json`；还会把农夫换成大肥鱼同款蓝发造型 |

> 自动爬塔 / 自动种田是纯本地启发式「鱼脑」，**不依赖 API Key**；只有「和鱼鱼聊天」才需要配置一个 OpenAI 兼容接口（未配置 Key 时不会发出任何外部请求）。
> 游戏与桌宠都通过 `F:\Code\dsh-dafeiyu\data\` 下的 JSON 文件与本地接口通信（可用环境变量 `DAFEIYU_DATA_DIR` 覆盖数据目录）。开发机上的大肥鱼版爬塔 Mod（`Dafeiyu/`）默认沿用该目录，其他电脑上会改用 `%LOCALAPPDATA%\Dafeiyu\`；独立发布的 `SpireAutoPlay/` 始终使用 `%LOCALAPPDATA%\SpireAutoPlay\`（可用 `SPIRE_AUTOPLAY_DATA_DIR` 覆盖），与桌宠和 `data/` 无关。

---

## ✨ 功能一览

- **置顶桌宠**：桌宠窗口逐像素透明、无边框、始终置顶（每 2 秒重新声明一次 topmost，压在游戏窗口之上）、不抢焦点（`WS_EX_NOACTIVATE`，点她不会把游戏切出去）。
- **会动的蓝毛小女仆（dsh-pet 全套交互搬过来了）**：使用 dsh-pet 的 109 套透明动画（待机、东张西望、拖拽悬空、5 种点击回应、碰撞眩晕、3 种走路、80 个随机小动作/玩耍/吃东西/节日动作、3 种碎碎念、6 种工作状态、睡觉三段、吃白饭 5 段）：
  - 鱼鱼在种田/打牌 → 「工作状态-忙碌点按」循环；暂停/睡觉 → 睡觉三段动画；离线/待机 → 随机动画链（待机 10% / 转向 5% / 漫步 5% / 随机动作 80%，会自己在屏幕上走来走去、东张西望）；
  - 点击 → 随机「点击回应」动画 + 点击音效 + Q 弹挤压 + 飘话 + 摸摸头；被投喂/聊天/升级/重大事件 → 对应的一次性动画；
  - **拖拽 & 甩抛**：弹簧跟手拖拽；松手可甩飞——重力 1400、碰壁/落地反弹 0.78、落地摩擦、落地 Q 弹按落速挤压、飞行中身体随速度倾斜、重撞（≥1200）播「碰撞回应-眩晕扶额」；600ms 内二连按拖动 = 弹弓（拉距决定力度）；飞行中抓住她按速度/体型弹出 `+N` 抓取积分与暖色粒子；
  - **睡觉**：菜单「睡觉 / 起来」或点一下睡着的她叫醒；睡觉时菜单里其他动作只弹拒绝台词（「我在睡觉，别烦我……」），睡着每 60 秒说一句梦话（有 API Key 时由 LLM 生成，否则本地台词）；
  - **碎碎念 & 表情包**：每 5 分钟（或右键手动）来一句碎碎念 + 随机表情包配图；右键「配图」子菜单按 dsh-pet 分组列出 27 张表情包（带缩略图），点一张就让鱼鱼配着那张图说一句；聊天气泡也能由模型自动配表情包；
  - **吃白饭**：右键「🍚 吃白饭」→ 跑向屏幕底部 → 期待开饭 → 左右追饭 → 碗饭 → 饭团 → 吃饱（带台词）；
  - **悬浮名字**：鼠标移到她身上显示「大肥鱼」小标签；
  - **显示位置 / 回到初始位置**：菜单可把桌宠送到屏幕四角，或复位到右下角；
  - **缩放大小 & 隐藏到托盘**：右键「📏 桌宠大小」可按 50% 迷你 / 65% 小巧 / 80% 偏小 / 100% 标准 / 125% 大 / 150% 超大 / 200% 巨大切换，也可「➕ 放大一点 / ➖ 缩小一点」（每次 10%，范围 40%–200%）或恢复默认 100%；缩放以脚底中心为锚点、气泡和文字保持原尺寸清晰可读，比例保存在 `pet_window.json` 下次启动恢复；右键「🙈 隐藏桌宠」或按全局热键 **Ctrl+Alt+H** 可把桌宠藏到系统托盘（窗口隐藏、停止渲染，本地后台与游戏继续运行），再按 **Ctrl+Alt+H**、双击托盘图标或托盘菜单「👁 显示桌宠」叫她回来；托盘右键菜单还有「📏 桌宠大小」与「❌ 退出桌宠」。
  - **🪟 悬浮控制条（两个模式各一套悬浮 UI 按钮）**：桌宠启动后会在屏幕顶部弹出一个不抢焦点的置顶悬浮面板（可拖动，位置/收起状态记在 `data/hud_window.json`，右上角 `—` 收起成一条小胶囊、`✕` 隐藏；桌宠右键菜单/托盘菜单有「🪟 显示 / 隐藏悬浮控制条」随时开关，桌宠藏到托盘时控制条照常可用）。顶部有 **星露谷 / 尖塔 2** 两个模式页签（带运行状态小圆点，自动跟随当前在玩的游戏），每个页签都有自己的一套按钮：实况状态栏（星露谷：模式/任务进度/日期时间 + 体力/金币/想法；尖塔 2：模式/幕数/层数 + HP/金币/想法）、**⏸ 暂停 / ▶ 继续**、**⏹ 结束游戏**（星露谷，3 秒内二次点击确认 → `/api/quit`）或 **🔄 重开一局**（尖塔 2 → `/api/restart`）、**🚀 启动游戏**（未运行时 `/api/launch` 直接打开该游戏）；下方「其他调整」可实时修改 `control.json`：**速度**（悠闲/正常/快速/极速，两个模式通用）、星露谷**自动开关**（买种子/照顾动物/采集砍树/清理开垦/自动钓鱼/自动酿酒/自动下矿/推进主线/自动任务，5 行 2 列共 9 个芯片，窗口高 466）与**最多耕地**步进（8–120，步长 8）、尖塔 2 的**角色**（随机/铁甲战士/静默猎手/故障机器人/储君/亡灵契约师）与**进阶等级**（0–20 步进）；每次操作底部会提示结果，修改立即生效（`/api/control`）。
- **气泡（默认不常驻）**：头顶气泡不再一直挂着挡视线——平时隐藏，只在**说话**（聊天回复、点击/投喂/摸摸回应、碎碎念/表情包、重大事件、睡觉/醒来台词等）、**电脑操作进行中/完成汇报**，或**鼠标悬停在桌宠身上**时临时显示当前实况想法（例如“这块地还没喝水呢，看我的！”）与一行状态（`春季 1 日 06:30 · 体力 240/270 · 40 金` / `第2幕 第30层 · HP 70/75 · 8 金`；游戏没开时悬停显示「等主人打开游戏，鱼鱼随时开工～」）；鼠标移开或台词计时结束就自动收起。右键菜单勾选「💬 常驻状态气泡」可恢复旧版实时状态气泡常驻（偏好保存在 `pet_window.json` 的 `bubbleAlways`）。气泡文字会**完整换行显示**（宽 280px、按气泡可用高度最多约 24 行 / 500 字，保留原始换行分段，只有极端长文本才在末尾省略），停留时间随字数自动延长（约 7 字/秒 + 缓冲，上限 90 秒）；桌宠贴在屏幕左右边缘时气泡会自动挪进屏幕可见范围，不会被屏幕边缘裁掉。
- **桌宠交互**：
  - **左键点她**：点击音效 + Q 弹 + 随机「点击回应」动画（开心跃动 / 害羞惊讶 / 傲娇生气 / 挠痒咯咯笑 / 元气挥手）+ 飘话 + 摸摸头（心情 +7、经验 +1）；睡着时点她 = 叫醒；
  - **按住拖动**：弹簧跟手，松手可甩抛 / 弹弓；静止位置保存在 `data/pet_window.json`；
  - **右键菜单**：`🍙 投喂零食`、`🫳 摸摸头`、`🍚 吃白饭`、`⏸ 暂停种田 / ▶ 继续种田`（爬塔时显示爬塔）、`⏹ 结束游戏（存档并退出）`、`🎮 开始游戏 ▸ 星露谷物语 / 杀戮尖塔 2`、`🪟 显示 / 隐藏悬浮控制条`、`💬 和鱼鱼聊天…`、`💭 碎碎念`、`💬 常驻状态气泡`（默认关）、`🖼 配图 ▸ 纳入对话的配图 / 其他`、`😴 睡觉 / ☀️ 起来`、`🎬 动作 ▸ 全部动画分类点播`、`📏 桌宠大小 ▸ 放大 / 缩小 / 预设 / 恢复默认`、`📍 显示位置 ▸ 四角`、`🙈 隐藏桌宠（Ctrl+Alt+H）`、`🏠 回到初始位置`、`❌ 退出桌宠`；
  - **聊天小窗**：在桌宠上方弹出输入框，Enter 发送、Esc 收起；回答会直接显示在气泡里，并附带当前游戏的实时实况（星露谷：日期天气、体力、作物、动物、背包、金币、今日收支；爬塔：层数、血量、敌人意图、手牌、遗物）。
  - **对话直接控制游戏**（不配 API Key 也能用，指令会被确定性地识别并执行；配了 Key 时由模型用自然语气回应）：
    - 「打开星露谷去种田吧」/「去种田」/「启动星露谷物语」→ 打开星露谷（SMAPI 启动、自动读档开工；若已暂停会恢复自动模式）；
    - 「打开杀戮尖塔2去爬塔」/「去爬塔」/「打牌」→ 打开杀戮尖塔 2 自动爬塔；
    - 「打开游戏」→ 有游戏在运行就继续那款，否则默认打开星露谷；
    - 「暂停一下」/「先暂停种田」→ 暂停自动游玩；「继续玩」/「继续种田吧」→ 恢复自动游玩；
    - 「结束游戏」/「关掉星露谷」→ 星露谷走回家睡觉存档并退出（爬塔暂不支持自动退出）。
- **🖥️ Computer Use（电脑操作，参考开源项目 Freefall）**：在聊天里说「电脑：打开记事本，输入你好并保存」「用电脑打开浏览器搜索北京天气」「看看屏幕上有什么」或「截屏」，鱼鱼就会截取屏幕、让多模态模型看截图并输出命令行指令（点击/输入/按键/滚动/拖拽/打开应用），经安全闸门后由 Win32 执行器操作电脑，再自动看新截图循环直到完成；桌宠气泡实时显示步骤，右键可「🛑 停止电脑操作」，也支持 `点击 X Y / 输入 文字 / 按 ctrl+s / 打开 记事本` 等不耗模型的即时指令。详见下方 Computer Use 章节。
- **自动爬塔（杀戮尖塔 2）**：自动从主菜单开局 / 继续存档、选角色、走图、战斗出牌与选目标、喝药水、选牌奖励（不好就跳过）、休息处、事件、商店、宝箱、卡牌选择界面、结算后自动下一局。
- **自动种田（星露谷）**：
  - 标题界面自动读取名字带「大肥鱼 / 肥鱼」的最新存档（农夫名或农场名均可）；鱼鱼不会去读其他名字的存档；
  - 每天起床后：**（先照看农舍里的小桶）→ [主线清晨] 社区中心还没解锁时先去公交站等 8:00 进镇触发剧情/读祝尼魔纸条 → 收获 → 补种子（去皮埃尔杂货店买当季种子）→ 开垦新地并播种 → 浇水（没水去池塘打）→ 摸动物 → 捡觅食物 / 砍树 → 清理整张农场的杂草/石头/树枝 → 照看农场上的酿酒小桶（收酒/补料）→ [主线白天] 找巫师解读祝尼魔文字 / 采集应季收集包觅食物 / 去社区中心捐收集包与金库 → [自动任务] 打造任务物品/看熔炉/去博物馆或冬日谜团灌木丛/接公告栏与特别订单/送东西/和镇民打招呼 → 放进出货箱 → 去矿井自动下矿（打怪/挖矿/找梯子下楼，傍晚坐电梯回城）→ 农活与下矿都没做的日子去煤矿森林自动钓鱼赚钱 → 回农舍上床睡觉**，循环往复；
  - 夜间自动处理**出货结算界面**（点「确定」）、**升级界面**（选职业，种地优先「农夫 Tiller」）与**存档**；如果过夜时弹出剧情/对话（随机事件、升级剧情等），会自动翻页/回答对话并处理未知阻塞菜单，不会再卡在「睡觉中」；
  - 缺体力会吃背包里的食物；优先贴着已有耕地开垦成片；雨天自动跳过浇水；
  - **自动钓鱼赚钱**：农活干完、还没到收工时间且体力 > 15 时，带着鱼竿去**煤矿森林（Forest）**的池塘/河边自动钓鱼（标准农场的小池塘只有垃圾，实测只会钓到垃圾和 Joja 可乐，所以会走去森林）——没有鱼竿会先拿一根竹鱼竿；自动扫描岸边可站人格并按「水深最大优先」挑抛竿方案，朝着深水抛 2~4 格（抛远时设置蓄力值，等价于按住工具键蓄到对应时长），等浮标被咬（`isNibbling`）立刻提竿，进 `BobberBar` 小游戏后由 `FishingAssistant` 把浮标条锁在鱼身上（原版涨进度、不拿宝箱）直到拉起；原版收鱼提示时模拟工具键把鱼收进背包；钓到的垃圾（破 CD / 湿报纸 / 垃圾 / 破眼镜 / 浮木）卖不了钱会随手丢掉不占格子；钓到的鱼/绿藻/河凝胶/Joja 可乐等背包快满时自动走回农场出货，再回森林继续钓（也能出到煤矿森林的河凝胶这类好东西）；到点收工或体力不足就收竿走回农场出货睡觉；钓鱼期间桌宠气泡/状态显示「钓鱼」与今日条数。由 `control.json` 的 `sdAutoFish`（默认开）控制；
  - **自动下矿（v0.7.0）**：白天的农活/主线干完后（还没到 16:30 且体力/血量够）自动去山区矿井：下矿前在星之果实餐吧用商店逻辑买 10 份「沙拉」当矿工便当（已有就不重复买；沙拉每天出货时也不再被当零食卖掉），有余钱时尝试打开冒险家公会商店挑能买得起的更好用剑（只买剑、留 900 金饭钱；商店打不开或没有更合适的剑就继续用现有的）；首次进矿自动翻完玛隆剧情拿「生锈的剑」并接任务 16；从已解锁的最深电梯层（`MineShaft.lowestLevelReached` 向下取整到 5 的倍数，≥5 层时乘电梯）或第 1 层开始逐层往下：附近 7 格内先打怪（走到相邻/同格朝怪用剑挥砍，10 刀打不掉血就放过；血 ≤52 吃沙拉；击杀记日志），只挖非普通石头的**高价值矿点**（铜/铁/金/宝石/晶球/煤炭等，每层最多 14 块），掉血到 55 或体力到 35 就吃东西；找到本层 `Buildings` 层 "mine" 图集的梯子（tile 173）就走过去按一次交互键下楼（`Game1.tryToCheckAt` → 原版 `MineShaft.checkAction` → `Game1.enterMine`，修复了早期淡入淡出期间连按导致重复传送多刷层的 bug），没梯子就优先砸高价值矿点、再砸普通石头直到梯子出现；武器越好下楼越深（伤害均值 <5→25 层、<7→40、<10→55、<14→75、≥14→100 层，都是 5 的倍数，到上限那层正好坐电梯收工）；**16:00 收工**（16:30 后不再出发）：收工状态下优先找梯子下到 5 的倍数层坐电梯回矿洞入口（不再恋战，只清 3.5 格内近身怪），走到 5 的倍数层时 `Game1.warpFarmer("Mine", 17, 4, true)` 出矿 → 走回农场 → 出货（矿石/宝石卖钱，木头/石头/硬木/纤维/树液等材料留着盖东西）→ 睡觉；血 ≤55 先吃沙拉、≤26 或体力 ≤6 直接撤回矿洞入口（电梯层优先坐电梯）、背包满、今日挖够 110 块或到 23:00 仍在矿里（直接走矿洞入口赶回家，避免 2 点晕倒掉钱）都会提前收工；梯子/电梯/挖矿/战斗/掉落/传送全部走游戏原版逻辑，`state_stardew.json` 的 `stats` 新增 `todayMinedRocks`/`todayMinedMonsters`/`mineDeepest`，今日小结追加「挖矿 N 块/打怪 M 只（下到第 X 层）」，日志记 `⛏️ 下矿啦…`、`🥗 沙拉`、`🗡️ 打跑了一只…`、`⛏️ 今天下矿小结…`；由 `control.json` 的 `sdAutoMine`（默认开）控制；
  - **自动做任务（v0.8.0，`sdAutoQuests`）**：新增 `Dafeiyu.Stardew/Core/Quests.cs`（`AutoFarmer` 新 partial）和开关「自动任务」（`ControlState.SdAutoQuests` / `DEFAULT_CONTROL` / `/api/control` 白名单 / HUD 第 9 个芯片 / 提示词控制状态「自动任务 开」），鱼鱼每天在主线之后、出货之前自动看任务日志和公告栏：① **打造任务**（如「开始铸造」熔炉）：在已学配方里找对应物品的 `CraftingRecipe`，缺的材料（铜矿石等）去铁匠铺等商店用原版 `ShopMenu` 购买，凑齐后用和 `CraftingPage` 相同的逻辑 `createItem` + `consumeIngredients` + `NotifyQuests(OnRecipeCrafted)` 真实打造并放进背包；② **熔炉冶炼**（任务链「打铁」铜锭）：把熔炉摆到农场空地上，缺铜矿石/煤炭去铁匠铺买，用熔炉自己的 `performObjectDropInAction` 放入 5 铜矿石+煤、等 30 分钟炼好后 `checkForAction` 取出铜锭；③ **地点任务**（如「考古发现」去博物馆）：`GoToLocation` 走到目标地图触发原版 `OnWarped` 自动完成；④ **冬日谜团**（任务 31）：去鹈鹕镇广场西边 `(28,14)` 的灌木丛，用 `Bush.performUseAction` 触发原版神秘身影过场对话，自动翻完拿到放大镜并移除任务；⑤ **介绍/社交**：遍历 `SocializeQuest.whoToGreet`，通过 `Game1.locations` 查每个镇民当前所在地图与格点，寻路过去走到身边面朝他调用 `NPC.checkAction` 打招呼（门锁着/天晚进不去就换人、明天再来），完成后继续接「交友指南」给村民送一份礼物；⑥ **公告栏每日求助**：每天先判断今天的求助鱼鱼是否做得到（交付物背包里有或商店买得到、要木头/石头/矿石等可收集资源、要打怪；特定鱼/做不了的料理不接），能做就走到镇上公告栏前打开原版 `Billboard` 菜单点「接受」，之后自动买交付物、拿着物品找 NPC 交付（`NPC.checkAction` → `OnItemOfferedToNpc` 真实扣物品/加好感/完成任务）、凑齐收集/打怪/钓鱼后空手找 NPC 回话；⑦ **特别订单**：打开镇上的原版 `SpecialOrdersBoard`，按目标类型挑当前能做的订单（交付、杀怪、到达矿层等；不支持/太难的先不接）点「接受」，交付类目标等背包有符合上下文标签的物品后自动去找目标 NPC 交付（例如接巫师的「奇特物质」等灵外质），完成后的金钱奖励按原版点击领奖框同款逻辑领掉，其它奖励由游戏 `SpecialOrder.Update` 自动发放；⑧ 任务日志里的交付/收集/打怪/钓鱼类任务凑齐后也会自动找对应 NPC 交差，出货时 `ShipLoot` 会保留进行中任务需要的交付物/打造材料/熔炼矿石，不把任务物品卖掉；`state_stardew.json` 新增 `quests` 字段（`autoQuests`/`daily`/`log[]` 含进度、剩余名单、目标、奖励/`specialOrders[]` 含目标进度与剩余天数/`nextGoals`/`todayDone`/`stats`），`server.py` 聊天提示词与控制状态同步显示任务进度/下一步/特别订单和「自动任务」开关；
  - **自动酿酒 / 小桶加工**：起床先照看**农舍里**的小桶，白天农活/采集/清理干完后照看**农场户外**的小桶：给空桶补料——按预计产出价值挑背包里的**水果**（酿酒，约 3× 基础价）或**蔬菜**（果汁，约 2.25× 基础价），先用小桶自己的 `performObjectDropInAction(probe:true)` 确认可放，再真实放入一个原料开始酿造（例如杨桃→杨桃果酒，需 10000 分钟≈7 天）；对 `readyForHarvest` 的桶走到旁边用原版 `checkForAction` 收进背包，收完顺手补下一桶；背包满收不了时先跑去出货箱卖掉些东西腾位置再回来收；收完的酒/果汁随后的出货会正常卖掉（不会把工匠产品当零食留下），到点或没原料时等待酿好。日志会记「🍷 酿酒小桶：收取了 N 瓶（…，预计 X 金）～」「🛢️ 给小桶补料 N 桶（…）」与每桶开始酿造时的产出/时间，今日小结加「收酒 N 瓶」；由 `control.json` 的 `sdAutoWine`（默认开）控制；需要自己先获得并把小桶（Keg）放在农场/农舍里；
  - **农夫外观（mod 自绘贴图，v5）**：首次读档自动把农夫换成大肥鱼同款女仆鲸鱼娘造型——用 `FishLookAssets` 通过 SMAPI 的 `AssetRequested` 图片补丁把自绘的**蓝渐变长卷发 + 白色荷叶边女仆发带 + 鲸鱼鳍耳 + 呆毛 + 腮红**（`assets/fish_hair.png`，16×96 三向，按原版 `down/right/up` 取图顺序存放）写进 `Characters/Farmer/hairstyles` 的 55 号空闲发型槽位，把**白围裙 + 蓝蝴蝶结 + 金扣 + 深蓝女仆裙**（`assets/fish_shirt.png`，8×32 四向；裙摆在发型层补画白色荷叶边与腰后白蝴蝶结，不会露腰）写进 `Characters/Farmer/shirts` 的 19 号水手服上衣槽位；把 `Characters/Farmer/skinColors` 的第 1 号肤色行替换成自绘**冷白瓷肌**（`assets/fish_skin.png`，3×1：暗部/中间色/高光），鱼鱼农夫使用 `skin=1` 所以只有她自己是白皮肤；**鲸鱼尾**：正面视角（`assets/fish_tail.png` 正面帧）由 `FishTailRenderer` 用 Harmony 在 `FarmerRenderer.draw` 的 Base 层之前画在农夫右后方；**左右侧面视角**用单独画的侧面帧（`fish_tail.png` 右/左帧，偏移 `(-8,14)` / `(0,14)`），鲸鱼尾从腰后自然**垂下在身后**、沿背后垂到裙摆下方并在底部展开成两瓣浅水青尾鳍（带 V 形缺口），不再横着伸在身侧；**背面视角**则是在背面发型层 `HAIR_UP` 里单独画了一整条从腰后白蝴蝶结下方居中垂下、向两侧展开成两瓣尾鳍的鲸鱼尾（朝向朝上时 `FishTailRenderer` 跳过身侧帧）；以上只对带外观 modData / 55 号发型的农夫生效；蓝眼睛和深蓝长裙（2 号）继续用游戏原版分层渲染（走路/挥工具/朝向动画全部照常）。素材由 `scripts/make_fish_sprites.py` 生成，可改像素后重跑再构建 Mod；
    ![大肥鱼农夫外观预览（正面 / 侧面 / 背面 / 左侧）](docs/farmer_look_preview.png)
  - **结束游戏**：收到指令后立刻放下手里的活走回农舍、上床睡觉（自动存档并进入第二天），醒来后安全退出游戏；在标题界面时直接退出。
  - **后台继续运行**：Mod 会把 `Game1.options.pauseWhenOutOfFocus` 关掉并挂一个空操作的 `inputSimulator`，这样星露谷窗口失焦/被别的窗口挡住/最小化时，游戏时间、虚拟按键（`Game1.GetKeyboardState` 补丁）和自动种田都会继续跑，不会「发呆」；
  - **种田经济修复**：`ShipLoot` 只保留不超过 3 个可吃食物（不再因为把一整堆 28 个防风草都当「留 3 个」而永远卖不出去；没钱时全卖）；`MaybeBuySeeds` 在钱少时把积蓄几乎全部再投资买种子（≥200 金才留 30 金零花钱）；上午农活干完后到 15:00 收工前的空档，会继续捡觅食物/砍树（搜索范围扩到农舍 60 格内，不再原地发呆）。
- **不是作弊**：
  - 爬塔：正常消耗能量/星数，正常摸牌与结算，不给自加 Buff、不免费出牌；
  - 星露谷：走路/跑步由虚拟按键驱动（速度、碰撞、体力全是游戏原逻辑），开垦/浇水/砍树用游戏自己的 `BeginUsingTool`，收获走 `Crop.harvest`，播种走 `Utility.tryToPlaceItem`，买种子走 `ShopMenu` 的真实库存与扣款，出货走 `Farm.shipItem`，睡觉走 `answerDialogueAction("Sleep_Yes")`；钓鱼正常消耗体力、走 `FishingRod.beginUsing/DoFunction` 与原版 `BobberBar` 小游戏（自动把浮标条锁在鱼身上并完成收杆，不改鱼获/金币数据）。

---

## 🚀 快速开始

环境：Windows、.NET 9 SDK（本机 `E:\Cache\dotnet`，含 WindowsDesktop 运行时）、Python 3.11（`python` 在 PATH 中）、Pillow + imageio-ffmpeg（仅重新抽帧时需要）。游戏：`F:\SteamLibrary\steamapps\common\Slay the Spire 2` 与 `F:\SteamLibrary\steamapps\common\Stardew Valley`（SMAPI 4.5.2）。

### 1. 启动大肥鱼桌宠

```powershell
# 双击仓库根目录的 start_pet.bat 也可以（会隐藏窗口启动）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start_pet.ps1
```

`start_pet.ps1` 会：帧序列缺失时先运行 `scripts/extract_pet_frames.py` 抽帧 → 需要时构建 `desktop_pet/DafeiyuPet.csproj` → 没检测到后台就拉起 `fish_tank/server.py`（隐藏窗口）→ 启动 `DafeiyuPet.exe`。
`-Build` 强制重新构建桌宠，`-Restart` 重启已在运行的桌宠。

桌宠默认出现在**屏幕右下角**，可随意拖动。

### 2. 启动游戏（三种方式任选）

- **直接跟鱼鱼说**：在桌宠聊天框里发「打开星露谷去种田吧」或「打开杀戮尖塔2去爬塔」——后台会真的启动游戏并恢复自动模式；说「暂停一下 / 继续玩 / 结束游戏」也能控制。
- **右键桌宠 → 🎮 开始游戏**：选「星露谷物语（去种田）」或「杀戮尖塔 2（去爬塔）」。
- **手动脚本**：
  - 爬塔：`powershell -File .\scripts\play_sts2.ps1`（直接启动游戏；改了 Mod 代码后用 `powershell -File .\scripts\dev_cycle.ps1` 重新构建并部署到 `mods/Dafeiyu/`）。Mod 启动后自动挂载控制器并默认开始自动爬塔；F8 暂停/继续。
  - 星露谷：`powershell -File .\scripts\play_stardew.ps1`（通过 SMAPI 启动）；改了 Mod 代码后用 `powershell -File .\scripts\dev_cycle_stardew.ps1 -NoLaunch` 构建部署。
  - 星露谷新建存档时把**农夫名字或农场名字带上「大肥鱼」或「肥鱼」**（如农夫「大肥鱼」、农场「肥鱼农场」）；到标题界面 2 秒后会自动读档开工；F8 暂停/继续。
  - 说明：游戏只有在窗口处于激活状态时才会响应虚拟按键，所以让鱼鱼干活时请让游戏窗口保持在前台（桌宠是置顶不抢焦点的，点她不会打断游戏）。用对话/菜单打开游戏后如果游戏窗口没有自动到最前面，点一下游戏窗口即可。

> 想改种田节奏、菜地上限、各项自动开关或指定存档名：编辑 `data/control.json`（字段见下方「数据文件」），或 `POST /api/control`，0.35 秒内生效。

### 3. 配置聊天 API Key（可选）

旧的网页面板已移除，现在可以任选其一：

```powershell
# 方式 A：一键脚本（等价于旧的「配置 API Key」）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\set_llm_key.ps1 -Provider opencode-go -ApiKey oc_sk_你的Key
# 也支持 -Provider deepseek / openai / custom，配合 -BaseUrl -Model；-ClearKey 清除 Key
```

- 方式 B：直接编辑 `data/llm_config.json`（`provider` / `baseUrl` / `model` / `apiKey`）；或启动 `server.py` 前设置环境变量 `DAFEIYU_LLM_API_KEY`、`OPENCODE_API_KEY`、`DEEPSEEK_API_KEY`、`OPENAI_API_KEY`。
- 默认预设 **OpenCode Go（订阅）**：Base URL `https://opencode.ai/inference/go/openai/v1`，模型 `deepseek-v4.1-flash`（Fast 版 `deepseek-v4.1-flash-fast`），Key 在 OpenCode Console 创建（`oc_sk_…` 开头）。请求会自动附带稳定的 `x-opencode-session` 头与 `User-Agent: DafeiyuTank/0.2`。
- 隐私：Key 只保存在本机 `data/llm_config.json`（接口只返回掩码）；只有你在桌宠里发消息时才会把**当前实况摘要 + 最近 12 条聊天**发给所配置的模型接口；未配置 Key 时不发任何外部请求。

---

## 🐟 桌宠操作说明

| 操作 | 作用 |
| --- | --- |
| 左键点桌宠 | 点击音效 + Q 弹 + 随机「点击回应」动画 + 飘话 + 摸摸头（心情 +7、经验 +1，同步给 Mod 养成）；睡着时 = 叫醒（先播「睡觉-起来」+ 醒来台词） |
| 快速甩动松手 | 把桌宠甩出去（重力/反弹/落地挤压/飞行倾斜/重撞眩晕动画）；600ms 内连按两次再拖动 = 弹弓（拉得越远弹得越猛） |
| 飞行中点她 | 收手停住；速度 ≥400 时弹出 `+N` 抓取积分与暖色粒子（`%` 速度越小分越高） |
| 按住拖动 | 弹簧跟手移动；位置保存在 `data/pet_window.json` |
| 右键桌宠 | 弹出菜单，见下表（菜单弹出时会停住飞行与漫步） |
| 聊天小窗 | Enter 发送、Esc 收起；发送后气泡先显示“让鱼鱼想一想…”并播「思考冒泡」，回复到达后气泡显示回复（可能配表情包）并播放点击回应动画（错误也会显示在气泡里）；可以发「打开星露谷去种田」「暂停一下」「继续玩」等指令 |
| 游戏内 F8 | 暂停 / 继续当前的自动游戏（桌宠进入打盹动画） |
| 全局热键 Ctrl+Alt+H | 无论桌宠在前台还是已藏进托盘，切换显示 / 隐藏桌宠（若与其它软件热键冲突会在 `data/pet.log` 记 `hotkey register failed`，仍可用托盘图标切换） |
| 托盘图标（大肥鱼头像） | 桌宠隐藏后仍留在系统托盘：双击图标或托盘菜单「👁 显示桌宠」叫她出来；右键菜单可切换显示/隐藏、开关「🪟 悬浮控制条」、调「📏 桌宠大小」或「❌ 退出桌宠」。第一次隐藏时会弹托盘气泡提示如何找回 |
| 悬浮控制条（大肥鱼控制台） | 贴在最上层、不抢焦点的小面板：拖动空白处移动；点页面顶端的 `星露谷` / `尖塔 2` 页签切换两套模式按钮；`—` 收起成小胶囊（点胶囊展开）；`✕` 隐藏（记在 `data/hud_window.json` 的 `visible`，下次启动保持隐藏；可从桌宠或托盘菜单重新显示）。暂停/结束/重开/启动/速度/自动开关/最多耕地/角色/进阶全部实时生效，底部一行提示操作结果 |

右键菜单：

| 菜单项 | 作用 |
| --- | --- |
| 🍙 投喂零食 | `POST /api/feed`：饱食 +28、心情 +6、经验 +3，8 秒冷却；播放大口吃零食动画 |
| 🫳 摸摸头 | 同左键点桌宠 |
| 🍚 吃白饭 | 演出：跑向屏幕底部 → 期待开饭 → 追饭 → 碗饭 → 饭团 → 吃饱（带台词） |
| ⏸ 暂停种田 / ▶ 继续种田（爬塔时显示爬塔） | `POST /api/control {"enabled": ...}`：暂停时桌宠和游戏里的鱼鱼一起打盹；睡觉时需先叫醒 |
| ⏹ 结束游戏（存档并退出） | 仅星露谷时显示：`POST /api/quit` → 鱼鱼走回农舍上床睡觉（自动存档进入第二天）→ 醒来后退出游戏 |
| 🎮 开始游戏 ▸ 星露谷物语 / 杀戮尖塔 2 | `POST /api/launch`：未运行就启动游戏并把自动模式设为开启；已在运行则直接恢复自动模式 |
| 💬 和鱼鱼聊天… | 在桌宠上方弹出聊天输入框（另见上方「对话直接控制游戏」） |
| 💭 碎碎念 | 立刻来一句碎碎念（随机表情包配图；有 API Key 用 LLM，否则本地台词） |
| 💬 常驻状态气泡 | 默认关闭：只在说话/操作电脑/鼠标悬停时显示气泡；勾选后恢复旧版一直显示游戏状态或待机文字气泡的效果，偏好保存在 `pet_window.json` 的 `bubbleAlways` |
| 🖼 配图 ▸ 纳入对话的配图 / 其他 | dsh-pet 的 27 张表情包（带缩略图）：点一张就让鱼鱼配着这张图说一句（`POST /api/whisper`，带图名） |
| 😴 睡觉 / ☀️ 起来 | 手动睡觉/叫醒（游戏暂停也会让她睡）；睡觉时除叫醒/回到初始位置/显示位置/退出外的操作只弹拒绝台词；睡着每 60 秒说一句梦话 |
| 🎬 动作 ▸ … | 点播任意动画：待机 / 转向 / 拖拽 / 点击回应 / 撞击 / 移动 / 小动作 / 玩耍 / 吃什么 / 时节 / 文字 / 碎碎念 / 工作状态 / 睡觉 / 吃白饭；移动类会真的走一段 |
| 📏 桌宠大小 ▸ 当前：100% / ➕ 放大一点 / ➖ 缩小一点 / 50% 迷你、65% 小巧、80% 偏小、100% 标准、125% 大、150% 超大、200% 巨大 / ↩ 恢复默认大小（100%） | 缩放桌宠本体渲染大小（帧用双线性重采样，气泡与文字保持原尺寸清晰可读，气泡尖角跟随缩放的头顶）；预设项带勾显示当前档位，「放大一点 / 缩小一点」每次 ±10%（限制 40%–200%）；切换以脚底中心为锚点不跳位，行走/拖拽/甩抛/弹弓/抓取积分/显示位置都按缩放后的体型计算，并把 `scale` 保存到 `data/pet_window.json` |
| 📍 显示位置 ▸ 四角 | 把桌宠送到屏幕右下角 / 左下角 / 右上角 / 左上角 |
| 🙈 隐藏桌宠（Ctrl+Alt+H） | 把桌宠藏到系统托盘：收起菜单/聊天框、停止渲染计时器、丢弃隐藏期间积压的事件（本地后台轮询和游戏照常运行），第一次隐藏时弹托盘气泡提示；再按 Ctrl+Alt+H、双击托盘图标或托盘菜单「👁 显示桌宠」让她回来（会挥手说「鱼鱼回来啦～」） |
| 🏠 回到初始位置 | 停住飞行与漫步，回到右下角并记住位置 |
| ❌ 退出桌宠 | 关闭桌宠（若后台服务是桌宠拉起的，会一并关闭；正在运行的游戏不受影响） |

桌宠状态与动画对应关系：星露谷 `watering / tilling / planting / harvesting / clearing / chopping / foraging / shipping / shopping / animals / eating` 与爬塔 `inCombat` → 「工作状态-忙碌点按」循环；`paused / sleeping` → 睡觉三段动画；离线/标题界面 → 随机动画链（待机 / 东张西望 / 漫步 / 80 个随机动作）；收到投喂/摸摸/聊天/重大事件（升级、新的一天、通关、失败）→ 对应一次性动画后回待机。

---

## 🖥️ Computer Use（电脑操作，参考 Freefall）

参考开源项目 **[Freefall](https://github.com/walidboulanouar/freefall)** 的 Computer Use 架构（看屏幕 → 模型输出命令行指令 → 安全闸门 → 执行器 → 再看屏幕），在 `fish_tank/computer_use.py` 里给大肥鱼装上了 Windows 电脑操作能力：

```
主人任务 → 截屏（主屏缩放到 1280 宽 JPEG）+ 前台窗口/可见窗口信息
        → 当前配置的多模态模型（llm_config.json；实测 deepseek-v4.1-flash 支持图片输入）
        → 模型只输出命令行指令（一行一条，坐标用截图里的像素坐标）
        → 安全闸门（密码/付款/删除/发送消息等先停下问主人「确认 / 取消」）
        → Win32 执行器（SetCursorPos + mouse_event + keybd_event + 剪贴板粘贴 + 真实启动应用）
        → 自动再截屏进入下一轮，直到模型输出 done "总结"（默认最多 12 步）
```

### 怎么用（在桌宠聊天框 / `POST /api/chat` 里说）

| 说法示例 | 效果 |
| --- | --- |
| 「电脑：打开记事本，输入「你好，我是大肥鱼」并按 Ctrl+S 保存」 | 启动后台电脑操作任务；鱼鱼自己看屏幕、点击、输入、保存，完成后把总结用气泡告诉你（同时写进聊天记录） |
| 「用电脑打开浏览器搜索北京天气」/「帮我打开浏览器搜索…」/「百度一下 星露谷」 | 同上，由模型看屏幕操作浏览器 |
| 「看看屏幕上有什么」/「屏幕上显示的是什么」 | 让鱼鱼看当前截图并用一句话描述（不点击不输入） |
| 「截屏」/「截图」 | 即时截屏保存到 `data/cu/screenshot_YYYYmmdd_HHMMSS.png`，回复文件路径 |
| 「停止电脑操作」/「停下」/ 右键桌宠「🛑 停止电脑操作」/ 1 秒内连按两次 **Esc** | 立刻叫停当前电脑操作 |
| 任务中出现风险提示时回复「确认」或「取消」 | 确认/取消那条有风险的操作（密码、付款、删除文件、卸载、关机、发送消息/邮件等） |

**即时指令（不经过模型、毫秒级执行，坐标为真实屏幕像素）：**

| 说 / 输入 | 执行 |
| --- | --- |
| `点击 500 300`、`单击 500,300`、`双击 500 300`、`右键 500 300`、`移动鼠标到 100 200` | 鼠标操作 |
| `滚动 向下 3` / `滚动 向上`（在鼠标当前位置滚轮） | 滚轮 |
| `输入 你好世界` | 用剪贴板把文字粘贴进当前焦点（支持中文） |
| `按 ctrl+s`、`快捷键 ctrl+shift+esc`、`按 回车` | 组合键 / 单键（ctrl alt shift win enter esc tab space backspace delete 方向键 f1-f12 字母数字等） |
| `打开 记事本` / `打开 notepad` / `打开 calc` / `打开 https://www.bing.com` / `打开 baidu.com` / `打开 <文件路径>` | 启动应用 / 网址 / 文件（打开后自动把新窗口切到前台） |

### 模型可用的命令（规划循环）

`move X Y`、`click X Y [left|right|middle] [xN]`、`double X Y`、`rightclick X Y`、`drag X1 Y1 X2 Y2`、`scroll X Y DX DY`、`type "文字"`、`press 组合键`、`wait 毫秒`、`open "应用名/网址/路径"`、`say "进度"`、`done "总结"`。模型提示词要求：先看截图确认坐标，点击输入框后再 `type`，界面加载就 `wait`，遇到密码/付款/删除/发送消息/卸载/关机先 `say`/`done` 说明不做，只让看屏幕时直接 `done` 描述。

### 安全与隐私

- **风险操作要确认**：命令文本命中「密码 / 删除 / 付款 / 支付 / 购买 / 转账 / 卸载 / 关机 / 重启 / 发送消息 / 发送邮件 / 发布 / 提交订单」等关键词时，任务暂停并向主人发消息询问，回复「确认」才继续，回复「取消」立即停止。
- **随时可停**：`POST /api/computer/stop`、对话说「停止电脑操作」、右键桌宠菜单、连按两次 Esc（1 秒内）。
- **会发送什么**：每一步都会把当前整屏截图（缩放 1280×720 JPEG）发给 `data/llm_config.json` 里配置的模型接口；截图包含桌宠自己和桌面上打开的窗口——用本地模型可完全留在本机；截屏里如果有敏感窗口请先最小化再让鱼鱼操作。
- **执行器是真实键鼠**：点击/拖拽/滚轮用 `SetCursorPos` + `mouse_event`，按键用 `keybd_event`，文字用剪贴板粘贴（支持中文）；打开应用用 `Popen` / `os.startfile` 并自动把新窗口带到前台；不会注入或读取任何密码。
- **每步耗时记录**：`data/cu_log.jsonl` 记录 `obsMs`（截图） / `inferMs`（模型推理） / `actMs`（执行）与结果，按步骤排查；当前只支持主屏、单个并发任务。

### 接口

| 路由 | 说明 |
| --- | --- |
| `GET /api/computer/status` | 当前电脑操作状态：`{active, status, task, step, maxSteps, message, lastCommand, dryRun, doneCount, lastResult, history, pendingConfirm}` |
| `POST /api/computer/task` | `{"task": "…", "dry_run"?: false, "max_steps"?: 12}`：后台启动一个电脑操作任务（`dry_run=true` 只演练计划不真的动鼠标键盘） |
| `POST /api/computer/stop` | 停止当前任务 |
| `POST /api/computer/confirm` | `{"approve": true|false}`：确认/取消等待中的风险操作 |
| `POST /api/computer/instant` | `{"command": "click 500 300"}`：直接执行一条即时指令 |
| `GET /api/computer/screen.jpg` | 最近一次电脑操作的截图（调试用） |
| `GET /api/state` | 返回里新增 `computer` 字段（同 `/api/computer/status`），桌宠用它显示气泡进度与完成结果 |

---

## 🌱 星露谷物语（Stardew Valley）自动种田

### 环境与安装

- 《星露谷物语》1.6.15（Steam 版，本机位于 `F:\SteamLibrary\steamapps\common\Stardew Valley`）；
- **SMAPI 4.5.2** 已按官方手动安装方式装好（`StardewModdingAPI.exe`、`smapi-internal/`、`StardewModdingAPI.deps.json` 在游戏根目录；`Mods/` 里有 ConsoleCommands / SaveBackup / Dafeiyu.Stardew）；
- 构建星露谷 Mod：.NET SDK（`E:\Cache\dotnet`）+ NuGet 包 `Pathoschild.Stardew.ModBuildConfig 4.1.1`（自动引用游戏 DLL 并把产物部署到 `Mods/Dafeiyu.Stardew/`）。

```powershell
# 构建并部署（-NoLaunch 只构建不启动游戏）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\dev_cycle_stardew.ps1 -NoLaunch
```

### 鱼脑在星露谷里的一天

1. 起床（农舍里）→ 走到门口出去；**节日当天**（`Utility.isFestivalDay()`，如冬季 8 日冰之节）鱼鱼不去镇上/森林，整天在家休息到晚上睡觉，不会误入节日活动；
2. **主线·清晨**（`sdAutoStory`）：社区中心还没解锁时，一早走到公交站等到 8:00 再走进鹈鹕镇，自动翻完「镇长带看社区中心」剧情并进社区中心读祝尼魔纸条（详见 v0.7.1）；
3. **收获**：成熟作物用游戏自身收获逻辑收进背包，枯死作物清掉；
4. **买种子**：菜地没满且种子不够时，沿地图传送点走到镇上进皮埃尔杂货店（营业时间 9:00–16:30；走不通或没开门时改用店家的远程订购），挑当季最便宜、非藤架的种子按预算购买；
5. **开垦 + 播种**：先种空耕地，再用锄头在菜地旁开新地（最多到「最多开垦」上限，优先贴着已有耕地连成片）；
6. **浇水**：给需要水的作物浇水，水壶空了去最近的水源打水；雨天跳过；
7. **动物**：摸摸还没摸过的动物；
8. **采集 / 砍树**：捡地上的觅食物与掉落物，砍已长成的树（平时砍房子 60 格内、每天最多 2 棵；主线建造收集包缺木头时放宽到全农场找最近的大树、每天最多 6 棵）；冬天缺雪山药/冬根时会顺路在地图上锄地翻（原版 `checkForBuriedItem` 8% 概率）；
9. **清杂物 / 割野草**：用镰刀 / 斧头 / 镐清理**整张农场**的杂草、树枝、石头并捡起掉落物（不再只清农舍 20 格内；菜地附近优先），同时用镰刀割掉 `terrainFeatures` 里的**野草 `Grass`**（1~4 簇，普通镰刀每挥一次 -1 簇、减到 0 才消失；一次挥镰会顺带扫到周围一片）：当剩余对象杂草 ≥ 30 棵或野草 ≥ 30 丛时进入**优先割草**模式——只挑最近的杂草/野草用镰刀割（不耗体力），收工时间从 15:00 放宽到 20:00、每日上限 300 处，先把盖满农场的草清干净；只剩零星杂草/野草后再把树枝和石头一起清；草清薄后自动恢复原来的收工时间去钓鱼。状态与日志会显示今日清理数、剩余杂草棵数与野草丛数（`state_stardew.json` 的 `farm.debris` 也新增 `grass` 计数）；
10. **主线·白天**（`sdAutoStory`）：读完纸条后去巫师塔看剧情拿读懂祝尼魔文字的魔法药水；缺应季收集包觅食物时去森林/公交站/后山/山区/镇上捡/锄地；背包里有能捐的收集包物品、或闲钱够捐金库时去社区中心捐收集包、领奖励，整片区域凑齐时播出原版区域修复动画；
11. **自动做任务**（`sdAutoQuests`）：领已完成任务奖励 → 打造任务（缺材料商店买、原版配方打造）→ 熔炉冶炼（摆熔炉、放矿+煤、等炼好取出）→ 预购交付物/可买的任务材料 → 地点任务（博物馆）与冬日谜团灌木丛 → 镇上公告栏/特别订单板（先判断能不能做，能做的才接）→ 交付/回话/特别订单目标 → 和镇民打招呼（介绍）与交友指南送礼 → 回农场；详见 v0.8.0；
12. **出货**：走到出货箱旁把作物、采集物等可卖的东西放进去（种子、肥料、木头石头纤维等材料、还没捐的收集包物品、任务需要的交付物/材料、自动下矿时的沙拉留着）；
13. **下矿**（`sdAutoMine`）：15:30 前且血量 > 20 时去山区矿井（买沙拉便当 → 可升级武器 → 进矿从最深电梯层或 1 层逐层挖高价值矿点/打怪/找梯子，16:00 收工下到 5 的倍数层坐电梯回入口 → 走回农场出货；下矿日不再去钓鱼）；
14. **钓鱼**：农活与下矿都没做的日子，收工时间前体力 > 15 去煤矿森林池塘/河边自动钓鱼（见 v0.5.3）；
15. **睡觉**：可选零活干到设定时间或体力不足时走回农舍上床睡觉 → 夜间自动点掉**出货结算界面**、处理**升级/职业选择界面**、自动推进**过夜剧情/对话**并等待**存档** → 第二天早上自动结算进账并继续循环。

### 实现说明

- 走路 / 跑步：Harmony 补丁 `Game1.GetKeyboardState` 注入虚拟方向键（和玩家按键一样进入游戏输入队列），A* 格子寻路 + 卡住重规划；速度、碰撞、奔跑全是游戏原逻辑；
- 工具（锄头 / 水壶 / 斧头 / 镐 / 镰刀）：选中对应快捷栏后调用 `Farmer.BeginUsingTool()`，与按下工具键完全相同的起手；
- 收获：`Crop.harvest(x, y, soil)`；播种：`Utility.tryToPlaceItem`；捡东西：`Game1.tryToCheckAt`（等同于按交互键）；进出门：`Building.doAction` / 地图 Warp（含地图边缘传送点的“走出去”）；
- 买种子：`Utility.TryOpenShopMenu("SeedShop")` 后调用 `ShopMenu` 自己的购买函数（真实库存、真实扣款）；出货：`Farm.shipItem`；
- 睡觉：`isInBed = true` + `answerDialogueAction("Sleep_Yes")`（与游戏自带睡觉流程一致）；夜间菜单：`ShippingMenu.okButton` 点确定、`LevelUpMenu` 退出/选职业、`SaveGameMenu` 等它自动存档；过夜期间同样调用 `AdvanceBlockingDialogue` 自动翻页/回答剧情对话（包括非 event 的 `DialogueBox`），无对话但事件等待时定时按确认键，若被未知菜单长时间阻塞（SaveGameMenu 除外）会记日志并尝试 `Game1.exitActiveMenu()` 兜底；
- 外观：读档后调用 `changeHairStyle / changeHairColor / changeEyeColor / changeSkinColor` 并换上 `Clothing`（水手服 1019 + 可染色长裙 2），把农夫换成大肥鱼同款女仆鲸鱼娘造型；皮肤用 `FishLookAssets` 把 `Characters/Farmer/skinColors` 第 1 行换成冷白瓷肌（`skin=1`）；鲸鱼尾由 Harmony 前缀 `FishTailPatch` 在 `FarmerRenderer.draw` 主重载里调用 `FishTailRenderer.Draw` 绘制（位置与动画帧偏移对齐、取整后按 `position + origin + 偏移 + origin*(1-4*scale)` 计算，保证和身体同一格）；背面朝上（facing=0）时 `FishTailRenderer` 跳过身侧尾巴，改由 `fish_hair.png` 的背面层自带居中垂下的双瓣鲸尾；外观版本记录在存档 `modData`（`Dafeiyu.Stardew.look`，当前 `v5`），清掉该键可恢复默认外观；
- 钓鱼：`GoFishingUntilWrapUp` 先走 `GoToLocation("Forest")` 到煤矿森林（Farm→Backwoods/森林路线由地图 Warp 图自动寻路），`FindCastOptions` 扫描当前地图所有 `isWaterTile && isTileFishable` 水格：以站在岸边、面朝 4 方向、前方第 2~4 格为合法水格为候选，用 `SimulateCastTileOffset` 复刻原版抛竿公式把「目标距离」换算成蓄力值（近处不蓄力；抛远时 `ToolUse.Begin` 后设置 `rod.castingPower`，tickUpdate 自动松手抛竿），并按 `FishingRod.distanceToLand` 选水深最大的落点（水越深垃圾越少）；`FishingRod.DoFunction` 在 `isNibbling` 时调用提竿触发 `hit`，1.5s 后原版打开 `BobberBar`；`FishingAssistant` 用 Harmony postfix 挂在 `BobberBar.update` 上，每帧把 `bobberBarPos` 对齐 `bobberPosition`、`bobberBarSpeed=0`、`treasure=false`（只在自动钓鱼协程里生效）；鱼上钩后 `fishCaught` 分支通过 `VirtualInput.UseTool`（`options.useToolButton` 的键盘键）收鱼，垃圾（`Category == -20` 且卖价 0）收完即从背包移除；`ShipLoot` 在背包只剩 ≤1 格时会连食物、可卖材料和树种子也卖掉腾位置，自动钓鱼开始前背包空位 ≤2 时先出货，森林里背包只剩 ≤1 格空位时回农场出货再继续；
- 酿酒：`ProcessKegsInLocation` 遍历当前地点 `objects.Pairs` 里的小桶（`QualifiedItemId == "(BC)12"`，回退按 `bigCraftable` + 名字「Keg/小桶」识别），空桶（`heldObject == null && !readyForHarvest && MinutesUntilReady <= 0`）先补料（`IsKegInput` 取水果 -79 / 蔬菜 -75，按 `Price×3` / `Price×2.25` 排序，`FindBestKegInput` 用 `performObjectDropInAction(probe:true)` 探测后 `TryLoadKeg` 真实放入），`readyForHarvest` 的桶走到相邻格朝向后调用 `checkForAction(p)` 收成品并立刻补下一桶；背包空了（`freeSpotsInInventory() <= 0`）在农场户外会先 `ShipLoot` 腾位再回来收；`ShipLoot` 会跳过大件机器（`bigCraftable`）且 `keepFood` 排除 `artisanGoodsCategory`，保证酒/果汁全部进箱卖掉；
- 剧情对话/事件：`AdvanceBlockingDialogue` 自动翻页（`Game1.pressActionButton`），1.6 事件用 `DialogueBox` 菜单显示的对话先处理 `DialogueBox`（不会被 `pressActionButton` 推错事件指令）再调 `DialogueBox.receiveLeftClick` 推进，提问时把 `selectedResponse` 设成肯定/友善的回答再点确认（例如「我愿意帮忙！」、自动收养猫咪），确认过的提问框会记下来不再重复点，避免卡在开场剧情或随机事件里；
- 下矿（`Core/Mining.cs`）：买沙拉/武器走 `Utility.TryOpenShopMenu` + 商店自己的购买逻辑；进矿/换层走 `p.ridingMineElevator` + `Game1.enterMine(floor)` 与梯子格的 `Game1.tryToCheckAt` → `MineShaft.checkAction`；整层内容异步加载时 `WaitEnterMineFloor` 会等 `stonesLeftOnThisLevel`/objects/梯子/电梯出现并稳定后才行动；挖矿用镐 `SwingToolAt`、打怪用 `ToolUse.Begin` 朝相邻/同格挥剑、吃东西用 `eatObject`、坐电梯出矿用 `Game1.warpFarmer("Mine", 17, 4, true)`，不改任何矿石/怪物/金币数据；`AdaptiveMine` 的深度上限由当前最好武器的平均伤害决定；
- 主线（`Core/Story.cs`）：社区中心解锁靠真实走进鹈鹕镇触发事件；读纸条/捐收集包/领奖励走 `JunimoNoteMenu` 与原版 `Bundle.tryToDepositThisItem`（先在包里找匹配材料、从背包格拿起、扣真实数量）、金库扣真实金币、区域完成调 `CommunityCenter.markAreaAsComplete / areaCompleteReward / restoreAreaCutscene`；通过地图 `Action`/`TouchAction` 里带 Warp 的门格子寻路（`FindDoorWarps` 扫全部 `map.Layers`，支持 `WarpCommunityCenter`/`LockedDoorWarp`/`Warp` 等），进社区中心、巫师塔都走游戏自己的门交互；`state_stardew.json` 的 `story` 字段由 `BuildStorySnapshot()` 实时计算（收集包定义来自存档的 `BundleData`，缓存名称），不改存档字段；
- 自动任务（`Core/Quests.cs`）：任务数据全部实时读 `Game1.player.questLog` / `Game1.questOfTheDay` / `player.team.specialOrders` / `availableSpecialOrders`；打造走 `CraftingRecipe`（与 `CraftingPage.clickCraftingRecipe` 相同的扣料、`NotifyQuests(OnRecipeCrafted)`、`craftingRecipes` 计数与成就检查）；熔炉用 `Object.performObjectDropInAction` + `checkForAction`（和真实使用熔炉一致）；打招呼/交付/项特别订单都走到 NPC 身边 `NPC.checkAction`（等价于按交互键，触发原版 `OnNpcSocialized` / `OnItemOfferedToNpc` / `onItemDelivered`）；公告栏/特别订单板用 `Town.performAction("Billboard 3"/"SpecialOrders", ...)` 打开原版 `Billboard` / `SpecialOrdersBoard` 菜单并调用其 `receiveLeftClick` 点接受按钮，公告栏布局坐标 `(42,56)`、特别订单板 `(62,93)`；商店购买用 `Utility.TryOpenShopMenu` + `ShopMenu.tryToPurchaseItem`（真实库存/扣款）；奖励领取与 `QuestLog` 点击领奖框相同（`Money += GetMoneyReward(); OnMoneyRewardClaimed(); OnLeaveQuestPage()`）；另修复了过夜 `LevelUpMenu` 只 `exitActiveMenu` 未 `okButtonClicked()` 导致 `newLevels` 越积越多、每晚重复弹一长串升级提示的问题（白天弹出升级提示也会自动点掉），并让主线应季觅食捡够本地需求后不再在同一张地图多捡同类觅食物。

已知限制：

- 室内动物（鸡舍 / 畜棚里面）的喂食与收产品尚未自动处理，户外动物可以自动摸头；
- 冬天户外不能种地，会自动跳过买种子（只做采集 / 清理 / 钓鱼）；
- 节日、剧情事件期间会暂停农活等待结束（剧情对话会自动翻页并友好回答，但不会跳过动画演出）；
- 砍树平时砍房子 60 格内已长成的树每天最多 2 棵（主线建造收集包缺木头时放宽到全农场、每天最多 6 棵；目前农场近处的树几乎都是之前砍剩的树桩，大树都在外围），树桩暂不挖；
- 下矿：只挖非普通石头的高价值矿点（每层最多 14 块）+ 为找梯子而砸的普通石头；武器还不够好时深度上限有限（生锈之剑约 25 层、之后按更好武器加深）；不主动使用楼梯/炸弹/农场图腾；16:00 收工后要先下到 5 的倍数层坐电梯回入口再走回农场，如果碰巧梯子特别难找会拖到很晚（血少会提前撤回入口，23:00 仍未出矿会直接走矿洞入口赶回家，避免 2 点晕倒掉钱）；下矿日不再去钓鱼；
- 主线：收集包按季节推进（春天种春季作物、夏天种夏季作物等），跨季节的收集包只能等对应季节；金库需要累计 42,500 金（捐金库时保留 3000 金零花钱）；自动采集应季觅食物只跑煤矿森林/公交站/后山/山区/镇上，不挖远古斑点（雪山药改在户外地图锄地翻）；不自动做料理/工匠品/腌制品，献祭物品靠种田、下矿、采集、钓鱼和商店自然获得；
- 跨地图主要依赖 农场巴士站出口 ↔ 巴士站 ↔ 鹈鹕镇 ↔ 皮埃尔杂货店 这条路线；
- 自动钓鱼目前只去煤矿森林（Forest）钓鱼（标准农场池塘只有垃圾；没鱼竿会拿竹鱼竿，不买鱼饵/浮标、不拿宝箱）；冒雨/下雪等天气都能钓，但收工后不会跨天夜钓；鱼竿/抛竿距离按当前钓鱼等级实时计算（等级越高能抛得更远，优先选最深的水）；
- 自动酿酒目前只支持放在**农场户外空地和农舍里**的小桶（不放小屋/畜棚/地窖等室内；不会自动制作/购买/放置小桶，也不做木桶陈酿）；只放水果（酒）和蔬菜（果汁），不放小麦/啤酒花/蜂蜜等其他小桶原料；酿造需要多个游戏日，期间小桶会保持原样直到下次收酒日；
- 自动做任务目前只支持星露谷：公告栏求助会跳过特定鱼类、特殊料理等暂时难以自动获取的委托（只接交付物背包已有或商店可买、基础资源收集、打怪类；可购买的资源只买铜矿石/煤炭这类便宜材料，贵金属靠下矿）；特别订单只接目标为交付/杀怪/到达矿层的订单（收集/出货/钓鱼/送礼物类暂不接）；「介绍」类社交任务按镇民作息与各家开门时间逐日推进（晚间关门的屋子会自动跳过换人）；「矿场深处」到达 40 层靠自动下矿自然推进（需要好武器与多天累计）；不自动给博物馆捐古物、不自动完成需要特定鱼的钓鱼任务。

---

## 🗼 杀戮尖塔 2 自动爬塔

- 全自动从主菜单开局 / 继续存档、选角色、走图、战斗出牌与选目标、喝药水、选牌奖励（不好就跳过）、休息处、事件、商店、宝箱、卡牌选择界面、结算后自动下一局。
- 正常消耗能量/星数，正常摸牌与结算，不给自加 Buff、不免费出牌；走图/点 UI/点事件选项通过游戏内按钮完成。
- 核心代码在 `Dafeiyu/Core/`：`CardEvaluator.cs`（卡牌特征提取与评分）、`CombatBrain.cs`（每回合评估可出牌 × 目标）、`AutoPilot.cs`（主循环状态机）、`PetEngine.cs`（养成）、`Snapshot.cs`（实况快照）、`FishController.cs`（Godot 节点 / F8 / IPC）、`Ipc.cs` / `GameUtil.cs`（JSON、UI 查找点击、伤害估算）。
- 卡牌识别不依赖硬编码全卡表（从运行时 `DynamicVars` + 描述文本 + 中英文关键词提取效果，对 596+ 张卡含 Mod 卡生效）；奖励阈值随牌库变大而提高，评分不够会跳过并自动点前进；商店暂不买「移除卡牌」服务。
- **Steam 创意工坊发布（独立 Mod「尖塔全自动爬塔 · Spire AutoPlay」）**：按用户要求，公开发布物为不含大肥鱼内容的纯《杀戮尖塔 2》Mod。已用 Mega Crit 官方上传器 `ModUploader`（v0.4.0）上传到《杀戮尖塔 2》创意工坊，物品 ID `3859516332`（<https://steamcommunity.com/sharedfiles/filedetails/?id=3859516332>，标题「尖塔全自动爬塔 · Spire AutoPlay」，标签 `Utility`，公开可见），上传内容只有 `SpireAutoPlay.dll` + `SpireAutoPlay.json`；发布前已确认工坊上没有同一 Mod。首次上传在预览图阶段遇到 `k_EResultTimeout`（条目已创建但未提交），用 `-i 3859516332` 重试同一物品后成功提交。工作区在 `workshop/SpireAutoPlay/`（`content/`、`image.png` 通用尖塔封面、`description.txt`、`workshop.json`、`mod_id.txt`、`uploaded_content.txt`、`release/`），离线安装包为 `dist/SpireAutoPlay-v1.0.0.zip`；后续更新只需把新的 `SpireAutoPlay.dll`/`SpireAutoPlay.json` 复制进 `content/` 再执行 `ModUploader.exe upload -w F:\Code\dsh-dafeiyu\workshop\SpireAutoPlay`；审核状态用 `ModUploader.exe status -w ...` 查询（本机需设 `HTTP_PROXY`/`HTTPS_PROXY=http://127.0.0.1:65532`）。Mega Crit 对工坊新提交有人工/扫描审核，未通过审核前玩家无法下载；截至 2026-12-20 16:27 状态为 `Not seen yet`（刚上传，审核系统尚未处理到），需稍后重查。
- 此前在 15:33 上传的大肥鱼版工坊条目 `3859498242`（「大肥鱼 · 自动爬塔」）在用户提出“单独包装成杀戮尖塔的 mod，不要包含大肥鱼的内容”后，已于 16:00 左右用 `ModUploader remove` 从创意工坊撤下（删除前状态 `Waiting to be checked`）；旧工作区存档在 `workshop/_retired_Dafeiyu_3859498242/`（勿再上传）。本地开发机仍保留大肥鱼版 `Dafeiyu/` 与桌宠联动，并保留可移植数据目录修复：`Dafeiyu/Core/Ipc.cs` 的 `AppPaths.ResolveDir` 先看 `DAFEIYU_DATA_DIR`，开发机（存在 `F:\Code\dsh-dafeiyu`）沿用原目录，其他电脑改用 `%LOCALAPPDATA%\Dafeiyu`。
- **独立发布版 Mod（`SpireAutoPlay/`，v1.0.0）**：从 `Dafeiyu/` 拆出的纯《杀戮尖塔 2》自动爬塔 Mod——新程序集 `SpireAutoPlay.dll`、命名空间 `SpireAutoPlay.Core`、清单 `SpireAutoPlay.json`（Mod ID `SpireAutoPlay`，名称「尖塔全自动爬塔」，作者 `dsh`，`min_game_version 0.111.1`）；移除了大肥鱼养成 / 投喂 / 桌宠联动（`PetEngine.cs`、`pet.json`、feed/pet 计数、`controlConnected`）与 `state.json` 的 `pet` 字段，`FishController`→`AutoPlayController`，所有「鱼鱼 / 鱼脑 / 大肥鱼」文案与注释替换为通用自动爬塔文案；数据目录固定为 `%LOCALAPPDATA%\SpireAutoPlay\`（`SPIRE_AUTOPLAY_DATA_DIR` 可覆盖，日志 `autoplay.log`，可选 `control.json` 调 enabled/speed/character/ascension/restart）。功能与本地版一致（自动开局 / 继续、走图、战斗出牌与选目标、喝药水、选牌奖励、休息处、事件、商店、宝箱、卡牌选择界面、结算后下一局，F8 暂停 / 继续）。冒烟测试：临时把 `mods/Dafeiyu` 挪出后仅加载 `mods/SpireAutoPlay` 启动游戏，自动以储君开局并从第 1 层推进到第 5 层（事件、战斗、选牌奖励正常，`state.json` 无 `pet`/`controlConnected` 字段，日志无报错），随后关闭游戏、把 `mods/SpireAutoPlay` 移出游戏目录并恢复 `mods/Dafeiyu`（避免本地桌宠启动游戏时两个自动爬塔 Mod 同时生效）。源码与工坊文本、DLL 字符串扫描均确认 `Dafeiyu` / `大肥鱼` / `鱼鱼` / `鱼脑` / `桌宠` / `投喂` / `PetEngine` 等字样为 0 命中。

---

## 🗂️ 数据文件与本地接口

目录：`F:\Code\dsh-dafeiyu\data\`（可用环境变量 `DAFEIYU_DATA_DIR` 覆盖；开发机上的大肥鱼版爬塔 Mod `Dafeiyu/` 默认也写这里，其他电脑上写 `%LOCALAPPDATA%\Dafeiyu\`）。独立发布的 `SpireAutoPlay/` Mod 不使用此目录，默认写 `%LOCALAPPDATA%\SpireAutoPlay\`（可用 `SPIRE_AUTOPLAY_DATA_DIR` 覆盖；文件为 `state.json` / `autoplay.log` / 可选 `control.json`）。

| 文件 | 写入方 | 说明 |
| --- | --- | --- |
| `state.json` | 爬塔 Mod | 约每 0.3 秒刷新：爬塔模式、想法、局内实况、最近事件 |
| `state_stardew.json` | 星露谷 Mod | 约每 0.3 秒刷新：星露谷模式、想法、日期天气、体力、金钱、农田/作物/菜地格子、动物、背包、喷壶、任务进度、`stats`（含今日挖矿块数/打怪数/最深矿层）、`story`（社区中心主线进度：`unlocked`/`noteRead`/`wizardPending`/`canReadJunimo`/`bundlesComplete`/`bundlesTotal`/`areasCompleteCount`/`bundles[]` 各收集包进度与还差材料/`nextGoals`）、`quests`（自动任务实况：`autoQuests`/`daily` 今日公告栏求助/`log[]` 任务日志各任务进度/`specialOrders[]` 特别订单目标进度与剩余天数/`nextGoals`/`todayDone`/`stats`）、最近事件 |
| `control.json` | 桌宠后台 / 手动 | 公共：`enabled`（暂停/继续）、`speed`（relaxed/normal/fast/turbo；星露谷=可选零活干到 20:00/18:00/15:00/12:00 收工）、`name`、`feed`/`pet`/`restart` 计数器；星露谷专用：`sdAutoLoad`、`sdAutoBuy`、`sdAutoAnimals`、`sdAutoForage`、`sdAutoClear`、`sdAutoFish`（自动钓鱼，默认开）、`sdAutoWine`（自动酿酒，默认开）、`sdAutoMine`（自动下矿，默认开）、`sdAutoStory`（自动推进主线/社区中心，默认开）、`sdAutoQuests`（自动做任务/公告栏求助/特别订单，默认开）、`sdMaxTiles`（8–120）、`sdSaveName`、`sdQuit` 计数器；爬塔专用：`character`、`ascension` |
| `pet.json` | 爬塔 Mod | 爬塔养成档案（等级、经验、饱食、心情、战绩等） |
| `pet_stardew.json` | 星露谷 Mod | 星露谷养成档案（同一套等级/饱食/心情 + 种田天数、收获、浇水、播种、出货、收入、砍树等统计） |
| `pet_window.json` | 桌宠 | 桌宠窗口位置（`x`/`y`）、朝向（`facing`）、缩放比例（`scale`，0.4–2.0，缺省 1.0）、气泡区预留高度（`topPad`，当前 480；旧文件缺 `topPad` 时按旧版 300 还原舞台位置，升级不跳位）与是否常驻状态气泡（`bubbleAlways`，缺省 false = 安静模式）；缩放/拖动/走到新位置或切换气泡选项时保存 |
| `hud_window.json` | 桌宠（悬浮控制条） | 悬浮控制条的位置（`x`/`y`）、是否收起（`collapsed`）、是否显示（`visible`，缺省 true；点控制条 `✕` 后记 `false`）与上次页签（`tab`：`stardew` / `sts2`） |
| `llm_config.json` | 后台服务 | 聊天接口配置（服务商 / Base URL / 模型 / 本机 API Key） |
| `chat.json` | 后台服务 | 聊天记录（最多保留最近 80 条） |
| `cu_state.json` | 后台服务（Computer Use） | 电脑操作状态（active/status/task/step/maxSteps/message/lastCommand/doneCount/history…），桌宠轮询显示 |
| `cu_log.jsonl` | 后台服务（Computer Use） | 每步电脑操作的耗时与结果（obsMs / inferMs / actMs），以及 finish / instant / confirm 记录 |
| `cu/` | 后台服务（Computer Use） | `last_screen.jpg`（最近截图）、`screenshot_时间.png`（截屏指令保存的截图） |
| `pet.log` / `dafeiyu.log` / `dafeiyu_stardew.log` | 桌宠 / 两个 Mod | 运行日志，便于排查 |

本地接口（`http://127.0.0.1:5188`）：

| 路由 | 说明 |
| --- | --- |
| `GET /api/state`、`GET /api/state?game=sts2|stardew` | 指定游戏（或自动判断当前/最近在运行的游戏）的实时状态；`service.games` 里给出两个游戏各自的实况新鲜度 |
| `POST /api/control` | 修改 `control.json`：`enabled`、`speed`、`character`、`ascension`、`name`、`sdMaxTiles`、`sdSaveName`、`sdAuto*` 开关等 |
| `POST /api/feed` / `POST /api/pet` | 投喂 / 摸摸计数器 +1（桌宠与两个 Mod 通用） |
| `POST /api/quit` | 星露谷：`sdQuit` 计数器 +1 → 回家睡觉存档后退出游戏 |
| `POST /api/launch` | `{"game": "stardew" | "sts2"}`：打开游戏（已在运行则不重复启动）并确保 `enabled=true`；返回 `{ok, launched, alreadyRunning, wasPaused, message}` |
| `POST /api/restart` | 爬塔：本局结束后重新开局计数器 +1 |
| `POST /api/shutdown` | 关闭本地后台服务 |
| `GET /api/llm`、`POST /api/llm` | 读取（掩码）或保存聊天接口配置（`provider/baseUrl/model/apiKey/clearKey`） |
| `POST /api/whisper` | 碎碎念 / 说梦话 / 配图说一句：`{"kind": "whisper" | "sleepTalk", "image"?: 表情包名, "game"?: ...}`，用 LLM 生成短句并返回 `{ok, text, image}`（未配 Key 时桌宠自动回落本地台词） |
| `GET /api/chat`、`POST /api/chat`、`POST /api/chat/clear` | 获取聊天记录 / 发送消息并获取回复（可带 `game`，自动附带对应游戏的实时实况；识别「打开星露谷 / 打开杀戮尖塔2 / 暂停 / 继续 / 结束游戏」指令并执行，也识别 Computer Use 的「电脑：… / 截屏 / 即时指令 / 停止电脑操作 / 确认 / 取消」，响应带 `action` 与 `image`（模型选的表情包））/ 清空记录 |
| `GET /api/computer/status`、`POST /api/computer/task`、`POST /api/computer/stop`、`POST /api/computer/confirm`、`POST /api/computer/instant`、`GET /api/computer/screen.jpg` | Computer Use（电脑操作）接口，见上方 Computer Use 章节 |
| `GET /api/health` | 健康检查 |

---

## 🎨 蓝毛小女仆素材说明与素材引用

### 素材引用（Attribution）

桌宠使用的蓝毛小女仆形象、透明动画、表情包、点击音效及相关衍生帧，均来自开源项目 **dsh-pet**，按 **MIT License** 同步与二次分发，原始版权归原作者所有：

| 项目 | 信息 |
| --- | --- |
| 上游仓库 | [PC2005-cloud/dsh-pet](https://github.com/PC2005-cloud/dsh-pet)（https://github.com/PC2005-cloud/dsh-pet） |
| 使用版本 | `dsh-pet@0.4.14` |
| 作者 / 版权 | Copyright (c) 2026 [PC2005-cloud](https://github.com/PC2005-cloud) |
| 许可证 | [MIT License](desktop_pet/assets/LICENSE-dsh-pet.txt)（完整许可文本保存在 `desktop_pet/assets/LICENSE-dsh-pet.txt`，`webm/NOTICE.txt` 为同步时自带的来源声明） |
| 本机源目录 | `%USERPROFILE%\.dsh\profiles\desktop\node_modules\dsh-pet\assets\` |
| 上游原始素材 | 动画：`assets/webm/*.webm`（VP9 alpha 透明背景，静音循环 / 单次播放，640×360，约 10 秒）；静态图：`assets/main-character.png`；表情包：`assets/memes/*.png`；点击音效：`assets/sound/click-duck.wav` |

本仓库对上游素材的引用方式：

- **原样同步**：`webm/*.webm`、`memes/*.png`、`sound/click-duck.wav`、`img/maid.png`、`img/avatar.png` 来自 dsh-pet 安装包（由 `scripts/sync_maid_assets.py` 复制，点击音效按 0.5 音量缩放）。
- **衍生作品**：`frames/<动画>.png` + `frames/frames.json` 是 `scripts/extract_pet_frames.py` 对 dsh-pet 的透明 webm 解码、裁剪、缩放后生成的雪碧图，同样按 MIT License 使用。
- **自绘素材**：《星露谷物语》农夫外观贴图 `Dafeiyu.Stardew/assets/fish_hair.png`、`fish_shirt.png`、`fish_tail.png`、`fish_skin.png` 由本仓库的 `scripts/make_fish_sprites.py` 绘制生成，不属于 dsh-pet。
- **架构参考**：Computer Use 章节参考了开源项目 [Freefall](https://github.com/walidboulanouar/freefall)，仅作思路借鉴，未包含其代码或素材。

> MIT License 要求保留版权声明与许可声明：再分发 `desktop_pet/assets/` 下的 dsh-pet 素材（含 `frames/` 衍生雪碧图）时，请一并保留 `desktop_pet/assets/LICENSE-dsh-pet.txt` 与 `desktop_pet/assets/webm/NOTICE.txt`。

桌宠使用的资源（都在 `desktop_pet/assets/`）：

| 路径 | 来源 | 说明 |
| --- | --- | --- |
| `webm/*.webm` + `webm/NOTICE.txt` | dsh-pet（MIT） | 同步过来的原始透明动画（dsh-pet 的全部 115 个 webm + 旧的 15 个自定义 webm） |
| `frames/<动画>.png` + `frames/frames.json` | 衍生自 dsh-pet webm（MIT） | `scripts/extract_pet_frames.py` 从 webm 解码裁剪的**雪碧图**（每个动画一张 10 列网格 PNG；12 fps、0.75 倍缩放、共 109 套动画约 723 MB，已按全局包围盒对齐；运行时按需解码 + LRU 缓存 5 张） |
| `memes/*.png` | dsh-pet（MIT） | dsh-pet 的 27 张表情包（配图气泡 / 配图菜单缩略图 / 聊天配图） |
| `sound/click-duck.wav` | dsh-pet（MIT） | 点击音效（已按 dsh-pet 的 0.5 音量缩放；点击时由 `winmm.PlaySound` 异步播放，100ms 节流） |
| `img/maid.png`、`img/avatar.png` | dsh-pet（MIT） | 静态立绘与头像（裁自 `main-character.png`） |
| `LICENSE-dsh-pet.txt` | dsh-pet（MIT） | dsh-pet 的完整 MIT 许可文本 |

重新同步素材：

```powershell
python scripts\sync_maid_assets.py            # 从 dsh-pet 复制 webm / 表情包 / 音效并生成 maid.png / avatar.png
python scripts\extract_pet_frames.py          # 重新解码生成桌宠雪碧图 + frames.json（全量约 2 分钟；--fps 12 --scale 0.75 --only 某个动画 可调）
```

> 注：`scripts/*.ps1` 里带中文的脚本都保存为 **UTF-8 with BOM**，否则 Windows PowerShell 5.1 会按 GBK 解析导致语法错误（`play_stardew.ps1`、`play_sts2.ps1`、`start_pet.ps1`、`set_llm_key.ps1`）。

---

## 🛠️ 开发与调试

常用脚本：

| 脚本 | 作用 |
| --- | --- |
| `scripts/dev_cycle.ps1` | 结束 StS2 → 构建爬塔 Mod → 复制到 `mods/Dafeiyu` → 启动游戏（`-NoLaunch` / `-SkipKill`） |
| `scripts/dev_cycle_stardew.ps1` | 结束星露谷 → 构建星露谷 Mod 并部署到 `Mods/Dafeiyu.Stardew` → 可通过 SMAPI 启动（`-NoLaunch` 只构建） |
| `scripts/play_stardew.ps1` | 仅通过 SMAPI 启动星露谷（不构建） |
| `scripts/play_sts2.ps1` | 仅启动《杀戮尖塔 2》（不构建；桌宠对话/菜单打开游戏用同一套路径） |
| `scripts/start_pet.ps1` / `start_pet.bat` | 启动桌宠（自动抽帧、按需构建、拉起后台服务、启动 `DafeiyuPet.exe`；`-Build` / `-Restart`） |
| `scripts/set_llm_key.ps1` | 配置 / 清除聊天接口与 API Key |
| `scripts/extract_pet_frames.py` | webm → 桌宠雪碧图（`frames/<动画>.png`）+ `frames.json` |
| `scripts/make_fish_sprites.py` | 生成星露谷农夫自定义外观素材 `Dafeiyu.Stardew/assets/fish_hair.png`（16×96 三向蓝渐变长发/女仆发带/鲸鳍耳/腮红/裙摆）、`fish_shirt.png`（8×32 四向水手女仆上衣）、`fish_tail.png`（24×80 四向鲸鱼尾）与 `fish_skin.png`（3×1 冷白瓷肌肤色行），按游戏真实取图顺序和偏移合成叠图预览 |
| `scripts/sync_maid_assets.py` | 从 dsh-pet 同步小女仆素材 |
| `scripts/karryns_prison_analyze.py` | 《Karryn's Prison》只读分析与知识库生成器（独立示例，见 `docs/karryns_prison/`） |

调试常用命令：

```powershell
# 桌宠日志 / Mod 日志
Get-Content "F:\Code\dsh-dafeiyu\data\pet.log" -Tail 30 -Encoding UTF8
Get-Content "F:\Code\dsh-dafeiyu\data\dafeiyu.log" -Tail 30 -Encoding UTF8
Get-Content "F:\Code\dsh-dafeiyu\data\dafeiyu_stardew.log" -Tail 30 -Encoding UTF8

# 看星露谷 Mod 的 SMAPI 日志标签：[大肥鱼 · 星露谷小农夫] / [Dafeiyu]
Select-String -Path "$env:APPDATA\StardewValley\ErrorLogs\SMAPI-latest.txt" -Pattern '大肥鱼|Dafeiyu' | Select-Object -Last 20

# 后台健康检查
Invoke-WebRequest http://127.0.0.1:5188/api/health -UseBasicParsing
```

> 调试提示：游戏在窗口失焦时会暂停响应模拟按键，所以测试自动游玩时请保持游戏窗口在前台。请只通过正常方式聚焦游戏窗口（不要写那种每 0.3 秒强行把游戏窗口拉到前台的脚本，会把用户的焦点一直抢走）。

---

## 📁 目录结构

```
F:\Code\dsh-dafeiyu
├─ desktop_pet/                     # 大肥鱼桌宠（C# WinForms，net9.0-windows）
│  ├─ DafeiyuPet.csproj             # UseWindowsForms；产物 bin\Release\net9.0-windows\DafeiyuPet.exe
│  ├─ Program.cs                    # 入口（DPI / 异常兜底）
│  ├─ PetForm.cs                    # 透明置顶桌宠窗口：UpdateLayeredWindow 逐像素 alpha、气泡、动画状态机、鼠标/右键菜单、聊天、缩放/隐藏托盘/Ctrl+Alt+H 热键、悬浮控制条开关
│  ├─ HudForm.cs                    # 悬浮控制条（大肥鱼控制台）：星露谷/尖塔2 两套悬浮 UI 按钮，自绘圆角面板、不抢焦点置顶、可拖动/收起、实时改 control.json
│  ├─ ChatBoxForm.cs                # 聊天输入小窗（Enter 发送 / Esc 收起）
│  ├─ AnimationLibrary.cs           # 加载 frames.json + PNG 帧（LRU 缓存、预乘 alpha）
│  ├─ ApiClient.cs                  # 轮询 /api/state、解析实况、控制/聊天请求、自动拉起后台服务
│  ├─ Native.cs / Paths.cs / PetLog.cs
│  └─ assets/                       # 素材来源与引用见「蓝毛小女仆素材说明与素材引用」（dsh-pet，MIT License）
│     ├─ webm/                      # dsh-pet 透明 webm 动画（含 NOTICE.txt）
│     ├─ frames/                    # 预抽的 PNG 帧序列 + frames.json（extract_pet_frames.py 由 dsh-pet webm 生成）
│     ├─ memes/                     # dsh-pet 的 27 张表情包
│     ├─ sound/                     # click-duck.wav 点击音效（dsh-pet）
│     ├─ img/                       # maid.png / avatar.png（裁自 dsh-pet 立绘 main-character.png）
│     └─ LICENSE-dsh-pet.txt        # dsh-pet 的 MIT 许可全文
├─ fish_tank/
│  ├─ server.py                     # 桌宠本地后台服务（状态 / 控制 / 聊天 / 结束游戏 / Computer Use 接口；旧的 static 网页已移除）
│  └─ computer_use.py               # Computer Use（参考 Freefall：截图 + 多模态模型 + 命令解析 + 安全闸门 + Win32 执行器）
├─ Dafeiyu/                         # 杀戮尖塔 2 Mod（Godot/.NET 9，大肥鱼版，与桌宠联动）
│  ├─ Dafeiyu.csproj / Dafeiyu.json / Directory.Build.props / Sts2PathDiscovery.props
│  └─ Core/                         # MainFile / FishController / AutoPilot / CombatBrain / CardEvaluator / PetEngine / Snapshot / Ipc / GameUtil
├─ SpireAutoPlay/                   # 杀戮尖塔 2 独立自动爬塔 Mod（Godot/.NET 9，创意工坊发布源；不含大肥鱼内容）
│  ├─ SpireAutoPlay.csproj / SpireAutoPlay.json / Directory.Build.props / Sts2PathDiscovery.props
│  └─ Core/                         # MainFile / AutoPlayController / AutoPilot / CombatBrain / CardEvaluator / Snapshot / Ipc / GameUtil
├─ Dafeiyu.Stardew/                 # 星露谷 SMAPI Mod（net6.0，ModBuildConfig 4.1.1）
│  ├─ Dafeiyu.Stardew.csproj / manifest.json / ModEntry.cs / FishLookAssets.cs（农夫自定义发型/上衣/肤色贴图补丁）/ FishTailRenderer.cs（鲸鱼尾 Harmony 绘制 + 后台运行）
│  ├─ assets/fish_hair.png / fish_shirt.png / fish_tail.png / fish_skin.png   # 大肥鱼女仆鲸鱼娘农夫外观像素素材（make_fish_sprites.py 生成）
│  └─ Core/                         # AutoFarmer（含夜间结算/升级界面处理、外观、自动钓鱼、自动酿酒、结束游戏流程）/ Story（主线社区中心）/ Quests（自动做任务）/ Mining（自动下矿）/ FishingAssistant（钓鱼小游戏辅助）/ GameUtil / TilePath / VirtualInput / PetEngine / SnapshotBuilder / Ipc
├─ workshop/SpireAutoPlay/          # Steam 创意工坊发布工作区（现役，物品 3859516332：content/ + image.png + description.txt + workshop.json + release/ + mod_id.txt）
├─ workshop/_retired_Dafeiyu_3859498242/  # 已从工坊撤下的旧大肥鱼版条目存档（勿再上传）
├─ dist/SpireAutoPlay-v1.0.0.zip    # 独立 Mod 离线安装包（SpireAutoPlay/ 文件夹：dll + json + README.txt）
├─ scripts/                         # 构建 / 启动 / 抽帧 / 同步 / 配置脚本（见上表）
├─ docs/karryns_prison/             # 《Karryn's Prison》只读分析示例输出
├─ data/                            # 运行时数据（已 gitignore）
├─ start_pet.bat                    # 双击启动桌宠
└─ README.md
```

---

## 📜 版本

- **v0.8.1（桌宠：气泡不再常驻挡视线）**：
  - 用户反馈状态对话框一直挂在头顶有点碍事：`PetForm.BubbleContent` 原来在没有临时说话台词时会一直返回实况想法或待机文字（例如游戏关闭时一直显示「等主人打开游戏，鱼鱼随时开工～ / 桌宠待机中」）；
  - 现在默认改为安静模式：气泡只在主动说话（聊天回复、点击/投喂/摸摸、碎碎念/表情包、重大事件、睡觉/醒来台词等，按阅读时间自动消失）、电脑操作进行中/完成汇报，以及鼠标悬停在桌宠身上时临时显示当前游戏状态或待机提示（移开即收起）；平时桌宠头顶干净，不再遮挡游戏画面；
  - 右键菜单新增多选勾选项「💬 常驻状态气泡」（默认不勾）：想恢复旧版状态气泡常驻可随时勾选，偏好保存在 `pet_window.json` 的 `bubbleAlways`，重启后保持；
  - 已重新构建并重启桌宠实机截图确认：游戏关闭待机时桌宠头顶不再显示待机气泡（光标不在桌宠上时完全没有气泡）。
- **v0.8.0（星露谷：自动做任务——任务日志 / 公告栏求助 / 特别订单）**：
  - 新增 `Dafeiyu.Stardew/Core/Quests.cs`（`AutoFarmer` 新 partial）与开关 `sdAutoQuests`（默认开；`ControlState`、`server.py` `DEFAULT_CONTROL` 与 `/api/control` 白名单、`ApiClient.ControlInfo`、`HudForm` 第 9 个芯片「自动任务」——悬浮控制条星露谷页变为 5 行 2 列 9 个开关、窗口高 466），每天在主线之后/出货之前依次执行：① 领取已完成任务/特别订单奖励（与任务日志点领奖框相同逻辑 `Money += GetMoneyReward(); OnMoneyRewardClaimed(); OnLeaveQuestPage()`）；② **打造任务**（`CraftingQuest`）：按已学配方找 `CraftingRecipe`，缺的可购买材料（铜矿石等）在铁匠铺/餐吧/杂货店/鱼店/牧场/木匠铺用原版 `ShopMenu.tryToPurchaseItem` 购买，凑齐后按 `CraftingPage` 同款逻辑 `createItem` + `consumeIngredients` + `NotifyQuests(OnRecipeCrafted)` 打造并放进背包；③ **熔炉冶炼**（`ItemHarvestQuest` 金属锭）：把背包里的熔炉摆到身边空地上（避开传送门/农舍门口），缺 5 铜矿石+1 煤去铁匠铺买，用熔炉自己的 `performObjectDropInAction` 放矿、等 30 游戏分钟炼好后 `checkForAction` 取出铜锭；④ **地点任务**（`GoSomewhereQuest`，如「考古发现」去博物馆）：`GoToLocation` 走到目标地点触发原版 `OnWarped`；⑤ **冬日谜团**（任务 31）：去鹈鹕镇广场西侧 `(28,14)` 的灌木丛用 `Bush.performUseAction` 触发原版神秘身影过场，自动翻完对话拿到放大镜并移除任务；⑥ **社交/介绍**（`SocializeQuest`）：遍历 `whoToGreet`，在 `Game1.locations` 找到每个镇民当前地图与格点，寻路过去走到身边面朝他调用 `NPC.checkAction` 打招呼（门锁着/进不去就跳过换人、次日继续），完成后继续给村民送一份礼物完成「交友指南」；⑦ **公告栏每日求助**：先判断今天的求助鱼鱼是否做得到（交付物背包有或商店可买、要木头/石头/铜铁金煤等可收集资源、要打怪；特殊的鱼/料理不接），能做就走公告栏前打开原版 `Billboard` 菜单点「接受」，之后自动买交付物、拿在手上找 NPC `checkAction` 交付，资源/打怪/钓鱼凑齐后空手找 NPC 回话；⑧ **特别订单**：打开镇上原版 `SpecialOrdersBoard`，按目标挑能做的订单（交付、杀怪、到达矿层等）点「接受」，交付类目标等背包有符合上下文标签的物品后自动找目标 NPC 交付，完成后的金钱奖励自动领取；⑨ `ShipLoot` 会保留进行中任务需要的交付物、打造材料、熔炼矿石和特别订单物品；`state_stardew.json` 新增 `quests` 字段（`autoQuests`/`daily` 今日公告栏求助是否可接与能否完成/`log[]` 各任务进度目标奖励与社交剩余名单/`specialOrders[]` 目标进度与剩余天数/`nextGoals` 任务下一步/`todayDone`/`stats` 含 `BillboardQuestsDone` 与 `QuestsCompleted`），`server.py` 聊天提示词摘要新增「任务进度／任务下一步」并同步「自动任务 开/关」；
  - 顺带修复：① `DismissLevelUpMenu` 对普通升级提示原来只 `exitActiveMenu` 而不调用 `okButtonClicked()`，导致 `newLevels` 累积了 17 条历史待处理记录、每晚过夜都要连弹一长串升级提示；现在调用原版 `okButtonClicked()`（应用等级奖励并真正从 `newLevels` 移除），白天弹出的 `LevelUpMenu` 也会自动点掉，过夜恢复顺滑（实测 3 秒完成换日）；② 主线应季觅食 `StoryForageInLocation` 捡到一件后没有从本地 `need` 需求里扣除，会在同一张地图把多余的同种觅食物全捡光、白跑很多路（例如为了 1 颗葡萄跑遍五张图）；现在捡够即划掉需求并退出该图循环；③ 砍树内层循环加入 `ShouldWrapUp()` 检查，到了收工时间不再一棵棵硬砍占掉整个下午；④ `GameUtil.LocationLabel` 补充博物馆/冒险家公会/各店铺等中文地名；⑤ 冒险家公会买剑一直买不到：`MeleeWeapon.ReloadData()` 会把武器数据里的 `Type 0`（挥砍剑）转成游戏内 `type.Value = 3`，旧过滤条件 `type.Value != 0` 把所有剑都跳过了；改为只买 `type.Value == 3` 的剑（排除镰刀）后实测买到「弯刀」（1500 金，伤害 9-17）；⑥ 在矿洞深处点「结束游戏」时 `QuitRoutine` 直接 `GoToLocation("FarmHouse")`，矿层之间没有普通地图 Warp 会找不到路并直接退出导致当天进度丢失；现在先从矿洞出口 `EmergencyExitMine` 撤回矿洞入口、再加一层「先回农场门口再进屋」的兜底，确保回家上床睡觉存档后再退出；
  - 实机验证（夏季 3~8 日，原生存档、走游戏自身菜单/商店/配方/对话逻辑）：夏季 3 日 08:50 左右自动开始做任务 → 在铁匠铺用商店逻辑买 20 铜矿石（3000 金）→ 日志「🔨 亲手打造了「熔炉」！任务「开始铸造」完成啦～」（任务 11 完成并自动接上后续任务 12「打铁」）→ 把熔炉摆在旁边空地，再买 5 铜矿石+1 煤炭（1000 金）放入熔炉、等 30 分钟炼好取出铜锭（日志「🔥 铜锭炼好啦！从熔炉里取出了「铜锭」～」）→ 任务 12 完成；接着去镇上广场西侧灌木丛互动，日志「🔍 在镇上广场的灌木丛后面找到了神秘身影！拿到了「放大镜」，冬日谜团解开了～」（任务 31 完成）；走进博物馆日志「📍 来到了博物馆，完成了任务「考古发现」！」（任务 23 完成）；打开特别订单板接取「奇特物质」（巫师，交付灵外质，报酬 2500 金，`state_stardew.json` 的 `quests.specialOrders` 显示 `InProgress`、还剩 5 天、目标 0/1；6 天到期前鱼鱼还没下到幽灵出没的深层拿灵外质，订单自然过期，接单/进度/倒计时/到期移除流程均按原版工作）；夏季 3~6 日「介绍」任务自动和 Caroline、Evelyn、Harvey、Jodi、Abigail、Leah、Sam、Emily、Gus、Pam、Shane、Elliott、Willy、Sebastian、George、Alex、Penny 打了招呼（进度 9/28→26/28，剩 Haley、Maru；Maru 家的木匠铺门有「仅限玛鲁的朋友」友好度锁、Haley 偶尔在屋里时进门没找到，鱼鱼每天继续尝试直到逮到她们在外面的时段，遇 LeahHouse 18:00 后锁门会自动跳过换人）；主线白天把炼好的铜锭捐进「铁匠的」收集包、把小麦×10 捐进「饲料」收集包；夏季 3~7 日随机到的公告栏求助（肯特海参/德米特里厄斯河豚/太阳鱼×4/艾米丽山洞萝卜/肯特辣椒）都是鱼鱼按规则判定做不了的，均正确跳过不乱接（可接类的接取/交付流程已用和特别订单板相同的原版菜单+`NPC.checkAction` 逻辑实现，但这几天没随机到可接委托，尚未实机触发）；夏季 7 日带着生锈的剑下矿到 25 层（当前武器深度上限 25，立刻收工），随后修复买剑判断；夏季 8 日 13:50 下矿前在冒险家公会买到「弯刀」（1500 金，9-17，钱包 5664→4164）→ 从 25 层开始用新武器下矿，16:00 收工前挖 45 块矿、打跑 2 只苍蝇、下到 26 层（`todayMinedRocks=45`/`mineDeepest=26`）；`/api/control` 写入 `sdAutoQuests=true` 成功、`server.py` 提示词摘要正确输出任务进度/公告栏/特别订单/下一步与「自动任务 开」；测试中修复了熔炉摆放路径误踩农舍门口传送点导致中断的问题（改为在玩家身边安全空地直接摆放并规划路径避开农场所有传送点），并在 8 日矿洞 26 层点「结束游戏」时发现旧 `QuitRoutine` 不存档直接退出的问题后完成上述修复并重新构建部署（当天中午的弯刀/26 层进度因此回滚，磁盘存档为 8 日 06:00：钱包 5664、任务日志「介绍」26/28 与「矿场深处」、最深 25 层）。
- **v0.7.1（星露谷：自动推进主线——社区中心 / 祝尼魔收集包）**：
  - 新增 `Dafeiyu.Stardew/Core/Story.cs`（`AutoFarmer` 新 partial）与开关 `sdAutoStory`（`ControlState` / `server.py` `DEFAULT_CONTROL` 与 `/api/control` 白名单 / `ApiClient.ControlInfo` / `HudForm` 第 8 个芯片「推进主线」——悬浮控制条星露谷页变成 4 行 2 列 8 个开关、窗口高 434）；鱼鱼每天按以下流程自动推进社区中心主线：① **清晨解锁**：社区中心未解锁（`!Game1.isLocationAccessible("CommunityCenter") && !ccDoorUnlock`）时，走到公交站等到 8:00 再从公交站走进鹈鹕镇，触发并自动翻完「镇长带看社区中心」的剧情（自动回答剧情提问、`ccDoorUnlock` 解锁社区中心、接「老鼠问题」）；② **读祝尼魔纸条**：进社区中心走到西边工艺室发光的纸条格旁，按交互键打开原版 `JunimoNoteMenu` 读纸条（`seenJunimoNote`、次日巫师来信）；③ **巫师塔拿魔法药水**：读过纸条后穿过煤矿森林，对森林西北角巫师塔门的原版 `LockedDoorWarp 8 24 WizardHouse 600 2300` 执行 `performAction` 进入巫师塔，自动翻完巫师剧情（森林视觉、喝药水），拿到能读懂祝尼魔文字的 `canReadJunimoText`；④ **捐收集包 / 金库**：背包里有当前可见收集包能捐的物品（已捐过的格子跳过、可选数量包按格子凑满、工具武器不捐）、或闲钱够捐金库（保留 3000 金零花钱）时去社区中心，用原版纸条菜单 + `Bundle.tryToDepositThisItem` 真实扣物品捐收集包、金库扣真实金币捐（`p.Money -= cost` + `bundleRewards`/`bundles.FieldDict`），凑齐收集包时用 `JunimoNoteMenu.GetBundleRewards` 领取奖励（如 30 冬季种子）；整片区域凑齐时依次调用 `CommunityCenter.markAreaAsComplete` / `areaCompleteReward` / `restoreAreaCutscene` 播原版区域修复动画（Junimo 修房子）与新纸条镜头过场；⑤ **应季觅食**：还缺冬季番红花/水晶果/冬根/雪山药等应季收集包材料时，依次去煤矿森林、公交站、后山、山区、镇上捡地上的应季觅食物；缺雪山药/冬根时在户外非农场地图找 `Diggable` 空土地用锄头锄地（原版 `checkForBuriedItem` 8% 概率翻出冬根/雪山药），直到凑齐；⑥ **建造收集包砍树**：缺木头时 `ForageAndTrees` 把每日砍树上限从 2 棵提到 6 棵、搜索范围从农舍 60 格扩到全农场并砍最近的大树（实测 6 棵约 72~87 木材/天），`ShipLoot` 会保留还没捐的收集包物品、自动下矿时保留沙拉便当；`state_stardew.json` 新增 `story` 字段（`unlocked` / `noteRead` / `wizardPending` / `canReadJunimo` / `bundlesComplete` / `bundlesTotal` / `areasCompleteCount` / `bundles[]`（当前可见收集包的进度 `done/slots` 与还差材料中文名）/ `nextGoals`（下一步该干嘛）等），`server.py` 聊天提示词与控制状态摘要同步显示主线进度和「推进主线」开关；节日当天（`Utility.isFestivalDay()`，如冬季 8 日冰之节）整天在家休息，不会误走进镇上/森林触发节日活动；
  - 地图门寻路升级：`GoToLocation` 新增对地图 `Action`/`TouchAction` 里带 `Warp` 的门格子的支持（`FindDoorWarps` 扫描每张地图全部 `map.Layers` 的 `Action`/`TouchAction`，识别 `WarpCommunityCenter`、`LockedDoorWarp`、`Warp`、`WarpMensLocker` 等；社区中心大门 `(52,19) WarpCommunityCenter`、巫师塔门都走这条路），`GoThroughDoor` 走到门口朝向后直接调用该门的原版 `GameLocation.performAction(门Action, player, 门格)`（和玩家对着门按交互键同一段逻辑，避免 `checkAction` 的 `PickTile` 在缩放/多格门上选错邻居格弹「虽然上锁了…」；触发传送后等最多 70 帧直到换图，被对话/菜单挡住才重试）；
  - 修复 `AdvanceBlockingDialogue` 的 1.6 提问框问题：`quickQuestion` 提问框同时处于 `dialogueUp=true + activeClickableMenu=DialogueBox`，以前先走 `pressActionButton` 会把事件 `CurrentCommand` 往前推一格（如特别订单看板事件推到 `pause 2000`），导致回答时 `Event.answerDialogue` 取错命令抛 `IndexOutOfRangeException` 卡死；现在优先处理 `DialogueBox`（`isQuestion` 时先把 `selectedResponse` 设成肯定回答再点确认，确认后记录 `_answeredQuestionBox` 不再重复点击，`responses` 为空时耐心等选项生成），并按 `db.dialogues[0]` 记录门的反馈对话；同时自动点掉晕倒被救后弹出的「丢失的物品」清单 `ItemListMenu`（点 OK 关闭，防止卡住）；
  - 下矿安全与节奏修复（配合 v0.7.0）：`WaitEnterMineFloor` 等待新楼层内容异步生成（`stonesLeftOnThisLevel`/objects/梯子/电梯出现并连续稳定 10 帧、至少 25 帧）再行动，不再误判「没梯子也没石头」；收工时间改为 16:00（16:30 后不再出发下矿），`MineFloorWork` 每轮先检查 `ShouldLeaveMine` 到点立刻停手交给主循环去 5 的倍数层坐电梯（`GoMiningUntilWrapUp` 结束于电梯层）；赶路下楼时血 ≤55 先吃沙拉、≤26 或体力 ≤6 直接用游戏出口 `warpFarmer("Mine",17,4,true)` 撤回矿洞入口（电梯层优先 `ExitMineViaElevator`），并清掉 3.5 格内近身怪防止被围殴；`MineRock` 每次挥镐前也检查吃喝；23:00 仍在矿里则应急撤到矿洞入口赶回家（避免 2 点晕倒丢钱丢物——实测曾在冬季 9 日 12 层被围殴晕倒，被林纳斯救回并扣 700 金 + 丢失虫肉/紫水晶/木材）；`MaybeUpgradeWeapon` 不再依赖 `hasQuest("16")`/`guildMember`，直接按冒险家公会商店库存与游戏 `Condition` 挑能买得起的更好用剑；武器深度上限调整为 5 的倍数（生锈之剑等 <5→25 层、<7→40、<10→55、<14→75、≥14→100 层），到上限那层正好坐电梯收工；
  - 实机验证（冬季 6~12 日，全部走游戏原生存档与游戏内逻辑，未注入/未改金币与作物）：冬季 6 日早上鱼鱼在公交站等到 8:00 走进鹈鹕镇触发社区中心剧情（自动翻完镇长与罗宾的对话、自动回答特别订单看板提问「我愿意帮忙！」）→ 进社区中心走到工艺室纸条旁读祝尼魔纸条（`seenJunimoNote`）；读完纸条后每天尝试去煤矿森林西北角巫师塔，最终在冬季 12 日 15:09 用 `performAction` 打开森林 `(5,26)` 的 `LockedDoorWarp 8 24 WizardHouse 600 2300` 进入巫师塔并自动播完整个巫师剧情（约 2 分钟对话+演出），15:11 日志「🧙 拜访了巫师塔！巫师给鱼鱼喝下能读懂祝尼魔文字的魔法药水，现在能看懂收集包纸条啦～」，`story.canReadJunimo` 变 true；冬季 7 日在森林/公交站/镇上捡到番红花、水晶果、冬根并锄地翻出雪山药，进社区中心把 4 样材料真实捐进「冬季采集」收集包 → 日志「🎉 收集包「冬季采集」凑齐啦！社区中心收集包进度 1/31」「🎁 领取收集包奖励：冬季种子×30 已经放进背包～」，随后原版镜头过场揭开茶水间/鱼缸等新收集包纸条；冬季 10 日砍 6 棵树得 72 木材并在矿洞 14 层砸出「山洞萝卜」，冬季 11 日去社区中心捐「木材×99」「石头×99」到「建筑」收集包（2/4）与「山洞萝卜×1」到「异国情调采集」（1/5）；冬季 8 日冰之节识别为节日后整天在家休息，9 日恢复正常；`HudForm` 实机截图确认第 8 个芯片「推进主线 开」排版正常（392×434），PostMessage 点击芯片 开→关→开 正确写回 `control.json` 并被 Mod 实况读取；`server.py` 提示词摘要正确输出主线进度/下一步/可见收集包与「推进主线 开」；测试中修复了提问框 `IndexOutOfRangeException`、节日误入冰之节、巫师塔门被 `checkAction` 选错格判上锁、矿洞晕倒扣钱等问题。
- **v0.7.0（星露谷：自动下矿挖矿打怪）**：
  - `AutoFarmer` 改为 `partial`，新增 `Core/Mining.cs` 与开关 `sdAutoMine`（`ControlState` / `server.py` `DEFAULT_CONTROL` 与 `/api/control` 白名单 / `ApiClient.ControlInfo` / `HudForm`「自动下矿」芯片，星露谷页自动开关变成 4 行 7 个芯片、窗口高 426）：白天农活/主线干完后自动去山区矿井——下矿前在星之果实餐吧用商店逻辑买 10 份「沙拉」（已有 ≥10 份就不买，留 400 金；`ShipLoot` 在自动下矿时保留沙拉不再当零食卖掉），解锁冒险家公会（有任务 16 或 `guildMember`）时去公会商店买能买得起的更好用剑（只买剑、伤害均值比当前 +1 以上、留 900 金）；首次进矿自动翻完玛隆剧情拿「生锈的剑」+ 任务 16；从已解锁的最深电梯层（`MineShaft.lowestLevelReached`，≥5 时向下取整到 5 的倍数乘电梯）或第 1 层开始逐层往下：7 格内先打怪（追到相邻/同格朝怪 `ToolUse.Begin` 挥剑，10 刀不掉血就放过；血 ≤52 或体力 ≤35 吃沙拉；击杀日志「🗡️ 打跑了一只…」）、只挖非普通石头的**高价值矿点**（铜/铁/金/宝石/晶球/煤炭等，每层最多 14 块），掉血 ≤55 / 体力 ≤35 先吃东西；找到本层 `Buildings` 层 `mine` 图集梯子（tile 173）就走过去朝它按一次交互键下楼（`Game1.tryToCheckAt` → 原版 `MineShaft.checkAction` → `Game1.enterMine(下一层)`；修复了首版淡入淡出期间反复连按导致重复传送多刷一层、以及 `WaitEnterMineFloor` 在楼层内容异步生成前就返回误判「没梯子也没石头」的问题），没有梯子就优先砸高价值矿点、再砸普通石头直到梯子出现；当前武器越好深度上限越深（伤害均值 <5→15 层、<7→25、<10→45、<14→70、≥14→100 层）；
  - 收工：17:00（`ShouldLeaveMine`）/ 血 ≤26 / 体力 ≤10 / 背包满 / 今日挖够 110 块时触发，在 5 的倍数层坐电梯回矿洞入口（`Game1.warpFarmer("Mine", 17, 4, true)`），收工下楼时不再追 5 格外的怪、专心找梯子；23:30 还困在矿里会直接走矿洞入口赶回家避免 2 点晕倒掉钱；出矿走回农场后 `ShipLoot` 卖矿石宝石，再 `GoHomeAndSleep` 回家睡觉；下矿日不再去钓鱼（`_didMineToday`）；
  - 实机验证（冬季 4–7 日，游戏原生存档、未注入/未改金币作物）：冬季 4 首版自动完成买沙拉/首进矿剧情拿剑/1→3 层挖矿打怪（发现梯子重复传送 bug）；修复后冬季 5 一天连下 1→10 层（破 78 块矿、打跑 15 只史莱姆/臭虫、挖到铜矿 40+ / 煤炭 / 晶球等，途中完成「探索矿场」任务 14 并开启新任务「开始铸造」「矿场深处」）；冬季 6 从已解锁的第 10 层电梯进入并下到第 11 层；`state_stardew.json` 的 `stats` 新增 `todayMinedRocks`/`todayMinedMonsters`/`mineDeepest`，今日小结追加「挖矿 N 块/打怪 M 只（下到第 X 层）」，HUD 芯片、`/api/control` 与聊天提示摘要同步支持 `sdAutoMine`。
- **v0.6.1（悬浮控制条：星露谷 & 杀戮尖塔 2 两套悬浮 UI 按钮）**：
  - 新增 `desktop_pet/HudForm.cs`「大肥鱼控制台」悬浮面板：无边框圆角自绘、始终置顶且 `WS_EX_NOACTIVATE`（点击按钮不抢走游戏焦点）、可拖动空白处移动、`—` 收起成 304×38 小胶囊（点胶囊展开）、`✕` 隐藏；位置/收起/显示偏好/页签保存到 `data/hud_window.json`；桌宠启动时若 `visible` 不为 false 自动显示；桌宠右键菜单与托盘菜单新增「🪟 显示 / 隐藏悬浮控制条」（桌宠藏进托盘时也能从托盘开关，控制条本身独立轮询、不依赖桌宠窗口显示）；
  - 面板顶部 `星露谷` / `尖塔 2` 两个模式页签（各带运行状态小圆点，自动跟随后台判定的当前游戏），每个模式一套按钮：实况状态框（星露谷：模式/任务进度/日期时间 + 体力/金币/想法；尖塔 2：模式/幕数/层数 + HP/金币/想法）、`⏸ 暂停种田 / ▶ 继续种田`（尖塔 2 为暂停/继续爬塔，改 `/api/control {"enabled":...}`）、`⏹ 结束游戏`（星露谷，3.5 秒内二次确认 → `/api/quit`；确认前按钮变「确认结束？」）、`🔄 重开一局`（尖塔 2，二次确认 → `/api/restart`）、`🚀 启动游戏`（未运行时 `/api/launch`，运行中显示「运行中」并禁用）；
  - 其他调整区：**速度**四档（悠闲/正常/快速/极速）两模式共用；星露谷页有 6 个自动开关芯片（买种子 `sdAutoBuy`、照顾动物 `sdAutoAnimals`、采集砍树 `sdAutoForage`、清理开垦 `sdAutoClear`、自动钓鱼 `sdAutoFish`、自动酿酒 `sdAutoWine`，带「开/关」小胶囊）与「最多耕地」步进（8–120 格，步长 8 → `sdMaxTiles`）；尖塔 2 页有 6 个角色芯片（随机/铁甲战士/静默猎手/故障机器人/储君/亡灵契约师 → `character`）与「进阶等级」步进（0–20 → `ascension`）；操作后本地即时更新 UI 并向 `/api/control` 发送补丁，底部提示成功/失败；`ApiClient.Snapshot` 新增 `Control`（完整解析 `controlFile`）、`HasService`、`FreshStardew`、`FreshSts2`（解析 `service.games.*.fresh`）以及 `SetControlAsync` / `RestartRunAsync`；
  - 验证：实机启动桌宠后面板显示正常（截图检查星露谷/尖塔 2 两个页签排版、收起胶囊与提示文案）；用窗口消息模拟点击逐项验证并全部写回 `control.json` 后还原——自动钓鱼 开→关→开、速度 悠闲→快速、最多耕地 48→40→48、暂停 `enabled` false→true→false、角色 静默猎手→故障机器人、进阶 10→9→10；页签切换后窗口尺寸 392×402（星露谷）/392×390（尖塔 2）正确切换；`—` 收起 304×38、点胶囊恢复；`WS_EX_NOACTIVATE` 样式生效（`exstyle=0x8010088`），用户实际拖动与点 `✕` 隐藏均正确写入 `hud_window.json`；说明：杀戮尖塔 2 暂不支持自动退出游戏，所以它的危险按钮是「重开一局」。
- **v0.6.0（星露谷：真正割掉满地的野草 `Grass` + 修复背包卡满后不钓鱼/不买种子）**：
  - **为什么之前「还是没除草」**：农场里那 2600 多格铺满全图的金黄色草丛**不是** `objects` 里的杂草对象 `Weeds`（那些早已清完，`debris.weeds` 一直是 0），而是 `terrainFeatures` 里的**野草 `Grass`**（存档实测 2607 格，其中 2585 格 `numberOfWeeds=4` 簇；秋季变金黄、冬季变青绿，普通镰刀每挥一次只 -1 簇、减到 0 才消失）。`ClearDebris` 之前只认对象杂物，所以对满地野草视而不见；自动运行 50 多天后野草自然蔓延成了整片草海；
  - 修复：`ClearDebris` 现在同时扫描 `farm.terrainFeatures` 的 `Grass`：有镰刀时把野草也纳入清理目标（按离玩家/农舍距离 + 菜地附近优先排序，跳过传送点旁），选中后连续挥镰直到该格地形被移除（每次挥镰顺带削周围一片的簇数）；对象杂草 ≥ 30 棵或野草 ≥ 30 丛时进入**优先割草**模式（对象杂物里先跳过树枝/石头，镰刀不耗体力），收工时间放宽到 **20:00**、每日上限 **300 处**；草清薄后自动恢复原来的收工时间，再一起清树枝/石头；状态气泡显示「正在清理野草（今日已清 N 处，剩余杂草 W 棵、野草 G 丛）」，日志记「清理了 N 处杂物（杂草…、野草 X 丛、树枝…、石头…；…农场还剩杂草…棵、野草…丛）」；`SnapshotBuilder` 的 `farm.debris` 新增 `grass` 计数；割野草不产地面掉落物时不再空跑 `CollectNearbyDrops`；
  - 顺手修复**背包只剩 1 格空位时的死循环**（截图里她拿着鱼竿站在农场发呆、连续多天没钓鱼也没买种子）：`ShipLoot` 在 `lowBag`（空位 ≤ 1）时以前只允许顺带卖掉树种子，其他种子（混合花卉种子、长满苔藓的种子等）永远跳过，加上干草/衣服/谜之盒卖不掉，12 格背包卡死在 1 个空位 → `GoFishingUntilWrapUp` 进入煤矿森林后因「空位 ≤ 1」立刻回场，`ShipLoot` 又清不出东西，于是一直「等待傍晚回家」；现在 `lowBag` 时**所有能卖的种子都一起卖掉腾位置**，每天收获后若空位 ≤ 1 先 `ShipLoot` 再去皮埃尔买种子，钓鱼改为**只要有 1 格空位就能下竿**（钓满后再回场出货，回场继续钓的条件也改为空位 > 0）；
  - 实测（冬季 2 日读档，最终版本）：06:10 直接开始清理野草，104 秒内清掉 80 处目标、农场的 `debris.grass` 从 2252 降到 2049 丛（≈2 丛/秒，镰刀扫到周围一片；体力保持 270 不耗）；状态文字里的剩余野草数与快照实际一致；读档后先出货了纤维×7 + 长满苔藓的种子×1（2 种 8 件 107 金）腾出空位；无 SMAPI 报错。
- **v0.5.9（星露谷：优先除草 + 大幅提高清理量，不再让农场被杂草盖着）**：
  - 修复**农场被 600+ 棵杂草盖住、鱼鱼却每天只割掉 15 棵草**的问题：`ClearDebris` 之前每天最多清 40 处杂物且不分类别，40 处里大多是树枝/石头，杂草一天只少 15 棵（要 40 多天清完）；现在先统计整张农场的剩余杂草，**剩余杂草 ≥ 30 棵时进入「优先除草」模式**——只挑最近的杂草用镰刀割（镰刀不消耗体力，且一次挥镰会顺带割掉周围一片，实测约 2–3 棵/次），可选零活的收工时间从 15:00 放宽到 19:00，每日上限提高到 260 处；只剩零星杂草后再把树枝/石头一起清，杂草清薄后自动恢复原来的 15:00 收工去钓鱼节奏；状态气泡显示「正在清理杂草（今日已清 N 处，还剩杂草 M 棵）」并配了除草台词，清理日志附带清理后农场剩余杂草数；
  - 顺手修复：`GoFishingUntilWrapUp` 开头先判断 `ShouldWrapUp()`，过了收工时间就直接返回，避免除草忙到 19:00 后还打印「去煤矿森林钓鱼」日志、闪一下钓鱼状态再回家睡觉；
  - 实测：夏季 4 日读档后在 08:50–19:10 连续除草，日志「清理了 136 处杂物（杂草 136、树枝 0、石头 0；木头 +0、石头 +0，农场还剩杂草 339 棵）」——镰刀顺手割掉成片杂草，农场杂草实际从 640 棵降到 339 棵（约 300 棵），体力保持 152 不掉；19:10 回场出货 189 件（232 金）并回家睡觉存档（20:30），全程无 SMAPI 报错；次日（夏季 5 日）正常收获 46 个小麦后继续除草，任务 63 时农场杂草已从 343 降到 181 棵；之后又补了一处小修：每清完一处按农场实际剩余杂草数刷新（原先按挥镰次数减 1，会比实际偏多），夏季 5 日复测任务 30 时状态显示「还剩杂草 262 棵」与农场实际 262 棵一致。
- **v0.5.8（修复聊天气泡显示不完大肥鱼的话）**：
  - 修复**气泡文字被截断**：`DrawBubble` 原先硬编码 `WrapText(..., 4)` 最多显示 4 行，第 5 行起直接被截成「…」（像 80 字的聊天回复只能看到「主人想轻松点就星露…」）；`Speak` 也把台词截到 130 字。现在去掉 4 行上限，按气泡可用高度完整换行显示——气泡区预留高度 `TopPad` 300→480，文字最大宽度 250→280，最多约 24 行 / 500 字（只有超过可用高度或 500 字的极端文本才在末尾省略），并保留 `\n` 原始分段（编号列表/分点回复能正常换行）；
  - 长回复停留更久：`Speak` 的显示时间按字数自动延长（`字数 × 140ms + 1.5s`，上限 90 秒；80 字聊天回复保持 15 秒），并提高了 Computer Use 状态、重大事件提示、聊天报错文本的上限（110/74/60 → 300/200/180 字）；
  - 气泡跟随缩放保持原尺寸；桌宠贴在屏幕左右边缘（窗口部分在屏幕外）时，气泡会自动平移到屏幕可见范围内（边框/阴影留 2px 边距），尾巴仍尽量指向桌宠中心；`OpenChatBox` 改为相对舞台顶部定位，聊天输入框仍出现在头顶上方约 240px；`pet_window.json` 新增 `topPad` 字段并兼容旧文件位置（旧文件缺 `topPad` 时按旧版 300px 还原舞台位置，升级后桌宠不会跳位）；
  - 验证：反射测试台全部通过——80 字聊天回复 `_speech` 完整保留、在 280px 宽度下完整换 5 行无省略号且气泡顶部不裁切；140 字长文本换 9 行完整显示、停留时间自动延长到 21.1 秒；带换行的编号列表保留分段；表情包配图 + 62 字文本完整显示；608 字极端输入按 500 字截断并完整排版不越界；贴右边缘时气泡像素落在屏幕内（screen x 1619–1919 / 0–1920）；旧版/新版 `pet_window.json` 位置迁移与恢复均通过；实机 50% 缩放下气泡显示正常。
- **v0.5.7（桌宠缩放大小 + 隐藏到托盘）**：
  - 新增 **📏 桌宠大小** 菜单（右键桌宠与托盘图标里都有）：预设 50% 迷你 / 65% 小巧 / 80% 偏小 / 100% 标准 / 125% 大 / 150% 超大 / 200% 巨大，以及 ➕ 放大一点 / ➖ 缩小一点（±10%）、↩ 恢复默认大小（100%），顶部显示当前百分比、当前预设带勾；范围 40%–200%；
  - 实现方式：`PetForm` 把固定舞台尺寸改为 `StageW/StageH/WinW/WinH/StageX/StageY` 计算属性（随 `_petScale` 变化），`Render` 按 `_petScale` 重采样动画帧并重新分配画布，气泡/文字/提示保持原尺寸、气泡尖角跟随缩放后的头顶；舞台尺寸联动行走、拖拽、甩抛/弹弓、抓取积分、显示位置、四角判断与对话窗定位；切换缩放时以脚底中心为锚点不跳位，并写入 `pet_window.json` 的 `scale`，下次启动自动恢复；
  - 新增 **🙈 隐藏桌宠**（右键菜单 / 全局热键 **Ctrl+Alt+H**）与**系统托盘图标**（`avatar.png` 生成的头像图标）：隐藏时关闭菜单与聊天框、停止渲染计时器、隐藏期间不排队旧事件（后台轮询继续），再按 Ctrl+Alt+H、双击托盘图标或托盘菜单「👁 显示桌宠」恢复（显示时挥手 + 气泡「鱼鱼回来啦～」并重新声明置顶）；托盘菜单还可改大小与退出；首次隐藏弹托盘气泡提示如何找回；热键注册失败时自动省略快捷键提示并记日志；
  - 验证：用反射测试台加载编译后的 `DafeiyuPet.dll`（临时数据目录）自动检查全部通过——初始 100%（508×576）、50%（窗口 360×441、画布重建）、65%/75% 步进、锚点保持、150%（舞台 714×405 / 窗口 746×711）、200%（984×846）、上下限 clamp（40% / 200%）、恢复默认、隐藏/显示状态与计时器、隐藏时改大小保持隐藏并写 `scale`、重新构造实例读取 `scale=1.25` 恢复 627×644；渲染输出 50%–200% 画面清晰、气泡随头顶缩放；实机运行日志确认 `hotkey registered: Ctrl+Alt+H`、右键菜单与托盘可正常隐藏/显示（`pet hidden` / `pet shown`）。
- **v0.5.6（修复不清杂草 + 过夜遇到事件卡住）**：
  - 修复**不清除草**：`ClearDebris` 之前只扫描农舍曼哈顿距离 20 格内的杂物，而 673 棵杂草、303 块石头、191 根树枝几乎都在农场外围，所以每天只清掉农舍旁新刷的 2 块石头；现已取消 20 格限制，扫描整张农场并按「菜地附近优先、离玩家/农舍近优先」排序，每天最多清 40 处（杂草用镰刀、树枝用斧头、石头用镐，掉落物照常捡起），清理日志分别统计「杂草 / 树枝 / 石头」数量；
  - 实机验证：夏季 3 日一次清理了 40 处（杂草 15、树枝 11、石头 14），掉落了 15 木材、15 石头、25 纤维、4 煤炭、1 晶球等；
  - 修复**过夜遇到事件/对话时卡在「睡觉中」**：`Tick` 的过夜分支之前只处理出货结算和升级菜单就 `return`，不会推进过夜期间的剧情/对话；现在过夜分支检测到 `eventUp / dialogueUp / DialogueBox` 时同样调用 `AdvanceBlockingDialogue()` 自动翻页并处理问答（`DialogueBox` 判定不再要求 `eventUp`），无对话但事件仍在等待时定时按确认键，并记录 `[event] 过夜时遇到剧情/对话` 日志；另外对过夜期间除 `ShippingMenu / LevelUpMenu / SaveGameMenu` 外的未知阻塞菜单，超过约 10 秒会记警告并尝试 `Game1.exitActiveMenu()` 兜底。
- **v0.5.5（自动酿酒 / 小桶加工）**：
  - 新增 **自动酿酒**：`AutoFarmer` 新增 `ProcessKegsInLocation`，起床先照看农舍里的小桶、农活与清理之后照看农场户外的小桶；空桶按预计收益从高到低挑背包里的水果（酿酒 3× 基础价）或蔬菜（果汁 2.25× 基础价），通过小桶自己的 `performObjectDropInAction(probe:true/false)` 真实补料；`readyForHarvest` 的桶用原版 `checkForAction(p)` 收取成品并随手补下一桶；背包满时在农场会先 `ShipLoot` 腾位再回来收；
  - `ShipLoot` 保护大件机器（`bigCraftable` 不进箱）并把工匠产品（`artisanGoodsCategory`，酒/果汁等）排除在「留 3 个当零食」规则之外，保证收来的酒全部卖掉；日志记收取/补料汇总与每桶产出名称与所需分钟数，今日小结加「收酒 N 瓶」；
  - 新增开关 `sdAutoWine`（`ControlState` / `server.py` `DEFAULT_CONTROL` / `/api/control`，默认开）；目前支持放在农场户外与农舍里的小桶（不自动造/买/放置小桶，不做木桶陈酿，仅加工水果与蔬菜）；
  - 实测（用临时测试标记往备份存档放了 3 个小桶：1 个装好成品果酒、2 个空桶，并加少量杨桃/蓝莓/草莓）：空桶成功放入杨桃并产出「杨桃果酒」（需 10000 分钟）；背包满时自动去出货箱卖掉 6 种 11 件（1319 金）腾位 → 回来收取「果酒」（400 金）→ 随后的出货把果酒 400 金卖掉且未当零食留下；测试存档已还原，正式存档没有测试小桶/物品。
- **v0.5.4（侧面鲸鱼尾视角修正）**：
  - 左右侧面视角的鲸鱼尾改成**从腰后自然垂下在身后**的侧面形态：在 `fish_tail.png` 的右/左方向帧里重画为一条从腰后根部下垂、沿背后略向后弯、垂到裙摆下方并在底部展开成两瓣浅水青尾鳍（带 V 形缺口）的鲸鱼尾；`FishTailRenderer` 偏移改为朝右 `(-8,14)`、朝左 `(0,14)`（朝右时尾巴位于身后左侧，朝左时镜像垂在身后右侧），不再横着伸在身侧像小手臂；
  - 正面（右后方探出）和背面（`HAIR_UP` 居中垂下双瓣尾鳍）保持不变；`scripts/make_fish_sprites.py` 的预览与 `docs/farmer_look_preview.png` 同步更新。
- **v0.5.3（自动钓鱼 + 背面鲸尾视角修正）**：
  - 新增 **自动钓鱼**：农活和出货之后、收工时间之前（体力 > 15）自动去**煤矿森林（Forest）**的池塘/河边钓鱼赚钱；没有鱼竿先拿一根竹鱼竿；`FindCastOptions` 扫描岸边可站人格与 2~4 格内合法可钓水格，用原版抛竿公式算出蓄力值并优先选 `distanceToLand` 最深的水格（近处 2 格不蓄力，远处设置 `castingPower` 抛远），等咬钩立即提竿；新增 `Core/FishingAssistant.cs`（Harmony postfix 挂在 `BobberBar.update` 上，把浮标条锁在鱼身位置并关掉宝箱，走原版收杆流程），收鱼时通过 `VirtualInput.UseTool` 模拟工具键把鱼收进背包，卖不了钱的垃圾（破 CD / 湿报纸 / 垃圾 / 破眼镜 / 浮木等）收完直接丢掉不占格子；背包只剩 ≤1 格空位时自动回农场出货再回森林继续钓；
  - 先在农场池塘实测通过（连钓 11 条、自动收杆/出货/睡觉存档），随后发现标准农场的小池塘只出垃圾与 Joja 可乐，于是改为去煤矿森林：实测寻路到森林、自动选最深水落点（水深 3 格，蓄力 0.83/0.63，鱼钩实际落水格与目标格一致）、一天钓起 11 条小嘴鲈鱼/绿藻/河凝胶/Joja 可乐、背包快满时自动回农场出货 173 金再返场继续，当天共出货 378 金、自动睡觉存档到次日（钱包 1167 金）；日志与今日小结会记「钓鱼 N 条」，`control.json` / `/api/control` 新增 `sdAutoFish`（默认开）；
  - 背包 12 格塞满时自动腾位置：`ShipLoot` 在只剩 ≤1 格空位时连可吃食物、可卖材料和树种子也卖掉，钓鱼前背包空位 ≤2 时自动回出货箱清包，森林钓鱼中途空位 ≤1 时回农场出货再返回，避免买不了种子、放不下鱼竿/鱼获；
  - 外观：**背面视角的鲸鱼尾**改成真正的背面形态——在 `HAIR_UP` 背面层里画一条从腰后白蝴蝶结下方居中垂下、到裙摆处向两侧展开成两瓣尾鳍（中间 V 形缺口、鳍尖浅水青）的鲸鱼尾；`FishTailRenderer` 在 facing=0（朝上/背面）时跳过原来从身侧伸出的尾巴（左右侧面视角后在 v0.5.4 进一步改成垂在身后的侧面鲸尾）；预览图 `docs/farmer_look_preview.png` 同步更新。
- **v0.5.2（白皮肤 / 冷白瓷肌）**：
  - 农夫外观升到 v5：`FishLookAssets` 新增 `Characters/Farmer/skinColors` 贴图补丁，把第 1 号肤色行换成自绘冷白瓷肌 `assets/fish_skin.png`（3×1：暗部 `#A67088` / 中间色 `#F2CBCC` / 高光 `#FFECE6`），配合 `changeSkinColor(1)` 让鱼鱼变成白皮肤，且因为只有鱼鱼使用 1 号肤色，不会影响 NPC / 其他角色；
  - `scripts/make_fish_sprites.py` 会生成 `fish_skin.png` 并在预览合成时把原版肤色替换成冷白瓷肌；外观版本 `FishLookVersion` 升到 5，旧存档读档后自动换成白皮肤。
- **v0.5.1（大肥鱼女仆鲸鱼娘农夫外观 v4：鲸尾 + 兽耳 + 蓝渐变长发）**：
  - 先去 Nexus Mods / 社区查了现成人物 Mod：没有「蓝毛大肥鱼女仆 + 鲸鱼尾」的农夫 Mod（只有替换 NPC 科罗布斯的 `DeepSeek-korbus`（mods/54467）以及零散的 Maid Outfit、Mermaid Farmer、兽耳尾巴配饰等，画风与角色特征都不匹配），于是继续用本 Mod 的自绘贴图方案自己捏；
  - 重画全部农夫外观素材（`scripts/make_fish_sprites.py`）：**蓝渐变长卷发**（深海蓝→亮蓝→发梢水青）、**白色荷叶边女仆发带**、**鲸鱼鳍耳**、呆毛、腮红；**深蓝女仆裙 + 白围裙 + 白色荷叶边裙摆 + 腰后白蝴蝶结**（裙摆/围裙画在发型层并自动盖住原版 1 格露腰缝），白泡泡袖通过 `SHIRT_UP` 左列采样控制；
  - 修复 v3 的贴图方向 bug：原版 `FarmerRenderer` 取发型顺序是 `down(0..31) → right(32..63) → up(64..95)`，此前素材按 `up/side/down` 存放导致正面变成后脑勺、背面有洞；现按原版顺序存放并修正预览脚本偏移（预览与游戏内一致）；
  - 新增 **鲸鱼尾**：`FishTailRenderer.cs` 用 Harmony 前缀挂在 `FarmerRenderer.draw` 主重载，在 Base 层之前把 `assets/fish_tail.png`（四方向 24×20 帧）画在农夫身后；只对换装后的农夫生效，修正了 SpriteBatch `origin` 语义导致尾巴偏移一格的问题；
  - 实测：春季 20 日读档后农夫外观自动升级为 v4，游戏截图中正面/背面/侧面都能看到蓝发女仆发带 + 鳍耳 + 白围裙/裙摆 + 身后摆动的鲸鱼尾；同时驯服了玛妮送猫事件（事件 1590166）：新增 `AutoFarmer.AdvanceBlockingDialogue` 自动翻页并处理 1.6 `DialogueBox` 事件对话，成功自动收养猫咪并继续农活。
- **v0.5.0（Computer Use 电脑操作，参考 Freefall）**：
  - 新增 `fish_tank/computer_use.py`：Freefall 式 Computer Use 循环——屏幕截图（1280 宽 JPEG）交给当前配置的多模态模型（已验证 `deepseek-v4.1-flash` 支持图片输入），模型只输出命令行指令（`click / double / rightclick / move / drag / scroll / type / press / wait / open / say / done`），逐条经安全闸门后由 Win32 执行器执行，再自动截图进入下一轮；
  - 命令解析（含中文别名）、截图坐标→真实屏幕坐标换算、打开应用后自动切前台（`AttachThreadInput` + Alt 轻敲）、剪贴板中文输入、即时指令（无需模型：点击/输入/按键/滚动/打开/截屏）；
  - 安全：风险关键词操作暂停并等待主人「确认 / 取消」；`/api/computer/stop`、对话「停止电脑操作」、右键桌宠「🛑 停止电脑操作」、1 秒内连按两次 Esc 叫停；`dry_run` 演练模式；每步耗时写入 `data/cu_log.jsonl`；
  - 对话入口：`电脑：<任务>` / `用电脑…` / `在电脑上…` / `打开浏览器…` / `百度一下…` / `看看屏幕上有什么` / `截屏` / 即时指令 / `停止电脑操作` / `确认` / `取消`；API：`/api/computer/{status,task,stop,confirm,instant,screen.jpg}`；
  - 桌宠：`/api/state` 新增 `computer` 字段，气泡实时显示电脑操作进度（`电脑操作 · 第 N/M 步`）与完成后总结，右键菜单新增「🛑 停止电脑操作」；
  - 实测：`电脑：在记事本里输入「你好，我是大肥鱼」并按 Ctrl+S 保存` 3 步完成（模型看截图点击输入框→剪贴板输入中文→Ctrl+S→复查保存），`data/cu/test_note.txt` 内容正确；`dry_run` 演练、`截屏`、对话停止、即时应答均验证。
- **v0.4.2（大肥鱼农夫外观 + 后台运行 + 种田经济修复）**：
  - 农夫外观 v3：新增 `Dafeiyu.Stardew/FishLookAssets.cs` 用 SMAPI `AssetRequested` 图片补丁 + 自绘素材 `assets/fish_hair.png` / `assets/fish_shirt.png`（`scripts/make_fish_sprites.py` 生成并做叠图预览），把农夫换成大肥鱼的蓝发女仆造型（长卷蓝发 + 白色女仆发带 + 鳍耳 + 水手女仆上衣 + 深蓝长裙）；`ApplyFishLookIfNeeded` 版本升到 v3（发色白色=贴图原色显示、清掉帽子）；
  - 修复星露谷窗口失焦/被遮挡/minimized 时整局冻结（看起来在发呆）：`ModEntry.EnsureBackgroundRunning` 关闭 `pauseWhenOutOfFocus` 并通过反射挂空 `inputSimulator` 让虚拟按键在后台也生效；
  - 修复种田经济死锁：`ShipLoot` 保留食物按个数而不是整堆（28 个防风草不再永远卖不掉；钱包 <100 时全卖），`MaybeBuySeeds` 穷时全款再投资买种子（≥200 金才留 30 金），`ForageAndTrees` 砍树范围扩到农舍 60 格内，收工前空闲时也会继续砍树/采集而不是站着发呆；
  - `ModEntry` 增加 `data/dump_farmer_textures.flag` 调试开关，可把原版农夫贴图导出到 `data/texdump/` 方便研究贴图布局。
- **v0.4.1（dsh-pet 交互全量移植 + 对话开游戏）**：
  - 桌宠交互搬到 dsh-pet 同款：右/左键菜单完整化（投喂 / 摸摸 / 吃白饭 / 暂停继续 / 结束游戏 / 开始游戏 / 聊天 / 碎碎念 / 配图 / 睡觉 / 动作 / 显示位置 / 回到初始位置 / 退出）；27 张表情包配图与缩略图；点击音效（click-duck.wav）+ 5 种点击回应 + Q 弹挤压；拖拽弹簧跟手 + 甩抛/弹弓物理 + 重力反弹 + 落地挤压 + 飞行倾斜 + 撞击眩晕动画 + 抓取积分粒子；睡觉三段/拒绝台词/梦话；每 5 分钟碎碎念；自主随机动画链（待机/转向/漫步/80 个随机动作）；悬浮名字提示；吃白饭演出；
  - 动画素材改为从 dsh-pet 全量抽取 109 套动画为雪碧图（`scripts/extract_pet_frames.py`），`AnimationLibrary` 改为雪碧图按需加载；
  - **对话控制游戏**：`POST /api/chat` 规则识别「打开星露谷 / 打开杀戮尖塔 2 / 打开游戏 / 暂停 / 继续 / 结束游戏」并执行（不配 API Key 也生效；配 Key 时 LLM 用自然语气回应且不暴露是规则指令）；新增 `POST /api/launch` 与右键「🎮 开始游戏」子菜单、`scripts/play_sts2.ps1`；
  - 新增 `POST /api/whisper`（碎碎念 / 说梦话 / 配图说一句）与聊天回复表情包选择（`[配图:名称]` 由模型挑选，返回 `image`）；
  - 修复 `play_stardew.ps1` 等中文 PowerShell 脚本在 PowerShell 5.1 下因无 BOM 乱码无法启动游戏的问题。
- **v0.4.0（桌宠模式）**：
  - 舍弃旧的「鱼缸网页面板」（`fish_tank/static/` 已移除，`server.py` 只保留 `/api/*` 本地接口）；
  - 新增 `desktop_pet/` 透明置顶桌宠：逐像素 alpha 分层窗口、始终置顶、不抢焦点、可拖拽、左键摸摸、右键菜单（投喂 / 摸摸 / 暂停继续 / 结束游戏 / 聊天 / 复位 / 退出）、聊天输入小窗、实时气泡（想法 + 体力/金币/时间或爬塔状态）、12 套动画状态机（含入睡/醒来三段、投喂、开心、害羞、咯咯笑、挥手、女仆舞、思考、打游戏）；
  - 新增 `scripts/extract_pet_frames.py`（webm 解码裁剪 → PNG 帧 + frames.json）、`scripts/start_pet.ps1` + `start_pet.bat`、`scripts/set_llm_key.ps1`；
  - 修复星露谷**卡在存档结算界面**：过夜时自动点掉出货结算 `ShippingMenu` 的「确定」、处理 `LevelUpMenu`（含选择职业，种地优先农夫 Tiller），等 `SaveGameMenu` 自动存档后进入新的一天；
  - 星露谷「结束游戏」：回家睡觉存档 → 醒来后退出游戏；农夫外观升级为 v2（蓝发 100 号 + 水手服 + 长裙）。
- **v0.3.0（星露谷种田更新）**：新增 `Dafeiyu.Stardew`（SMAPI 4.5.2）自动种田 Mod：自动读档、开垦、买种子、播种、浇水、收获、砍树采集、清杂物、摸动物、出货、睡觉；面板支持双游戏切换、星露谷实况卡片与控制台、暂停/结束游戏按钮，聊天实况支持星露谷；首次读档会把农夫换成大肥鱼同款造型。
- **RPG 代肝模式已移除**：移除了 `rpg_pilot/`、`/api/rpg/*` 接口与相关前端/数据；保留 `scripts/karryns_prison_analyze.py` 与 `docs/karryns_prison/` 作为独立的只读游戏文件分析示例。
- **v0.2.0（含实时对话更新）**：新增「和女仆实时聊天」：可配置 OpenCode Go 订阅（默认 `https://opencode.ai/inference/go/openai/v1` + `deepseek-v4.1-flash`，自动附带 `x-opencode-session`）/ DeepSeek 官方 / OpenAI / 自定义 OpenAI 兼容 API Key，每次回复自动附带实时战况；大肥鱼形象更新为 dsh-pet 的蓝毛小女仆动画状态机。
- **v0.1.0**：首个可运行版本：游戏内自动爬塔 Mod + 本地养成鱼缸面板；支持自动开局/续玩、战斗启发式、选牌/奖励/地图/休息处/事件/商店/宝箱处理，兼容 HextechRunes 符文选择。
