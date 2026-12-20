using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Crops;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

internal sealed class DayStats
{
    public int Harvested;
    public int HarvestValue;
    public int FishCaught;
    public int WineCollected;
    public int WineValue;
    public int Watered;
    public int Planted;
    public int Tilled;
    public int Foraged;
    public int Cleared;
    public int Wood;
    public int Stone;
    public int ShippedCount;
    public int ShippedValue;
    public int SeedsBought;
    public int AnimalsPetted;
    public int TreesChopped;
    public int MinedRocks;
    public int MinedMonsters;
    public int MineDeepest;
}

/// <summary>
/// 星露谷「鱼脑」：按天循环的小农夫。
/// 早上起床 → 收获 → 补种子（去杂货店买）→ 浇水 → 开垦播种 → 摸动物 → 采集/砍树/清杂物 → 出货 → 回屋睡觉 → 第二天。
/// 所有动作都走游戏本身的输入/工具/收获/出货/商店逻辑（不直接改作物、金币等数据）。
/// </summary>
internal sealed partial class AutoFarmer
{
    private readonly ModEntry _mod;
    private readonly PetEngine _pet;
    private readonly EventLog _log;
    private ControlState _control = new();
    private bool _hotkeyPaused;
    private bool _controlConnected;

    public bool IsEnabled => _control.Enabled && !_hotkeyPaused;
    public bool HotkeyPaused => _hotkeyPaused;
    public bool ControlConnected => _controlConnected;

    // ---- 协程调度（支持嵌套 IEnumerator） ----
    private readonly Stack<IEnumerator> _stack = new();
    private bool _awaitingNewDay;
    private bool _dayDirty;
    private bool _inDayRoutine;
    private long _nextRoutineId;
    private long _routineId;
    private int _tickCounter;

    // ---- 面板快照用的状态 ----
    public string Mode { get; private set; } = "title";
    public string ModeLabel { get; private set; } = "待机";
    public string Thought { get; private set; } = "";
    public string StatusLine { get; private set; } = "";
    public string TaskKind { get; private set; } = "";
    public string TaskLabel { get; private set; } = "";
    public int TaskDone { get; private set; }
    public int TaskTotal { get; private set; }
    public DayStats Day { get; private set; } = new();
    public string LastDaySummary { get; private set; } = "";
    public DateTime? SleepingSince { get; private set; }

    // ---- 内部 ----
    private readonly Walker _walker = new();
    private readonly HashSet<Point> _extraBlocked = new();
    private bool _lastWalkOk;
    private bool _lastPathFound;
    private DayStats _prevDay = new();
    private int _moneyBeforeSleep = -1;
    private int _lastFeedCounter = -1;
    private int _lastPetCounter = -1;
    private int _lastRestartCounter = -1;
    private int _lastQuitCounter = -1;
    private bool _quitRequested;
    private string _quitStage = "";
    private int _quitAtTick;
    private bool _lookPending;
    private int _lookApplyAtTick;
    private bool _autoLoadTried;
    private int _titleTicks;
    private int _titleCooldown;
    private int _dayCounter;
    private readonly HashSet<string> _warnedOnce = new();

    private static readonly string[] WaterThoughts =
    {
        "咕嘟咕嘟～喝饱水快快长！", "这块地还没喝水呢，看我的！", "一壶一壶来，不急不急～", "浇水浇到尾巴都湿啦～"
    };
    private static readonly string[] HarvestThoughts =
    {
        "哇，熟啦熟啦！收进篮子里～", "大丰收！今晚加餐！", "摘下来的时候手感真好～", "这都是本鱼的劳动成果！"
    };
    private static readonly string[] FishingThoughts =
    {
        "浮标快动呀，鱼儿快上钩～", "嘘……别把鱼吓跑啦～", "愿者上钩～看鱼鱼的钓鱼技术！", "钓几条鱼换金币，今晚加餐有着落啦～"
    };
    private static readonly string[] WineThoughts =
    {
        "小桶咕嘟咕嘟……水果变成酒啦～", "收酒、补料，酿酒流水线开工！", "这一桶酿的是什么酒呢？好期待～", "酿酒赚大钱，鱼鱼的小金库又鼓一点～"
    };

    public AutoFarmer(ModEntry mod, PetEngine pet, EventLog log)
    {
        _mod = mod;
        _pet = pet;
        _log = log;
    }

    // =====================================================================
    // 生命周期 / 事件
    // =====================================================================

    public void OnSaveLoaded()
    {
        ResetRoutine();
        StoryResetCache();
        _awaitingNewDay = false;
        _autoLoadTried = false;
        _dayDirty = true;
        _prevDay = new DayStats();
        _moneyBeforeSleep = -1;
        SetMode("idle", "起床", "新的一天，鱼鱼醒来啦～", "刚进入存档，准备开始今天的农活。");
        var p = Game1.player;
        _log.Add("save", $"已进入存档「{p?.farmName}」——{p?.Name} 的农场（{Game1.year} 年 {GameUtil.SeasonLabel(Game1.season)} {Game1.dayOfMonth} 日）。", true);
        // 读档后稍等一小会儿（等游戏把存档里的农夫渲染初始化完）再换装，避免被初始外观覆盖
        _lookPending = true;
        _lookApplyAtTick = _tickCounter + 90;
    }

    public void OnDayStarted()
    {
        ResetRoutine();
        _awaitingNewDay = false;
        _dayDirty = true;
        _inDayRoutine = false;
        SleepingSince = null;

        // 结算昨天：出货进账 + 给鱼鱼长经验
        var p = Game1.player;
        if (_moneyBeforeSleep >= 0 && p != null)
        {
            int earned = p.Money - _moneyBeforeSleep;
            DayStats prev = Day;
            _prevDay = prev;
            string summary = $"收获 {prev.Harvested}、浇水 {prev.Watered}、播种 {prev.Planted}、出货 {prev.ShippedCount} 件（约 {prev.ShippedValue} 金），实际进账 {earned} 金";
            LastDaySummary = summary;
            _pet.OnSleep(p.Money, Math.Max(0, earned));
            _log.Add("morning", $"🌅 第 {_dayCounter + 1} 天开始啦：钱包 {p.Money} 金（今早进账 {earned} 金）。（昨天：{summary}）");
        }
        else
        {
            _log.Add("morning", $"🌅 第 {Game1.year} 年 {GameUtil.SeasonLabel(Game1.season)} {Game1.dayOfMonth} 日开始，钱包 {p?.Money ?? 0} 金。");
        }
        _dayCounter++;
        if (_quitRequested)
        {
            // 收到「结束游戏」后睡的这一觉已经完成存档：稍等片刻就退出
            _dayDirty = false;
            _quitStage = "quit_soon";
            _quitAtTick = _tickCounter + 150;
            SetMode("idle", "准备退出", "存档完成！鱼鱼要关游戏啦，主人明天见～", "已经睡了一觉存好档，马上退出游戏。");
            _log.Add("quit", "🛏️ 睡了一觉存档完成，鱼鱼马上退出游戏～", true);
            return;
        }
        SetMode("idle", "起床", "伸个懒腰，新的一天开始啦！", "刚睡醒，准备出门干活。");
    }

    public void OnReturnedToTitle()
    {
        ResetRoutine();
        _awaitingNewDay = false;
        _autoLoadTried = false;
        _titleTicks = 0;
        _titleCooldown = 0;
        if (_quitRequested && _quitStage == "heading_home")
        {
            _quitStage = "quit_soon";
            _quitAtTick = _tickCounter + 40;
        }
        SetMode("title", "在标题界面", "等主人选好存档……或者我来点「读取存档」！", "等待载入存档。");
    }

    public void OnDayEnding()
    {
        _moneyBeforeSleep = Game1.player?.Money ?? -1;
    }

    public void SetControl(ControlState control, bool hotkeyPaused, bool controlConnected)
    {
        bool wasEnabled = IsEnabled;
        _control = control;
        _hotkeyPaused = hotkeyPaused;
        _controlConnected = controlConnected;
        var p = _pet.Profile;
        // 改名同步
        if (!string.IsNullOrWhiteSpace(control.Name)) _pet.Rename(control.Name);
        // 投喂 / 摸摸（跳过启动时的初始计数）
        if (_lastFeedCounter < 0) _lastFeedCounter = control.Feed;
        else if (control.Feed > _lastFeedCounter)
        {
            _lastFeedCounter = control.Feed;
            _pet.Feed();
        }
        if (_lastPetCounter < 0) _lastPetCounter = control.Pet;
        else if (control.Pet > _lastPetCounter)
        {
            _lastPetCounter = control.Pet;
            _pet.Pet();
        }
        if (_lastRestartCounter < 0) _lastRestartCounter = control.Restart;

        // 面板「结束游戏」：先回家睡觉存档，醒来后退出
        if (_lastQuitCounter < 0) _lastQuitCounter = control.SdQuit;
        else if (control.SdQuit > _lastQuitCounter)
        {
            _lastQuitCounter = control.SdQuit;
            _quitRequested = true;
            _quitStage = "heading_home";
            _dayDirty = false;
            _hotkeyPaused = false;
            _log.Add("control", "收到指令：存档并结束游戏！鱼鱼先回家睡一觉存好档，然后就关游戏～", true);
            ResetRoutine();
            _inDayRoutine = false;
            if (!Context.IsWorldReady)
            {
                _quitStage = "quit_soon";
                _quitAtTick = _tickCounter + 40;
            }
            else
            {
                StartRoutine(QuitRoutine());
            }
        }

        if (wasEnabled != IsEnabled)
        {
            if (!IsEnabled)
            {
                _walker.Stop();
                VirtualInput.Clear();
                ResetRoutine();
                _inDayRoutine = false;
                SetMode("paused", "打盹中", "Zzz……鱼鱼先眯一会儿，主人慢慢来～", "已暂停自动种田，按 F8 或在面板继续。");
                _log.Add("control", "收到指令：暂停自动种田。");
            }
            else
            {
                _dayDirty = true;
                _log.Add("control", "收到指令：继续自动种田！");
                SetMode("idle", "醒来", "唔……睡饱啦！开工开工～", "继续自动种田。");
            }
        }
        FishingAssistant.Enabled = IsEnabled && _control.SdAutoFish;
    }

    public void ToggleHotkey()
    {
        _hotkeyPaused = !_hotkeyPaused;
        if (_hotkeyPaused)
        {
            _walker.Stop();
            VirtualInput.Clear();
            ResetRoutine();
            SetMode("paused", "打盹中", "Zzz……", "F8：鱼鱼暂停了，手动模式交给你。");
            _log.Add("control", "F8：鱼鱼暂停了，手动模式交给你。");
        }
        else
        {
            _dayDirty = true;
            _log.Add("control", "F8：鱼鱼继续自动种田！");
        }
        FishingAssistant.Enabled = IsEnabled && _control.SdAutoFish;
    }

    private void ResetRoutine()
    {
        if (FishingAssistant.AutoControl)
        {
            FishingAssistant.AutoControl = false;
            try { FishingAssistant.Abort(Game1.player); } catch { }
        }
        _stack.Clear();
        _routineId = ++_nextRoutineId;
        _inDayRoutine = false;
        _walker.Stop();
        VirtualInput.Clear();
    }

    private void SetMode(string mode, string label, string? thought = null, string? statusLine = null)
    {
        Mode = mode;
        ModeLabel = label;
        if (thought != null) Thought = thought;
        if (statusLine != null) StatusLine = statusLine;
    }

    private void Log(string kind, string text, bool major = false) => _log.Add(kind, text, major);

    private void WarnOnce(string key, string text)
    {
        if (_warnedOnce.Add(key)) _log.Add("warn", text);
    }

    // =====================================================================
    // 主循环
    // =====================================================================

    public void Tick()
    {
        _tickCounter++;
        // 「结束游戏」倒计时到了就退出（睡完觉存好档之后）
        if (_quitRequested && _quitStage == "quit_soon" && _tickCounter >= _quitAtTick)
        {
            _quitStage = "quitting";
            _log.Add("quit", "鱼鱼关掉星露谷啦，晚安～", true);
            try { Game1.quit = true; } catch { }
            return;
        }
        if (!Context.IsWorldReady)
        {
            if (!_quitRequested) TickTitleAutoLoad();
            return;
        }
        _autoLoadTried = false;
        if (!IsEnabled && !_quitRequested)
        {
            if (_stack.Count > 0) ResetRoutine();
            return;
        }
        var p = Game1.player;
        if (p == null) return;

        if (_lookPending && _tickCounter >= _lookApplyAtTick)
        {
            _lookPending = false;
            ApplyFishLookIfNeeded();
        }

        // 睡觉/过夜期间：保持等待，等 DayStarted 事件唤醒；顺手把夜间结算界面的「确定」点掉
        if (_awaitingNewDay || Game1.newDay || p.passedOut)
        {
            HandleOvernightMenus();
            // 过夜时也可能遇到剧情/对话（随机事件、升级剧情、第一夜过场等）：同样自动翻页/处理对话菜单，
            // 否则会一直停在「睡觉中」卡住不动。
            bool overnightBlocking = Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu is DialogueBox;
            if (overnightBlocking)
            {
                if (_sleepEventTicks == 0)
                    _mod.Monitor.Log($"[event] 过夜时遇到剧情/对话：eventUp={Game1.eventUp} dialogueUp={Game1.dialogueUp} menu={Game1.activeClickableMenu?.GetType().Name ?? "-"} speaker={Game1.currentSpeaker?.Name ?? "-"}", LogLevel.Info);
                AdvanceBlockingDialogue();
                _sleepEventTicks++;
                if (_sleepEventTicks > 300 && _sleepEventTicks % 30 == 0 && !Game1.dialogueUp && Game1.activeClickableMenu is not DialogueBox)
                {
                    // 过夜事件没有对话界面却还在等确认键：按一下确认键推动脚本
                    Game1.pressActionButton(Game1.GetKeyboardState(), default(MouseState), Game1.input.GetGamePadState());
                }
                _sleepUnknownTicks = 0;
            }
            else
            {
                _sleepEventTicks = 0;
                // 兜底：睡觉流程被未知菜单长期停住（SaveGameMenu 除外）时尝试关掉它，避免整夜卡在「睡觉中」
                var sleepMenu = Game1.activeClickableMenu;
                if (sleepMenu != null && sleepMenu is not ShippingMenu && sleepMenu is not LevelUpMenu && sleepMenu is not SaveGameMenu)
                {
                    _sleepUnknownTicks++;
                    if (_sleepUnknownTicks == 300)
                        _mod.Monitor.Log($"[sleep] 睡觉流程被未知菜单 {sleepMenu.GetType().Name} 停住了，稍后尝试关闭它。", LogLevel.Warn);
                    if (_sleepUnknownTicks > 600)
                    {
                        _sleepUnknownTicks = 0;
                        try { Game1.exitActiveMenu(); } catch { }
                    }
                }
                else
                {
                    _sleepUnknownTicks = 0;
                }
            }
            if (_awaitingNewDay) SetMode("sleeping", _quitRequested ? "睡觉存档中" : "睡觉中", _quitRequested ? "Zzz……睡一觉存好档，鱼鱼就关游戏啦，主人明天见～" : "Zzz……梦里全是大萝卜～", _quitRequested ? "正在睡觉存档，醒来后退出游戏。" : "正在睡觉，等待新的一天。");
            return;
        }
        else
        {
            _sleepEventTicks = 0;
            _sleepUnknownTicks = 0;
        }
        // 意外弹窗：在矿里晕倒被救回后的「丢失的物品」清单（ItemListMenu）——点 OK 关掉，不然会一直卡着不动
        if (Game1.activeClickableMenu is ItemListMenu itemListMenu)
        {
            if (++_itemListMenuTicks >= 25)
            {
                _itemListMenuTicks = 0;
                try
                {
                    var b = itemListMenu.okButton?.bounds ?? Rectangle.Empty;
                    if (b.Width > 0) itemListMenu.receiveLeftClick(b.Center.X, b.Center.Y);
                    else Game1.exitActiveMenu();
                }
                catch { try { Game1.exitActiveMenu(); } catch { } }
            }
        }
        else _itemListMenuTicks = 0;
        // 白天弹出技能升级提示（LevelUpMenu）也会挡住一切操作：稍等一下就用和过夜菜单同样的逻辑点掉，避免卡住
        if (Game1.activeClickableMenu is LevelUpMenu luDay)
        {
            if (++_dayLevelUpTicks >= 25)
            {
                _dayLevelUpTicks = 0;
                try { DismissLevelUpMenu(luDay); }
                catch (Exception ex) { _mod.Monitor.Log("DismissLevelUpMenu(day) failed: " + ex.Message, LogLevel.Warn); }
            }
        }
        else _dayLevelUpTicks = 0;

        // 菜单/对话/过场：先等游戏恢复自由（不打断剧情与节日）；剧情对话自动按确认键翻页，避免卡在开场/事件对话
        if (Game1.activeClickableMenu != null || Game1.eventUp || Game1.dialogueUp || Game1.fadeToBlack)
        {
            if (_stack.Count > 0) { _walker.Stop(); VirtualInput.Clear(); }
            if (Game1.eventUp || Game1.dialogueUp || Game1.activeClickableMenu is DialogueBox) AdvanceBlockingDialogue();
            if (_inDayRoutine || _quitRequested) return;
        }
        else
        {
            _dialogueAdvanceTicks = 0;
            _lastDialogueTag = "";
            _lastQuestionSig = "";
            _answeredQuestionBox = null;
        }

        if (_quitRequested)
        {
            if (_stack.Count == 0 && _quitStage == "heading_home")
            {
                // 兜底：退出流程万一中断了，直接进入退出倒计时
                _quitStage = "quit_soon";
                _quitAtTick = _tickCounter + 60;
            }
            if (_stack.Count > 0) Advance();
            return;
        }

        if (!_inDayRoutine && _dayDirty && !Game1.eventUp && !Game1.fadeToBlack && Game1.activeClickableMenu == null && !Game1.dialogueUp)
        {
            _dayDirty = false;
            _inDayRoutine = true;
            StartRoutine(RunDayGuarded());
        }

        if (_stack.Count == 0) return;
        Advance();
    }

