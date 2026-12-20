尖塔全自动爬塔 · Spire AutoPlay v1.0.0
《杀戮尖塔 2》（Slay the Spire 2）独立自动爬塔 Mod

【安装】
把 SpireAutoPlay 文件夹（含 SpireAutoPlay.dll 与 SpireAutoPlay.json）放进游戏目录：
  ...\Steam\steamapps\common\Slay the Spire 2\mods\
启动游戏，在主菜单的模组列表确认 SpireAutoPlay 已启用即可。
也可以在 Steam 创意工坊直接订阅。

【使用】
进游戏后自动爬塔默认开启：自动从主菜单开局或继续存档、选角色、走图、战斗出牌、喝药水、选牌奖励、休息处、事件、商店、宝箱、卡牌选择，一局结束自动下一局。
按 F8 可随时暂停 / 继续自动爬塔，把手动操作拿回来。

【特性】
· 纯本地启发式决策，不需要联网、不需要 API Key、不需要任何外部程序
· 正常消耗能量、正常摸牌与结算，不修改卡牌数值、不加 Buff、不免费出牌
· 无前置 Mod、无依赖
· 适配游戏版本 v0.111.1 正式分支（其他版本或测试分支可能因游戏更新失效）
· 仅供单人模式娱乐使用，多人联机不建议开启

【数据目录】
运行状态与日志默认保存在 %LOCALAPPDATA%\SpireAutoPlay\：
  state.json     实时状态
  autoplay.log   运行日志
可用环境变量 SPIRE_AUTOPLAY_DATA_DIR 指定其他目录。
可选在数据目录放置 control.json 调整行为：
  { "enabled": true, "speed": "normal", "character": "random", "ascension": 0 }
  speed：relaxed / normal / fast / turbo；character 默认 random；ascension：0–20。
