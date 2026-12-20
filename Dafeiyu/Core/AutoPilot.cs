using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Rooms;
using MegaCrit.Sts2.Core.AutoSlay.Handlers.Screens;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace Dafeiyu.Core;

public sealed class AutoPilot
{
    private readonly PetEngine _pet;
    private readonly EventLog _log;
    private readonly Rng _rng = new(20261216);
    private readonly System.Random _sysRng = new();

    public string Thought { get; private set; } = "鱼鱼正在醒来...";
    public string Mode { get; private set; } = "loading";
    public string StatusLine { get; private set; } = "正在等待游戏加载";
    public bool InCombat { get; private set; }
    public int SpeedMs { get; private set; } = 250;

    private bool _forceNewRun;
    private bool _startingRun;
    private RunState? _runStateRef;
    private RunState? _rewardedRunRef;
    private readonly HashSet<string> _rewardedFloors = new();
    private bool _runEndRecorded;
    private bool _restartInitialized;
    private int _lastRestartCounter;
    private int _lastControlFeedCounter = -1;
    private int _lastControlPetCounter = -1;

    // combat state
    private ICombatState? _combatStateRef;
    private int _combatTurn;
    private bool _combatTurnEnded;
    private bool _combatPotionUsedThisTurn;
    private bool _combatWasActive;
    private RoomType _combatRoomType = RoomType.Monster;
    private string _combatBossName = "首领";
    private string _combatEliteName = "精英";
    private readonly HashSet<CardModel> _combatBlacklist = new();

    // room state
    private string _restKey = "";
    private string _eventKey = "";
    private readonly HashSet<string> _eventTried = new();
    private string _eventOptionsSignature = "";
    private string _treasureKey = "";
    private int _treasureStep;
    private long _treasureStepAt;
    private string _shopKey = "";
    private bool _shopOpened;
    private bool _shopDone;
    private readonly HashSet<MerchantEntry> _shopTried = new();
    private long _lastShopActionAt;
    private bool _shopBusy;

    // map state
    private MapCoord? _mapPendingCoord;
    private long _mapPendingAt;

    // overlays
    private Node? _cardScreenRef;
    private long _cardScreenAt;
    private int _cardSkipAttempts;
    private long _cardLastActionAt;
    private NRewardsScreen? _rewardsScreenRef;
    private readonly HashSet<NRewardButton> _rewardsClicked = new();
    private NCombatPileCardSelectScreen? _combatPileRef;
    private readonly HashSet<NGridCardHolder> _combatPileClicked = new();
    private long _combatPileAt;

    // 战斗中的手牌选择（如「响指」选择一张牌获得保留、弃牌/消耗/升级等由 FromHand 打开的选牌模式）
    private bool _wasInHandSelection;
    private readonly HashSet<CardModel> _handSelectionPicked = new();
    private string _handSelectionPrompt = "";
    private long _handSelectionAt;
    private long _lastOverlayLogAt;
    private string _lastUnknownOverlay = "";
    private long _menuActionAt;
    private Node? _hextechRef;
    private long _hextechAt;
    private int _hextechCardClicks;

    public AutoPilot(PetEngine pet, EventLog log)
    {
        _pet = pet;
        _log = log;
    }

    public string CurrentRoomLabel { get; private set; } = "";

    public void ApplyControl(ControlState control)
    {
        if (!string.IsNullOrWhiteSpace(control.Name) && control.Name.Trim() != _pet.Profile.Name)
        {
            _pet.Rename(control.Name);
        }
        if (!_restartInitialized)
        {
            // 面板里的 restart 是递增计数器；刚启动时先同步为当前值，不能把历史点击当成新请求，
            // 否则每次重启游戏都会把上一局存档当成“要重开”而放弃。
            _restartInitialized = true;
            _lastRestartCounter = control.Restart;
        }
        else if (control.Restart > _lastRestartCounter)
        {
            _lastRestartCounter = control.Restart;
            // Only honored when back at the main menu; never abandon a run mid-combat.
            _log.Add("control", "收到「结算后重开」请求，将在回到主菜单后开新局。");
            _forceNewRun = true;
        }
        else if (control.Restart < _lastRestartCounter)
        {
            _lastRestartCounter = control.Restart;
        }
        if (control.Feed != _lastControlFeedCounter)
        {
            if (_lastControlFeedCounter >= 0 && control.Feed > _lastControlFeedCounter)
            {
                if (!_pet.Feed()) _log.Add("feed", "鱼鱼还在嚼呢，等几秒再喂吧～");
            }
            _lastControlFeedCounter = control.Feed;
        }
        if (control.Pet != _lastControlPetCounter)
        {
            if (_lastControlPetCounter >= 0 && control.Pet > _lastControlPetCounter)
            {
                _pet.Pet();
            }
            _lastControlPetCounter = control.Pet;
        }

        SpeedMs = (control.Speed ?? "normal").ToLowerInvariant() switch
        {
            "relaxed" => 600,
            "normal" => 280,
            "fast" => 130,
            "turbo" => 60,
            _ => 280
        };
    }