    private int _dialogueAdvanceTicks;
    private int _itemListMenuTicks;
    private int _dayLevelUpTicks;
    private string _lastDialogueTag = "";
    private string _lastQuestionSig = "";
    private int _sleepEventTicks;
    private int _sleepUnknownTicks;

    /// <summary>事件/剧情对话自动翻页：每 ~0.3 秒调用一次原版 pressActionButton（不需要真实鼠标），避免鱼鱼卡在开场白。</summary>
    private DialogueBox? _answeredQuestionBox;
    private string _lastAdvError = "";

    private void LogAdvError(string where, Exception ex)
    {
        string first = "";
        try { first = (ex.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim() ?? ""; } catch { }
        string msg = where + ": " + ex.GetType().Name + ": " + ex.Message + " @ " + first;
        if (msg == _lastAdvError) return;
        _lastAdvError = msg;
        _mod.Monitor.Log("[event] AdvanceBlockingDialogue 出错：" + msg, LogLevel.Warn);
    }

    private void AdvanceBlockingDialogue()
    {
        try
        {
            string speaker = Game1.currentSpeaker?.Name ?? "";
            string tag = (Game1.currentLocation?.Name ?? "") + "|" + speaker + "|" + (Game1.CurrentEvent != null);
            if (tag != _lastDialogueTag)
            {
                _lastDialogueTag = tag;
                _dialogueAdvanceTicks = 0;
                string dlg = "";
                try { if (Game1.currentSpeaker?.CurrentDialogue?.Count > 0) dlg = Game1.currentSpeaker.CurrentDialogue.Peek().getCurrentDialogue(); } catch { }
                _mod.Monitor.Log($"[event] 检测到剧情/对话：loc={Game1.currentLocation?.Name} speaker={speaker} event={Game1.CurrentEvent != null} dialogueUp={Game1.dialogueUp} text={dlg}", LogLevel.Info);
            }
            // 必须先处理 DialogueBox 菜单！1.6 的 quickQuestion 提问框会同时处于「dialogueUp=true + activeClickableMenu=DialogueBox」：
            // 如果这时走 pressActionButton，它会把事件 CurrentCommand 往前推一格，导致回答时 Event.answerDialogue 取错命令越界！
            if (Game1.activeClickableMenu is DialogueBox db)
            {
                // 1.6 的事件/过夜对话提问用 DialogueBox 菜单显示：用点击推进或选择回答
                _dialogueAdvanceTicks++;
                if (_dialogueAdvanceTicks >= 16)
                {
                    _dialogueAdvanceTicks = 0;
                    if (db.isQuestion)
                    {
                        if (ReferenceEquals(db, _answeredQuestionBox))
                        {
                            // 这道题已经确认回答过了：只等游戏自己转场关闭对话框，绝不能再点（重复 answerDialogue 会让事件脚本越界！）
                        }
                        else
                        {
                            var responses = db.responses ?? Array.Empty<Response>();
                            var ccs = db.responseCC;
                            if (db.selectedResponse >= responses.Length) { try { db.selectedResponse = -1; } catch { } }
                            if (db.selectedResponse < 0)
                            {
                                if (responses.Length > 0)
                                {
                                    int pick = -1;
                                    var summary = new System.Text.StringBuilder();
                                    for (int i = 0; i < responses.Length; i++)
                                    {
                                        string key = responses[i].responseKey ?? "";
                                        string text = responses[i].responseText ?? "";
                                        summary.Append($"[{i}]{key}:{text} ");
                                        if (pick < 0 && System.Text.RegularExpressions.Regex.IsMatch(key + " " + text, "yes|是|好|愿意|当然|收养|收下|留下|想|accept|adopt", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                            pick = i;
                                    }
                                    if (pick < 0) pick = 0;
                                    string sig = summary.ToString();
                                    if (sig != _lastQuestionSig)
                                    {
                                        _lastQuestionSig = sig;
                                        _mod.Monitor.Log($"[event] 自动回答剧情提问：选择第 {pick + 1} 项「{responses[pick].responseText}」（共 {responses.Length} 项：{summary}）", LogLevel.Info);
                                        try
                                        {
                                            var ev = Game1.currentLocation?.currentEvent;
                                            string cur = ev != null ? ev.GetCurrentCommand() ?? "" : "";
                                            if (cur.Length > 90) cur = cur.Substring(0, 90) + "…";
                                            _mod.Monitor.Log($"[event] 提问诊断：loc={Game1.currentLocation?.Name} qkey={Game1.currentLocation?.lastQuestionKey} evId={ev?.id} cmdIdx={ev?.CurrentCommand} cmd={cur}", LogLevel.Info);
                                        }
                                        catch (Exception ex) { _mod.Monitor.Log("[event] 提问诊断失败：" + ex.Message, LogLevel.Trace); }
                                    }
                                    // DialogueBox 只确认「已选中」的 selectedResponse：先把选中项设成我们要的答案；点一下（若还在打字就补完文字，否则下一轮确认）
                                    try { db.selectedResponse = pick; } catch (Exception ex) { LogAdvError("selectResponse", ex); }
                                    try
                                    {
                                        if (ccs != null && pick < ccs.Count && ccs[pick] != null)
                                        {
                                            var b = ccs[pick].bounds;
                                            db.receiveLeftClick(b.Center.X, b.Center.Y);
                                        }
                                        else db.receiveLeftClick(0, 0);
                                    }
                                    catch (Exception ex) { LogAdvError("questionClick1", ex); }
                                }
                                // responses 为空：选项还没生成（打字/转场中），等下一轮，别乱点
                            }
                            else
                            {
                                // 已经选好答案：点确认；游戏确认后会清空 selectedResponse 并开始转场
                                int sel = db.selectedResponse;
                                try
                                {
                                    if (ccs != null && sel < ccs.Count && ccs[sel] != null)
                                    {
                                        var b = ccs[sel].bounds;
                                        db.receiveLeftClick(b.Center.X, b.Center.Y);
                                    }
                                    else db.receiveLeftClick(0, 0);
                                }
                                catch (Exception ex) { LogAdvError("questionClick2", ex); }
                                try
                                {
                                    if (db.selectedResponse == -1)
                                    {
                                        _answeredQuestionBox = db;
                                        _mod.Monitor.Log("[event] 剧情提问已确认，等对话框关掉～", LogLevel.Trace);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    else
                    {
                        _answeredQuestionBox = null;
                        try { db.receiveLeftClick(0, 0); } catch (Exception ex) { LogAdvError("click", ex); }
                    }
                }
            }
            else if (Game1.dialogueUp)
            {
                _dialogueAdvanceTicks++;
                if (_dialogueAdvanceTicks >= 18)
                {
                    _dialogueAdvanceTicks = 0;
                    try { Game1.pressActionButton(Game1.GetKeyboardState(), default(MouseState), Game1.input.GetGamePadState()); }
                    catch (Exception ex) { LogAdvError("pressActionButton", ex); }
                }
            }
            else
            {
                _answeredQuestionBox = null;
            }
        }
        catch (Exception ex)
        {
            LogAdvError("outer", ex);
        }
    }

    // =====================================================================
    // 夜间结算界面：出货账单（ShippingMenu）点确定、升级提示（LevelUpMenu）选职业/确认
    // =====================================================================

    private string _overnightMenuKind = "";
    private int _overnightMenuTicks;

    private void HandleOvernightMenus()
    {
        var menu = Game1.activeClickableMenu;
        if (menu == null)
        {
            _overnightMenuKind = "";
            _overnightMenuTicks = 0;
            return;
        }
        string kind = menu.GetType().Name;
        if (kind != _overnightMenuKind)
        {
            _overnightMenuKind = kind;
            _overnightMenuTicks = 0;
        }
        _overnightMenuTicks++;

        if (menu is ShippingMenu sm)
        {
            // 开场动画约 2.5 秒，之后点右下角「确定」看今天的进账；隔一会儿再点一次（翻页/退场动画）
            if (_overnightMenuTicks > 160 && sm.okButton != null)
            {
                try { sm.receiveLeftClick(sm.okButton.bounds.Center.X, sm.okButton.bounds.Center.Y); } catch { }
                _overnightMenuTicks = 100;
            }
        }
        else if (menu is LevelUpMenu lu)
        {
            if (_overnightMenuTicks > 25)
            {
                try { DismissLevelUpMenu(lu); } catch (Exception ex) { _mod.Monitor.Log("DismissLevelUpMenu failed: " + ex.Message, LogLevel.Warn); }
            }
        }
        // SaveGameMenu：游戏自己保存并继续，不用点
    }

    private void DismissLevelUpMenu(LevelUpMenu lu)
    {
        var p = Game1.player;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var profField = typeof(LevelUpMenu).GetField("professionsToChoose", flags);
        var profs = profField?.GetValue(lu) as List<int>;
        if (lu.isProfessionChooser && profs != null && profs.Count > 0)
        {
            int skill = (int)(typeof(LevelUpMenu).GetField("currentSkill", flags)?.GetValue(lu) ?? -1);
            int level = (int)(typeof(LevelUpMenu).GetField("currentLevel", flags)?.GetValue(lu) ?? 0);
            int pick = profs[0];
            // 种地优先选「农夫 Tiller」（作物价值 +10%）；其它技能随便选第一个
            if (skill == 0 && level == 5 && profs.Count > 1) pick = profs[1];
            p.professions.Add(pick);
            try
            {
                typeof(LevelUpMenu).GetMethod("getImmediateProfessionPerk", flags)?.Invoke(lu, new object[] { pick });
            }
            catch { }
            lu.isActive = false;
            lu.informationUp = false;
            lu.isProfessionChooser = false;
            try { lu.RemoveLevelFromLevelList(); } catch { }
            _log.Add("skill", $"技能升级啦！鱼鱼选好了新的职业方向（职业 #{pick}）。", true);
            return;
        }
        // 普通升级提示 / 已选完职业：走原版 okButtonClicked（应用等级奖励 + 把这条 pending 从 newLevels 里划掉），再退出菜单。
        // 直接 exitActiveMenu 不会调用 cleanupBeforeExit，之前导致 newLevels 越积越多、每晚都要弹一长串升级提示。
        try
        {
            if (lu.isActive && !lu.isProfessionChooser)
                lu.okButtonClicked();
        }
        catch (Exception ex) { _mod.Monitor.Log("LevelUpMenu.okButtonClicked failed: " + ex.Message, LogLevel.Warn); }
        if (ReferenceEquals(Game1.activeClickableMenu, lu)) Game1.exitActiveMenu();
    }

    /// <summary>「结束游戏」：回家上床睡觉（自动存档并进入第二天），醒来后由 Tick 倒计时退出游戏。</summary>
    private IEnumerator QuitRoutine()
    {
        yield return WaitPlayerFree(600);
        if (!Context.IsWorldReady) yield break;
        _quitStage = "heading_home";
        // 在矿井里收到「结束游戏」：矿井层之间没有普通地图 Warp，GoToLocation("FarmHouse") 找不到路会直接放弃；
        // 先用游戏自己的矿洞出口传送回矿洞入口，再从山区走回农场睡觉存档，避免丢当天进度。
        if (Context.IsWorldReady && Game1.currentLocation is MineShaft)
        {
            SetMode("shipping", "回家存档", "主人叫我收工啦！鱼鱼先从矿洞出来再回家睡觉存档～", "正在从矿洞出口撤回入口，然后回家睡觉存档。");
            _log.Add("quit", "主人在矿井里按了「结束游戏」，鱼鱼先走矿洞出口回入口，再回家睡觉存好档～");
            yield return EmergencyExitMine("收到结束游戏指令，先撤回矿洞入口");
            if (!Context.IsWorldReady) yield break;
            yield return WaitPlayerFree(240);
        }
        if (Game1.currentLocation?.NameOrUniqueName != "FarmHouse")
        {
            SetMode("shipping", "回家存档", "主人叫我收工啦！先回家睡一觉存好档～", "正在走回农舍，准备睡觉存档后结束游戏。");
            yield return GoToLocation("FarmHouse");
        }
        // 兜底：还不在农舍（门没开/寻路失败等）就传送到农场门口再走进去，别直接退出丢当天进度
        if (Context.IsWorldReady && Game1.currentLocation is not FarmHouse)
        {
            bool warpTried = false;
            try
            {
                var farm = Game1.getFarm();
                Point entry = farm.GetMainFarmHouseEntry();
                _log.Add("quit", $"没能直接走回农舍（在「{GameUtil.LocationLabel(Game1.currentLocation?.NameOrUniqueName ?? "?")}」），先回农场门口再进屋睡觉存档～");
                Game1.warpFarmer("Farm", entry.X, entry.Y, 2);
                warpTried = true;
            }
            catch { }
            if (warpTried)
            {
                yield return WaitTicks(100);
                yield return WaitPlayerFree(240);
            }
            if (Context.IsWorldReady && Game1.currentLocation is not FarmHouse)
                yield return GoToLocation("FarmHouse");
        }
        if (Context.IsWorldReady && Game1.currentLocation is FarmHouse fh)
        {
            Point bed = fh.GetPlayerBedSpot();
            yield return WalkNear(bed, includeSelf: true);
            if (_lastWalkOk)
            {
                int dir = TilePath.DirTo(Game1.player.TilePoint, bed);
                if (dir >= 0) Game1.player.FacingDirection = dir;
                yield return null;
            }
            yield return WaitPlayerFree(240);
            _moneyBeforeSleep = Game1.player.Money;
            _awaitingNewDay = true;
            _quitStage = "sleeping";
            SetMode("sleeping", "睡觉存档中", "Zzz……睡一觉存好档，鱼鱼就关游戏啦，主人明天见～", "正在睡觉存档，醒来后退出游戏。");
            _log.Add("quit", $"🛏️ 回家睡觉存档啦（{GameUtil.TimeLabel(Game1.timeOfDay)}）。睡醒就退出游戏～");
            TryStartSleep("quit sleep failed: ");
            yield return WaitTicks(30);
            if (Context.IsWorldReady && !Game1.newDay && !Game1.fadeToBlack)
            {
                TryStartSleep("quit sleep retry failed: ");
            }
            // 兜底：等了很久也没进入新的一天，就直接退出（不阻塞面板的「结束游戏」）
            yield return WaitTicks(1500);
            if (Context.IsWorldReady && _quitRequested)
            {
                _log.Add("warn", "睡觉存档没有顺利完成，直接退出游戏（当天进度可能没保存）。");
                _quitStage = "quit_soon";
                _quitAtTick = _tickCounter + 30;
            }
        }
        else
        {
            _log.Add("warn", "没能走回农舍睡觉存档，正在直接退出游戏……");
            _quitStage = "quit_soon";
            _quitAtTick = _tickCounter + 60;
        }
    }

    // =====================================================================
    // 农夫外观：换成大肥鱼同款（蓝发 + 女仆风配色）
    // =====================================================================

    private const int FishHairStyle = FishLookAssets.HairStyleIndex; // 55：被 FishLookAssets 替换成自绘的大肥鱼长发+白色女仆发带+鳍耳
    private const int FishShirtId = 1019;          // 水手服 1019：基础贴图被 FishLookAssets 替换成女仆上衣（白水手领+蓝蝴蝶结+围裙）
    private const int FishPantsId = FishLookAssets.PantsId; // 长裙（染成深蓝）
    private const int FishLookVersion = 5; // v5：改用冷白瓷肌（FishLookAssets.SkinToneIndex，贴图行被替换成白皮肤调色板）

    private void ApplyFishLookIfNeeded()
    {
        try
        {
            var p = Game1.player;
            if (p == null) return;
            const string key = "Dafeiyu.Stardew.look";
            string version = "v" + FishLookVersion;
            if (p.modData.TryGetValue(key, out var cur) && cur == version) return;

            // 蓝发直接画进自定义贴图里了 → 发色设为白色原样显示；蓝眼睛、白皙皮肤
            p.changeHairStyle(FishHairStyle);
            p.changeHairColor(Color.White);
            p.changeEyeColor(new Color(64, 136, 236));
            p.changeSkinColor(FishLookAssets.SkinToneIndex);
            p.accessory.Value = -1;
            p.facialHair.Value = -1;
            try { p.hat.Value = null; } catch { }

            var shirt = new Clothing(FishShirtId.ToString());
            var pants = new Clothing(FishPantsId.ToString());
            if (shirt.dyeable.Value) shirt.clothesColor.Value = new Color(255, 255, 255);
            if (pants.dyeable.Value) pants.clothesColor.Value = new Color(54, 72, 150); // 深蓝长裙（裙体由自绘裙摆覆盖，这里垫底色）
            p.shirtItem.Value = shirt;
            p.pantsItem.Value = pants;
            p.shirt.Value = "-1";
            p.pants.Value = "-1";
            p.UpdateClothing();
            p.modData[key] = version;
            _mod.Monitor.Log($"[look] 已把农夫换成大肥鱼同款造型（{version}）：hair={p.hair.Value} shirt={p.shirtItem.Value?.DisplayName} pants={p.pantsItem.Value?.DisplayName}", LogLevel.Info);
            _log.Add("look", "给农夫换上了大肥鱼同款蓝发女仆造型～", true);
        }
        catch (Exception ex)
        {
            _mod.Monitor.Log("ApplyFishLook failed: " + ex, LogLevel.Warn);
        }
    }

    private void StartRoutine(IEnumerator routine)
    {
        ResetRoutine();
        _stack.Push(routine);
    }

    private void Advance()
    {
        int guard = 0;
        while (_stack.Count > 0 && guard++ < 16)
        {
            var top = _stack.Peek();
            bool moved;
            try
            {
                moved = top.MoveNext();
            }
            catch (Exception ex)
            {
                _mod.Monitor.Log("AutoFarmer routine error: " + ex, LogLevel.Error);
                _log.Add("error", "鱼脑打了个结：" + ex.Message);
                ResetRoutine();
                _inDayRoutine = false;
                _dayDirty = true; // 稍后重试
                return;
            }
            if (!moved)
            {
                _stack.Pop();
                if (_stack.Count == 0)
                {
                    // 当天流程结束（正常走到睡觉或出错退出）
                    _inDayRoutine = false;
                }
                continue;
            }
            if (top.Current is IEnumerator nested)
            {
                _stack.Push(nested);
                continue;
            }
            break; // yield return null → 等下一帧
        }
    }

    private IEnumerator RunDayGuarded()
    {
        try
        {
            yield return DayRoutine();
        }
        finally
        {
            _inDayRoutine = false;
        }
    }

    // =====================================================================
    // 标题界面：自动读取大肥鱼的存档
    // =====================================================================

    private void TickTitleAutoLoad()
    {
        if (!IsEnabled)
        {
            SetMode("paused", "打盹中", "Zzz……", "已暂停：请在面板点击「继续」或按 F8。");
            return;
        }
        if (!_control.SdAutoLoad)
        {
            SetMode("title", "在标题界面", "主菜单好安静呀，主人选好存档我就开工！", "等待手动载入存档（可在面板开启「自动读档」）。");
            return;
        }
        if (Game1.activeClickableMenu is not TitleMenu)
        {
            SetMode("loading", "读取存档中", "正在把鱼鱼的小农场搬出来……", "正在载入存档…");
            return;
        }
        if (_autoLoadTried)
        {
            SetMode("title", "在标题界面", "咦，没找到叫「大肥鱼」的存档……主人帮我建一个好不好？", "等待存档：没有找到名字含「大肥鱼」的存档。");
            return;
        }
        _titleTicks++;
        // 等标题菜单稳定 2 秒再动手，避免开机动画期间读档
        if (_titleTicks < 120) return;

        string? save = FindFishSaveFolder();
        if (save == null)
        {
            _autoLoadTried = true;
            _log.Add("load", $"标题界面没有找到鱼鱼的存档（请新建一个农夫或农场名字带「{CurrentFishName()}」的存档，或使用面板里的存档名设置）。");
            return;
        }
        _autoLoadTried = true;
        try
        {
            _log.Add("load", $"在标题界面发现鱼鱼的存档「{save}」，自动读取！", true);
            SetMode("loading", "读取存档中", "找到我的小农场啦！马上进来～", $"正在载入存档「{save}」…");
            SaveGame.Load(save);
            Game1.exitActiveMenu();
        }
        catch (Exception ex)
        {
            _mod.Monitor.Log("Auto load save failed: " + ex, LogLevel.Error);
            _log.Add("error", "自动读档失败：" + ex.Message);
        }
    }

    private string CurrentFishName() => !string.IsNullOrWhiteSpace(_control.Name) ? _control.Name!.Trim() : _pet.Profile.Name;

    private string? FindFishSaveFolder()
    {
        try
        {
            string savesDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StardewValley", "Saves");
            if (!Directory.Exists(savesDir)) return null;
            if (!string.IsNullOrWhiteSpace(_control.SdSaveName))
            {
                string explicitName = _control.SdSaveName!.Trim();
                // 允许填完整文件夹名，或只填农夫名/前缀
                var exact = Directory.GetDirectories(savesDir).FirstOrDefault(d =>
                    string.Equals(Path.GetFileName(d), explicitName, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return Path.GetFileName(exact);
                var prefix = Directory.GetDirectories(savesDir)
                    .Where(d => Path.GetFileName(d).StartsWith(explicitName + "_", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(Directory.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (prefix != null) return Path.GetFileName(prefix);
            }
            string fish = CurrentFishName();
            // 也接受默认名「大肥鱼」；存档文件夹名是「农场名_编号」（比如 肥鱼农场_457153321），
            // 所以既看文件夹名里有没有鱼鱼的名字，也看存档信息里的农夫名。
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fish, "大肥鱼", "Dafeiyu", "肥鱼" };
            string? best = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (var dir in Directory.GetDirectories(savesDir))
            {
                string folder = Path.GetFileName(dir);
                // 必须是有效存档文件夹（含存档文件 + SaveGameInfo）
                string infoPath = Path.Combine(dir, "SaveGameInfo");
                string savePath = Path.Combine(dir, folder);
                if (!File.Exists(infoPath) || !File.Exists(savePath)) continue;
                bool match = false;
                foreach (var n in names)
                {
                    if (string.IsNullOrEmpty(n)) continue;
                    if (folder.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { match = true; break; }
                }
                if (!match)
                {
                    try
                    {
                        // SaveGameInfo 是 XML，农夫名字段 <name>…</name> 在文件开头不远处
                        using var fs = new FileStream(infoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        var buf = new byte[8192];
                        int read = fs.Read(buf, 0, buf.Length);
                        string head = System.Text.Encoding.UTF8.GetString(buf, 0, read);
                        foreach (var n in names)
                        {
                            if (!string.IsNullOrEmpty(n) && head.Contains("<name>" + n + "</name>", StringComparison.OrdinalIgnoreCase)) { match = true; break; }
                        }
                    }
                    catch { }
                }
                if (!match) continue;
                var t = File.GetLastWriteTimeUtc(savePath);
                if (t > bestTime) { bestTime = t; best = folder; }
            }
            return best;
        }
        catch (Exception ex)
        {
            _mod.Monitor.Log("FindFishSaveFolder failed: " + ex, LogLevel.Warn);
            return null;
        }
    }

    // =====================================================================
    // 一天的主流程
    // =====================================================================

    private IEnumerator DayRoutine()
    {
        Day = new DayStats();
        TaskKind = ""; TaskLabel = ""; TaskDone = 0; TaskTotal = 0;
        _didMineToday = false;
        _minedRocksToday = 0;
        _minedMonstersToday = 0;
        _minedFloorsToday = 0;
        _mineDebugDumped = false;
        yield return WaitPlayerFree(600);
        if (!Context.IsWorldReady) yield break;

        // 主线相关的当日标记
        _didStoryMidDayToday = false;
        _didStoryForageToday = false;
        _storyDonatedToday = 0;
        _storyBundlesDoneToday = 0;
        _storyAreasDoneToday = 0;

        // 自动做任务的当日标记
        _didQuestRoutineToday = false;
        _didGiftForQuestToday = false;
        _questMorningLogged = false;
        _questsDoneToday = 0;
        _questNpcTriedToday.Clear();
        _questNpcTriesToday.Clear();

        // 有钱就先升级背包（24 格 / 36 格），下矿和日常都更宽裕（等价于皮埃尔杂货店里的背包升级对话）
        MaybeUpgradeBackpack();

        // 节日：鱼鱼不干活，直接等一天过去（节日当天只要走进镇上/森林就会触发节日活动，所以用 Utility.isFestivalDay() 从早上就认出来）
        bool isFestival = false;
        try { isFestival = Utility.isFestivalDay() || Game1.isFestival(); } catch { }
        if (isFestival)
        {
            SetMode("idle", "过节中", "今天是节日！鱼鱼先看热闹，晚上再回家～", "节日当天暂停农活，等节日结束后继续。");
            yield return WaitUntilEveningThenSleep();
            yield break;
        }

        // 0) 农舍里的酿酒小桶：起床先收酒 / 补料（放在离开农舍前最顺路）
        if (_control.SdAutoWine && Game1.currentLocation is FarmHouse fh0)
            yield return ProcessKegsInLocation(fh0, "农舍");

        yield return EnsureOnFarm();
        if (!Context.IsWorldReady) yield break;

        // 0.5) 主线：社区中心还没解锁时，趁 8:00~13:00 从公交站进镇触发剧情并读祝尼魔纸条
        if (_control.SdAutoStory) yield return StoryMorningRoutine();
        if (!Context.IsWorldReady) yield break;

        // 1) 收获
        yield return HarvestAll();
        // 2) 补种子（去皮埃尔杂货店）——背包只剩 ≤1 格空位时先出货腾位置（连种子一起卖掉腾地方），不然买不了种子
        if (Game1.player.freeSpotsInInventory() <= 1) yield return ShipLoot();
        yield return MaybeBuySeeds();
        // 3) 开垦 + 播种
        yield return TillAndPlant();
        // 4) 浇水（包括刚种下的）
        yield return WaterAll();
        // 5) 动物
        if (_control.SdAutoAnimals) yield return CareForAnimals();
        // 6) 采集、砍树、清杂物（可选的零活，到点就收工）
        if (_control.SdAutoForage) yield return ForageAndTrees();
        if (_control.SdAutoClear) yield return ClearDebris();
        // 7) 白天还有力气就再补种一轮（比如捡到混合种子）
        yield return TillAndPlant();
        // 7.5) 农场上的酿酒小桶：先收酒、顺手把刚收获的水果/蔬菜补进空桶，再统一出货
        if (_control.SdAutoWine && Game1.currentLocation?.NameOrUniqueName == "Farm")
            yield return ProcessKegsInLocation(Game1.getFarm(), "农场");
        // 7.8) 主线：拜访巫师 / 采集应季觅食物 / 去社区中心捐收集包（在出货前做，避免把能捐的东西卖掉）
        if (_control.SdAutoStory) yield return StoryMidDayRoutine();
        if (!Context.IsWorldReady) yield break;
        // 7.9) 自动做任务：打造/交付/社交/公告栏求助/特别订单/地点任务（也在出货前做，免得把任务物品卖掉）
        if (_control.SdAutoQuests) yield return QuestsMidDayRoutine();
        if (!Context.IsWorldReady) yield break;
        // 8) 出货
        yield return ShipLoot();
        // 9) 下矿：去矿井挖矿、打怪、找梯子下楼（时间太晚/没准备好会自动跳过）
        if (_control.SdAutoMine) yield return GoMiningUntilWrapUp();
        yield return ShipLoot();
        // 9.5) 农活干完啦：去煤矿森林钓鱼赚钱（下矿的日子就不去钓鱼了；背包快满时会先回出货箱清一下）
        if (_control.SdAutoFish && !_didMineToday) yield return GoFishingUntilWrapUp();
        yield return ShipLoot();
        // 10) 回家睡觉
        yield return GoHomeAndSleep();
    }

    /// <summary>可选零活的收工时间：悠闲 20:00 / 正常 18:00 / 快速 15:00 / 极速 12:00。</summary>
    private int SleepTargetTime()
    {
        var p = Game1.player;
        int bySpeed = _control.Speed switch
        {
            "relaxed" => 2000,
            "fast" => 1500,
            "turbo" => 1200,
            _ => 1800
        };
        // 体力不足就早点收工
        if (p != null && p.Stamina <= 22) return Math.Min(bySpeed, Math.Max(1000, Game1.timeOfDay + 20));
        return bySpeed;
    }

    /// <summary>可选零活是否该收工了（核心农活不受这个限制，只受体力和 22:00 限制）。</summary>
    private bool ShouldWrapUp()
    {
        if (Game1.timeOfDay >= 2200) return true;
        if (Game1.timeOfDay >= SleepTargetTime()) return true;
        if (Game1.player.Stamina <= 12) return true;
        return false;
    }

    /// <summary>核心农活（收获/播种/浇水/出货）是否必须收尾了。</summary>
    private bool MustStopCore()
    {
        if (Game1.timeOfDay >= 2300) return true;
        return false;
    }

    // =====================================================================
    // 基础等待/移动
    // =====================================================================

    private static bool PlayerFree => Context.IsWorldReady && Game1.player != null && Game1.player.CanMove && !Game1.player.UsingTool
        && Game1.player.movementDirections.Count == 0 && Game1.activeClickableMenu == null && !Game1.dialogueUp && !Game1.eventUp && !Game1.fadeToBlack && !Game1.newDay;

    private static IEnumerator WaitTicks(int n)
    {
        for (int i = 0; i < n; i++) yield return null;
    }

    private IEnumerator WaitPlayerFree(int maxTicks)
    {
        int guard = 0;
        while (!PlayerFree && guard++ < maxTicks) yield return null;
    }

    private static List<Point> AdjacentOrSelf(GameLocation loc, Point target, bool includeSelf, bool walkableOnly)
    {
        var list = new List<Point>();
        if (includeSelf && (!walkableOnly || TilePath.IsWalkable(loc, target))) list.Add(target);
        foreach (var nb in TilePath.Neighbors4(target))
        {
            if (!walkableOnly || TilePath.IsWalkable(loc, nb)) list.Add(nb);
        }
        return list;
    }

    /// <summary>走到目标格的相邻格（includeSelf=true 时也接受站在目标格上）。结果在 _lastWalkOk。</summary>
    private IEnumerator WalkNear(Point target, bool includeSelf = false, bool walkableOnly = true)
    {
        _lastWalkOk = false;
        var p = Game1.player;
        var loc = Game1.currentLocation;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!Context.IsWorldReady || Game1.currentLocation != loc) yield break;
            var stands = AdjacentOrSelf(loc, target, includeSelf, walkableOnly);
            if (stands.Contains(p.TilePoint)) { _lastWalkOk = true; yield break; }
            // 选一条最短可行路径
            List<Point>? best = null;
            foreach (var s in stands)
            {
                var path = TilePath.FindPath(loc, p.TilePoint, s, _extraBlocked);
                if (path != null && (best == null || path.Count < best.Count)) best = path;
            }
            if (best == null) yield break;
            yield return FollowPath(best);
            if (_lastWalkOk) yield break;
        }
    }

    /// <summary>走到指定格上（比如传送点）。</summary>
    private IEnumerator WalkOnto(Point target)
    {
        _lastWalkOk = false;
        var p = Game1.player;
        var loc = Game1.currentLocation;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!Context.IsWorldReady || Game1.currentLocation != loc) yield break;
            if (p.TilePoint == target) { _lastWalkOk = true; yield break; }
            var path = TilePath.FindPath(loc, p.TilePoint, target, _extraBlocked);
            if (path == null) yield break;
            yield return FollowPath(path);
            if (_lastWalkOk) yield break;
        }
    }

    private IEnumerator FollowPath(List<Point> path)
    {
        _lastWalkOk = false;
        var p = Game1.player;
        var loc = Game1.currentLocation;
        _walker.Begin(path, p, _control.Speed != "relaxed");
        int guard = 0;
        int limit = Math.Max(300, path.Count * 150 + 120);
        int busyTicks = 0;
        while (guard++ < limit)
        {
            yield return null;
            if (!Context.IsWorldReady) { _walker.Stop(); yield break; }
            if (Game1.currentLocation != loc) { _walker.Stop(); _lastWalkOk = true; yield break; } // 走进传送点换图了
            if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp)
            {
                _walker.Stop();
                if (++busyTicks > 900) yield break;
                continue;
            }
            busyTicks = 0;
            var res = _walker.Step(p, (from, goal) => TilePath.FindPath(loc, from, goal, _extraBlocked));
            if (res == Walker.Result.Arrived) { _lastWalkOk = true; yield break; }
            if (res == Walker.Result.Stuck)
            {
                _extraBlocked.Add(_walker.BlockedTile);
                _walker.Stop();
                yield break;
            }
            if (res == Walker.Result.Lost)
            {
                _walker.Stop();
                yield break;
            }
        }
        _walker.Stop();
    }

    private static IEnumerator FacePlayerTowards(Point from, Point to)
    {
        int dir = TilePath.DirTo(from, to);
        if (dir >= 0) Game1.player.FacingDirection = dir;
        yield return null;
    }

    // =====================================================================
    // 工具使用
    // =====================================================================

    /// <summary>站在目标格相邻格，面朝目标格，使用指定工具（走游戏本身的 BeginUsingTool）。</summary>
    private IEnumerator SwingToolAt(Point tile, Tool tool)
    {
        _lastSwingOk = false;
        if (tool == null) yield break;
        var p = Game1.player;
        if (!GameUtil.SelectItem(p, tool)) yield break;
        yield return WaitPlayerFree(180);
        int dir = TilePath.DirTo(p.TilePoint, tile);
        if (dir < 0) yield break;
        p.FacingDirection = dir;
        yield return null;
        ToolUse.Begin(p, dir);
        int guard = 0;
        while (!p.UsingTool && p.CanMove && guard++ < 12) yield return null;
        guard = 0;
        while ((p.UsingTool || !p.CanMove) && guard++ < 240) yield return null;
        if (p.UsingTool || !p.CanMove)
        {
            try { p.completelyStopAnimatingOrDoingAction(); p.forceCanMove(); } catch { }
        }
        _lastSwingOk = true;
        yield return null;
    }

    private bool _lastSwingOk;

    /// <summary>在背包里找可吃的食物并吃掉（补体力）。</summary>
    private IEnumerator TryEatFood(bool force = false)
    {
        var p = Game1.player;
        if (!force && p.Stamina > 70) yield break;
        Object? food = null;
        int bestScore = 0;
        foreach (var it in p.Items)
        {
            if (it is not Object o) continue;
            if (o.Category == Object.SeedsCategory || o.Category == -19) continue;
            int ed = o.Edibility;
            if (ed <= 0 || ed == -300) continue;
            if (o.QualifiedItemId == "(O)434") continue; // 星之果实留着
            if (ed > bestScore) { bestScore = ed; food = o; }
        }
        if (food == null) yield break;
        if (!GameUtil.SelectItem(p, food)) yield break;
        SetMode("eating", "吃东西", "干不动啦，先啃一口补充体力！", $"吃掉了 {food.DisplayName}，恢复体力～");
        p.isEating = false;
        p.eatObject(food, overrideFullness: true);
        int guard = 0;
        while ((p.isEating || !p.CanMove) && guard++ < 240) yield return null;
        yield return WaitTicks(6);
        yield return WaitPlayerFree(180);
    }

    // =====================================================================
    // 地点切换（沿地图传送点走）
    // =====================================================================

    private IEnumerator EnsureOnFarm()
    {
        int guard = 0;
        while (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName != "Farm" && guard++ < 4)
        {
            yield return GoToLocation("Farm");
        }
    }

    /// <summary>沿地图的 Warp 图寻路到目标地点（走上传送点换图）。</summary>
    private IEnumerator GoToLocation(string targetName)
    {
        _lastWalkOk = false;
        int hops = 0;
        while (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName != targetName && hops++ < 8)
        {
            var loc = Game1.currentLocation;
            // 先看目标是不是当前地图上某栋建筑的室内（农舍/鸡舍/畜棚/小屋……），是的话去敲那扇门
            var bld = loc.buildings.FirstOrDefault(b =>
            {
                var ind = b.GetIndoors();
                if (ind == null) return false;
                if (string.Equals(ind.NameOrUniqueName, targetName, StringComparison.OrdinalIgnoreCase)) return true;
                return string.Equals(targetName, "FarmHouse", StringComparison.OrdinalIgnoreCase) && b.HasIndoorsName("Farmhouse");
            });
            if (bld != null)
            {
                yield return EnterBuilding(loc, bld);
                int w0 = 0;
                while (Context.IsWorldReady && Game1.currentLocation == loc && w0++ < 120) yield return null;
                if (Game1.currentLocation == loc)
                {
                    // 兜底：按游戏的门传送逻辑直接进去
                    try
                    {
                        var indoors = bld.GetIndoors();
                        if (indoors != null && indoors.warps.Count > 0)
                        {
                            Game1.warpFarmer(indoors.NameOrUniqueName, indoors.warps[0].X, indoors.warps[0].Y - 1, 2, bld.indoors.Value != null);
                        }
                    }
                    catch { }
                    yield return WaitTicks(80);
                }
                yield return WaitPlayerFree(300);
                yield return WaitTicks(10);
                continue;
            }
            var next = FindNextHop(loc, targetName);
            if (next == null)
            {
                try
                {
                    string wp = string.Join(",", loc.warps.Where(w => !w.npcOnly.Value).Select(w => w.TargetName));
                    string dr = string.Join(";", FindDoorWarps(loc).Select(d => $"{d.Tile.X},{d.Tile.Y}:{d.Target}:{d.Action}"));
                    _mod.Monitor.Log($"[warp] {loc.NameOrUniqueName} -> {targetName} 找不到路：warps=[{wp}] doors=[{dr}]", LogLevel.Info);
                }
                catch { }
                WarnOnce("warp_" + loc.NameOrUniqueName + "_" + targetName, $"找不到从「{loc.NameOrUniqueName}」去「{targetName}」的路……");
                yield break;
            }
            if (next.Warp != null)
            {
                yield return GoThroughWarp(loc, next.Warp);
                int wait = 0;
                while (Context.IsWorldReady && Game1.currentLocation == loc && wait++ < 150) yield return null;
                if (Context.IsWorldReady && Game1.currentLocation == loc)
                {
                    // 兜底：直接触发传送（正常走路没踩到传送点时）
                    try { Game1.warpFarmer(next.Warp.TargetName, next.Warp.TargetX, next.Warp.TargetY, 2); } catch { }
                    yield return WaitTicks(80);
                }
            }
            else
            {
                // 地图上的门（Action 里带 Warp 的格子，比如社区中心、巫师塔的门）：走到门口按交互键，由游戏自己的门逻辑传送
                yield return GoThroughDoor(loc, next);
                int wait = 0;
                while (Context.IsWorldReady && Game1.currentLocation == loc && wait++ < 180) yield return null;
                if (Context.IsWorldReady && Game1.currentLocation == loc)
                {
                    WarnOnce("door_" + loc.NameOrUniqueName + "_" + targetName, $"从「{GameUtil.LocationLabel(loc.NameOrUniqueName)}」去「{GameUtil.LocationLabel(targetName)}」的门没能打开……");
                    yield break;
                }
            }
            yield return WaitPlayerFree(300);
            yield return WaitTicks(10);
        }
        _lastWalkOk = Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == targetName;
    }

    private IEnumerator GoThroughWarp(GameLocation loc, Warp warp)
    {
        // 地图边缘的出口传送点常放在地图外一格（例如 x=80 / y=-1 / y=65）：
        // 先走到最靠边的地图内格子，再朝出口方向按方向键「走出去」。
        int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
        var tile = new Point(warp.X, warp.Y);
        var onMap = new Point(Math.Clamp(warp.X, 0, w - 1), Math.Clamp(warp.Y, 0, h - 1));
        if (tile == onMap)
        {
            yield return WalkOnto(tile);
            // 走上传送点后本帧/下帧由游戏自己换图
            yield break;
        }
        yield return WalkOnto(onMap);
        if (!_lastWalkOk) yield break;
        Keys key = Keys.None;
        if (warp.X < 0) key = VirtualInput.Left;
        else if (warp.X >= w) key = VirtualInput.Right;
        else if (warp.Y < 0) key = VirtualInput.Up;
        else if (warp.Y >= h) key = VirtualInput.Down;
        if (key == Keys.None) yield break;
        for (int i = 0; i < 90 && Context.IsWorldReady && Game1.currentLocation == loc; i++)
        {
            if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp) { VirtualInput.Clear(); yield return null; continue; }
            VirtualInput.Set(key);
            yield return null;
        }
        VirtualInput.Clear();
    }

    /// <summary>走到建筑门口正前方，按「交互键」（tryToCheckAt → Building.doAction）进门。</summary>
    private IEnumerator EnterBuilding(GameLocation loc, Building bld)
    {
        Point door = bld.getPointForHumanDoor();
        Point stand = new Point(door.X, door.Y + 1);
        yield return WalkOnto(stand);
        if (!_lastWalkOk)
        {
            yield return WalkNear(door);
        }
        if (!_lastWalkOk) yield break;
        var p = Game1.player;
        // 站在门口一格内，面朝门，调用和按交互键相同的入口
        if (Math.Abs(p.TilePoint.X - door.X) > 1 || Math.Abs(p.TilePoint.Y - door.Y) > 1) yield break;
        p.FacingDirection = 0;
        yield return null;
        for (int i = 0; i < 3; i++)
        {
            try { Game1.tryToCheckAt(new Vector2(door.X, door.Y), p); } catch { }
            yield return WaitTicks(18);
            if (Game1.currentLocation != loc) yield break;
        }
    }

    private static Warp? FindNextWarp(GameLocation from, string targetName)
    {
        // 直接能到的
        foreach (var w in from.warps)
        {
            if (w.npcOnly.Value) continue;
            if (string.Equals(w.TargetName, targetName, StringComparison.OrdinalIgnoreCase)) return w;
        }
        // BFS 找最短换图路线：记录到达每个地点「从 from 出发的第一步该走哪个传送点」
        string fromName = from.NameOrUniqueName;
        var queue = new Queue<string>();
        var firstStep = new Dictionary<string, Warp>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fromName };
        queue.Enqueue(fromName);
        while (queue.Count > 0)
        {
            var curName = queue.Dequeue();
            var cur = string.Equals(curName, fromName, StringComparison.OrdinalIgnoreCase) ? from : Game1.getLocationFromName(curName);
            if (cur == null) continue;
            bool atStart = string.Equals(curName, fromName, StringComparison.OrdinalIgnoreCase);
            foreach (var w in cur.warps)
            {
                if (w.npcOnly.Value) continue;
                if (string.IsNullOrEmpty(w.TargetName)) continue;
                if (!seen.Add(w.TargetName)) continue;
                var step = atStart ? w : firstStep[curName];
                firstStep[w.TargetName] = step;
                if (string.Equals(w.TargetName, targetName, StringComparison.OrdinalIgnoreCase)) return step;
                queue.Enqueue(w.TargetName);
            }
        }
        return null;
    }

    // =====================================================================
    // 1) 收获
    // =====================================================================

    private IEnumerator HarvestAll()
    {
        var farm = Game1.getFarm();
        int guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 300 && Context.IsWorldReady)
        {
            if (MustStopCore()) yield break;
            var targets = new List<(Vector2 tile, float dist)>();
            foreach (var (tile, soil) in GameUtil.AllSoil(farm))
            {
                var crop = soil.crop;
                if (crop == null) continue;
                if (_floorBlocked.Contains("h" + (int)tile.X + "," + (int)tile.Y)) continue;
                if (crop.dead.Value) { targets.Add((tile, 9999f + Dist(tile))); continue; }
                if (soil.readyForHarvest()) targets.Add((tile, Dist(tile)));
            }
            if (targets.Count == 0) break;
            targets.Sort((a, b) => a.dist.CompareTo(b.dist));
            var target = targets[0];
            var key = "h" + (int)target.tile.X + "," + (int)target.tile.Y;
            if (!_floorBlocked.Add(key)) continue;

            yield return WalkNear(new Point((int)target.tile.X, (int)target.tile.Y));
            if (!_lastWalkOk) continue;

            // 再确认一次状态（可能走路时变了）
            if (!farm.terrainFeatures.TryGetValue(target.tile, out var tf) || tf is not HoeDirt soil1 || soil1.crop == null) continue;
            var crop1 = soil1.crop;
            if (crop1.dead.Value)
            {
                soil1.destroyCrop(showAnimation: true);
                Day.Cleared++;
                continue;
            }
            if (!soil1.readyForHarvest()) continue;

            SetMode("harvesting", "收获", HarvestThoughts[(_tickCounter / 7) % HarvestThoughts.Length], $"正在收获 {GameUtil.CropName(crop1)}（今日已收 {Day.Harvested}）");
            TaskKind = "harvest"; TaskLabel = "收获"; TaskDone = Day.Harvested; TaskTotal = Day.Harvested + targets.Count;

            // 镰刀类作物先换镰刀做动作，再走游戏收获逻辑
            bool scytheCrop = false;
            try { scytheCrop = crop1.GetHarvestMethod() == HarvestMethod.Scythe; } catch { }
            var p = Game1.player;
            if (scytheCrop)
            {
                var scythe = GameUtil.FindScythe(p);
                if (scythe != null) GameUtil.SelectItem(p, scythe);
            }
            int dir = TilePath.DirTo(p.TilePoint, new Point((int)target.tile.X, (int)target.tile.Y));
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;

            string cropName = GameUtil.CropName(crop1);
            int x = (int)target.tile.X, y = (int)target.tile.Y;
            bool harvestOk = false;
            try { harvestOk = crop1.harvest(x, y, soil1); } catch (Exception ex) { _mod.Monitor.Log("harvest error: " + ex.Message, LogLevel.Warn); }
            if (harvestOk) soil1.destroyCrop(showAnimation: false);
            int wait = 0;
            while ((!p.CanMove || p.UsingTool) && wait++ < 150) yield return null;
            yield return WaitTicks(4);

            Day.Harvested++;
            _pet.OnHarvested(cropName, 1, 0);
            if (Day.Harvested == 1 || Day.Harvested % 10 == 0)
                Log("harvest", $"收获了 {cropName}（今日已收 {Day.Harvested} 个）。");
        }
    }

    private readonly HashSet<string> _floorBlocked = new();

    private float Dist(Vector2 tile) => Math.Abs(tile.X - Game1.player.TilePoint.X) + Math.Abs(tile.Y - Game1.player.TilePoint.Y);

    // =====================================================================
    // 2) 买种子
    // =====================================================================

    private IEnumerator MaybeBuySeeds()
    {
        if (!_control.SdAutoBuy) yield break;
        var p = Game1.player;
        var farm = Game1.getFarm();
        int crops = 0, emptyDirt = 0;
        foreach (var (_, soil) in GameUtil.AllSoil(farm))
        {
            if (soil.crop != null) crops++;
            else emptyDirt++;
        }
        int seedsInBag = CountPlantableSeeds(p, Game1.season);
        int target = Math.Max(1, _control.SdMaxTiles);
        int need = target - (crops + seedsInBag);
        if (need <= 0) yield break;
        if (p.Money < 20) yield break; // 连一包最便宜的种子都买不起就先不买

        // 营业时间（9:00-16:30）& 路能走通时，亲自走到鹈鹕镇皮埃尔的杂货店；
        // 否则先赊着店家的电话订购（仍然走商店自己的库存与扣款逻辑）。
        bool shopHours = Game1.timeOfDay >= 900 && Game1.timeOfDay <= 1630;
        bool canWalk = FindNextWarp(farm, "SeedShop") != null;
        if (shopHours && canWalk)
        {
            yield return GoToLocation("SeedShop");
        }
        bool inShop = Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == "SeedShop";
        if (inShop)
        {
            SetMode("shopping", "去皮埃尔杂货店", "到镇上啦！看看今天有什么种子～", "正在皮埃尔杂货店挑种子。");
        }
        else if (Game1.currentLocation?.NameOrUniqueName != "Farm")
        {
            yield return GoToLocation("Farm");
        }
        yield return WaitPlayerFree(240);

        SetMode("shopping", "买种子", "盘算一下钱包……买哪种种子最划算呢？", "正在挑选当季种子。");
        if (!Utility.TryOpenShopMenu("SeedShop", (string)null))
        {
            WarnOnce("shop_open", "打不开皮埃尔的种子商店（可能被节日/剧情占用）。");
            if (!inShop) yield break;
            yield return GoToLocation("Farm");
            yield break;
        }
        yield return WaitTicks(20);
        var menu = Game1.activeClickableMenu as ShopMenu;
        if (menu == null)
        {
            if (inShop) yield return GoToLocation("Farm");
            yield break;
        }

        // 挑当季、非藤架、最便宜的种子
        Object? pick = null;
        int pickPrice = int.MaxValue;
        foreach (var kv in menu.itemPriceAndStock)
        {
            if (kv.Key is not Object o) continue;
            if (o.Category != Object.SeedsCategory) continue;
            if (o.Stack <= 0) continue;
            if (kv.Value == null) continue;
            int price = kv.Value.Price;
            if (price <= 0 || kv.Value.Stock == 0) continue;
            if (!GameUtil.IsGoodSeedForSeason(o.ItemId, Game1.season, out _)) continue;
            if (price < pickPrice) { pickPrice = price; pick = o; }
        }

        if (pick != null && pickPrice < int.MaxValue)
        {
            // 前期把几乎全部积蓄拿去再投资买种子（不然穷的时候永远买不起）；钱多时再留 30 金零花钱
            int reserve = p.Money >= 200 ? 30 : 0;
            int budget = Math.Max(0, p.Money - reserve);
            var info = menu.itemPriceAndStock[pick];
            int stock = info.Stock == int.MaxValue ? 9999 : Math.Max(0, info.Stock);
            int count = Math.Min(need, Math.Min(stock, budget / pickPrice));
            // 背包最多放得下多少（粗略按 999 堆叠）
            if (count > 0)
            {
                string seedName = pick.DisplayName;
                string harvestName = GameUtil.HarvestNameForSeed(pick.ItemId, Game1.season);
                bool ok = TryPurchaseFromShop(menu, pick, count);
                if (ok)
                {
                    Day.SeedsBought += count;
                    _pet.OnSeedsBought(seedName, count, count * pickPrice);
                    Log("shop", $"在皮埃尔杂货店买了 {count} 包「{seedName}」（{pickPrice} 金/包，共 {count * pickPrice} 金），准备种{harvestName}！");
                }
                else
                {
                    WarnOnce("shop_buy_fail", "种子购买失败（商店逻辑没有按预期工作）。");
                }
            }
        }
        else
        {
            _log.Add("shop", "皮埃尔今天没有适合当季种的种子（冬天外面种不了地）。");
        }
        yield return WaitTicks(50);
        if (Game1.activeClickableMenu != null)
        {
            Game1.exitActiveMenu();
            yield return WaitTicks(20);
        }
        if (inShop || Game1.currentLocation?.NameOrUniqueName == "SeedShop")
        {
            yield return GoToLocation("Farm");
        }
    }

    private static int CountPlantableSeeds(Farmer p, Season season)
    {
        int total = 0;
        foreach (var it in p.Items)
        {
            if (it is Object o && o.Category == Object.SeedsCategory && o.Stack > 0)
            {
                if (GameUtil.IsGoodSeedForSeason(o.ItemId, season, out _)) total += o.Stack;
                else if (o.ItemId == "770") total += o.Stack; // 混合种子也能种
            }
        }
        return total;
    }

    private static MethodInfo? _tryPurchaseMethod;

    /// <summary>用游戏 ShopMenu 自己的购买逻辑：扣钱、检查库存、把买到的东西放进背包。</summary>
    private static bool TryPurchaseFromShop(ShopMenu menu, ISalable item, int count)
    {
        try
        {
            _tryPurchaseMethod ??= typeof(ShopMenu).GetMethod("tryToPurchaseItem", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_tryPurchaseMethod == null) return false;
            int moneyBefore = Game1.player.Money;
            int stackBefore = CountItem(Game1.player, item.QualifiedItemId);
            object? removed = _tryPurchaseMethod.Invoke(menu, new object?[] { item, null, count, 0, 0 });
            // 购买后物品在「鼠标上」(heldItem)，把它放进背包
            if (menu.heldItem is Item bought)
            {
                menu.heldItem = null;
                var leftover = Game1.player.addItemToInventory(bought);
                if (leftover != null)
                {
                    // 背包满了：剩下的放地上
                    Game1.createItemDebris(leftover, Game1.player.Position, Game1.player.FacingDirection, Game1.player.currentLocation);
                }
            }
            if (removed is true)
            {
                menu.itemPriceAndStock.Remove(item);
                menu.forSale.Remove(item);
            }
            int stackAfter = CountItem(Game1.player, item.QualifiedItemId);
            return stackAfter > stackBefore || Game1.player.Money < moneyBefore;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("shop-buy", "tryToPurchaseItem failed: " + (ex.InnerException ?? ex).Message, LogLevel.Warn);
            return false;
        }
    }

    private static int CountItem(Farmer p, string qualifiedId)
    {
        int total = 0;
        foreach (var it in p.Items)
            if (it != null && it.QualifiedItemId == qualifiedId) total += it.Stack;
        return total;
    }

    // =====================================================================
    // 3) 浇水
    // =====================================================================

    private IEnumerator WaterAll()
    {
        var farm = Game1.getFarm();
        var can = GameUtil.FindWateringCan(Game1.player);
        if (can == null) { WarnOnce("no_can", "背包里找不到喷壶，浇不了水。"); yield break; }
        int guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 500 && Context.IsWorldReady)
        {
            var p = Game1.player;
            if (MustStopCore()) yield break;
            if (p.Stamina <= 6)
            {
                yield return TryEatFood(force: true);
                if (p.Stamina <= 6) yield break;
            }
            var targets = new List<(Vector2 tile, float dist)>();
            foreach (var (tile, soil0) in GameUtil.AllSoil(farm))
            {
                if (soil0.crop == null) continue;
                if (soil0.isWatered()) continue;
                if (_floorBlocked.Contains("w" + (int)tile.X + "," + (int)tile.Y)) continue;
                bool needs = false;
                try { needs = soil0.needsWatering(); } catch { }
                if (!needs) continue;
                targets.Add((tile, Dist(tile)));
            }
            if (targets.Count == 0) break;
            targets.Sort((a, b) => a.dist.CompareTo(b.dist));
            var target = targets[0];
            var key = "w" + (int)target.tile.X + "," + (int)target.tile.Y;
            if (!_floorBlocked.Add(key)) continue;

            if (can.WaterLeft <= 0 && !can.IsBottomless)
            {
                yield return RefillWateringCan(can);
                if (can.WaterLeft <= 0) { WarnOnce("refill_fail", "找不到能打水的地方，浇不了水。"); yield break; }
            }

            SetMode("watering", "浇水", WaterThoughts[(_tickCounter / 11) % WaterThoughts.Length], $"正在给作物浇水（今日已浇 {Day.Watered} 格，水壶 {can.WaterLeft}/{can.waterCanMax}）");
            TaskKind = "watering"; TaskLabel = "浇水"; TaskDone = Day.Watered; TaskTotal = Day.Watered + targets.Count;

            yield return WalkNear(new Point((int)target.tile.X, (int)target.tile.Y));
            if (!_lastWalkOk) continue;
            if (!farm.terrainFeatures.TryGetValue(target.tile, out var tf) || tf is not HoeDirt soil2) continue;
            if (soil2.crop == null || soil2.isWatered()) continue;

            yield return SwingToolAt(new Point((int)target.tile.X, (int)target.tile.Y), can);
            if (soil2.isWatered())
            {
                Day.Watered++;
                _pet.OnWatered();
            }
        }
    }

    private IEnumerator RefillWateringCan(WateringCan can)
    {
        var farm = Game1.getFarm();
        var p = Game1.player;
        SetMode("watering", "打水", "水壶空啦，去池塘打点水～", "正在找最近的水源给喷壶补水。");
        // 在农场里找最近的水边
        Point me = p.TilePoint;
        (Point stand, Point water)? best = null;
        int bestD = int.MaxValue;
        int radius = 40;
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                int x = farm.GetMainFarmHouseEntry().X + dx;
                int y = farm.GetMainFarmHouseEntry().Y + dy;
                if (!farm.isTileOnMap(x, y)) continue;
                if (!farm.CanRefillWateringCanOnTile(x, y)) continue;
                // 水格本身不能站，找相邻可站的格子
                foreach (var nb in TilePath.Neighbors4(new Point(x, y)))
                {
                    if (!TilePath.IsWalkable(farm, nb)) continue;
                    int d = Math.Abs(nb.X - me.X) + Math.Abs(nb.Y - me.Y);
                    if (d < bestD) { bestD = d; best = (nb, new Point(x, y)); }
                }
            }
        }
        if (best == null) yield break;
        yield return WalkOnto(best.Value.stand);
        if (!_lastWalkOk) yield break;
        // 站到水边后若不在相邻格（比如站在岸上但目标水格不是四邻），换一个相邻格
        if (!GameUtil.IsAdjacent(p.TilePoint, best.Value.water))
        {
            yield return WalkNear(best.Value.water);
            if (!_lastWalkOk) yield break;
        }
        yield return SwingToolAt(best.Value.water, can);
        yield return WaitTicks(4);
    }

    // =====================================================================
    // 4) 开垦 + 播种
    // =====================================================================

    private IEnumerator TillAndPlant()
    {
        var farm = Game1.getFarm();
        int guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 400 && Context.IsWorldReady)
        {
            if (MustStopCore()) yield break;

            // 先种已有的空耕地
            var empty = new List<(Vector2 tile, float dist)>();
            foreach (var (tile, soil) in GameUtil.AllSoil(farm))
                if (soil.crop == null && !_floorBlocked.Contains("p" + (int)tile.X + "," + (int)tile.Y)) empty.Add((tile, Dist(tile)));
            var seeds = FindBestSeed(Game1.player, Game1.season);
            if (seeds != null && empty.Count > 0)
            {
                empty.Sort((a, b) => a.dist.CompareTo(b.dist));
                var target = empty[0];
                var key = "p" + (int)target.tile.X + "," + (int)target.tile.Y;
                if (!_floorBlocked.Add(key)) continue;
                SetMode("planting", "播种", "一颗一颗埋进土里，快快发芽吧～", $"正在播种 {seeds.DisplayName}（今日已种 {Day.Planted} 格）");
                TaskKind = "planting"; TaskLabel = "播种"; TaskDone = Day.Planted; TaskTotal = Day.Planted + Math.Min(empty.Count, seeds.Stack);
                yield return WalkNear(new Point((int)target.tile.X, (int)target.tile.Y), includeSelf: true);
                if (!_lastWalkOk) continue;
                if (!GameUtil.SelectItem(Game1.player, seeds)) continue;
                if (seeds.Stack <= 0) continue;
                // 用游戏自己的「放置物品」逻辑：范围、季节、扣种子、联机都由它处理
                bool placed = Utility.tryToPlaceItem(farm, seeds, (int)target.tile.X * 64 + 32, (int)target.tile.Y * 64 + 32);
                if (placed && farm.terrainFeatures.TryGetValue(target.tile, out var tf) && tf is HoeDirt { crop: not null })
                {
                    Day.Planted++;
                    _pet.OnSeedPlanted(seeds.DisplayName, 1);
                }
                yield return WaitTicks(5);
                continue;
            }

            // 没有空耕地了：如果手里还有种子、允许开垦，就用锄头开新地
            if (seeds == null) yield break;
            if (!_control.SdAutoClear) yield break;
            int totalField = 0;
            foreach (var (_, soil) in GameUtil.AllSoil(farm)) { if (soil.crop != null || true) totalField++; }
            if (totalField >= Math.Max(1, _control.SdMaxTiles)) yield break;
            var hoe = GameUtil.FindHoe(Game1.player);
            if (hoe == null) { WarnOnce("no_hoe", "背包里找不到锄头，没法开垦新地。"); yield break; }
            if (Game1.player.Stamina <= 10)
            {
                yield return TryEatFood(force: true);
                if (Game1.player.Stamina <= 10) yield break;
            }
            var spot = FindTillSpot(farm, seeds);
            if (spot == null) { WarnOnce("no_till_spot", "附近找不到能开垦的空地了。"); yield break; }
            var tkey = "t" + spot.Value.X + "," + spot.Value.Y;
            _floorBlocked.Add(tkey);
            SetMode("tilling", "开垦", "嘿咻！把这块地翻一翻，又能多长几棵菜～", $"正在开垦新耕地（今日已开垦 {Day.Tilled} 格）");
            TaskKind = "tilling"; TaskLabel = "开垦"; TaskDone = Day.Tilled; TaskTotal = Day.Tilled + 1;
            yield return WalkNear(spot.Value);
            if (!_lastWalkOk) continue;
            yield return SwingToolAt(spot.Value, hoe);
            if (farm.terrainFeatures.TryGetValue(new Vector2(spot.Value.X, spot.Value.Y), out var ntf) && ntf is HoeDirt { crop: null })
            {
                Day.Tilled++;
                Log("till", $"开垦了一块新耕地（今日第 {Day.Tilled} 块）。");
            }
        }
    }

    private static Object? FindBestSeed(Farmer p, Season season)
    {
        Object? mixed = null;
        foreach (var it in p.Items)
        {
            if (it is not Object o || o.Category != Object.SeedsCategory || o.Stack <= 0) continue;
            if (GameUtil.IsGoodSeedForSeason(o.ItemId, season, out _)) return o;
            if (o.ItemId == "770" && mixed == null) mixed = o;
        }
        return mixed;
    }

    /// <summary>菜地的中心：农舍门口往南偏几格的固定区域（清理杂物时优先清理这一片）。</summary>
    private static Point FieldAnchor(Farm farm)
    {
        var entry = farm.GetMainFarmHouseEntry();
        return new Point(entry.X + 1, entry.Y + 7);
    }

    /// <summary>在农场里找一块适合新开垦的格子：可挖掘、没东西挡、优先贴着已有耕地/菜地中心。</summary>
    private Point? FindTillSpot(Farm farm, Object seeds)
    {
        var entry = farm.GetMainFarmHouseEntry();
        Point anchor = FieldAnchor(farm);
        // 已有耕地较多时，以耕地平均位置为锚点，让菜地连成一片
        int sx = 0, sy = 0, n = 0;
        foreach (var (tile, _) in GameUtil.AllSoil(farm)) { sx += (int)tile.X; sy += (int)tile.Y; n++; }
        if (n >= 6) anchor = new Point(sx / n, sy / n);

        Point? best = null;
        int bestScore = int.MaxValue;
        for (int dy = -14; dy <= 14; dy++)
        {
            for (int dx = -14; dx <= 14; dx++)
            {
                int x = anchor.X + dx, y = anchor.Y + dy;
                var tile = new Point(x, y);
                if (_floorBlocked.Contains("t" + x + "," + y)) continue;
                if (!IsTillable(farm, tile)) continue;
                // 周围至少有一个可站的格子
                bool hasStand = false;
                foreach (var nb in TilePath.Neighbors4(tile))
                    if (TilePath.IsWalkable(farm, nb)) { hasStand = true; break; }
                if (!hasStand) continue;
                // 离农舍门至少 6 格，避免堵门
                int doorDist = Math.Abs(x - entry.X) + Math.Abs(y - entry.Y);
                if (doorDist < 6) continue;
                // 不选传送点附近
                bool nearWarp = false;
                foreach (var w in farm.warps)
                    if (Math.Abs(w.X - x) + Math.Abs(w.Y - y) <= 2) { nearWarp = true; break; }
                if (nearWarp) continue;
                int score = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(x - anchor.X) * 2;
                // 贴着已有耕地的格子强烈加分（连成片、好浇水）
                int adjField = 0;
                foreach (var nb in TilePath.Neighbors4(tile))
                    if (farm.terrainFeatures.TryGetValue(new Vector2(nb.X, nb.Y), out var nf) && nf is HoeDirt hd && !(hd.crop?.raisedSeeds.Value ?? false)) adjField++;
                score -= adjField * 4;
                if (score < bestScore) { bestScore = score; best = tile; }
            }
        }
        return best;
    }

    private static bool IsTillable(Farm farm, Point tile)
    {
        if (!farm.isTileOnMap(tile.X, tile.Y)) return false;
        try
        {
            if (farm.doesTileHaveProperty(tile.X, tile.Y, "Diggable", "Back") == null) return false;
            if (farm.terrainFeatures.ContainsKey(new Vector2(tile.X, tile.Y))) return false;
            if (farm.objects.ContainsKey(new Vector2(tile.X, tile.Y))) return false;
            if (farm.IsTileBlockedBy(new Vector2(tile.X, tile.Y), CollisionMask.All & ~CollisionMask.Farmers & ~CollisionMask.Characters, CollisionMask.All)) return false;
            return true;
        }
        catch { return false; }
    }

    // =====================================================================
    // 5) 动物
    // =====================================================================

    private IEnumerator CareForAnimals()
    {
        var farm = Game1.getFarm();
        int guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 40 && Context.IsWorldReady)
        {
            if (Game1.timeOfDay >= 1900 || ShouldWrapUp()) yield break;
            FarmAnimal? target = null;
            float bestD = float.MaxValue;
            foreach (var animal in farm.animals.Values)
            {
                if (animal == null) continue;
                if (animal.wasPet.Value || animal.wasAutoPet.Value) continue;
                float d = Dist(animal.TilePoint.ToVector2());
                if (d < bestD) { bestD = d; target = animal; }
            }
            if (target == null) break;
            var atile = target.TilePoint;
            var key = atile.X + "," + atile.Y;
            if (!_floorBlocked.Add(key)) break;
            SetMode("animals", "照顾动物", "小宝贝们，来摸摸头～今天也要开开心心呀！", $"正在去找 {target.displayName} 摸摸头。");
            yield return WalkNear(atile, includeSelf: true);
            if (!_lastWalkOk) continue;
            if (target.wasPet.Value || target.wasAutoPet.Value) continue;
            // 动物可能走开了：距离 1 格以内才能摸
            var pt = Game1.player.TilePoint;
            if (Math.Abs(pt.X - target.TilePoint.X) > 1 || Math.Abs(pt.Y - target.TilePoint.Y) > 1) continue;
            int before = target.friendshipTowardFarmer.Value;
            int wait = 0;
            while (Game1.player.movementDirections.Count > 0 || !Game1.player.CanMove) { if (wait++ > 60) break; yield return null; }
            try { target.pet(Game1.player); } catch { }
            yield return WaitTicks(14);
            if (target.wasPet.Value)
            {
                Day.AnimalsPetted++;
                _pet.OnAnimalPetted(target.displayName);
                Log("animal", $"摸了摸 {target.displayName}，它开心地叫了一声～");
            }
            if (Game1.activeClickableMenu != null) { Game1.exitActiveMenu(); yield return WaitTicks(10); }
        }
    }

    // =====================================================================
    // 6) 觅食 / 砍树 / 清杂物
    // =====================================================================

    private IEnumerator ForageAndTrees()
    {
        var farm = Game1.getFarm();
        // 6.1 地上的觅食物 / 掉落物
        int guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 80 && Context.IsWorldReady && !ShouldWrapUp())
        {
            Object? pick = null;
            Point pickTile = default;
            float bestD = float.MaxValue;
            foreach (var kv in farm.objects.Pairs)
            {
                if (!GameUtil.IsPickupObject(farm, kv.Key, kv.Value)) continue;
                float d = Math.Abs(kv.Key.X - Game1.player.TilePoint.X) + Math.Abs(kv.Key.Y - Game1.player.TilePoint.Y);
                if (kv.Key.X < 1 || kv.Key.Y < 1) continue;
                if (_floorBlocked.Contains("f" + (int)kv.Key.X + "," + (int)kv.Key.Y)) continue;
                if (d < bestD && d < 60) { bestD = d; pick = kv.Value; pickTile = new Point((int)kv.Key.X, (int)kv.Key.Y); }
            }
            if (pick == null) break;
            var key = "f" + pickTile.X + "," + pickTile.Y;
            if (!_floorBlocked.Add(key)) continue;
            string itemName = pick.DisplayName;
            SetMode("foraging", "采集", "咦，地上有好东西！捡起来捡起来～", $"正在捡起 {itemName}（今日已采集 {Day.Foraged} 件）。");
            yield return WalkNear(pickTile, includeSelf: true);
            if (!_lastWalkOk) continue;
            // 站到旁边后用游戏自己的交互（checkAction）捡起
            bool got = false;
            for (int i = 0; i < 3 && !got; i++)
            {
                try { got = Game1.tryToCheckAt(new Vector2(pickTile.X, pickTile.Y), Game1.player); } catch { }
                yield return WaitTicks(6);
                if (!farm.objects.ContainsKey(new Vector2(pickTile.X, pickTile.Y))) got = true;
            }
            if (got && !farm.objects.ContainsKey(new Vector2(pickTile.X, pickTile.Y)))
            {
                Day.Foraged++;
                _pet.OnForaged(itemName);
            }
            yield return WaitTicks(2);
        }

        // 6.2 砍树（只砍房子附近已经长大的树；平时一天最多两棵，主线建造收集包缺木头时多砍几棵，留够体力）
        if (!_control.SdAutoForage) yield break;
        int treesToday = 0;
        int treeCap = (_control.SdAutoStory && StoryCcUnlocked() && NeedWoodForConstructionBundle()) ? 6 : 2;
        guard = 0;
        _floorBlocked.Clear();
        while (guard++ < 24 && Context.IsWorldReady && !ShouldWrapUp() && treesToday < treeCap)
        {
            var axe = GameUtil.FindAxe(Game1.player);
            if (axe == null) break;
            if (Game1.player.Stamina < 70)
            {
                yield return TryEatFood();
                if (Game1.player.Stamina < 45) break;
            }
            Tree? tree = null;
            Point treeTile = default;
            float bestD = float.MaxValue;
            var entry = farm.GetMainFarmHouseEntry();
            int maxFromHome = treeCap > 2 ? 400 : 60; // 主线缺木头时全农场找大树（平时只砍房子附近的，不跑太远）
            foreach (var kv in farm.terrainFeatures.Pairs)
            {
                if (kv.Value is not Tree t) continue;
                if (t.stump.Value || t.growthStage.Value < 3) continue;
                var tp = new Point((int)kv.Key.X, (int)kv.Key.Y);
                if (_floorBlocked.Contains("tree" + tp.X + "," + tp.Y)) continue;
                int fromHome = Math.Abs(tp.X - entry.X) + Math.Abs(tp.Y - entry.Y);
                if (fromHome > maxFromHome) continue;
                float d = Math.Abs(kv.Key.X - Game1.player.TilePoint.X) + Math.Abs(kv.Key.Y - Game1.player.TilePoint.Y);
                if (d < bestD) { bestD = d; tree = t; treeTile = tp; }
            }
            if (tree == null) break;
            var key = "tree" + treeTile.X + "," + treeTile.Y;
            if (!_floorBlocked.Add(key)) break;
            SetMode("chopping", "砍树", "嘿哟！嘿哟！木头可是很重要的材料～", $"正在砍树（今日第 {treesToday + 1} 棵）。");
            TaskKind = "chopping"; TaskLabel = "砍树"; TaskDone = treesToday; TaskTotal = treesToday + 1;

            int hits = 0;
            while (hits++ < 14 && Context.IsWorldReady)
            {
                // 砍树很花时间：到了收工时间就别再一棵棵硬砍下去（不然会占用一整个下午做任务/下矿的时间）
                if (ShouldWrapUp()) break;
                if (!farm.terrainFeatures.TryGetValue(new Vector2(treeTile.X, treeTile.Y), out var tf) || tf is not Tree curTree) break;
                if (curTree.stump.Value) break;
                if (Game1.player.Stamina < 16) break;
                yield return WalkNear(treeTile);
                if (!_lastWalkOk) break;
                yield return SwingToolAt(treeTile, axe);
                if (farm.terrainFeatures.TryGetValue(new Vector2(treeTile.X, treeTile.Y), out var tf2) && tf2 is Tree t2 && t2.stump.Value)
                {
                    Day.TreesChopped++;
                    treesToday++;
                    _pet.OnTreeChopped();
                    Log("tree", $"砍倒了一棵树！今日已砍 {treesToday} 棵。");
                    // 走过去把掉落的木头捡起来
                    yield return WaitTicks(30);
                    yield return CollectNearbyDrops(farm, treeTile, "wood");
                    break;
                }
                if (!farm.terrainFeatures.ContainsKey(new Vector2(treeTile.X, treeTile.Y))) break;
            }
            yield return WaitTicks(6);
        }
    }