    public async Task RunLoopAsync(Func<bool> isEnabled, CancellationToken ct)
    {
        _log.Add("system", "大肥鱼自动驾驶已启动，鱼脑在线！");
        while (!ct.IsCancellationRequested)
        {
            if (!isEnabled())
            {
                Mode = "paused";
                StatusLine = "鱼鱼暂停中，点「继续爬塔」或按 F8 唤醒它。";
                await Task.Delay(180, ct);
                continue;
            }
            try
            {
                await StepAsync(ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _log.Add("error", "鱼脑短路了一下：" + ex.Message);
                MainFile.Logger.Error("AutoPilot step failed: " + ex);
                await Task.Delay(800, ct);
            }
            try { await Task.Delay(SpeedMs, ct); } catch (OperationCanceledException) { throw; }
        }
    }

    private async Task StepAsync(CancellationToken ct)
    {
        if (NGame.Instance == null)
        {
            Mode = "loading";
            StatusLine = "正在等游戏启动...";
            return;
        }
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        if (root == null) return;

        // 1) Main menu: start or resume a run.
        var mainMenu = root.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/MainMenu");
        var runNode = root.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/Run");
        bool runVisible = runNode != null && runNode.IsVisibleInTree() && GodotObject.IsInstanceValid(runNode);
        if (SafeVisible(mainMenu) && !runVisible)
        {
            Mode = "main_menu";
            InCombat = false;
            await HandleMainMenuAsync(mainMenu!, ct);
            return;
        }

        var runState = RunManager.Instance.DebugOnlyGetState();
        if (runState == null)
        {
            Mode = "loading";
            StatusLine = "正在进入高塔...";
            return;
        }
        SyncRunState(runState);
        var me = LocalContext.GetMe(runState);
        if (me == null)
        {
            Mode = "loading";
            return;
        }

        // 2) Map takes priority over any stale reward overlay when it is open (the game leaves NRewardsScreen
        //    on the overlay stack while the map is already active, see AutoSlayer's drain logic).
        var map = NMapScreen.Instance;
        if (map != null && map.IsOpen && !CombatManager.Instance.IsInProgress)
        {
            if (_combatWasActive)
            {
                InCombat = false;
                FinishCombatReward(runState, me);
            }
            InCombat = false;
            Mode = "map";
            CurrentRoomLabel = "地图";
            await HandleMapAsync(runState, me, map, ct);
            return;
        }

        // 3) Modal/overlay screens take priority.
        var stack = NOverlayStack.Instance;
        if (stack != null && stack.ScreenCount > 0)
        {
            var top = stack.Peek() as Node;
            if (top != null)
            {
                await HandleOverlayAsync(top, ct);
                return;
            }
        }

        // 4) Combat.
        if (CombatManager.Instance.IsInProgress)
        {
            InCombat = true;
            Mode = "combat";
            // 战斗中的手牌选择模式（NPlayerHand.SelectCards）不是覆盖层，必须优先处理，
            // 否则鱼脑会误以为手牌全不可打而结束回合，导致游戏卡在“选择卡牌”界面。
            if (await HandleHandSelectionAsync(ct))
            {
                return;
            }
            await HandleCombatAsync(runState, me, ct);
            return;
        }
        else if (_wasInHandSelection)
        {
            _wasInHandSelection = false;
            _handSelectionPicked.Clear();
        }
        if (_combatWasActive)
        {
            InCombat = false;
            FinishCombatReward(runState, me);
        }
        InCombat = false;

        // 5) Room-specific behavior.
        var room = runState.CurrentRoom;
        if (room == null)
        {
            Mode = "room";
            StatusLine = "正在进入下一个房间...";
            return;
        }
        CurrentRoomLabel = RoomLabel(room.RoomType);
        switch (room.RoomType)
        {
            case RoomType.RestSite:
                Mode = "rest";
                await HandleRestSiteAsync(runState, me, ct);
                break;
            case RoomType.Event:
                Mode = "event";
                await HandleEventAsync(runState, me, ct);
                break;
            case RoomType.Shop:
                Mode = "shop";
                await HandleShopAsync(runState, me, ct);
                break;
            case RoomType.Treasure:
                Mode = "treasure";
                await HandleTreasureAsync(runState, me, ct);
                break;
            default:
                Mode = "room";
                StatusLine = room.RoomType switch
                {
                    RoomType.Monster or RoomType.Elite or RoomType.Boss => "战斗即将开始...",
                    _ => "等待房间结算..."
                };
                await Task.Delay(130, ct);
                break;
        }
    }

    // ===================== Run lifecycle =====================

    private void SyncRunState(RunState runState)
    {
        if (!ReferenceEquals(_runStateRef, runState))
        {
            _runStateRef = runState;
            _runEndRecorded = false;
            _rewardedRunRef = runState;
            _rewardedFloors.Clear();
            _combatStateRef = null;
            _combatWasActive = false;
            _combatTurn = 0;
            _combatTurnEnded = false;
            _combatBlacklist.Clear();
            _restKey = "";
            _eventKey = "";
            _eventTried.Clear();
            _treasureKey = "";
            _treasureStep = 0;
            _shopKey = "";
            _mapPendingCoord = null;
            var me = LocalContext.GetMe(runState);
            var cname = me != null ? GameUtil.CharacterName(me) : "未知角色";
            _pet.OnRunStart(cname);
            _log.Add("run", $"进入爬塔：{cname}（{runState.MapPointHistory.Sum(h => h.Count) + 1} 层）");
        }
        _forceNewRun = false;
    }

    private void RewardFloorIfNeeded(RunState rs, Player me)
    {
        try
        {
            if (!ReferenceEquals(_rewardedRunRef, rs))
            {
                _rewardedRunRef = rs;
                _rewardedFloors.Clear();
            }
            if (rs.TotalFloor <= 0) return;
            var key = $"{rs.CurrentActIndex}:{rs.TotalFloor}";
            if (_rewardedFloors.Add(key))
            {
                _pet.OnFloorCleared(rs.TotalFloor, me.Creature.CurrentHp, me.Creature.MaxHp);
            }
        }
        catch { }
    }

    // ===================== Main menu =====================

    private async Task HandleMainMenuAsync(Control mainMenu, CancellationToken ct)
    {
        if (_startingRun) return;
        var now = System.Environment.TickCount64;
        if (now - _menuActionAt < 500) return;

        var continueBtn = mainMenu.GetNodeOrNull<NButton>("MainMenuTextButtons/ContinueButton");
        var abandonBtn = mainMenu.GetNodeOrNull<NButton>("MainMenuTextButtons/AbandonRunButton");
        var singleBtn = mainMenu.GetNodeOrNull<NButton>("MainMenuTextButtons/SingleplayerButton");

        // Resume an in-progress save unless we just finished a run or the user asked for a new run.
        if (!_forceNewRun && continueBtn != null && continueBtn.Visible && continueBtn.IsEnabled)
        {
            _startingRun = true;
            try
            {
                _statusLineSet("发现未完成的爬塔存档，继续这一局！");
                _log.Add("run", "检测到已有存档，鱼鱼接替继续爬塔。");
                GameUtil.ForceClick(continueBtn);
                _menuActionAt = now;
                await Task.Delay(700, ct);
                await GameUtil.WaitUntilAsync(() => RunManager.Instance.DebugOnlyGetState() != null, 20000, ct, 120);
            }
            finally { _startingRun = false; }
            return;
        }

        // If a finished save is still hanging around, remove it before starting a fresh run.
        if (ContinueVisible(continueBtn) && _forceNewRun)
        {
            _log.Add("run", "清理上一局残留存档，准备新开一局。");
            try { (mainMenu as NMainMenu)?.AbandonRun(); } catch { }
            _menuActionAt = now;
            await Task.Delay(500, ct);
            return;
        }

        if (singleBtn == null || !singleBtn.Visible || !singleBtn.IsEnabled)
        {
            _statusLineSet("主菜单按钮还没准备好...");
            await Task.Delay(300, ct);
            return;
        }

        _startingRun = true;
        try
        {
            _statusLineSet("鱼鱼正在选择角色，准备出发！");
            GameUtil.ForceClick(singleBtn);
            _menuActionAt = now;
            await Task.Delay(300, ct);

            Control? charSelect = null;
            NButton? standard = null;
            await GameUtil.WaitUntilAsync(() =>
            {
                charSelect = mainMenu.GetNodeOrNull<Control>("Submenus/CharacterSelectScreen");
                standard = mainMenu.GetNodeOrNull<NButton>("Submenus/SingleplayerSubmenu/StandardButton");
                return SafeVisible(charSelect) || SafeVisible(standard);
            }, 5000, ct, 80);

            if (SafeVisible(standard) && !SafeVisible(charSelect))
            {
                GameUtil.ForceClick(standard);
                await GameUtil.WaitUntilAsync(() =>
                {
                    charSelect = mainMenu.GetNodeOrNull<Control>("Submenus/CharacterSelectScreen");
                    return SafeVisible(charSelect);
                }, 5000, ct, 80);
            }
            if (!SafeVisible(charSelect))
            {
                _log.Add("error", "没能打开角色选择界面，稍后重试。");
                return;
            }
            await Task.Delay(250, ct);

            var container = charSelect!.GetNodeOrNull<Node>("CharSelectButtons/ButtonContainer");
            if (container == null) return;
            var buttons = GameUtil.FindAll<NCharacterSelectButton>(container);
            foreach (var b in buttons)
            {
                try { b.UnlockIfPossible(); } catch { }
            }
            var available = buttons.Where(b => !b.IsLocked && b.Character.IsPlayable).ToList();
            if (available.Count == 0)
            {
                _log.Add("error", "没有可用角色。");
                return;
            }

            NCharacterSelectButton? chosen = null;
            string wanted = (_controlCharacter ?? "random").Trim().ToLowerInvariant();
            if (wanted != "" && wanted != "random")
            {
                chosen = available.FirstOrDefault(b => string.Equals(b.Character.Id.Entry, wanted, StringComparison.OrdinalIgnoreCase));
                if (chosen == null)
                {
                    chosen = available.FirstOrDefault(b => GameUtil.Loc(b.Character.Title, "").ToLowerInvariant().Contains(wanted));
                }
            }
            chosen ??= available[_sysRng.Next(available.Count)];
            string chosenLabel = chosen.Character.Id.Entry;
            try { chosenLabel = GameUtil.Loc(chosen.Character.Title, chosen.Character.Id.Entry); } catch { }
            chosen.Select();
            await Task.Delay(220, ct);

            // Set desired ascension on the ascension panel (default 0 for the fish unless configured).
            try
            {
                var ascPanel = charSelect.GetNodeOrNull<NAscensionPanel>("%AscensionPanel");
                if (ascPanel != null && ascPanel.Ascension != _controlAscension)
                {
                    ascPanel.SetAscensionLevel(_controlAscension);
                    _log.Add("run", $"设置进阶等级：{_controlAscension}");
                    await Task.Delay(180, ct);
                }
            }
            catch { }

            if (!GodotObject.IsInstanceValid(charSelect)) return;
            var confirm = charSelect.GetNodeOrNull<NButton>("ConfirmButton");
            if (confirm == null)
            {
                _log.Add("error", "找不到角色确认按钮。");
                return;
            }
            await GameUtil.WaitUntilAsync(() => GodotObject.IsInstanceValid(confirm) && confirm.IsEnabled, 2000, ct, 60);
            if (!GodotObject.IsInstanceValid(confirm)) return;
            NGame.Instance.DebugSeedOverride = null;
            GameUtil.ForceClick(confirm);
            _menuActionAt = now;
            _log.Add("run", $"选择角色：{chosenLabel}，启程！");
            await Task.Delay(800, ct);
            await GameUtil.WaitUntilAsync(() =>
            {
                var st = RunManager.Instance.DebugOnlyGetState();
                var run = NGame.Instance?.CurrentRunNode;
                return st != null && run != null;
            }, 20000, ct, 120);
            _menuActionAt = System.Environment.TickCount64;
        }
        finally
        {
            _startingRun = false;
        }
    }

    private static bool ContinueVisible(NButton? continueBtn) => continueBtn != null && SafeVisible(continueBtn);

    private static bool SafeVisible(GodotObject? obj)
    {
        if (obj == null || !GodotObject.IsInstanceValid(obj)) return false;
        try
        {
            if (obj is Node node)
            {
                if (!node.IsInsideTree()) return false;
                return node is not CanvasItem canvas || canvas.IsVisibleInTree();
            }
            if (obj is CanvasItem item) return item.IsVisibleInTree();
            return true;
        }
        catch { return false; }
    }

    private string? _controlCharacter;
    private int _controlAscension;
    public void SetCharacterPreference(string? character) => _controlCharacter = character;
    public void SetAscensionPreference(int ascension) => _controlAscension = Math.Clamp(ascension, 0, 20);

    private void _statusLineSet(string text) => StatusLine = text;

    // ===================== Overlay screens =====================

    private async Task HandleOverlayAsync(Node top, CancellationToken ct)
    {
        var now = System.Environment.TickCount64;
        switch (top)
        {
            case NCardRewardSelectionScreen cardScreen:
                Mode = "card_reward";
                await HandleCardRewardAsync(cardScreen, ct);
                return;

            case NRewardsScreen rewardsScreen:
                Mode = "rewards";
                StatusLine = "挑挑拣拣战利品";
                await HandleRewardsScreenAsync(rewardsScreen, ct);
                return;

            case NGameOverScreen:
                await HandleGameOverAsync(ct);
                return;

            case NDeckUpgradeSelectScreen:
                Mode = "reward_select";
                StatusLine = "选择要升级的卡牌";
                await RunBuiltinAsync(() => new DeckUpgradeScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NDeckTransformSelectScreen:
                Mode = "reward_select";
                StatusLine = "选择要变化的卡牌";
                await RunBuiltinAsync(() => new DeckTransformScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NDeckEnchantSelectScreen:
                Mode = "reward_select";
                StatusLine = "选择要附魔的卡牌";
                await RunBuiltinAsync(() => new DeckEnchantScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NDeckCardSelectScreen:
                Mode = "card_select";
                StatusLine = "从牌库里挑选卡牌";
                await RunBuiltinAsync(() => new DeckCardSelectScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NSimpleCardSelectScreen:
                Mode = "card_select";
                StatusLine = "选择卡牌";
                await RunBuiltinAsync(() => new SimpleCardSelectScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NCombatPileCardSelectScreen combatPileScreen:
                Mode = "card_select";
                await HandleCombatPileSelectAsync(combatPileScreen, ct);
                return;

            case NChooseACardSelectionScreen:
                Mode = "card_select";
                StatusLine = "发现可选卡牌";
                await RunBuiltinAsync(() => new ChooseACardScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NChooseABundleSelectionScreen:
                Mode = "reward_select";
                StatusLine = "挑选一捆卡牌";
                await RunBuiltinAsync(() => new ChooseABundleScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NChooseARelicSelection:
                Mode = "reward_select";
                StatusLine = "挑选遗物";
                await RunBuiltinAsync(() => new ChooseARelicScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            case NCrystalSphereScreen:
                Mode = "event";
                StatusLine = "玩转水晶球";
                await RunBuiltinAsync(() => new CrystalSphereScreenHandler().HandleAsync(_rng, ct), ct);
                return;

            default:
                var typeName = top.GetType().Name;
                if (typeName.Contains("HextechRuneSelection", StringComparison.OrdinalIgnoreCase))
                {
                    Mode = "rune_select";
                    await HandleHextechSelectionAsync(top, ct);
                    return;
                }
                if (_lastUnknownOverlay != typeName || now - _lastOverlayLogAt > 5000)
                {
                    _lastUnknownOverlay = typeName;
                    _lastOverlayLogAt = now;
                    _log.Add("system", $"遇到尚未专门处理的界面：{typeName}，先等它自己消失。");
                }
                Mode = "overlay";
                StatusLine = $"等待界面：{typeName}";
                await Task.Delay(250, ct);
                return;
        }
    }

    private async Task HandleRewardsScreenAsync(NRewardsScreen screen, CancellationToken ct)
    {
        if (!ReferenceEquals(_rewardsScreenRef, screen))
        {
            _rewardsScreenRef = screen;
            _rewardsClicked.Clear();
        }
        var rs = RunManager.Instance.DebugOnlyGetState();
        var me = rs != null ? LocalContext.GetMe(rs) : null;
        bool hasPotionSlot = me?.HasOpenPotionSlots ?? false;

        var buttons = GameUtil.FindAll<NRewardButton>(screen)
            .Where(b => b.IsEnabled && GameUtil.IsVisible(b) && b.Reward != null && !_rewardsClicked.Contains(b))
            .ToList();
        // Prefer non-potion rewards; potions only when there is an open slot.
        NRewardButton? pick = buttons.FirstOrDefault(b => b.Reward is not PotionReward)
                              ?? (hasPotionSlot ? buttons.FirstOrDefault(b => b.Reward is PotionReward) : null);
        if (pick != null)
        {
            _rewardsClicked.Add(pick);
            string rewardType = pick.Reward?.GetType().Name ?? "Reward";
            string label = rewardType switch
            {
                "GoldReward" => "金币",
                "RelicReward" => "遗物",
                "PotionReward" => "药水",
                "CardReward" => "卡牌",
                "CardRemovalReward" => "移除卡牌",
                "SpecialCardReward" => "特殊卡牌",
                _ => "奖励"
            };
            Thought = $"战利品！收下{label}～";
            StatusLine = $"领取奖励：{label}";
            _log.Add("reward", $"领取战利品：{label}");
            try { pick.ForceClick(); } catch (Exception ex) { _log.Add("error", "领取奖励失败：" + ex.Message); }
            await Task.Delay(320, ct);
            return;
        }

        var proceed = GameUtil.FindFirst<NProceedButton>(screen);
        if (proceed != null && proceed.IsEnabled && GameUtil.IsVisible(proceed))
        {
            Thought = "奖励拿完啦，继续前进！";
            StatusLine = "离开奖励界面";
            try { proceed.ForceClick(); } catch (Exception ex) { _log.Add("error", "离开奖励界面失败：" + ex.Message); }
            await Task.Delay(250, ct);
            return;
        }
        StatusLine = "整理战利品中...";
        await Task.Delay(150, ct);
    }

    private async Task HandleCombatPileSelectAsync(NCombatPileCardSelectScreen screen, CancellationToken ct)
    {
        var now = System.Environment.TickCount64;
        if (!ReferenceEquals(_combatPileRef, screen))
        {
            _combatPileRef = screen;
            _combatPileClicked.Clear();
            _combatPileAt = 0;
            _log.Add("card_select", "战斗中需要从牌堆挑选卡牌。");
        }
        if (now - _combatPileAt < 280) return;
        _combatPileAt = now;

        string prompt = "";
        try
        {
            var label = screen.GetNodeOrNull<RichTextLabel>("%BottomLabel");
            if (label != null)
            {
                prompt = GameUtil.Clean(label.GetParsedText());
                if (string.IsNullOrWhiteSpace(prompt)) prompt = GameUtil.Clean(label.Text);
            }
        }
        catch { }
        var pl = prompt.ToLowerInvariant();
        bool wantsBadCard = pl.Contains("丢弃") || pl.Contains("消耗") || pl.Contains("移除") || pl.Contains("放回") ||
                            pl.Contains("discard") || pl.Contains("exhaust") || pl.Contains("remove");
        bool wantsGoodCard = pl.Contains("手牌") || pl.Contains("加入") || pl.Contains("抽取") || pl.Contains("获得") ||
                             pl.Contains("hand") || pl.Contains("draw") || pl.Contains("add");

        var holders = GameUtil.FindAll<NGridCardHolder>(screen)
            .Where(h => h.CardModel != null && GameUtil.IsVisible(h))
            .ToList();
        var remaining = holders.Where(h => !_combatPileClicked.Contains(h)).ToList();
        var confirm = screen.GetNodeOrNull<NConfirmButton>("%Confirm");

        // Pick a card first (if a choice is available), then confirm when allowed.
        if (remaining.Count > 0 && (holders.Count > _combatPileClicked.Count))
        {
            var scored = new List<(NGridCardHolder Holder, CardModel Card, double Score)>();
            foreach (var h in remaining)
            {
                double sc = 0;
                try { sc = CardEvaluator.MetaScore(h.CardModel!, null); } catch { }
                scored.Add((h, h.CardModel!, sc));
            }
            scored.Sort((a, b) => wantsBadCard ? a.Score.CompareTo(b.Score) : b.Score.CompareTo(a.Score));
            var pick = scored[0];
            // Don't pick a second card if confirm is already available and we already picked one (manual confirm mode).
            if (_combatPileClicked.Count > 0 && confirm != null && confirm.IsEnabled)
            {
                // fallthrough to confirm
            }
            else
            {
                _combatPileClicked.Add(pick.Holder);
                Thought = $"{(wantsBadCard ? "处理掉" : "选出")}【{GameUtil.CardName(pick.Card)}】{(string.IsNullOrWhiteSpace(prompt) ? "" : "：" + Truncate(prompt, 26))}";
                StatusLine = $"从牌堆选择：{GameUtil.CardName(pick.Card)}";
                try { pick.Holder.EmitSignal(NCardHolder.SignalName.Pressed, pick.Holder); } catch (Exception ex) { _log.Add("error", "牌堆选牌失败：" + ex.Message); }
                await Task.Delay(120, ct);
                return;
            }
        }

        if (confirm != null && confirm.IsEnabled)
        {
            try { confirm.ForceClick(); } catch (Exception ex) { _log.Add("error", "牌堆选牌确认失败：" + ex.Message); }
            await Task.Delay(150, ct);
            return;
        }
        // No holders and confirm disabled: fallback to the first clickable holder grid signal.
        if (holders.Count == 0)
        {
            StatusLine = "等待牌堆展示卡牌...";
        }
    }

    private async Task HandleHextechSelectionAsync(Node screen, CancellationToken ct)
    {
        var now = System.Environment.TickCount64;
        if (!ReferenceEquals(_hextechRef, screen))
        {
            _hextechRef = screen;
            _hextechAt = now;
            _hextechCardClicks = 0;
            _log.Add("rune", "海克斯符文选择界面出现，鱼鱼挑一个顺眼的！");
        }
        StatusLine = "挑选海克斯符文";
        if (now - _hextechAt < 650) return;

        var buttons = GameUtil.FindAll<BaseButton>(screen).Where(b => SafeVisible(b)).ToList();
        // 1) Confirm button enabled -> press it.
        string[] confirmNames = { "PlayerRuneConfirm", "EnemyOnlyConfirm", "SelfPickConfirm", "RuneConfirm", "Confirm" };
        BaseButton? confirm = null;
        foreach (var b in buttons)
        {
            var n = b.Name.ToString();
            if (confirmNames.Contains(n) && !b.Disabled)
            {
                confirm = b;
                break;
            }
        }
        if (confirm != null)
        {
            _hextechAt = now;
            Thought = "就选这个符文啦，确认！";
            _log.Add("rune", "确认海克斯符文选择。");
            try { confirm.EmitSignal(BaseButton.SignalName.Pressed); } catch { }
            await Task.Delay(500, ct);
            return;
        }

        // 2) Otherwise pick a rune card (buttons are named "<Id>_Card").
        var cards = buttons.Where(b =>
        {
            var n = b.Name.ToString();
            return n.EndsWith("_Card", StringComparison.OrdinalIgnoreCase) && !b.Disabled;
        }).ToList();
        if (cards.Count > 0)
        {
            var card = cards[_hextechCardClicks % cards.Count];
            _hextechCardClicks++;
            _hextechAt = now;
            Thought = $"挑中符文：{card.Name.ToString().Replace("_Card", "")}";
            StatusLine = "选择海克斯符文";
            try { card.EmitSignal(BaseButton.SignalName.Pressed); } catch { }
            await Task.Delay(350, ct);
            return;
        }

        // 3) Self-pick style buttons (SelfPick_<id>).
        var selfPicks = buttons.Where(b =>
        {
            var n = b.Name.ToString();
            return n.StartsWith("SelfPick_", StringComparison.OrdinalIgnoreCase) && !n.Contains("Confirm") && !n.Contains("Panel") && !n.Contains("Grid") && !n.Contains("Scroll") && !b.Disabled;
        }).ToList();
        if (selfPicks.Count > 0)
        {
            var pick = selfPicks[_hextechCardClicks % selfPicks.Count];
            _hextechCardClicks++;
            _hextechAt = now;
            Thought = "挑选符文：" + pick.Name.ToString().Replace("SelfPick_", "");
            try { pick.EmitSignal(BaseButton.SignalName.Pressed); } catch { }
            await Task.Delay(350, ct);
            return;
        }
        StatusLine = "研究海克斯符文中...";
    }

    private async Task RunBuiltinAsync(Func<Task> action, CancellationToken ct)
    {
        try
        {
            await action();
            await Task.Delay(150, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.Add("error", "处理界面时出错：" + ex.Message);
            await Task.Delay(300, ct);
        }
    }

    private async Task HandleCardRewardAsync(NCardRewardSelectionScreen screen, CancellationToken ct)
    {
        var now = System.Environment.TickCount64;
        if (!ReferenceEquals(_cardScreenRef, screen))
        {
            _cardScreenRef = screen;
            _cardScreenAt = now;
            _cardSkipAttempts = 0;
            _cardLastActionAt = 0;
            StatusLine = "挑选一张卡牌奖励";
            return;
        }
        if (now - _cardScreenAt < 420 || now - _cardLastActionAt < 300)
        {
            // Let the cards fly in / give the previous action time to resolve.
            return;
        }
        var holders = GameUtil.FindAll<NCardHolder>(screen)
            .Where(h => h.CardModel != null && GameUtil.IsVisible(h))
            .ToList();
        if (holders.Count == 0) return;

        var rs = RunManager.Instance.DebugOnlyGetState();
        var me = LocalContext.GetMe(rs);
        var deck = me?.Deck.Cards?.ToList() ?? new List<CardModel>();
        bool bossReward = false;
        try { bossReward = rs?.CurrentRoom?.RoomType == RoomType.Boss; } catch { }

        var scored = new List<(NCardHolder Holder, CardModel Card, double Score)>();
        foreach (var h in holders)
        {
            var card = h.CardModel!;
            double sc = 0;
            try { sc = CardEvaluator.MetaScore(card, deck); } catch { }
            scored.Add((h, card, sc));
        }
        scored.Sort((a, b) => b.Score.CompareTo(a.Score));
        var best = scored[0];
        double threshold = CardEvaluator.RewardThreshold(deck, bossReward);

        if (best.Score >= threshold || _cardSkipAttempts >= 2)
        {
            if (_cardSkipAttempts >= 2 && best.Score < threshold)
            {
                _log.Add("card_reward", $"跳过没有生效，改拿评分最高的一张：{GameUtil.CardName(best.Card)}。");
            }
            else
            {
                _log.Add("card_reward", $"选牌：{GameUtil.CardName(best.Card)}（评分 {best.Score:0.0}，门槛 {threshold:0.0}，牌库 {deck.Count} 张）");
            }
            Thought = $"这张【{GameUtil.CardName(best.Card)}】看起来不错，收下！";
            try
            {
                best.Holder.EmitSignal(NCardHolder.SignalName.Pressed, best.Holder);
            }
            catch (Exception ex)
            {
                _log.Add("error", "选牌点击失败：" + ex.Message);
            }
            _cardLastActionAt = now;
            _cardSkipAttempts = 0;
            await Task.Delay(200, ct);
            return;
        }

        // Skip: pick the visible "skip" alternative button (usually the first one; Reroll comes after it).
        var altContainer = GameUtil.FindAll<Node>(screen).FirstOrDefault(n => n.Name == "RewardAlternatives");
        var alts = altContainer != null
            ? altContainer.GetChildren().OfType<NCardRewardAlternativeButton>().Where(a => GameUtil.IsVisible(a)).ToList()
            : GameUtil.FindAll<NCardRewardAlternativeButton>(screen).Where(a => GameUtil.IsVisible(a)).ToList();
        if (alts.Count > 0)
        {
            int skipIndex = 0;
            for (int i = 0; i < alts.Count; i++)
            {
                var label = alts[i].GetNodeOrNull<Label>("Label");
                var text = label?.Text ?? "";
                if (text.Contains("跳过") || text.Contains("Skip", StringComparison.OrdinalIgnoreCase)) { skipIndex = i; break; }
            }
            var alt = alts[skipIndex];
            _cardSkipAttempts++;
            Thought = "这些牌都不太合胃口，跳过，省得把牌库弄臃肿。";
            _cardLastActionAt = now;
            if (_cardSkipAttempts == 1)
            {
                _log.Add("card_reward", $"跳过卡牌奖励（最高分 {best.Score:0.0} < {threshold:0.0}）。");
                try { alt.ForceClick(); } catch (Exception ex) { _log.Add("error", "跳过点击失败：" + ex.Message); }
            }
            else
            {
                // ForceClick did not close the screen; invoke the screen's completion handler directly (timing/animation guard workaround).
                try
                {
                    var mi = typeof(NCardRewardSelectionScreen).GetMethod("OnAlternateRewardSelected", BindingFlags.Instance | BindingFlags.NonPublic);
                    mi?.Invoke(screen, new object[] { skipIndex });
                    _log.Add("card_reward", "通过反射触发跳过选项。");
                }
                catch (Exception ex) { _log.Add("error", "反射跳过失败：" + ex.InnerException?.Message ?? ex.Message); }
            }
        }
        else
        {
            // No skip button available: take the best one.
            _log.Add("card_reward", $"没有找到跳过按钮，拿走【{GameUtil.CardName(best.Card)}】。");
            try { best.Holder.EmitSignal(NCardHolder.SignalName.Pressed, best.Holder); } catch { }
            _cardSkipAttempts = 0;
            _cardLastActionAt = now;
        }
        await Task.Delay(200, ct);
    }

    private async Task HandleGameOverAsync(CancellationToken ct)
    {
        Mode = "game_over";
        InCombat = false;
        StatusLine = "这一局结束啦，总结一下...";
        Thought = "不管输赢，鱼鱼都尽力了！";
        var rs = RunManager.Instance.DebugOnlyGetState();
        if (!_runEndRecorded && rs != null)
        {
            _runEndRecorded = true;
            bool victory = !rs.IsGameOver;
            int totalFloor = rs.TotalFloor;
            int act = rs.CurrentActIndex;
            string cname = "鱼鱼";
            try
            {
                var me = LocalContext.GetMe(rs);
                if (me != null) cname = GameUtil.CharacterName(me);
                RewardFloorIfNeeded(rs, me!);
            }
            catch { }
            string detail = $"第 {act + 1} 幕 · {totalFloor} 层";
            _pet.OnRunEnd(victory, totalFloor, act, cname, detail);
        }
        try
        {
            await new GameOverScreenHandler().HandleAsync(_rng, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.Add("error", "结算画面处理出错：" + ex.Message);
        }
        await Task.Delay(400, ct);
        _forceNewRun = true;
        _runEndRecorded = false;
    }

    // ===================== Map =====================

    private async Task HandleMapAsync(RunState rs, Player me, NMapScreen map, CancellationToken ct)
    {
        var candidates = NextMapCandidates(rs);
        if (candidates.Count == 0)
        {
            StatusLine = "地图正在生成，稍等一下...";
            return;
        }
        RewardFloorIfNeeded(rs, me);

        MapPoint chosen;
        if (candidates.Count == 1)
        {
            chosen = candidates[0];
        }
        else
        {
            double bestScore = double.MinValue;
            chosen = candidates[0];
            foreach (var c in candidates)
            {
                double sc = BestPathScore(c, 4, rs, me);
                if (sc > bestScore) { bestScore = sc; chosen = c; }
            }
        }

        var nodes = GameUtil.FindAll<NMapPoint>(map);
        var target = nodes.FirstOrDefault(n => n.Point != null && n.Point.coord.Equals(chosen.coord));
        if (target == null || !target.IsEnabled)
        {
            StatusLine = $"去往「{PointTypeName(chosen.PointType)}」的路还没亮...";
            return;
        }
        var now = System.Environment.TickCount64;
        if (_mapPendingCoord.HasValue && _mapPendingCoord.Value.Equals(chosen.coord) && now - _mapPendingAt < 2800)
        {
            return;
        }
        _mapPendingCoord = chosen.coord;
        _mapPendingAt = now;
        _pet.AddXp(1, null);
        Thought = $"下一站：{PointTypeName(chosen.PointType)}（第 {chosen.coord.row + 1} 行）";
        StatusLine = $"向「{PointTypeName(chosen.PointType)}」出发！";
        _log.Add("map", $"走图：选择 {PointTypeName(chosen.PointType)}（行 {chosen.coord.row} 列 {chosen.coord.col}）");
        try { target.ForceClick(); } catch (Exception ex) { _log.Add("error", "地图点击失败：" + ex.Message); }
        await Task.Delay(150, ct);
    }

    private static List<MapPoint> NextMapCandidates(RunState rs)
    {
        var result = new List<MapPoint>();
        try
        {
            if (rs.VisitedMapCoords.Count == 0)
            {
                result.AddRange(rs.Map.GetPointsInRow(0));
                if (result.Count == 0 && rs.Map.StartingMapPoint != null) result.Add(rs.Map.StartingMapPoint);
            }
            else
            {
                var last = rs.VisitedMapCoords[^1];
                var point = rs.Map.GetPoint(last);
                if (point != null) result.AddRange(point.Children);
            }
        }
        catch { }
        return result;
    }

    private static double NodeWeight(MapPoint p, RunState rs, Player me)
    {
        double hpRatio = me.Creature.MaxHp > 0 ? (double)me.Creature.CurrentHp / me.Creature.MaxHp : 1;
        int gold = me.Gold;
        return p.PointType switch
        {
            MapPointType.Monster => 3.2,
            MapPointType.Elite => hpRatio > 0.68 ? 7.8 : hpRatio > 0.5 ? 3.5 : -2.0,
            MapPointType.RestSite => hpRatio < 0.62 ? 10.0 : 6.2,
            MapPointType.Shop => gold >= 160 ? 7.2 : gold >= 90 ? 5.0 : 2.4,
            MapPointType.Treasure => 8.0,
            MapPointType.Unknown => 4.6,
            MapPointType.Ancient => 9.0,
            MapPointType.Boss => 5.0,
            _ => 2.0
        };
    }

    private static double BestPathScore(MapPoint node, int depth, RunState rs, Player me)
    {
        if (depth <= 0 || node == null) return 0;
        double w = NodeWeight(node, rs, me);
        double bestChild = 0;
        foreach (var child in node.Children)
        {
            double sc = BestPathScore(child, depth - 1, rs, me);
            if (sc > bestChild) bestChild = sc;
        }
        return w + bestChild * 0.86;
    }

    public static string PointTypeName(MapPointType type)
    {
        return type switch
        {
            MapPointType.Monster => "怪物",
            MapPointType.Elite => "精英",
            MapPointType.Boss => "首领",
            MapPointType.RestSite => "休息处",
            MapPointType.Shop => "商店",
            MapPointType.Treasure => "宝箱",
            MapPointType.Unknown => "未知",
            MapPointType.Ancient => "远古",
            _ => "未知"
        };
    }

    public static string RoomLabel(RoomType type)
    {
        return type switch
        {
            RoomType.Monster => "怪物房间",
            RoomType.Elite => "精英房间",
            RoomType.Boss => "首领房间",
            RoomType.Treasure => "宝箱房间",
            RoomType.Shop => "商店",
            RoomType.Event => "事件",
            RoomType.RestSite => "休息处",
            RoomType.Map => "地图",
            _ => "房间"
        };
    }

    // ===================== Combat =====================

    /// <summary>
    /// 处理战斗中的手牌选择界面（NPlayerHand 的 SimpleSelect / UpgradeSelect 模式）。
    /// 触发例子：响指（选择一张牌获得保留）、弃牌、消耗、手牌升级等。
    /// 这不是 NOverlayStack 上的覆盖层，而是手牌本身的特殊模式，所以单独在这里检测。
    /// </summary>
    private async Task<bool> HandleHandSelectionAsync(CancellationToken ct)
    {
        var hand = NPlayerHand.Instance;
        if (hand == null || !GodotObject.IsInstanceValid(hand) || !hand.IsInCardSelection)
        {
            if (_wasInHandSelection)
            {
                _wasInHandSelection = false;
                _handSelectionPicked.Clear();
                _handSelectionPrompt = "";
                _log.Add("hand_select", "手牌选择完成，继续战斗。");
            }
            return false;
        }

        string currentPrompt = ReadHandSelectionPrompt(hand);
        if (!_wasInHandSelection)
        {
            _wasInHandSelection = true;
            _handSelectionPicked.Clear();
            _handSelectionAt = 0;
            _handSelectionPrompt = currentPrompt;
            _log.Add("hand_select", $"需要选择手牌：{_handSelectionPrompt}");
        }
        else if (!string.IsNullOrWhiteSpace(currentPrompt) && currentPrompt != _handSelectionPrompt)
        {
            // 同一张牌/连续效果可能紧接着弹出第二轮不同提示的选牌，重置本轮选择状态。
            _handSelectionPrompt = currentPrompt;
            _handSelectionPicked.Clear();
            _handSelectionAt = 0;
            _log.Add("hand_select", $"新的手牌选择：{_handSelectionPrompt}");
        }

        var now = System.Environment.TickCount64;
        if (now - _handSelectionAt < 160) return true;
        _handSelectionAt = now;

        // 读取 CardSelectorPrefs（MinSelect / MaxSelect）来判断需要选几张。
        int minSelect = 1;
        int maxSelect = 1;
        int selectedCount = _handSelectionPicked.Count;
        try
        {
            var prefsField = typeof(NPlayerHand).GetField("_prefs", BindingFlags.Instance | BindingFlags.NonPublic);
            var prefs = prefsField?.GetValue(hand);
            if (prefs != null)
            {
                var t = prefs.GetType();
                var minP = t.GetProperty("MinSelect");
                var maxP = t.GetProperty("MaxSelect");
                if (minP != null) minSelect = Math.Max(0, Convert.ToInt32(minP.GetValue(prefs)));
                if (maxP != null) maxSelect = Math.Max(1, Convert.ToInt32(maxP.GetValue(prefs)));
            }
            var selField = typeof(NPlayerHand).GetField("_selectedCards", BindingFlags.Instance | BindingFlags.NonPublic);
            if (selField?.GetValue(hand) is System.Collections.ICollection col) selectedCount = col.Count;
        }
        catch { }

        // 至少选 minSelect 张；若为“可选的至多 N 张”（minSelect=0），也主动选 1 张做点有利的事。
        int target = minSelect > 0 ? minSelect : Math.Min(maxSelect, 1);
        target = Math.Clamp(target, 0, Math.Max(1, maxSelect));
        selectedCount = Math.Max(selectedCount, _handSelectionPicked.Count);

        var confirm = hand.GetNodeOrNull<NConfirmButton>("%SelectModeConfirmButton");
        bool confirmReady = confirm != null && GodotObject.IsInstanceValid(confirm) && confirm.IsEnabled && GameUtil.IsVisible(confirm);

        if (selectedCount >= target || target == 0)
        {
            if (confirmReady)
            {
                if (selectedCount > 0 && selectedCount < minSelect)
                {
                    // 还没达到最少张数，继续选。
                }
                else
                {
                    Thought = $"选好了，确认这 {selectedCount} 张牌。";
                    StatusLine = $"确认手牌选择（{selectedCount} 张）";
                    _log.Add("hand_select", $"确认手牌选择：{selectedCount} 张（{_handSelectionPrompt}）。");
                    try { confirm!.ForceClick(); } catch (Exception ex) { _log.Add("error", "手牌选择确认失败：" + ex.Message); }
                    // 连续选牌效果（如多段“选择一张牌” ）会在确认后立刻开启下一轮，清空本轮已选记录。
                    _handSelectionPicked.Clear();
                    _handSelectionAt = 0;
                    await Task.Delay(180, ct);
                    return true;
                }
            }
            else
            {
                StatusLine = "整理选中的手牌...";
                await Task.Delay(100, ct);
                return true;
            }
        }

        var holders = hand.ActiveHolders
            .Where(h => h != null && GodotObject.IsInstanceValid(h) && h.CardModel != null && GameUtil.IsVisible(h))
            .ToList();
        if (holders.Count == 0)
        {
            // 没有可点的牌了：如果确认按钮可用就确认，否则等状态刷新。
            if (confirmReady)
            {
                try { confirm!.ForceClick(); } catch { }
                await Task.Delay(180, ct);
            }
            else
            {
                StatusLine = "等待可选的手牌...";
                await Task.Delay(100, ct);
            }
            return true;
        }

        string prompt = _handSelectionPrompt ?? "";
        string pl = prompt.ToLowerInvariant();
        bool wantsBadCard = ContainsAny(pl, "丢弃", "弃牌", "消耗", "移除", "变化", "转化", "变形", "失去", "置回", "放回", "回到牌堆", "牌堆顶", "虚无", "discard", "exhaust", "remove", "transform", "put back", "ethereal");
        bool isUpgrade = ContainsAny(pl, "升级", "upgrade");

        double ScoreForSelection(CardModel card)
        {
            try
            {
                if (isUpgrade) return CardEvaluator.UpgradePriority(card);
                return CardEvaluator.MetaScore(card, null);
            }
            catch { return 0; }
        }

        var remaining = holders.Where(h => !_handSelectionPicked.Contains(h.CardModel!)).ToList();
        if (remaining.Count == 0) remaining = holders;
        remaining.Sort((a, b) =>
        {
            int cmp = ScoreForSelection(a.CardModel!).CompareTo(ScoreForSelection(b.CardModel!));
            return wantsBadCard ? cmp : -cmp;
        });
        var pick = remaining[0];
        var card = pick.CardModel!;
        _handSelectionPicked.Add(card);

        string actionWord = wantsBadCard ? "舍弃" : isUpgrade ? "升级" : "保留";
        Thought = $"{(string.IsNullOrWhiteSpace(prompt) ? "" : prompt)} 选【{GameUtil.CardName(card)}】→ {actionWord}";
        StatusLine = $"手牌选择：{GameUtil.CardName(card)}（{actionWord}）";
        _log.Add("hand_select", $"从手牌选择【{GameUtil.CardName(card)}】（{actionWord}，{_handSelectionPrompt}）。");
        try
        {
            pick.EmitSignal(NCardHolder.SignalName.Pressed, pick);
        }
        catch (Exception ex)
        {
            _log.Add("error", "手牌选择点击失败：" + ex.Message);
        }
        await Task.Delay(180, ct);
        return true;
    }

    private static string ReadHandSelectionPrompt(NPlayerHand hand)
    {
        try
        {
            var label = hand.GetNodeOrNull<RichTextLabel>("%SelectionHeader");
            if (label != null)
            {
                var text = GameUtil.Clean(label.GetParsedText());
                if (string.IsNullOrWhiteSpace(text)) text = GameUtil.Clean(label.Text);
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        }
        catch { }
        return "选择手牌";
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        foreach (var k in keywords)
        {
            if (text.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private async Task HandleCombatAsync(RunState runState, Player me, CancellationToken ct)
    {
        var state = CombatManager.Instance.DebugOnlyGetState();
        var pcs = me.PlayerCombatState;
        if (state == null || pcs == null) return;

        if (!ReferenceEquals(_combatStateRef, state))
        {
            _combatStateRef = state;
            _combatTurn = 0;
            _combatTurnEnded = false;
            _combatPotionUsedThisTurn = false;
            _combatWasActive = true;
            _combatBlacklist.Clear();
            try
            {
                _combatRoomType = runState.BaseRoom?.RoomType ?? runState.CurrentRoom?.RoomType ?? RoomType.Monster;
            }
            catch { _combatRoomType = RoomType.Monster; }
            var enemies = state.Enemies.Where(e => e.IsAlive).ToList();
            _combatBossName = enemies.FirstOrDefault()?.Name ?? "首领";
            _combatEliteName = enemies.FirstOrDefault()?.Name ?? "精英";
            var names = string.Join("、", enemies.Take(3).Select(e => e.Name));
            _log.Add("combat", $"进入战斗：{names}（{RoomLabel(_combatRoomType)}，第 {runState.TotalFloor} 层）");
            StatusLine = $"与 {names} 斗智斗勇中";
        }

        if (pcs.Phase != PlayerTurnPhase.Play)
        {
            StatusLine = pcs.Phase switch
            {
                PlayerTurnPhase.None => "对面正在行动，鱼鱼屏住呼吸...",
                PlayerTurnPhase.Start => "回合开始，摸牌中...",
                PlayerTurnPhase.AutoPrePlay => "回合开始效果结算中...",
                PlayerTurnPhase.AutoPostPlay => "回合结束效果结算中...",
                PlayerTurnPhase.End => "回合收尾中...",
                _ => "等待出牌时机..."
            };
            return;
        }

        if (pcs.TurnNumber != _combatTurn)
        {
            _combatTurn = pcs.TurnNumber;
            _combatTurnEnded = false;
            _combatPotionUsedThisTurn = false;
            _combatBlacklist.Clear();
        }
        if (_combatTurnEnded)
        {
            StatusLine = "本回合已结束，等对面出招...";
            return;
        }

        int alive = state.Enemies.Count(e => e.IsAlive);
        int incoming = CardEvaluator.EstimateIncoming(state, me);
        var snap = new CombatSnapshot
        {
            State = state,
            Me = me,
            Pcs = pcs,
            Enemies = state.Enemies.Where(e => e.IsAlive).ToList(),
            HittableEnemies = state.HittableEnemies.Where(e => e.IsAlive).ToList(),
            Incoming = incoming
        };
        StatusLine = $"第 {pcs.TurnNumber} 回合 · 能量 {pcs.Energy} · 来袭 {incoming} · 敌人 {alive}";

        CombatDecision decision;
        try { decision = CombatBrain.Decide(snap, _combatBlacklist, _combatPotionUsedThisTurn); }
        catch (Exception ex)
        {
            _log.Add("error", "鱼脑算牌出错：" + ex.Message);
            decision = new CombatDecision { Kind = CombatDecisionKind.EndTurn };
        }
        Thought = decision.Thought;

        switch (decision.Kind)
        {
            case CombatDecisionKind.PlayCard when decision.Card != null:
            {
                var card = decision.Card;
                int prevEnergy = pcs.Energy;
                int prevHand = pcs.Hand.Cards.Count;
                bool ok = false;
                try { ok = card.TryManualPlay(decision.Target); } catch (Exception ex) { _log.Add("error", "出牌失败：" + ex.Message); }
                if (!ok)
                {
                    _combatBlacklist.Add(card);
                    return;
                }
                _pet.OnCardPlayed(decision.ExpectedDamage);
                if (decision.IsLethal) _log.Add("combat", $"斩杀机会！{GameUtil.CardName(card)} → {(decision.Target != null ? decision.Target.Name : "目标")}");
                // Wait until the card actually resolves (leaves hand / energy drops / play phase ends).
                await GameUtil.WaitUntilAsync(() =>
                {
                    if (!CombatManager.Instance.IsInProgress) return true;
                    var liveMe = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());
                    var livePcs = liveMe?.PlayerCombatState;
                    if (livePcs == null) return true;
                    if (livePcs.Phase != PlayerTurnPhase.Play) return true;
                    if (livePcs.Energy != prevEnergy) return true;
                    if (!livePcs.Hand.Cards.Any(c => ReferenceEquals(c, card))) return true;
                    return false;
                }, 2600, ct, 40);

                // If the card is still in hand after the wait, blacklist it for this turn to prevent loops.
                try
                {
                    if (CombatManager.Instance.IsInProgress && ReferenceEquals(LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState())?.PlayerCombatState, pcs) &&
                        pcs.Phase == PlayerTurnPhase.Play && pcs.Energy == prevEnergy && pcs.Hand.Cards.Any(c => ReferenceEquals(c, card)) && pcs.Hand.Cards.Count == prevHand)
                    {
                        _combatBlacklist.Add(card);
                    }
                }
                catch { }
                await Task.Delay(Math.Max(30, SpeedMs / 2), ct);
                return;
            }
            case CombatDecisionKind.UsePotion when decision.Potion != null:
            {
                try
                {
                    decision.Potion.EnqueueManualUse(decision.Target);
                    _combatPotionUsedThisTurn = true;
                    _log.Add("potion", $"喝下药水：{GameUtil.PotionName(decision.Potion)}");
                }
                catch (Exception ex)
                {
                    _log.Add("error", "使用药水失败：" + ex.Message);
                    _combatPotionUsedThisTurn = true;
                }
                await Task.Delay(500, ct);
                return;
            }
            case CombatDecisionKind.EndTurn:
            default:
                _combatTurnEnded = true;
                try { PlayerCmd.EndTurn(me, canBackOut: false); }
                catch (Exception ex) { _log.Add("error", "结束回合失败：" + ex.Message); _combatTurnEnded = false; }
                await Task.Delay(120, ct);
                return;
        }
    }

    private void FinishCombatReward(RunState runState, Player me)
    {
        _combatWasActive = false;
        _combatStateRef = null;
        try
        {
            if (!me.Creature.IsAlive) return;
            _pet.OnKill();
            if (_combatRoomType == RoomType.Boss)
            {
                _pet.OnBossDefeated(_combatBossName, runState.CurrentActIndex);
                _log.Add("combat", $"击败首领：{_combatBossName}！");
            }
            else if (_combatRoomType == RoomType.Elite)
            {
                _pet.OnEliteDefeated(_combatEliteName);
                _log.Add("combat", $"击败精英：{_combatEliteName}！");
            }
            RewardFloorIfNeeded(runState, me);
        }
        catch { }
    }

    // ===================== Rest site =====================

    private async Task HandleRestSiteAsync(RunState rs, Player me, CancellationToken ct)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var room = root.GetNodeOrNull<NRestSiteRoom>("/root/Game/RootSceneContainer/Run/RoomContainer/RestSiteRoom");
        if (room == null) { StatusLine = "正在走进休息处..."; return; }
        var key = RoomKey(rs, "rest");
        var proceed = room.ProceedButton;

        if (_restKey != key)
        {
            var buttons = GameUtil.FindAll<NRestSiteButton>(room)
                .Where(b => b.Option != null && b.Option.IsEnabled && GameUtil.IsVisible(b))
                .ToList();
            if (buttons.Count > 0)
            {
                double hpRatio = me.Creature.MaxHp > 0 ? (double)me.Creature.CurrentHp / me.Creature.MaxHp : 1;
                NRestSiteButton? pick = null;
                double best = double.MinValue;
                foreach (var b in buttons)
                {
                    double sc = ScoreRestOption(b.Option, hpRatio);
                    if (sc > best) { best = sc; pick = b; }
                }
                if (pick != null)
                {
                    _restKey = key;
                    string optName = GameUtil.Loc(pick.Option.Title, pick.Option.OptionId);
                    Thought = $"在休息处选择「{optName}」";
                    StatusLine = $"休息处：{optName}";
                    _log.Add("rest", $"休息处选择：{optName}（HP {me.Creature.CurrentHp}/{me.Creature.MaxHp}）");
                    try { pick.ForceClick(); } catch (Exception ex) { _log.Add("error", "休息处点击失败：" + ex.Message); }
                    await Task.Delay(350, ct);
                    return;
                }
            }
        }

        if (proceed != null && proceed.IsEnabled && GameUtil.IsVisible(proceed))
        {
            try { proceed.ForceClick(); } catch { }
            await Task.Delay(250, ct);
            return;
        }
        StatusLine = "休息处处理中...";
        await Task.Delay(150, ct);
    }

    private static double ScoreRestOption(MegaCrit.Sts2.Core.Entities.RestSite.RestSiteOption option, double hpRatio)
    {
        string id = (option.OptionId ?? "").ToLowerInvariant();
        string title = GameUtil.Loc(option.Title, "");
        string desc = GameUtil.Loc(option.Description, "");
        string all = (id + " " + title + " " + desc).ToLowerInvariant();
        double score = 4.5;
        bool isHeal = all.Contains("heal") || all.Contains("休息") || all.Contains("回复") || all.Contains("恢复");
        bool isSmith = all.Contains("smith") || all.Contains("锻造") || all.Contains("升级");
        if (isHeal)
        {
            score = hpRatio < 0.5 ? 11.0 : hpRatio < 0.68 ? 8.8 : hpRatio < 0.82 ? 5.6 : 2.2;
        }
        else if (isSmith)
        {
            score = hpRatio >= 0.68 ? 7.6 : hpRatio >= 0.5 ? 5.2 : 2.6;
        }
        if (desc.Contains("遗物") || id.Contains("dig")) score += 1.5;
        if (desc.Contains("最大生命")) score += hpRatio < 0.7 ? 2.0 : 0.8;
        if (desc.Contains("诅咒")) score -= 5.0;
        if (desc.Contains("失去") && desc.Contains("生命")) score -= hpRatio < 0.6 ? 4.0 : 1.2;
        return score;
    }

    // ===================== Event =====================

    private async Task HandleEventAsync(RunState rs, Player me, CancellationToken ct)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var eventRoom = root.GetNodeOrNull<Node>("/root/Game/RootSceneContainer/Run/RoomContainer/EventRoom");
        if (eventRoom == null) { StatusLine = "正在走进事件房间..."; return; }
        var key = RoomKey(rs, "event");
        if (_eventKey != key)
        {
            _eventKey = key;
            _eventTried.Clear();
            _eventOptionsSignature = "";
            _log.Add("event", "进入事件房间，看看有什么奇遇。");
        }

        // FakeMerchant style event: just proceed if present.
        var fakeMerchant = GameUtil.FindFirst<NFakeMerchant>(eventRoom);
        if (fakeMerchant != null)
        {
            var p = GameUtil.FindFirst<NProceedButton>(fakeMerchant);
            if (p != null && p.IsEnabled && GameUtil.IsVisible(p))
            {
                StatusLine = "离开奇怪的事件...";
                try { p.ForceClick(); } catch { }
                await Task.Delay(350, ct);
                return;
            }
        }

        // Ancient event dialogue.
        var ancient = GameUtil.FindFirst<NAncientEventLayout>(eventRoom);
        if (ancient != null)
        {
            var currentOptions = GameUtil.FindAll<NEventOptionButton>(ancient)
                .Where(o => o.Option != null && o.IsEnabled && GameUtil.IsVisible(o) && !o.Option.IsLocked).ToList();
            if (currentOptions.Count == 0)
            {
                var hitbox = ancient.GetNodeOrNull<NButton>("%DialogueHitbox");
                if (hitbox != null && hitbox.Visible && hitbox.IsEnabled)
                {
                    StatusLine = "和远古存在对话中...";
                    try { hitbox.EmitSignal(NClickableControl.SignalName.Released, hitbox); } catch { }
                    await Task.Delay(450, ct);
                    return;
                }
            }
        }

        var options = GameUtil.FindAll<NEventOptionButton>(eventRoom)
            .Where(o => o.Option != null && o.IsEnabled && GameUtil.IsVisible(o) && !o.Option.IsLocked)
            .ToList();
        if (options.Count == 0)
        {
            StatusLine = "事件剧情播放中...";
            await Task.Delay(200, ct);
            return;
        }

        string sig = string.Join("|", options.Select(o => o.Option.TextKey));
        if (sig != _eventOptionsSignature)
        {
            _eventOptionsSignature = sig;
            // Options changed: only keep tried markers for options that still exist with the same text key.
            _eventTried.IntersectWith(options.Select(o => o.Option.TextKey));
        }

        // Never pick a lethal option if another option exists.
        List<NEventOptionButton> candidates = options;
        var safe = new List<NEventOptionButton>();
        foreach (var o in options)
        {
            bool kills = false;
            try
            {
                kills = o.Option.WillKillPlayer != null && o.Event?.Owner != null && o.Option.WillKillPlayer(o.Event.Owner);
            }
            catch { }
            if (!kills) safe.Add(o);
        }
        if (safe.Count > 0) candidates = safe;

        // If there is a proceed option, the event is resolved: leave.
        var proceedOpt = candidates.FirstOrDefault(o => o.Option.IsProceed);
        if (proceedOpt != null)
        {
            Thought = "事件讲完啦，继续爬塔！";
            StatusLine = "离开事件房间";
            try { proceedOpt.ForceClick(); } catch { }
            await Task.Delay(300, ct);
            return;
        }

        var untried = candidates.Where(o => !_eventTried.Contains(o.Option.TextKey) && !o.Option.WasChosen).ToList();
        if (untried.Count == 0)
        {
            untried = candidates.Where(o => !_eventTried.Contains(o.Option.TextKey)).ToList();
        }
        if (untried.Count == 0)
        {
            // Everything tried once; click the highest scored one (handles confirmation toggles) with a throttle.
            untried = candidates;
        }

        double hpRatio = me.Creature.MaxHp > 0 ? (double)me.Creature.CurrentHp / me.Creature.MaxHp : 1;
        NEventOptionButton? pick = null;
        double bestScore = double.MinValue;
        foreach (var o in untried)
        {
            double sc = ScoreEventOption(o, hpRatio);
            if (sc > bestScore) { bestScore = sc; pick = o; }
        }
        if (pick == null) return;

        _eventTried.Add(pick.Option.TextKey);
        string title = GameUtil.Loc(pick.Option.Title, pick.Option.TextKey);
        string desc = GameUtil.Loc(pick.Option.Description, "");
        Thought = $"事件选择：「{title}」";
        StatusLine = $"事件：{title}";
        _log.Add("event", $"事件选择：{title}（{Truncate(desc, 48)}）");
        try { pick.ForceClick(); } catch (Exception ex) { _log.Add("error", "事件点击失败：" + ex.Message); }
        await Task.Delay(650, ct);
    }

    private static string Truncate(string s, int len)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= len ? s : s[..len] + "…";
    }

    private static double ScoreEventOption(NEventOptionButton o, double hpRatio)
    {
        string title = GameUtil.Loc(o.Option.Title, "");
        string desc = GameUtil.Loc(o.Option.Description, "");
        string all = (title + " " + desc).ToLowerInvariant();
        double score = 0;
        if (o.Option.IsProceed) return 999;

        if (all.Contains("诅咒")) score -= 6.0;
        if (all.Contains("遗物")) score += 4.5;
        if (all.Contains("升级")) score += 2.0;
        if (all.Contains("移除") || all.Contains("变化")) score += 1.8;
        if (all.Contains("复制")) score += 1.5;
        if (all.Contains("金币")) score += 1.8;
        if (all.Contains("药水")) score += 1.4;
        if (all.Contains("最大生命"))
        {
            score += (all.Contains("失去") || all.Contains("减少")) ? -2.6 : 2.6;
        }
        if (all.Contains("回复") || all.Contains("治疗") || all.Contains("恢复"))
        {
            score += hpRatio < 0.62 ? 3.4 : 1.2;
        }
        if (all.Contains("卡牌") && !all.Contains("诅咒")) score += 0.9;
        if (all.Contains("战斗") || all.Contains("敌人") || all.Contains("精英") || all.Contains("首领"))
        {
            score += hpRatio < 0.55 ? -3.0 : -0.4;
        }
        if (all.Contains("失去") || all.Contains("减少"))
        {
            score -= hpRatio < 0.5 ? 2.0 : 0.8;
        }
        if (all.Contains("获得") || all.Contains("得到")) score += 0.8;
        if (all.Contains("钱") || all.Contains("付费") || all.Contains("花费"))
        {
            score -= 0.6;
        }
        // Slight preference for the first option on ties, deterministic.
        return score;
    }

    // ===================== Shop =====================

    private async Task HandleShopAsync(RunState rs, Player me, CancellationToken ct)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var room = root.GetNodeOrNull<NMerchantRoom>("/root/Game/RootSceneContainer/Run/RoomContainer/MerchantRoom");
        if (room == null) { StatusLine = "正在走进商店..."; return; }
        var key = RoomKey(rs, "shop");
        if (_shopKey != key)
        {
            _shopKey = key;
            _shopOpened = false;
            _shopDone = false;
            _shopTried.Clear();
            _log.Add("shop", $"逛商店（金币 {me.Gold}）。");
        }
        if (_shopBusy) return;

        var now = System.Environment.TickCount64;
        if (room.Inventory == null) return;

        if (!room.Inventory.IsOpen)
        {
            if (!_shopOpened)
            {
                _shopOpened = true;
                if (now - _lastShopActionAt < 500) return;
                _lastShopActionAt = now;
                StatusLine = "推开商店的门，看看货架...";
                try { room.OpenInventory(); } catch (Exception ex) { _log.Add("error", "打开商店失败：" + ex.Message); }
                await Task.Delay(550, ct);
                return;
            }
            var proceed = room.ProceedButton;
            if (proceed != null && proceed.IsEnabled && GameUtil.IsVisible(proceed))
            {
                if (now - _lastShopActionAt < 350) return;
                _lastShopActionAt = now;
                StatusLine = "买完啦，继续爬塔！";
                try { proceed.ForceClick(); } catch { }
                await Task.Delay(300, ct);
                return;
            }
            StatusLine = "商店准备中...";
            await Task.Delay(150, ct);
            return;
        }

        if (_shopDone)
        {
            // Close the inventory if it is still open.
            var back = GameUtil.FindFirst<NBackButton>(room);
            if (back != null && GameUtil.IsVisible(back))
            {
                try { back.ForceClick(); } catch { }
                await Task.Delay(300, ct);
            }
            else
            {
                _shopDone = false;
                _shopOpened = true;
            }
            return;
        }

        if (now - _lastShopActionAt < 300) return;

        var deck = me.Deck.Cards.ToList();
        NMerchantSlot? bestSlot = null;
        double bestValue = double.MinValue;
        string bestLabel = "";
        foreach (var slot in room.Inventory.GetAllSlots())
        {
            try
            {
                var entry = slot.Entry;
                if (entry == null || !entry.IsStocked || !entry.EnoughGold) continue;
                if (_shopTried.Contains(entry)) continue;
                if (entry is MerchantCardRemovalEntry) continue;
                int cost = entry.Cost;
                int goldLeft = me.Gold - cost;
                double value = double.MinValue;
                string label = "";
                switch (entry)
                {
                    case MerchantRelicEntry re:
                        if (goldLeft >= 8 || cost <= 160)
                        {
                            value = 9.2;
                            label = "遗物 " + (re.Model != null ? GameUtil.RelicName(re.Model) : "?");
                        }
                        break;
                    case MerchantCardEntry ce:
                    {
                        var card = ce.CreationResult?.Card;
                        if (card == null) break;
                        double sc = CardEvaluator.MetaScore(card, deck);
                        double threshold = Math.Max(4.2, CardEvaluator.RewardThreshold(deck) - 0.4);
                        if (sc >= threshold && goldLeft >= 12)
                        {
                            value = sc - 1.5;
                            label = "卡牌 " + GameUtil.CardName(card) + $"（评分 {sc:0.0}）";
                        }
                        break;
                    }
                    case MerchantPotionEntry pe:
                        if (me.HasOpenPotionSlots && goldLeft >= 35 && me.Potions.Count() < me.MaxPotionCount)
                        {
                            value = 5.6 + (pe.Model?.Rarity == PotionRarity.Rare ? 0.5 : 0);
                            label = "药水 " + (pe.Model != null ? GameUtil.PotionName(pe.Model) : "?");
                        }
                        break;
                }
                if (value > bestValue)
                {
                    bestValue = value;
                    bestSlot = slot;
                    bestLabel = label;
                }
            }
            catch { }
        }

        if (bestSlot == null)
        {
            _shopDone = true;
            _lastShopActionAt = now;
            Thought = "货架上没有值得买的，省下金币～";
            _log.Add("shop", "没有合适的商品，离开货架。");
            var back = GameUtil.FindFirst<NBackButton>(room);
            if (back != null && GameUtil.IsVisible(back))
            {
                try { back.ForceClick(); } catch { }
                await Task.Delay(300, ct);
            }
            return;
        }

        // Buy the chosen slot. The purchase may open overlay screens (e.g. relic rewards), so drain them while it runs.
        var chosenEntry = bestSlot.Entry;
        int chosenCost = chosenEntry.Cost;
        _shopTried.Add(chosenEntry);
        _shopBusy = true;
        _lastShopActionAt = now;
        Thought = $"买下 {bestLabel}（{chosenCost} 金）";
        StatusLine = $"购物：{bestLabel}";
        _log.Add("shop", $"购买 {bestLabel}，花费 {chosenCost} 金币（剩余预计 {me.Gold - chosenCost}）。");
        try
        {
            Task purchaseTask;
            try
            {
                purchaseTask = chosenEntry.OnTryPurchaseWrapper(room.Inventory.Inventory);
            }
            catch (Exception ex)
            {
                _log.Add("error", "购买失败：" + ex.Message);
                _shopBusy = false;
                return;
            }
            await DrainOverlaysUntilAsync(purchaseTask, ct);
            await Task.Delay(320, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log.Add("error", "购买结算出错：" + ex.Message); }
        finally { _shopBusy = false; }
    }

    private async Task DrainOverlaysUntilAsync(Task pending, CancellationToken ct)
    {
        try
        {
            while (!pending.IsCompleted)
            {
                ct.ThrowIfCancellationRequested();
                var stack = NOverlayStack.Instance;
                if (stack != null && stack.ScreenCount > 0)
                {
                    var top = stack.Peek() as Node;
                    if (top != null)
                    {
                        await HandleOverlayAsync(top, ct);
                        await Task.Delay(80, ct);
                        continue;
                    }
                }
                await Task.Delay(60, ct);
            }
            await pending;
        }
        catch
        {
            if (!pending.IsCompleted)
            {
                _ = pending.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }
            throw;
        }
    }

    // ===================== Treasure =====================

    private async Task HandleTreasureAsync(RunState rs, Player me, CancellationToken ct)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var room = root.GetNodeOrNull<NTreasureRoom>("/root/Game/RootSceneContainer/Run/RoomContainer/TreasureRoom");
        if (room == null) { StatusLine = "正在走进宝箱房..."; return; }
        var key = RoomKey(rs, "treasure");
        if (_treasureKey != key)
        {
            _treasureKey = key;
            _treasureStep = 0;
            _treasureStepAt = 0;
            _log.Add("treasure", $"发现宝箱（第 {rs.TotalFloor} 层）！");
        }
        var now = System.Environment.TickCount64;
        if (now - _treasureStepAt < 500) return;

        var proceed = room.ProceedButton;
        if (_treasureStep == 0)
        {
            var chest = room.GetNodeOrNull<NClickableControl>("Chest");
            if (chest != null)
            {
                _treasureStep = 1;
                _treasureStepAt = now;
                Thought = "开宝箱！会开出什么好东西呢？";
                StatusLine = "开宝箱！";
                try { chest.ForceClick(); } catch { }
                await Task.Delay(650, ct);
            }
            return;
        }
        if (_treasureStep == 1)
        {
            var holders = GameUtil.FindAll<NTreasureRoomRelicHolder>(room)
                .Where(h => h.IsEnabled && GameUtil.IsVisible(h))
                .ToList();
            if (holders.Count > 0)
            {
                _treasureStepAt = now;
                Thought = "拿走宝箱里的遗物～";
                StatusLine = "挑选宝箱遗物";
                try { holders[0].ForceClick(); } catch { }
                await Task.Delay(400, ct);
                return;
            }
            if (proceed == null || !proceed.IsEnabled)
            {
                // Maybe the chest needs another click or an overlay is opening.
                var chest = room.GetNodeOrNull<NClickableControl>("Chest");
                if (chest != null && now - _treasureStepAt > 900)
                {
                    _treasureStepAt = now;
                    try { chest.ForceClick(); } catch { }
                }
                return;
            }
            _treasureStep = 2;
        }
        if (_treasureStep >= 2 && proceed != null && proceed.IsEnabled && GameUtil.IsVisible(proceed))
        {
            _treasureStepAt = now;
            StatusLine = "收好遗物，继续出发。";
            try { proceed.ForceClick(); } catch { }
            await Task.Delay(250, ct);
        }
    }

    private static string RoomKey(RunState rs, string tag)
    {
        try
        {
            return $"{tag}:{rs.CurrentActIndex}:{rs.TotalFloor}:{rs.CurrentRoom?.RoomType}:{rs.CurrentRoom?.Id}";
        }
        catch
        {
            return tag + ":unknown";
        }
    }
}