    private IEnumerator CollectNearbyDrops(Farm farm, Point around, string kind)
    {
        for (int round = 0; round < 6; round++)
        {
            Object? drop = null;
            Point dropTile = default;
            float bestD = float.MaxValue;
            foreach (var kv in farm.objects.Pairs)
            {
                if (kv.Value == null || !kv.Value.IsSpawnedObject) continue;
                float d = Math.Abs(kv.Key.X - around.X) + Math.Abs(kv.Key.Y - around.Y);
                if (d > 5) continue;
                float dp = Math.Abs(kv.Key.X - Game1.player.TilePoint.X) + Math.Abs(kv.Key.Y - Game1.player.TilePoint.Y);
                if (dp < bestD) { bestD = dp; drop = kv.Value; dropTile = new Point((int)kv.Key.X, (int)kv.Key.Y); }
            }
            if (drop == null) break;
            string id = drop.ItemId;
            yield return WalkNear(dropTile, includeSelf: true);
            if (!_lastWalkOk) break;
            for (int i = 0; i < 3; i++)
            {
                try { Game1.tryToCheckAt(new Vector2(dropTile.X, dropTile.Y), Game1.player); } catch { }
                yield return WaitTicks(4);
                if (!farm.objects.ContainsKey(new Vector2(dropTile.X, dropTile.Y))) break;
            }
            yield return WaitTicks(2);
            if (drop != null)
            {
                if (drop.ItemId == "388" || drop.ItemId == "709") { Day.Wood += drop.Stack; _pet.OnCleared("wood", drop.Stack); }
                else if (drop.ItemId == "390") { Day.Stone += drop.Stack; _pet.OnCleared("stone", drop.Stack); }
                else { Day.Foraged += drop.Stack; _pet.OnForaged(drop.DisplayName, drop.Stack); }
            }
        }
    }

    private IEnumerator ClearDebris()
    {
        const int MaxClearPerDay = 300;
        var farm = Game1.getFarm();
        var entry = farm.GetMainFarmHouseEntry();
        var fieldAnchor = FieldAnchor(farm);
        var scythe = GameUtil.FindScythe(Game1.player);
        var axe = GameUtil.FindAxe(Game1.player);
        var pickaxe = GameUtil.FindPickaxe(Game1.player);
        int guard = 0;
        _floorBlocked.Clear();
        int clearedToday = 0, weedsToday = 0, grassToday = 0, twigsToday = 0, stonesToday = 0;
        int CountWeeds()
        {
            int n = 0;
            foreach (var kv in farm.objects.Pairs)
            {
                var o = kv.Value;
                if (o == null) continue;
                try { if (o.IsWeeds()) n++; } catch { }
            }
            return n;
        }
        int CountGrass()
        {
            int n = 0;
            foreach (var kv in farm.terrainFeatures.Pairs)
            {
                if (kv.Value is Grass) n++;
            }
            return n;
        }
        int weedsLeft = CountWeeds();
        int grassLeft = CountGrass();
        // 农场被杂草/野草盖住时：优先用镰刀割（不耗体力），并把可选零活的收工时间放宽到 20:00，
        // 先把地清出来再恢复钓鱼；只剩零星杂草/野草后才把树枝、石头一起清。
        // 注意：秋季满地金黄色的「野草」不在 objects 里，而是 terrainFeatures 里的 Grass（1~4 簇，普通镰刀每挥一次 -1 簇，减到 0 才消失）。
        bool scytheWork = weedsLeft >= 30 || grassLeft >= 30;
        bool ClearTimeUp()
        {
            if (Game1.timeOfDay >= 2200) return true;
            if (Game1.player.Stamina <= 12) return true;
            int wrap = scytheWork ? Math.Max(SleepTargetTime(), 2000) : SleepTargetTime();
            return Game1.timeOfDay >= wrap;
        }
        while (guard++ < 420 && Context.IsWorldReady && !ClearTimeUp())
        {
            if (clearedToday >= MaxClearPerDay) break;
            if (Game1.player.Stamina < 25)
            {
                yield return TryEatFood();
                if (Game1.player.Stamina < 14) break;
            }
            // 优先用镰刀清理时：对象杂物里只挑杂草（树枝/石头先放着），地形上的野草 Grass 照样割
            bool skipNonWeedObjects = scytheWork && (weedsLeft >= 8 || grassLeft >= 8);
            // 扫描整张农场地图找最近的杂物（对象杂草/树枝/石头 + 地形野草 Grass）
            Object? debris = null;
            Point dTile = default;
            string kind = "";
            float bestD = float.MaxValue;
            foreach (var kv in farm.objects.Pairs)
            {
                var o = kv.Value;
                if (o == null || !GameUtil.IsDebrisObject(o)) continue;
                var tp = new Point((int)kv.Key.X, (int)kv.Key.Y);
                if (_floorBlocked.Contains("d" + tp.X + "," + tp.Y)) continue;
                string k = GameUtil.DebrisKind(o);
                if (skipNonWeedObjects && k != "weeds") continue;
                int fromHome = Math.Abs(tp.X - entry.X) + Math.Abs(tp.Y - entry.Y);
                // 别清传送点/出货箱旁边的关键格子
                bool nearWarp = false;
                foreach (var w in farm.warps)
                    if (Math.Abs(w.X - tp.X) + Math.Abs(w.Y - tp.Y) <= 1) { nearWarp = true; break; }
                if (nearWarp) continue;
                // 菜地附近的杂物优先清理，好让菜地连成片；其余按离玩家/农舍远近排序
                bool inFieldZone = Math.Abs(tp.X - fieldAnchor.X) <= 7 && tp.Y >= fieldAnchor.Y - 4 && tp.Y <= fieldAnchor.Y + 7;
                float d = Math.Abs(kv.Key.X - Game1.player.TilePoint.X) + Math.Abs(kv.Key.Y - Game1.player.TilePoint.Y) + fromHome * 0.05f - (inFieldZone ? 6f : 0f);
                if (d < bestD) { bestD = d; debris = o; dTile = tp; kind = k; }
            }
            if (scythe != null)
            {
                foreach (var kv in farm.terrainFeatures.Pairs)
                {
                    if (kv.Value is not Grass) continue;
                    var tp = new Point((int)kv.Key.X, (int)kv.Key.Y);
                    if (_floorBlocked.Contains("d" + tp.X + "," + tp.Y)) continue;
                    int fromHome = Math.Abs(tp.X - entry.X) + Math.Abs(tp.Y - entry.Y);
                    bool nearWarp = false;
                    foreach (var w in farm.warps)
                        if (Math.Abs(w.X - tp.X) + Math.Abs(w.Y - tp.Y) <= 1) { nearWarp = true; break; }
                    if (nearWarp) continue;
                    bool inFieldZone = Math.Abs(tp.X - fieldAnchor.X) <= 7 && tp.Y >= fieldAnchor.Y - 4 && tp.Y <= fieldAnchor.Y + 7;
                    float d = Math.Abs(kv.Key.X - Game1.player.TilePoint.X) + Math.Abs(kv.Key.Y - Game1.player.TilePoint.Y) + fromHome * 0.05f - (inFieldZone ? 6f : 0f) + 0.5f;
                    if (d < bestD) { bestD = d; debris = null; dTile = tp; kind = "grass"; }
                }
            }
            bool hasTarget = debris != null || kind == "grass";
            if (!hasTarget)
            {
                // 能清到的杂草/野草都清完了（剩下的都在进不去的角落）：改为混合清理树枝/石头
                if (scytheWork) { scytheWork = false; continue; }
                break;
            }
            var key = "d" + dTile.X + "," + dTile.Y;
            if (!_floorBlocked.Add(key)) continue;

            Tool? tool = kind switch
            {
                "twig" => axe,
                "stone" => pickaxe,
                _ => scythe ?? (Tool?)axe ?? pickaxe
            };
            if (tool == null) continue;
            string toolName = kind == "twig" ? "树枝" : kind == "stone" ? "石头" : kind == "grass" ? "野草" : "杂草";
            string thought = kind == "grass" ? "野草长得比鱼鱼还高啦，看鱼鱼割割割～"
                : kind == "weeds" ? "杂草快把农场盖住啦，看鱼鱼割割割～"
                : "杂草和石头真碍事，统统清理掉！";
            SetMode("clearing", "清理农场", thought, $"正在清理{toolName}（今日已清 {clearedToday} 处，剩余杂草 {Math.Max(0, weedsLeft)} 棵、野草 {Math.Max(0, grassLeft)} 丛）。");
            TaskKind = "clearing"; TaskLabel = "清理杂物"; TaskDone = clearedToday; TaskTotal = clearedToday + 1;

            int hits = 0;
            bool removed = false;
            while (hits++ < 6 && Context.IsWorldReady)
            {
                if (kind == "grass")
                {
                    // Grass 地形有 numberOfWeeds（1~4 簇）：普通镰刀每挥一次 -1 簇，减到 0 才会被移除，要一直挥到它消失
                    if (!farm.terrainFeatures.TryGetValue(new Vector2(dTile.X, dTile.Y), out var gtf) || gtf is not Grass) { removed = true; break; }
                }
                else if (!farm.objects.TryGetValue(new Vector2(dTile.X, dTile.Y), out var cur) || cur == null)
                {
                    removed = true; break;
                }
                yield return WalkNear(dTile);
                if (!_lastWalkOk) break;
                yield return SwingToolAt(dTile, tool);
                yield return WaitTicks(3);
                if (kind == "grass")
                {
                    if (!farm.terrainFeatures.ContainsKey(new Vector2(dTile.X, dTile.Y))) { removed = true; break; }
                }
                else if (!farm.objects.ContainsKey(new Vector2(dTile.X, dTile.Y))) { removed = true; break; }
            }
            if (removed)
            {
                clearedToday++;
                Day.Cleared++;
                if (kind == "twig") { twigsToday++; Day.Wood++; _pet.OnCleared("wood", 1); }
                else if (kind == "stone") { stonesToday++; Day.Stone++; _pet.OnCleared("stone", 1); }
                else if (kind == "grass") { grassToday++; _pet.OnCleared("weeds", 1); }
                else { weedsToday++; _pet.OnCleared("weeds", 1); }
                if (kind != "grass")
                {
                    yield return WaitTicks(8);
                    yield return CollectNearbyDrops(farm, dTile, kind == "twig" ? "wood" : kind == "stone" ? "stone" : "fiber");
                }
                // 镰刀一挥会顺带割掉周围一片：按农场实际剩余数刷新
                weedsLeft = CountWeeds();
                grassLeft = CountGrass();
                scytheWork = weedsLeft >= 30 || grassLeft >= 30;
            }
        }
        if (clearedToday > 0) Log("clear", $"清理了 {clearedToday} 处杂物（杂草 {weedsToday}、野草 {grassToday} 丛、树枝 {twigsToday}、石头 {stonesToday}；木头 +{Day.Wood}、石头 +{Day.Stone}，农场还剩杂草 {CountWeeds()} 棵、野草 {CountGrass()} 丛）。");
    }

    // =====================================================================
    // 7) 出货
    // =====================================================================

    private static readonly HashSet<string> KeepIds = new()
    {
        "388", "390", "709", "771", "766" // 木头、石头、硬木、纤维、树液：留着以后盖东西
    };

    private IEnumerator ShipLoot()
    {
        var farm = Game1.getFarm();
        var p = Game1.player;
        // 先找有没有可卖的东西
        var toShip = new List<Item>();
        int edibleKept = 0;
        // 背包只剩 1 格空位时连能吃的、能卖的材料、树种子也先卖掉腾位置
        // （否则背包 12 格塞满后买不了种子、没地方放鱼竿和鱼获）
        bool lowBag = p.freeSpotsInInventory() <= 1;
        foreach (var it in p.Items)
        {
            if (it is not Object o || o.Stack <= 0) continue;
            if (o.bigCraftable.Value) continue; // 大件机器/家具（比如酿酒小桶）不拿去卖
            // 平时种子留着种；背包只剩 ≤1 格空位（lowBag）时连各类种子也一起卖掉腾位置，
            // 否则 12 格背包会被混合种子/花种卡满：买不了种子、也钓不了鱼（只剩 1 个空位会触发回场死循环）。
            if (o.Category == Object.SeedsCategory && !lowBag) continue;
            if (o.Category == -19) continue;
            if (!lowBag && KeepIds.Contains(o.ItemId)) continue;
            // 自动下矿时留着沙拉当矿工便当（别早上刚买完晚上又被卖掉，白亏差价）
            if (!lowBag && _control.SdAutoMine && o.ItemId == "196") continue;
            // 主线：还没捐的收集包物品留着，别卖掉
            if (!lowBag && IsStoryBundleItem(o)) continue;
            // 任务：任务需要的材料/交付物留着，别卖掉
            if (!lowBag && IsQuestNeededItem(o)) continue;
            if (o.questItem.Value) continue;
            long price = 0;
            try { price = o.sellToStorePrice(); } catch { }
            if (price <= 0) continue;
            // 能吃的留 3 个补体力（按个数，不是按堆数！以前保留 3 整堆导致一整背包防风草永远卖不出去）。
            // 如果一整堆超过 3 个，或者钱包见底，就直接整堆卖掉——不要试图拆堆（addItemToInventory 会把拆出来的又合并回原堆）。
            // 工匠产品（酒、果汁、奶酪等）是拿来卖钱的，不当零食留。
            bool keepFood = p.Money >= 100 && !lowBag;
            if (keepFood && o.Category != Object.artisanGoodsCategory && o.Edibility > 8 && edibleKept + o.Stack <= 3)
            {
                edibleKept += o.Stack;
                continue;
            }
            toShip.Add(o);
        }
        if (toShip.Count == 0) yield break;

        // 走到出货箱旁
        var bin = farm.buildings.FirstOrDefault(b => b.buildingType.Value == "Shipping Bin");
        Point? standTarget = null;
        if (bin != null)
        {
            Point binTile = new Point(bin.tileX.Value, bin.tileY.Value);
            // 出货箱占 2x1，选一个相邻可站的格子
            var candidates = new List<Point>();
            foreach (var nb in TilePath.Neighbors4(binTile))
                if (TilePath.IsWalkable(farm, nb)) candidates.Add(nb);
            candidates.AddRange(TilePath.Neighbors4(new Point(binTile.X + 1, binTile.Y)).Where(nb => TilePath.IsWalkable(farm, nb)));
            if (candidates.Count > 0)
            {
                candidates.Sort((a, b) => (Math.Abs(a.X - p.TilePoint.X) + Math.Abs(a.Y - p.TilePoint.Y)).CompareTo(Math.Abs(b.X - p.TilePoint.X) + Math.Abs(b.Y - p.TilePoint.Y)));
                standTarget = candidates[0];
            }
        }
        SetMode("shipping", "出货", "今天的收获统统换成金币吧！叮当叮当～", $"正把 {toShip.Count} 种收获放进出货箱。");
        if (standTarget != null)
        {
            yield return WalkOnto(standTarget.Value);
            if (bin != null)
            {
                var entry = farm.GetMainFarmHouseEntry();
                int dir = TilePath.DirTo(p.TilePoint, new Point(bin.tileX.Value, bin.tileY.Value));
                if (dir >= 0) p.FacingDirection = dir;
                yield return null;
            }
        }
        int shipped = 0, value = 0, count = 0;
        for (int i = 0; i < p.Items.Count; i++)
        {
            var it = p.Items[i];
            if (it == null || !toShip.Contains(it)) continue;
            long price = 0;
            int stack = it.Stack;
            string name = it.DisplayName;
            try { price = it.sellToStorePrice(); } catch { }
            try { farm.shipItem(it, p); } catch { }
            if (!p.Items.Contains(it))
            {
                shipped++; count += stack; value += (int)price * stack;
                yield return WaitTicks(3);
            }
        }
        if (shipped > 0)
        {
            Day.ShippedCount += count;
            Day.ShippedValue += value;
            _pet.OnShipped(count, value);
            Log("ship", $"把 {shipped} 种共 {count} 件收获放进了出货箱（预计能卖 {value} 金），今晚结算！");
        }
        yield return WaitTicks(6);
    }

    // =====================================================================
    // 9) 钓鱼：农活干完去农场池塘钓鱼赚钱
    // =====================================================================

    /// <summary>背包里找鱼竿；没有就给一根竹鱼竿（走正常入包逻辑，背包满则拿不到）。</summary>
    private FishingRod? EnsureFishingRod(Farmer p)
    {
        foreach (var it in p.Items)
            if (it is FishingRod existing) return existing;
        FishingRod? rod = null;
        try { rod = ItemRegistry.Create("(T)BambooPole") as FishingRod; } catch { }
        if (rod == null)
        {
            try { rod = new FishingRod(0); } catch { }
        }
        if (rod == null) return null;
        if (!p.addItemToInventoryBool(rod))
        {
            WarnOnce("fish_rod_full", "背包满啦，鱼竿塞不进去……");
            return null;
        }
        Log("fish", "鱼鱼还没有鱼竿，先拿一根竹鱼竿去池塘试试手！", true);
        return rod;
    }

    /// <summary>模拟原版 FishingRod 抛竿落点：以站位格为基准，返回鱼钩落在面前第几格（dir=0上 1右 2下 3左）。</summary>
    private static int SimulateCastTileOffset(int dir, float power, int added)
    {
        const int baseTile = 100;
        float sx = baseTile * 64 + 32, sy = baseTile * 64 + 32;
        float bx = sx, by = sy;
        if (dir == 1 || dir == 3)
        {
            float num = Math.Max(128f, power * (added + 4) * 64f);
            num -= 8f;
            bx = sx + (dir == 1 ? 1f : -1f) * num;
        }
        else
        {
            float d = Math.Max(128f, power * (added + 3) * 64f);
            by = dir == 2 ? sy + d : sy - d;
        }
        int tx = (int)(bx / 64f), ty = (int)(by / 64f);
        return dir == 0 ? baseTile - ty : dir == 2 ? ty - baseTile : dir == 1 ? tx - baseTile : baseTile - tx;
    }

    private static int FishingAddedDistance(int fishingLevel)
    {
        if (fishingLevel >= 15) return 4;
        if (fishingLevel >= 8) return 3;
        if (fishingLevel >= 4) return 2;
        if (fishingLevel >= 1) return 1;
        return 0;
    }

    /// <summary>
    /// 扫描当前地图生成所有可用的抛竿方案：站到岸边可站人格、面朝 4 个方向，在可达距离（2~4 格）内
    /// 找合法可钓水格，并算出该距离对应的蓄力值（0 蓄力=近处 2 格）。越深的水（distanceToLand 越大）越优先。
    /// </summary>
    private static List<(Point stand, int dir, int tiles, float power, int depth)> FindCastOptions(GameLocation location, int added)
    {
        var options = new List<(Point stand, int dir, int tiles, float power, int depth)>();
        var seen = new HashSet<(int, int, int, int)>();
        int w = location.Map.Layers[0].LayerWidth, h = location.Map.Layers[0].LayerHeight;
        int[] dx = { 0, 1, 0, -1 };
        int[] dy = { -1, 0, 1, 0 };
        bool InMap(int x, int y) => x >= 0 && y >= 0 && x < w && y < h;
        bool IsWater(int x, int y)
        {
            if (!InMap(x, y)) return false;
            try { return location.isWaterTile(x, y); } catch { return false; }
        }
        bool IsWaterFishable(int x, int y)
        {
            if (!InMap(x, y)) return false;
            try { return location.isWaterTile(x, y) && location.isTileFishable(x, y); } catch { return false; }
        }
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!IsWaterFishable(x, y)) continue;
                for (int dir = 0; dir < 4; dir++)
                {
                    int sx = x - dx[dir] * 2, sy = y - dy[dir] * 2;
                    if (!InMap(sx, sy) || IsWater(sx, sy)) continue;
                    if (!location.isTileOnMap(sx, sy)) continue;
                    var stand = new Point(sx, sy);
                    if (!TilePath.IsWalkable(location, stand)) continue;
                    bool vertical = dir == 0 || dir == 2;
                    for (int k = 2; k <= 4; k++)
                    {
                        float power;
                        if (k == 2)
                        {
                            power = 0f;
                            if (SimulateCastTileOffset(dir, 0f, added) != 2) continue;
                        }
                        else
                        {
                            power = vertical ? (k - 0.25f) / (added + 3f) : (k + 0.125f) / (added + 4f);
                            if (power > 0.95f) power = 0.95f;
                            float expected = Math.Min(0.999f, power + 0.02f);
                            if (SimulateCastTileOffset(dir, expected, added) != k) continue;
                        }
                        int tx = sx + dx[dir] * k, ty = sy + dy[dir] * k;
                        if (!IsWaterFishable(tx, ty)) continue;
                        int depth = 1;
                        try { depth = FishingRod.distanceToLand(tx, ty, location); } catch { }
                        if (!seen.Add((sx, sy, dir, k))) continue;
                        options.Add((stand, dir, k, power, depth));
                    }
                }
            }
        }
        return options;
    }

    /// <summary>软收杆：把没抛成/没咬钩/想中止的这一杆恢复成空闲状态。</summary>
    private static IEnumerator CancelRodSoft(Farmer p, FishingRod rod)
    {
        VirtualInput.Clear();
        try
        {
            if (rod != null && FishingAssistant.RodInUse(rod)) rod.doneFishing(p, false);
        }
        catch { }
        yield return WaitTicks(2);
        try
        {
            if (p.UsingTool || !p.CanMove)
            {
                p.completelyStopAnimatingOrDoingAction();
                p.forceCanMove();
            }
        }
        catch { }
    }

    private IEnumerator GoFishingUntilWrapUp()
    {
        if (!_control.SdAutoFish) yield break;
        var p = Game1.player;
        if (!Context.IsWorldReady || p == null) yield break;
        if (ShouldWrapUp()) yield break; // 已经过了收工时间（例如杂草多除草忙到很晚）：直接回家休息，不再喊去钓鱼
        if (Game1.currentLocation?.NameOrUniqueName != "Farm")
        {
            yield return EnsureOnFarm();
            if (Game1.currentLocation?.NameOrUniqueName != "Farm") yield break;
        }
        // 先尽量腾出背包空位（背包只剩 ≤2 格时把能卖的东西卖掉；鱼竿要占 1 格，鱼获也要位置）
        if (p.freeSpotsInInventory() <= 2) yield return ShipLoot();
        var rod = EnsureFishingRod(p);
        if (rod == null) yield break;
        if (!GameUtil.SelectItem(p, rod))
        {
            WarnOnce("fish_rod_sel", "鱼竿拿不到手上……");
            yield break;
        }
        if (p.freeSpotsInInventory() <= 0)
        {
            WarnOnce("fish_bag_full", "背包满啦，没地方放鱼竿和鱼获，鱼鱼今天先不钓了。");
            yield break;
        }
        if (FishingAssistant.RodInUse(rod) || p.UsingTool)
        {
            yield return CancelRodSoft(p, rod);
            yield return WaitPlayerFree(180);
        }

        // 标准农场的小池塘里只有垃圾，去煤矿森林的池塘/河边钓真鱼赚钱
        const string fishLocation = "Forest";
        FishingAssistant.AutoControl = true;
        int caughtToday = 0;
        int failedCasts = 0;
        try
        {
            SetMode("fishing", "钓鱼", "农活干完啦，鱼鱼去煤矿森林钓鱼赚钱～", "正从农场出发去煤矿森林。");
            TaskKind = "fishing"; TaskLabel = "钓鱼"; TaskDone = 0; TaskTotal = 0;
            Log("fish", "农活干完啦，鱼鱼拿着鱼竿去煤矿森林钓鱼赚钱～", true);
            bool firstCastLog = true;
            while (Context.IsWorldReady && !ShouldWrapUp() && p.Stamina > 15)
            {
                if (Game1.currentLocation?.NameOrUniqueName != fishLocation)
                {
                    SetMode("fishing", "钓鱼", "走咯走咯，去煤矿森林钓鱼赚钱～", "正在前往煤矿森林的水边。");
                    yield return GoToLocation(fishLocation);
                }
                if (!Context.IsWorldReady) yield break;
                if (Game1.currentLocation?.NameOrUniqueName != fishLocation)
                {
                    WarnOnce("fish_travel_fail", "没能走到煤矿森林的水边……");
                    break;
                }
                var loc = Game1.currentLocation;
                int lastAdded = FishingAddedDistance(p.FishingLevel);
                var castOptions = FindCastOptions(loc, lastAdded);
                if (castOptions.Count == 0)
                {
                    WarnOnce("fish_no_spot", "水边找不到可以下竿的位置……");
                    break;
                }
                if (firstCastLog)
                {
                    firstCastLog = false;
                    _mod.Monitor.Log($"[fish] {loc.NameOrUniqueName} 找到 {castOptions.Select(o => o.stand).Distinct().Count()} 个可下竿站位 / {castOptions.Count} 种抛竿方案（最深水 {castOptions.Max(o => o.depth)} 格，钓鱼等级 {p.FishingLevel}）。", LogLevel.Trace);
                }
                bool bagFull = false;
                bool stopTrip = false;
                while (Context.IsWorldReady && !ShouldWrapUp() && p.Stamina > 15)
                {
                    // 只要还有 1 格空位就能再钓一条（鱼进包后满了再回农场出货）；以前要求 >1 格，背包被杂物占满时会空跑一趟
                    if (p.freeSpotsInInventory() <= 0)
                    {
                        bagFull = true;
                        break;
                    }
                    if (!GameUtil.SelectItem(p, rod))
                    {
                        var againRod = p.Items.OfType<FishingRod>().FirstOrDefault();
                        if (againRod == null || !GameUtil.SelectItem(p, againRod)) { stopTrip = true; break; }
                        rod = againRod;
                    }
                    int curAdded = FishingAddedDistance(p.FishingLevel);
                    if (curAdded != lastAdded)
                    {
                        lastAdded = curAdded;
                        castOptions = FindCastOptions(loc, curAdded);
                        if (castOptions.Count == 0) { stopTrip = true; break; }
                    }
                    // 优先选水深最大的方案（水越深越不容易钓到垃圾），同水深选离当前位置近的站位
                    bool reached = false;
                    int castDir = 2, castTiles = 2, castDepth = 0;
                    float castPower = 0f;
                    var ordered = castOptions
                        .OrderByDescending(s => s.depth)
                        .ThenBy(s => Math.Abs(s.stand.X - p.TilePoint.X) + Math.Abs(s.stand.Y - p.TilePoint.Y))
                        .Take(30).ToList();
                    foreach (var s in ordered)
                    {
                        if (ShouldWrapUp() || p.Stamina <= 15) break;
                        if (p.TilePoint == s.stand)
                        {
                            castDir = s.dir; castTiles = s.tiles; castPower = s.power; castDepth = s.depth; reached = true; break;
                        }
                        yield return WalkOnto(s.stand);
                        if (_lastWalkOk && p.TilePoint == s.stand)
                        {
                            castDir = s.dir; castTiles = s.tiles; castPower = s.power; castDepth = s.depth; reached = true; break;
                        }
                        if (!Context.IsWorldReady) yield break;
                    }
                    if (!reached)
                    {
                        WarnOnce("fish_unreachable", "走不到水边能下竿的位置……");
                        stopTrip = true;
                        break;
                    }

                    yield return WaitPlayerFree(180);
                    if (!GameUtil.SelectItem(p, rod)) { stopTrip = true; break; }
                    p.FacingDirection = castDir;
                    p.Halt();
                    yield return null;
                    yield return null;

                    // 抛竿：近处直接不蓄力（落点 2 格）；想抛远到深水时设置蓄力值（等价于按住工具键蓄力到对应时长再松手）
                    SetMode("fishing", "钓鱼", FishingThoughts[(_tickCounter / 37) % FishingThoughts.Length], $"正在煤矿森林的水边钓鱼（今天已钓 {caughtToday} 条，体力 {p.Stamina:0}）。");
                    Point castStand = p.TilePoint;
                    ToolUse.Begin(p, castDir);
                    if (castPower > 0f && rod.isTimingCast) rod.castingPower = castPower;
                    int[] fdx = { 0, 1, 0, -1 };
                    int[] fdy = { -1, 0, 1, 0 };
                    _mod.Monitor.Log($"[fish] 抛竿：站位({castStand.X},{castStand.Y}) 朝{castDir} 目标第{castTiles}格({castStand.X + fdx[castDir] * castTiles},{castStand.Y + fdy[castDir] * castTiles}) 水深{castDepth} 蓄力{castPower:0.00}", LogLevel.Trace);
                    int guard = 0;
                    while (guard++ < 720 && Context.IsWorldReady)
                    {
                        if (rod.isFishing && !rod.isNibbling) break;
                        if (Game1.activeClickableMenu != null && Game1.activeClickableMenu is not BobberBar) break;
                        bool inCast = rod.isTimingCast || rod.isCasting || rod.castedButBobberStillInAir || rod.isFishing || rod.hit
                            || rod.isNibbling || rod.isReeling || rod.pullingOutOfWater || rod.fishCaught;
                        if (!inCast && !p.UsingTool && guard > 12) break;
                        yield return null;
                    }
                    if (!rod.isFishing && !rod.isNibbling && !rod.hit && !rod.isReeling && !rod.pullingOutOfWater && !rod.fishCaught)
                    {
                        failedCasts++;
                        _mod.Monitor.Log($"[fish] 这次抛竿没成功落水（第 {failedCasts} 次），收回重试。", LogLevel.Debug);
                        yield return CancelRodSoft(p, rod);
                        yield return WaitPlayerFree(180);
                        if (failedCasts >= 4)
                        {
                            WarnOnce("fish_cast_fail", "试了几次都没能把鱼钩甩进水里……");
                            stopTrip = true;
                            break;
                        }
                        continue;
                    }
                    failedCasts = 0;
                    if (rod.isFishing)
                    {
                        _mod.Monitor.Log($"[fish] 鱼钩落水格=({(int)(rod.bobber.X / 64f)},{(int)(rod.bobber.Y / 64f)})，等鱼儿咬钩…", LogLevel.Trace);
                    }

                    // 等鱼咬钩：isNibbling 出现时立刻提竿
                    guard = 0;
                    bool wrappedEarly = false;
                    while (guard++ < 3600 && Context.IsWorldReady && rod.isFishing && !rod.isNibbling)
                    {
                        if (guard % 120 == 0) SetMode("fishing", "钓鱼", FishingThoughts[(_tickCounter / 37) % FishingThoughts.Length], $"正在煤矿森林的水边等鱼咬钩（今天已钓 {caughtToday} 条，体力 {p.Stamina:0}）。");
                        if (guard > 180 && ShouldWrapUp()) { wrappedEarly = true; break; }
                        if (Game1.activeClickableMenu != null || Game1.eventUp) { wrappedEarly = true; break; }
                        yield return null;
                    }
                    if (wrappedEarly || !rod.isFishing || !rod.isNibbling)
                    {
                        yield return CancelRodSoft(p, rod);
                        yield return WaitPlayerFree(180);
                        stopTrip = true;
                        break;
                    }

                    // 提竿：与游戏里按工具键等价的 DoFunction 调用（咬钩判定 hit → 1.5s 后进入 BobberBar 小游戏）
                    SetMode("fishing", "钓鱼", "上钩啦！看鱼鱼把它拉上来～", "正在收杆玩钓鱼小游戏。");
                    rod.DoFunction(Game1.currentLocation, (int)rod.bobber.X, (int)rod.bobber.Y, 1, p);

                    // 等待小游戏弹出（或垃圾/直接收鱼动画开始）
                    guard = 0;
                    while (guard++ < 900 && Context.IsWorldReady)
                    {
                        if (Game1.activeClickableMenu is BobberBar) break;
                        if (rod.pullingOutOfWater || rod.fishCaught || rod.isReeling) break;
                        if (!rod.isFishing && !rod.hit && !rod.isNibbling && !rod.pullingOutOfWater && !rod.fishCaught && !p.UsingTool) break;
                        yield return null;
                    }
                    if (Game1.activeClickableMenu is BobberBar)
                    {
                        guard = 0;
                        while (guard++ < 3600 && Context.IsWorldReady && Game1.activeClickableMenu is BobberBar)
                            yield return null;
                        if (Game1.activeClickableMenu is BobberBar stuckBar)
                        {
                            _mod.Monitor.Log("[fish] 钓鱼小游戏超时未结束，安全退出这一杆。", LogLevel.Warn);
                            try { stuckBar.emergencyShutDown(); } catch { }
                            yield return WaitTicks(150);
                            if (Game1.activeClickableMenu is BobberBar)
                            {
                                try { Game1.exitActiveMenu(); } catch { }
                            }
                            yield return CancelRodSoft(p, rod);
                            yield return WaitPlayerFree(240);
                            continue;
                        }
                    }

                    // 等待收鱼动画：playerCaughtFishEndFunction 会把 fishCaught 置 true
                    guard = 0;
                    while (guard++ < 900 && Context.IsWorldReady && !rod.fishCaught)
                    {
                        if (!rod.inUse() && !p.UsingTool && !rod.pullingOutOfWater) break;
                        yield return null;
                    }
                    if (rod.fishCaught)
                    {
                        string fishName = "鱼";
                        string fishId = "";
                        bool isTrash = false;
                        try
                        {
                            if (rod.whichFish != null)
                            {
                                fishId = rod.whichFish.QualifiedItemId;
                                var fishItem = ItemRegistry.Create(fishId);
                                if (fishItem != null)
                                {
                                    fishName = fishItem.DisplayName;
                                    if (fishItem is Object fo && fo.Category == -20)
                                    {
                                        long sp = 0;
                                        try { sp = fo.sellToStorePrice(); } catch { }
                                        if (sp <= 0) isTrash = true; // 破 CD / 湿报纸 / 垃圾 / 破眼镜 这类卖不了钱的垃圾，收完直接丢掉不占格子
                                    }
                                }
                            }
                        }
                        catch { }
                        // 收鱼：原版 tickUpdate 的 fishCaught 分支要检测到 oldKBState 里按下过 useToolButton 才收进背包并 doneFishing
                        int k = 0;
                        guard = 0;
                        while (rod.fishCaught && guard++ < 300 && Context.IsWorldReady)
                        {
                            if (k % 6 < 3) VirtualInput.Set(VirtualInput.UseTool);
                            else VirtualInput.Clear();
                            k++;
                            yield return null;
                        }
                        VirtualInput.Clear();
                        guard = 0;
                        while (guard++ < 240 && Context.IsWorldReady && (p.UsingTool || !p.CanMove || FishingAssistant.RodInUse(rod)))
                            yield return null;
                        if (isTrash)
                        {
                            try
                            {
                                for (int si = 0; si < p.Items.Count; si++)
                                {
                                    if (p.Items[si] is Object trashObj && trashObj.QualifiedItemId == fishId && trashObj.Category == -20)
                                    {
                                        long sp = 0;
                                        try { sp = trashObj.sellToStorePrice(); } catch { }
                                        if (sp <= 0) { p.removeItemFromInventory(trashObj); break; }
                                    }
                                }
                            }
                            catch { }
                            Log("fish", $"捞到了垃圾「{fishName}」，鱼鱼随手丢掉了～");
                        }
                        else
                        {
                            caughtToday++;
                            Day.FishCaught++;
                            TaskDone = caughtToday;
                            Log("fish", $"🎣 钓到了一条「{fishName}」（今天第 {caughtToday} 条）！");
                        }
                        yield return WaitTicks(12);
                    }
                    else
                    {
                        VirtualInput.Clear();
                        yield return CancelRodSoft(p, rod);
                        yield return WaitPlayerFree(180);
                        yield return WaitTicks(20);
                    }
                }

                if (stopTrip) break;
                if (bagFull)
                {
                    SetMode("shipping", "回农场出货", "鱼篓快装满啦，先回农场出货～", "正从煤矿森林走回农场出货。");
                    yield return GoToLocation("Farm");
                    if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == "Farm")
                    {
                        yield return ShipLoot();
                        if (Context.IsWorldReady && !ShouldWrapUp() && p.Stamina > 15 && p.freeSpotsInInventory() > 0 && GameUtil.SelectItem(p, rod))
                        {
                            continue; // 回森林继续下一趟
                        }
                    }
                    break;
                }
                break;
            }
        }
        finally
        {
            VirtualInput.Clear();
            FishingAssistant.AutoControl = false;
        }
        // 收竿：如果还在森林，先走回农场（后面的 ShipLoot / 回家睡觉都在农场）
        if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName != "Farm")
        {
            SetMode("fishing", "钓鱼", "今天钓得差不多啦，收竿回家～", "正从煤矿森林走回农场。");
            yield return GoToLocation("Farm");
        }
    }


    // =====================================================================
    // 酿酒：照看小桶（收酒/果汁 + 补料）
    // =====================================================================

    private static bool IsKeg(Object o)
    {
        try
        {
            if (o.QualifiedItemId == "(BC)12") return true; // 小桶 Keg
            if (!o.bigCraftable.Value) return false;
            string n = o.Name ?? "";
            if (n.IndexOf("Keg", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string dn = "";
            try { dn = o.DisplayName ?? ""; } catch { }
            return dn.Contains("小桶") || dn.IndexOf("Keg", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }

    /// <summary>小桶可加工的作物：水果（酿酒 3× 基础价）和蔬菜（果汁 2.25× 基础价），按预计产出价值打分。</summary>
    private static bool IsKegInput(Object o, out double score)
    {
        score = 0;
        try
        {
            if (o.questItem.Value) return false;
            if (o.Category == Object.FruitsCategory)
            {
                score = 3.0 * Math.Max(1, o.Price);
                return true;
            }
            if (o.Category == Object.VegetableCategory)
            {
                score = 2.25 * Math.Max(1, o.Price);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool HasAnyKegInput(Farmer p)
    {
        foreach (var it in p.Items)
            if (it is Object o && o.Stack > 0 && IsKegInput(o, out _)) return true;
        return false;
    }

    /// <summary>挑出背包里最值钱的酿酒原料，并用小桶自己的 probe 确认这桶收不收。</summary>
    private static Object? FindBestKegInput(Farmer p, Object keg)
    {
        var candidates = new List<(Object item, double score)>();
        foreach (var it in p.Items)
        {
            if (it is not Object obj || obj.Stack <= 0) continue;
            if (!IsKegInput(obj, out double sc)) continue;
            candidates.Add((obj, sc));
        }
        if (candidates.Count == 0) return null;
        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        foreach (var c in candidates)
        {
            try
            {
                if (keg.performObjectDropInAction(c.item, true, p)) return c.item;
            }
            catch { }
        }
        return null;
    }

    private static bool TryLoadKeg(Object keg, Farmer p, out string itemName)
    {
        itemName = "";
        var best = FindBestKegInput(p, keg);
        if (best == null) return false;
        try { itemName = best.DisplayName ?? "作物"; } catch { itemName = "作物"; }
        try
        {
            bool ok = keg.performObjectDropInAction(best, false, p);
            if (ok)
            {
                string outName = "";
                try { outName = keg.heldObject.Value?.DisplayName ?? "?"; } catch { }
                ModEntry.Log($"[wine] 小桶开始酿造：放入「{itemName}」→「{outName}」（需 {keg.MinutesUntilReady} 分钟）", LogLevel.Trace);
            }
            return ok;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("keg-load", "keg performObjectDropInAction failed: " + ex.Message, LogLevel.Warn);
            return false;
        }
    }

    /// <summary>
    /// 处理当前地点（农场户外 / 农舍）的所有小桶：
    ///  1) 先给空桶补料（消耗背包里的水果/蔬菜，腾出空位）；
    ///  2) 再收取 readyForHarvest 的成品（原版 checkForAction 收进背包），收完立刻补下一桶。
    /// 只操作游戏原版小桶的交互函数，不直接改产物/时间/金币。
    /// </summary>
    private IEnumerator ProcessKegsInLocation(GameLocation loc, string locLabel)
    {
        if (loc == null || Game1.currentLocation != loc) yield break;
        var p = Game1.player;
        if (p == null) yield break;
        var kegs = new List<(Vector2 tile, Object keg)>();
        try
        {
            foreach (var kv in loc.objects.Pairs)
            {
                if (kv.Value is Object o && IsKeg(o)) kegs.Add((kv.Key, o));
            }
        }
        catch { }
        if (kegs.Count == 0) yield break;

        SetMode("winemaking", "酿酒", WineThoughts[(_tickCounter / 37) % WineThoughts.Length], $"正在照看{locLabel}的酿酒小桶（共 {kegs.Count} 个）。");
        int loaded = 0, collected = 0;
        long collectedValue = 0;
        var loadedNames = new Dictionary<string, int>();
        var collectedNames = new Dictionary<string, int>();
        bool skippedFull = false;

        // 1) 先给空桶补料
        var emptyKegs = kegs
            .Where(k => !k.keg.readyForHarvest.Value && k.keg.heldObject.Value == null && k.keg.MinutesUntilReady <= 0)
            .OrderBy(k => Math.Abs((int)k.tile.X - p.TilePoint.X) + Math.Abs((int)k.tile.Y - p.TilePoint.Y))
            .ToList();
        foreach (var k in emptyKegs)
        {
            if (!Context.IsWorldReady || Game1.currentLocation != loc) break;
            if (!HasAnyKegInput(p)) break;
            Point tile = new Point((int)k.tile.X, (int)k.tile.Y);
            yield return WalkNear(tile, includeSelf: false, walkableOnly: true);
            if (!_lastWalkOk) continue;
            int dir = TilePath.DirTo(p.TilePoint, tile);
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;
            if (TryLoadKeg(k.keg, p, out string iname))
            {
                loaded++;
                loadedNames[iname] = loadedNames.TryGetValue(iname, out int c0) ? c0 + 1 : 1;
                yield return WaitTicks(2);
            }
        }

        // 2) 收成品，收完顺手补料
        var readyKegs = kegs
            .Where(k => k.keg.readyForHarvest.Value)
            .OrderBy(k => Math.Abs((int)k.tile.X - p.TilePoint.X) + Math.Abs((int)k.tile.Y - p.TilePoint.Y))
            .ToList();
        foreach (var k in readyKegs)
        {
            if (!Context.IsWorldReady || Game1.currentLocation != loc) break;
            if (p.freeSpotsInInventory() <= 0)
            {
                // 背包满了收不了酒：在农场户外时先跑去出货箱卖掉些东西腾位置，再回来收
                if (loc is Farm)
                {
                    SetMode("shipping", "腾背包", "背包满啦，先卖掉点东西腾位置收酒～", "正在去出货箱腾位置。");
                    yield return ShipLoot();
                    if (!Context.IsWorldReady || Game1.currentLocation != loc) break;
                    SetMode("winemaking", "酿酒", WineThoughts[(_tickCounter / 37) % WineThoughts.Length], $"继续照看{locLabel}的酿酒小桶（共 {kegs.Count} 个）。");
                }
                if (p.freeSpotsInInventory() <= 0) { skippedFull = true; break; }
            }
            Point tile = new Point((int)k.tile.X, (int)k.tile.Y);
            yield return WalkNear(tile, includeSelf: false, walkableOnly: true);
            if (!_lastWalkOk) continue;
            int dir = TilePath.DirTo(p.TilePoint, tile);
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;
            var product = k.keg.heldObject.Value;
            string pname = "酒";
            int pcount = 1;
            long pvalue = 0;
            try
            {
                if (product != null)
                {
                    pname = product.DisplayName ?? "酒";
                    pcount = Math.Max(1, product.Stack);
                    pvalue = product.sellToStorePrice();
                }
            }
            catch { }
            bool ok = false;
            try { ok = k.keg.checkForAction(p); }
            catch (Exception ex) { _mod.Monitor.Log("keg checkForAction failed: " + ex.Message, LogLevel.Warn); }
            if (ok)
            {
                collected += pcount;
                collectedValue += pvalue * pcount;
                collectedNames[pname] = collectedNames.TryGetValue(pname, out int c1) ? c1 + pcount : pcount;
                yield return WaitTicks(2);
                if (TryLoadKeg(k.keg, p, out string iname))
                {
                    loaded++;
                    loadedNames[iname] = loadedNames.TryGetValue(iname, out int c2) ? c2 + 1 : 1;
                    yield return WaitTicks(2);
                }
            }
        }

        if (collected > 0)
        {
            string names = string.Join("、", collectedNames.Select(kv => kv.Value > 1 ? $"{kv.Key}×{kv.Value}" : kv.Key));
            Log("wine", $"🍷 酿酒小桶：收取了 {collected} 瓶（{names}，预计 {collectedValue} 金）～");
            Day.WineCollected += collected;
            Day.WineValue += (int)Math.Min(int.MaxValue, collectedValue);
        }
        if (loaded > 0)
        {
            string names = string.Join("、", loadedNames.Select(kv => kv.Value > 1 ? $"{kv.Key}×{kv.Value}" : kv.Key));
            Log("wine", $"🛢️ 给小桶补料 {loaded} 桶（{names}），开始慢慢酿啦～");
        }
        if (skippedFull)
            WarnOnce("wine_bag_full", "背包满啦，有酿好的酒先留在桶里，等腾出空位再收～");
    }

    // =====================================================================
    // 10) 回家睡觉
    // =====================================================================

    private IEnumerator GoHomeAndSleep()
    {
        var p = Game1.player;
        int target = SleepTargetTime();
        // 时间还早：在附近溜达/等待，顺便看看有没有零活；到点就睡
        int guard = 0;
        while (Context.IsWorldReady && Game1.timeOfDay < target && Game1.timeOfDay < 2200 && p.Stamina > 12 && guard++ < 120000)
        {
            SetMode("idle", "歇一会儿", "今天的农活差不多啦，晒晒太阳歇一会儿～", $"等待傍晚回家（现在 {GameUtil.TimeLabel(Game1.timeOfDay)}，计划 {GameUtil.TimeLabel(target)} 收工）。");
            // 边上如果有觅食/杂物，顺手再做一点；实在没事也别傻站着，隔一会儿去砍两棵树
            if (_tickCounter % 90 == 0)
            {
                var farm = Game1.getFarm();
                if (Game1.currentLocation?.NameOrUniqueName == "Farm")
                {
                    if (farm.objects.Values.Any(o => o != null && GameUtil.IsPickupObject(farm, Vector2.Zero, o)))
                    {
                        yield return ForageAndTrees();
                    }
                    else if (_control.SdAutoForage && _tickCounter % 450 == 0 && p.Stamina > 80)
                    {
                        yield return ForageAndTrees();
                    }
                }
            }
            yield return null;
        }

        SetMode("sleeping", "回家睡觉", "呼……今天辛苦啦，回屋睡觉去！", "正在走回农舍准备睡觉。");
        yield return GoToLocation("FarmHouse");
        if (Context.IsWorldReady && Game1.currentLocation is FarmHouse fh)
        {
            Point bed = fh.GetPlayerBedSpot();
            yield return WalkNear(bed, includeSelf: true);
            if (_lastWalkOk)
            {
                int dir = TilePath.DirTo(p.TilePoint, bed);
                if (dir >= 0) p.FacingDirection = dir;
                yield return null;
            }
            yield return WaitPlayerFree(240);
            _moneyBeforeSleep = p.Money;
            _awaitingNewDay = true;
            SetMode("sleeping", "睡觉中", "Zzz……梦里全是大萝卜～", "正在睡觉，等待新的一天。");
            Log("sleep", $"🛏️ 鱼鱼回到床上睡觉啦（{GameUtil.TimeLabel(Game1.timeOfDay)}，钱包 {p.Money} 金）。今天：{DaySummary()}");
            TryStartSleep("sleep failed: ");
            // 稍等确认是否真的开始过夜；没有的话再试一次
            yield return WaitTicks(30);
            if (Context.IsWorldReady && !Game1.newDay && !Game1.fadeToBlack)
            {
                TryStartSleep("sleep retry failed: ");
            }
        }
        else
        {
            // 没能回到农舍：记一笔，过一小会儿重新尝试回家
            _log.Add("warn", $"没能走回农舍（当前在「{GameUtil.LocationLabel(Game1.currentLocation?.NameOrUniqueName ?? "?")}」），稍后再试……");
            yield return WaitTicks(30);
            _dayDirty = true;
        }
    }

    /// <summary>上床睡觉：和游戏内「上床」一样把农夫标记为在床上，再走 Sleep_Yes 的过夜流程（存档 + 进入第二天）。</summary>
    private void TryStartSleep(string errorPrefix)
    {
        try
        {
            var p = Game1.player;
            if (p != null)
            {
                p.Halt();
                p.isInBed.Value = true;
                p.FacingDirection = 2;
            }
            Game1.currentLocation.answerDialogueAction("Sleep_Yes", null);
        }
        catch (Exception ex)
        {
            _mod.Monitor.Log(errorPrefix + ex.Message, LogLevel.Warn);
        }
    }

    private IEnumerator WaitUntilEveningThenSleep()
    {
        int guard = 0;
        while (Context.IsWorldReady && Game1.timeOfDay < 2000 && guard++ < 30000) yield return null;
        yield return GoHomeAndSleep();
    }

    public string DaySummary() =>
        $"收获 {Day.Harvested}、浇水 {Day.Watered}、播种 {Day.Planted}、开垦 {Day.Tilled}、采集 {Day.Foraged}、清理 {Day.Cleared}、出货 {Day.ShippedCount} 件（约 {Day.ShippedValue} 金）"
        + (Day.FishCaught > 0 ? $"、钓鱼 {Day.FishCaught} 条" : "")
        + (Day.WineCollected > 0 ? $"、收酒 {Day.WineCollected} 瓶（约 {Day.WineValue} 金）" : "")
        + (Day.MinedRocks > 0 || Day.MinedMonsters > 0
            ? $"、挖矿 {Day.MinedRocks} 块" + (Day.MinedMonsters > 0 ? $"/打怪 {Day.MinedMonsters} 只" : "") + (Day.MineDeepest > 0 ? $"（下到第 {Day.MineDeepest} 层）" : "")
            : "");
}
