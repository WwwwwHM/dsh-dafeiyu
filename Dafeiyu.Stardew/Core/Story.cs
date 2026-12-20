using System.Collections;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

/// <summary>
/// 星露谷「主线推进」模块：社区中心（祝尼魔收集包）主线。
/// 1) 8:00~13:00 从公交站进入鹈鹕镇，触发镇长带看社区中心的剧情（解锁社区中心 + 接「老鼠问题」）；
/// 2) 进社区中心，走到发光的祝尼魔纸条旁按交互键，真正打开纸条菜单（标记已读、次日巫师来信）；
/// 3) 收到巫师信后去煤矿森林西北角的巫师塔，看完剧情拿到能读懂祝尼魔文字的魔法药水；
/// 4) 之后背包里有能捐的收集包物品/闲钱够捐金库时，去社区中心逐片区域打开纸条：
///    用 Bundle.tryToDepositThisItem 捐物品、扣钱捐金库、领取收集包奖励；整片区域凑齐时
///    触发游戏原版 markAreaAsComplete / areaCompleteReward / restoreAreaCutscene 区域修复动画；
/// 5) 季节觅食（如冬天的番红花/水晶果/冬根/雪地根）还缺时，顺路去森林、公交站、后山、山区、镇上捡/挖。
/// 全部走游戏自身的剧情、菜单、收集包与奖励逻辑，不直接改存档字段。
/// </summary>
internal sealed partial class AutoFarmer
{
    private const int StoryVaultReserve = 3000;

    private sealed class StoryIngredient
    {
        public string Id = "";
        public int? Category;
        public int Stack;
        public int Quality;
        public string Name = "?";
    }

    private sealed class StoryBundleMeta
    {
        public int Index;
        public int Area;
        public string AreaName = "";
        public string Name = "";
        public string DisplayName = "";
        public string RewardDesc = "";
        public bool IsMoney;
        public int Cost;
        public int Slots;
        public List<StoryIngredient> Ingredients = new();
    }

    private sealed class NextHop
    {
        public Warp? Warp;
        public Point DoorTile = new(-1, -1);
        public string? DoorAction;
        public string TargetName = "";
    }

    private readonly struct DoorWarpInfo
    {
        public readonly Point Tile;
        public readonly string Action;
        public readonly string Target;
        public readonly bool Touch; // true=TouchAction（踩上去触发），false=Action（站旁边按交互键）
        public DoorWarpInfo(Point tile, string action, string target, bool touch = false) { Tile = tile; Action = action; Target = target; Touch = touch; }
    }

    private bool _didStoryMidDayToday;
    private bool _didStoryForageToday;
    private int _storyDonatedToday;
    private int _storyBundlesDoneToday;
    private int _storyAreasDoneToday;
    private int _storyWizardTriedDay = -1;
    private bool _storySeenNoteLogged;
    private bool _storyWizardLogged;
    private static Dictionary<int, StoryBundleMeta>? _storyBundleMeta;
    private static readonly Dictionary<string, List<DoorWarpInfo>> _doorWarpCache = new();

    // 社区中心 6 片区域里祝尼魔纸条所在格（与原版 CommunityCenter.getNotePosition 一致；下标=区域编号 0~5）
    private static readonly Point[] StoryNoteTiles =
    {
        new(14, 5),   // 0 茶水间 Pantry
        new(14, 23),  // 1 工艺室 Crafts Room
        new(40, 10),  // 2 鱼缸 Fish Tank
        new(63, 14),  // 3 锅炉房 Boiler Room
        new(55, 6),   // 4 金库 Vault
        new(46, 11),  // 5 布告栏 Bulletin Board
    };

    // =====================================================================
    // 基础状态 / 缓存
    // =====================================================================

    private static int StoryDayStamp()
    {
        try { return Game1.year * 10000 + (int)Game1.season * 100 + Game1.dayOfMonth; } catch { return 0; }
    }

    private static CommunityCenter? StoryCc()
    {
        try { return Game1.RequireLocation<CommunityCenter>("CommunityCenter"); } catch { return null; }
    }

    private static bool StoryMailInList(IEnumerable<string>? list, string mail)
    {
        if (list == null) return false;
        foreach (var m in list)
            if (m == mail || m.StartsWith(mail + "%", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>已收到的信（mailReceived 里，不含明天的）。</summary>
    private static bool StoryMailReceived(string mail)
    {
        try { return Game1.player != null && StoryMailInList(Game1.player.mailReceived, mail); } catch { return false; }
    }

    /// <summary>已收到或明天会收到的信（对应 hasOrWillReceiveMail）。</summary>
    private static bool StoryHasMail(string mail)
    {
        try
        {
            var p = Game1.player;
            if (p == null) return false;
            if (StoryMailInList(p.mailReceived, mail)) return true;
            foreach (var m in p.mailForTomorrow)
                if (m == mail || m.StartsWith(mail + "%", StringComparison.Ordinal)) return true;
            return false;
        }
        catch { return false; }
    }

    private static bool StoryCcDoorUnlocked()
    {
        try { return Game1.MasterPlayer != null && Game1.MasterPlayer.mailReceived.Contains("ccDoorUnlock"); } catch { return false; }
    }

    private static bool StoryCcUnlocked()
    {
        try
        {
            if (StoryCcDoorUnlocked()) return true;
            return Game1.isLocationAccessible("CommunityCenter");
        }
        catch { return false; }
    }

    private static bool StoryCanReadJunimo()
    {
        try { return StoryMailReceived("canReadJunimoText"); } catch { return false; }
    }

    private static string StoryAreaLabel(int area)
    {
        try
        {
            string s = CommunityCenter.getAreaDisplayNameFromNumber(area);
            if (!string.IsNullOrWhiteSpace(s)) return s;
        }
        catch { }
        return area switch
        {
            0 => "茶水间", 1 => "工艺室", 2 => "鱼缸", 3 => "锅炉房", 4 => "金库", 5 => "布告栏", _ => "社区中心"
        };
    }

    private static string StoryObjectName(string id)
    {
        try
        {
            string qid = id.StartsWith("(") ? id : "(O)" + id;
            var it = ItemRegistry.Create(qid);
            if (it != null && !string.IsNullOrWhiteSpace(it.DisplayName)) return it.DisplayName;
        }
        catch { }
        return id;
    }

    private static void StoryResetCache()
    {
        _storyBundleMeta = null;
        _doorWarpCache.Clear();
    }

    /// <summary>解析当前存档的收集包定义（Game1.netWorldState.Value.BundleData），带缓存。</summary>
    private static Dictionary<int, StoryBundleMeta> StoryMeta()
    {
        if (_storyBundleMeta != null) return _storyBundleMeta;
        var map = new Dictionary<int, StoryBundleMeta>();
        try
        {
            foreach (var kv in Game1.netWorldState.Value.BundleData)
            {
                string key = kv.Key ?? "";
                string raw = kv.Value ?? "";
                string[] kp = key.Split('/');
                if (kp.Length < 2 || !int.TryParse(kp[1], out int idx)) continue;
                string[] parts = raw.Split('/');
                if (parts.Length < 3) continue;
                var meta = new StoryBundleMeta
                {
                    Index = idx,
                    Area = CommunityCenter.getAreaNumberFromName(kp[0]),
                    Name = parts[0],
                    DisplayName = parts.Length > 6 && !string.IsNullOrWhiteSpace(parts[6]) ? parts[6] : parts[0],
                    RewardDesc = parts.Length > 1 ? parts[1] : ""
                };
                meta.AreaName = StoryAreaLabel(meta.Area);
                var toks = ArgUtility.SplitBySpace(parts[2]);
                for (int i = 0; i + 2 < toks.Length; i += 3)
                {
                    int stack = int.TryParse(toks[i + 1], out var st) ? st : 1;
                    int quality = int.TryParse(toks[i + 2], out var q) ? q : 0;
                    var ing = new StoryIngredient { Stack = Math.Max(1, stack), Quality = quality };
                    string idOrCat = toks[i];
                    if (int.TryParse(idOrCat, out int cat) && cat < 0) ing.Category = cat;
                    else ing.Id = idOrCat;
                    meta.Ingredients.Add(ing);
                }
                meta.Slots = meta.Ingredients.Count;
                if (parts.Length > 4 && int.TryParse(parts[4], out int slotsOverride) && slotsOverride > 0) meta.Slots = slotsOverride;
                if (meta.Ingredients.Count > 0 && meta.Ingredients[meta.Ingredients.Count - 1].Category == -1)
                {
                    meta.IsMoney = true;
                    meta.Cost = meta.Ingredients[meta.Ingredients.Count - 1].Stack;
                }
                // 解析每个材料的显示名（只做一次）
                foreach (var ing in meta.Ingredients)
                {
                    try
                    {
                        if (ing.Category == -1) { ing.Name = "金币"; continue; }
                        if (ing.Category.HasValue)
                        {
                            string rep = JunimoNoteMenu.GetRepresentativeItemId(new BundleIngredientDescription(ing.Category.Value.ToString(), ing.Stack, ing.Quality, false));
                            string rn = StoryObjectName(rep);
                            ing.Name = (string.IsNullOrEmpty(rn) || rn == rep) ? "任意同类物品" : "任意" + rn + "类";
                        }
                        else
                        {
                            ing.Name = StoryObjectName(ing.Id);
                        }
                    }
                    catch { ing.Name = string.IsNullOrEmpty(ing.Id) ? "?" : ing.Id; }
                }
                map[idx] = meta;
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("story-meta", "解析收集包数据失败：" + ex.Message, LogLevel.Warn);
        }
        _storyBundleMeta = map;
        return map;
    }

    private static bool StoryBundleIsComplete(StoryBundleMeta meta, bool[]? bools)
    {
        if (bools == null) return false;
        int done = 0;
        for (int i = 0; i < bools.Length; i++) if (bools[i]) done++;
        return done >= meta.Slots;
    }

    private static void StoryBundleCounts(CommunityCenter cc, out int done, out int total)
    {
        done = 0; total = 0;
        try
        {
            var states = cc.bundlesDict();
            var metas = StoryMeta();
            foreach (var kv in states)
            {
                total++;
                if (metas.TryGetValue(kv.Key, out var meta) ? StoryBundleIsComplete(meta, kv.Value) : (kv.Value != null && kv.Value.All(b => b))) done++;
            }
        }
        catch { }
    }

    private static int StoryAreasDone(CommunityCenter cc)
    {
        int n = 0;
        try { for (int i = 0; i < 6; i++) if (cc.areasComplete[i]) n++; } catch { }
        return n;
    }

    /// <summary>一个物品是否匹配某个收集包材料（和 Bundle.IsValidItemForThisIngredientDescription 同规则，忽略腌制/风味）。</summary>
    private static bool StoryItemMatches(Item? item, StoryIngredient ing)
    {
        if (item == null) return false;
        try
        {
            if (ing.Quality > item.Quality) return false;
            if (ing.Category.HasValue)
            {
                if (item.QualifiedItemId == "(O)107" && ing.Category.Value == -5) return true;
                return item.Category == ing.Category.Value;
            }
            if (string.IsNullOrEmpty(ing.Id)) return false;
            return ItemRegistry.HasItemId(item, ing.Id);
        }
        catch { return false; }
    }

    private static bool StoryIsToolLike(Item it) => it is Tool || it is MeleeWeapon || it is FishingRod;

    // =====================================================================
    // 每日入口（由 DayRoutine 调用）
    // =====================================================================

    /// <summary>清晨第一时间：社区中心还没解锁时，趁 8:00~13:00 从公交站进镇触发剧情并读纸条。</summary>
    private IEnumerator StoryMorningRoutine()
    {
        if (!_control.SdAutoStory || !Context.IsWorldReady || _quitRequested) yield break;
        bool fest = false;
        try { fest = Utility.isFestivalDay() || Game1.isFestival(); } catch { }
        if (fest) yield break;
        if (StoryCcUnlocked()) yield break;
        yield return StoryUnlockAndReadNote();
    }

    /// <summary>白天（农活干完、出货之前）：拜访巫师 / 采集应季收集包觅食物 / 去社区中心捐收集包。</summary>
    private IEnumerator StoryMidDayRoutine()
    {
        if (!_control.SdAutoStory || !Context.IsWorldReady || _quitRequested) yield break;
        if (_didStoryMidDayToday) yield break;
        _didStoryMidDayToday = true;
        bool festToday = false;
        try { festToday = Utility.isFestivalDay() || Game1.isFestival(); } catch { }
        if (festToday) yield break; // 节日当天不去镇上/森林（会误入节日活动）
        if (Game1.timeOfDay >= 2100) yield break;
        if (!StoryCcUnlocked()) yield break;

        // 1) 巫师塔：读过祝尼魔纸条（seenJunimoNote）、还没喝到读懂祝尼魔文字的药水（巫师塔的剧情只要求读过纸条）
        if (StoryMailReceived("seenJunimoNote") && !StoryCanReadJunimo())
        {
            yield return StoryVisitWizard();
            if (!Context.IsWorldReady || _quitRequested) yield break;
        }

        // 2) 季节觅食采集（如冬季番红花/水晶果/冬根/雪地根）：时间还早才去
        if (Game1.timeOfDay < 1600 && !_didStoryForageToday && _control.SdAutoForage && StoryNeededSeasonForageMissing().Count > 0)
        {
            yield return StoryForageTrip();
            if (!Context.IsWorldReady || _quitRequested) yield break;
        }

        // 3) 去社区中心捐收集包（背包里有能捐的东西 / 闲钱够捐金库 / 还没读过纸条）
        if (Game1.timeOfDay < 2030 && StoryHasPendingDonations())
        {
            yield return StoryVisitCommunityCenter();
        }
    }

    // =====================================================================
    // 1) 社区中心解锁：公交站等 8:00 → 进镇看剧情 → 进社区中心读纸条
    // =====================================================================

    private static int StorySafeAccessible()
    {
        try { return Game1.isLocationAccessible("CommunityCenter") ? 1 : 0; } catch { return -1; }
    }

    private IEnumerator StoryUnlockAndReadNote()
    {
        if (_quitRequested) yield break;
        var p = Game1.player;
        if (p == null) yield break;

        SetMode("story", "主线·社区中心", "去鹈鹕镇看看社区中心吧！", "正在前往公交站，准备 8:00 从公交站进入鹈鹕镇触发剧情。");
        yield return GoToLocation("BusStop");
        if (!Context.IsWorldReady) yield break;
        if (Game1.currentLocation?.NameOrUniqueName != "BusStop")
        {
            WarnOnce("story_busstop_fail", "没走到公交站……明天再试试。");
            if (Game1.currentLocation?.NameOrUniqueName != "Farm") yield return GoToLocation("Farm");
            yield break;
        }

        // 镇长只在 8:00~13:00 在社区中心门口：先等到 8:00
        int guard = 0;
        while (Context.IsWorldReady && !_quitRequested && Game1.timeOfDay < 800 && guard++ < 14400)
        {
            SetMode("story", "主线·等镇上开门", "还没到 8 点，在公交站等一等镇长～", "等到 8:00 再从公交站进入鹈鹕镇，触发社区中心剧情。");
            yield return null;
        }
        if (!Context.IsWorldReady || _quitRequested) yield break;
        if (Game1.timeOfDay >= 1315 || Game1.isFestival())
        {
            WarnOnce("story_unlock_late", "今天已经太晚（或赶上节日）啦，来不及触发社区中心剧情，明天早点去～");
            yield return GoToLocation("Farm");
            yield break;
        }

        SetMode("story", "主线·社区中心", "进镇子咯！", "正从公交站走进鹈鹕镇，触发社区中心剧情。");
        yield return GoToLocation("Town");
        yield return WaitStorySettle(18000);
        if (!Context.IsWorldReady) yield break;

        _mod.Monitor.Log($"[story] 进镇后：loc={Game1.currentLocation?.NameOrUniqueName} time={Game1.timeOfDay} ccDoorUnlock={StoryCcDoorUnlocked()} accessible={StorySafeAccessible()} unlocked={StoryCcUnlocked()} mail=[{string.Join(",", Game1.player.mailReceived)}] events=[{string.Join(",", Game1.player.eventsSeen)}]", LogLevel.Info);

        if (!StoryCcUnlocked())
        {
            WarnOnce("story_unlock_fail", "进了镇子但社区中心剧情还没触发（可能天气/时间/入口不对），明天再试试～");
            yield return GoToLocation("Farm");
            yield break;
        }

        Log("story", "🎬 社区中心剧情触发啦！镇长带着鱼鱼参观破旧的社区中心，里面好像住着奇妙的小祝尼魔……", true);
        SetMode("story", "主线·社区中心", "去社区中心里面看看！", "正在走到社区中心门口，进去找祝尼魔纸条。");
        yield return WaitPlayerFree(240);
        yield return StoryTownToCcAndBack();
        if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation?.NameOrUniqueName != "Farm")
            yield return GoToLocation("Farm");
    }

    /// <summary>当前在鹈鹕镇：走到社区中心门口进门 → 读纸条/捐收集包 → 离开回镇上。</summary>
    private IEnumerator StoryTownToCcAndBack()
    {
        if (!Context.IsWorldReady || _quitRequested) yield break;
        if (Game1.currentLocation?.NameOrUniqueName != "Town")
        {
            yield return GoToLocation("Town");
            yield return WaitStorySettle(3600);
        }
        if (!Context.IsWorldReady || Game1.currentLocation?.NameOrUniqueName != "Town" || !StoryCcUnlocked()) yield break;

        yield return StoryEnterCommunityCenter();
        yield return WaitStorySettle(1200);
        if (Game1.currentLocation is CommunityCenter)
        {
            yield return StoryDonateLoopInCc();
            yield return WaitStorySettle(900);
            if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation is CommunityCenter)
            {
                SetMode("story", "主线·回农场", "社区中心的事办完啦，回农场干活咯～", "正在离开社区中心。");
                yield return GoToLocation("Town");
            }
        }
    }

    private IEnumerator StoryEnterCommunityCenter()
    {
        if (!Context.IsWorldReady) yield break;
        var loc = Game1.currentLocation;
        if (loc == null || loc.NameOrUniqueName == "CommunityCenter") yield break;
        DoorWarpInfo? door = null;
        foreach (var d in FindDoorWarps(loc))
            if (string.Equals(d.Target, "CommunityCenter", StringComparison.OrdinalIgnoreCase)) { door = d; break; }
        if (door == null)
        {
            _mod.Monitor.Log($"[story] 镇上没扫到社区中心大门的 Action（共扫到 {FindDoorWarps(loc).Count} 个门）", LogLevel.Trace);
            if (StoryCcDoorUnlocked())
            {
                _mod.Monitor.Log("[story] 走 WarpCommunityCenter 同款传送进社区中心（兜底）", LogLevel.Trace);
                try { Game1.warpFarmer("CommunityCenter", 32, 23, false); } catch { }
                yield return WaitTicks(100);
            }
            else WarnOnce("story_cc_door_missing", "在镇上没找到社区中心的大门……");
            yield break;
        }
        _mod.Monitor.Log($"[story] 社区中心大门 @ ({door.Value.Tile.X},{door.Value.Tile.Y}) Action={door.Value.Action}", LogLevel.Trace);
        yield return WalkNear(door.Value.Tile);
        var p = Game1.player;
        for (int attempt = 0; attempt < 5 && Context.IsWorldReady && Game1.currentLocation == loc; attempt++)
        {
            if (Game1.dialogueUp || Game1.eventUp) { yield return WaitTicks(24); continue; }
            if (p.TilePoint != door.Value.Tile && Math.Abs(p.TilePoint.X - door.Value.Tile.X) + Math.Abs(p.TilePoint.Y - door.Value.Tile.Y) <= 1)
            {
                int dir = TilePath.DirTo(p.TilePoint, door.Value.Tile);
                if (dir >= 0) p.FacingDirection = dir;
                yield return null;
                try { Game1.tryToCheckAt(new Vector2(door.Value.Tile.X, door.Value.Tile.Y), p); } catch { }
            }
            else
            {
                yield return WalkNear(door.Value.Tile);
            }
            for (int w = 0; w < 30 && Context.IsWorldReady && Game1.currentLocation == loc; w++) yield return null;
            if (Game1.currentLocation != loc) yield break;
        }
        // 兜底：原版门动作没触发（比如被对话/位置卡住）时，走和 WarpCommunityCenter 完全相同的传送
        if (Context.IsWorldReady && Game1.currentLocation == loc && StoryCcDoorUnlocked())
        {
            _mod.Monitor.Log("[story] 社区中心大门交互没触发，走 WarpCommunityCenter 同款传送（兜底）", LogLevel.Trace);
            try { Game1.warpFarmer("CommunityCenter", 32, 23, false); } catch { }
            yield return WaitTicks(100);
        }
    }

    // =====================================================================
    // 2) 读祝尼魔纸条 & 捐收集包
    // =====================================================================

    private IEnumerator WaitStorySettle(int maxTicks)
    {
        int guard = 0, calm = 0;
        while (Context.IsWorldReady && guard++ < maxTicks)
        {
            if (!Context.IsWorldReady) yield break;
            bool busy = Game1.eventUp || Game1.CurrentEvent != null || Game1.dialogueUp || Game1.fadeToBlack || Game1.freezeControls ||
                        Game1.activeClickableMenu != null || (Game1.player != null && !Game1.player.CanMove) ||
                        Game1.viewportFreeze;
            if (!busy)
            {
                try { if (Game1.isViewportOnCustomPath()) busy = true; } catch { }
            }
            if (busy) { calm = 0; yield return null; }
            else
            {
                if (++calm >= 12) yield break;
                yield return null;
            }
        }
    }

    private static Point StoryNoteTile(int area) => StoryNoteTiles[Math.Clamp(area, 0, StoryNoteTiles.Length - 1)];

    /// <summary>走到纸条旁按交互键打开 JunimoNoteMenu；走不到/帧没对上时兜底直接用原版菜单构造器打开。</summary>
    private IEnumerator StoryOpenNoteMenu(int area, Action<bool> result)
    {
        result(false);
        var cc = StoryCc();
        var p = Game1.player;
        if (cc == null || p == null || !Context.IsWorldReady || Game1.currentLocation != cc) yield break;
        Point note = StoryNoteTile(area);
        yield return WalkNear(note);
        for (int attempt = 0; attempt < 5 && Context.IsWorldReady && Game1.currentLocation == cc; attempt++)
        {
            if (Game1.activeClickableMenu is JunimoNoteMenu) { result(true); yield break; }
            if (Game1.activeClickableMenu != null || Game1.eventUp || Game1.dialogueUp || p.UsingTool)
            {
                yield return WaitTicks(15);
                continue;
            }
            if (_lastWalkOk && p.TilePoint != note &&
                Math.Abs(p.TilePoint.X - note.X) + Math.Abs(p.TilePoint.Y - note.Y) <= 1)
            {
                int dir = TilePath.DirTo(p.TilePoint, note);
                if (dir >= 0) p.FacingDirection = dir;
                yield return null;
                try { Game1.tryToCheckAt(new Vector2(note.X, note.Y), p); } catch { }
            }
            for (int w = 0; w < 45 && Context.IsWorldReady; w++)
            {
                if (Game1.activeClickableMenu is JunimoNoteMenu) { result(true); yield break; }
                yield return null;
            }
            if (Game1.activeClickableMenu == null && !Game1.eventUp && !Game1.dialogueUp) yield return WalkNear(note);
            yield return WaitTicks(4);
        }
        if (Context.IsWorldReady && Game1.currentLocation == cc && Game1.activeClickableMenu == null && !Game1.eventUp && !Game1.dialogueUp)
        {
            bool created = false;
            try
            {
                Game1.activeClickableMenu = new JunimoNoteMenu(area, cc.bundlesDict());
                created = true;
            }
            catch (Exception ex) { ModEntry.LogOnce("story-note-menu", "打开祝尼魔纸条菜单失败：" + ex.Message, LogLevel.Warn); }
            if (created)
            {
                yield return WaitTicks(6);
                if (Game1.activeClickableMenu is JunimoNoteMenu) result(true);
            }
        }
    }

    private IEnumerator StoryDonateLoopInCc()
    {
        var cc = StoryCc();
        if (cc == null || Game1.currentLocation != cc) yield break;
        for (int pass = 0; pass < 8 && Context.IsWorldReady; pass++)
        {
            if (_quitRequested || Game1.currentLocation != cc) yield break;

            // 当前应该存在/可以出现的纸条区域
            var areas = new List<int>();
            for (int a = 0; a < 6; a++)
            {
                if (cc.areasComplete[a] || !cc.shouldNoteAppearInArea(a)) continue;
                if (!cc.isJunimoNoteAtArea(a))
                {
                    // 新解锁的区域还没把纸条画到地图上：让游戏自己播一遍「镜头移过去贴纸条」的小过场
                    cc.checkForNewJunimoNotes();
                    yield return WaitStorySettle(900);
                    if (!Context.IsWorldReady || Game1.currentLocation != cc) yield break;
                }
                if (!cc.areasComplete[a] && cc.shouldNoteAppearInArea(a)) areas.Add(a);
            }
            if (areas.Count == 0) break;

            bool anyProgress = false;
            foreach (int area in areas)
            {
                if (!Context.IsWorldReady || _quitRequested || Game1.currentLocation != cc) yield break;
                if (cc.areasComplete[area] || !cc.shouldNoteAppearInArea(area)) continue;

                bool opened = false;
                yield return StoryOpenNoteMenu(area, r => opened = r);
                if (!Context.IsWorldReady || Game1.currentLocation != cc) yield break;
                var menu = Game1.activeClickableMenu as JunimoNoteMenu;
                if (!opened || menu == null) continue;

                if (!_storySeenNoteLogged && StoryMailReceived("seenJunimoNote"))
                {
                    _storySeenNoteLogged = true;
                    Log("story", "📜 读到了社区中心的祝尼魔纸条！纸条上画着奇怪的符号……明天巫师应该会来信。", true);
                }

                bool areaCompleted = false;
                Action<bool> doneCb = v => areaCompleted = v;
                int before = _storyDonatedToday;
                if (area == 4) yield return StoryDonateVault(cc, menu, area, doneCb);
                else yield return StoryDonateItems(cc, menu, area, doneCb);
                if (!Context.IsWorldReady) yield break;

                if (_storyDonatedToday > before) anyProgress = true;

                if (Game1.activeClickableMenu is JunimoNoteMenu)
                {
                    try { Game1.exitActiveMenu(); } catch { }
                    yield return WaitTicks(10);
                }
                yield return WaitStorySettle(1200);
                if (!Context.IsWorldReady) yield break;

                if (areaCompleted && Game1.currentLocation == cc)
                {
                    // 和原版一样：关掉纸条菜单后播放区域修复动画（小祝尼魔出来修房子）
                    SetMode("story", "主线·修复社区中心", "小祝尼魔们开始修房间啦！", $"正在修复社区中心的「{StoryAreaLabel(area)}」。");
                    try { cc.restoreAreaCutscene(area); } catch (Exception ex) { ModEntry.LogOnce("story-restore", "播放区域修复动画失败：" + ex.Message, LogLevel.Trace); }
                    yield return WaitTicks(20);
                    yield return WaitStorySettle(2600);
                    if (!Context.IsWorldReady || Game1.currentLocation != cc) yield break;
                    _storyAreasDoneToday++;
                    Log("story", $"🏆 社区中心「{StoryAreaLabel(area)}」区域修复完成！（已修复 {StoryAreasDone(cc)}/6 片区域）", true);
                }
                yield return WaitStorySettle(300);
            }
            if (!anyProgress) break;
        }
    }

    private IEnumerator StoryDonateItems(CommunityCenter cc, JunimoNoteMenu menu, int area, Action<bool> areaCompleted)
    {
        var p = Game1.player;
        if (p == null) yield break;
        var metas = StoryMeta();
        foreach (var bundle in menu.bundles)
        {
            if (bundle == null || bundle.complete) continue;
            metas.TryGetValue(bundle.bundleIndex, out var meta);
            string bname = meta?.DisplayName ?? bundle.label ?? ("#" + bundle.bundleIndex);
            int guard = 0;
            while (!bundle.complete && guard++ < 12 && Context.IsWorldReady && !_quitRequested)
            {
                int slotIdx = -1;
                Item? item = null;
                int matchIdx = -1;
                for (int s = 0; s < p.Items.Count && slotIdx < 0; s++)
                {
                    var it = p.Items[s];
                    if (it == null || it.Stack <= 0 || StoryIsToolLike(it)) continue;
                    int mi;
                    try { mi = bundle.GetBundleIngredientDescriptionIndexForItem(it); } catch { continue; }
                    if (mi < 0 || mi >= bundle.ingredients.Count) continue;
                    var needCheck = bundle.ingredients[mi];
                    if (needCheck.completed || it.Stack < needCheck.stack) continue;
                    slotIdx = s; item = it; matchIdx = mi;
                }
                if (item == null || matchIdx < 0) break;

                var need = bundle.ingredients[matchIdx];
                int qty = need.stack;
                string itemName = item.DisplayName;
                bool removeSlot = item.Stack <= qty;
                try
                {
                    var slotComp = new ClickableTextureComponent(new Rectangle(0, 0, 64, 64), (Texture2D?)null, Rectangle.Empty, 1f) { item = null };
                    if (removeSlot) p.Items[slotIdx] = null;
                    var rest = bundle.tryToDepositThisItem(item, slotComp, "LooseSprites\\JunimoNote", menu);
                    if (rest != null && !p.Items.Contains(rest))
                    {
                        if (!p.addItemToInventoryBool(rest))
                        {
                            try { Utility.CollectOrDrop(rest); } catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.LogOnce("story-donate", "捐收集包物品失败：" + ex.Message, LogLevel.Warn);
                    yield break;
                }
                _storyDonatedToday++;
                Log("story", $"📦 往收集包「{bname}」里捐了 {itemName}×{qty}～");
                yield return WaitTicks(5);

                int completedCount = 0;
                foreach (var ing2 in bundle.ingredients) if (ing2.completed) completedCount++;
                if (completedCount >= bundle.numberOfIngredientSlots) break;
            }
            int done = 0;
            foreach (var ing3 in bundle.ingredients) if (ing3.completed) done++;
            if (!bundle.complete && done >= bundle.numberOfIngredientSlots)
                yield return StoryCompleteBundle(cc, menu, bundle, area, meta, areaCompleted);
        }
    }

    private IEnumerator StoryDonateVault(CommunityCenter cc, JunimoNoteMenu menu, int area, Action<bool> areaCompleted)
    {
        var p = Game1.player;
        if (p == null) yield break;
        var metas = StoryMeta();
        foreach (var bundle in menu.bundles)
        {
            if (bundle == null || bundle.complete) continue;
            int cost = 0;
            try { cost = bundle.ingredients.Count > 0 ? bundle.ingredients[bundle.ingredients.Count - 1].stack : 0; } catch { }
            if (cost <= 0 || p.Money - cost < StoryVaultReserve) continue;
            metas.TryGetValue(bundle.bundleIndex, out var meta);
            string bname = meta?.DisplayName ?? bundle.label ?? ("#" + bundle.bundleIndex);
            p.Money -= cost;
            try { Game1.playSound("select"); } catch { }
            bundle.complete = true;
            try
            {
                cc.bundleRewards[bundle.bundleIndex] = true;
                cc.bundles.FieldDict[bundle.bundleIndex][0] = true;
                cc.checkForNewJunimoNotes();
            }
            catch (Exception ex) { ModEntry.LogOnce("story-vault", "金库收集包状态更新失败：" + ex.Message, LogLevel.Warn); }
            _storyDonatedToday++;
            Log("story", $"💰 往社区中心金库捐了 {cost} 金（收集包「{bname}」，钱包还剩 {p.Money} 金）～", true);
            StoryClaimRewards(cc, area);
            yield return WaitTicks(8);
        }
        bool all = true;
        foreach (var b in menu.bundles) if (b != null && !b.complete) { all = false; break; }
        if (all && !cc.areasComplete[area])
        {
            try
            {
                cc.markAreaAsComplete(area);
                cc.areaCompleteReward(area);
            }
            catch (Exception ex) { ModEntry.LogOnce("story-area", "金库区域完成处理失败：" + ex.Message, LogLevel.Warn); }
            areaCompleted(true);
        }
        yield return null;
    }

    private IEnumerator StoryCompleteBundle(CommunityCenter cc, JunimoNoteMenu menu, Bundle bundle, int area, StoryBundleMeta? meta, Action<bool> areaCompleted)
    {
        int idx = bundle.bundleIndex;
        try
        {
            var arr = cc.bundles[idx];
            if (arr != null)
                for (int i = 0; i < arr.Length; i++) cc.bundles.FieldDict[idx][i] = true;
            bundle.complete = true;
            cc.bundleRewards[idx] = true;
            cc.checkForNewJunimoNotes();
        }
        catch (Exception ex) { ModEntry.LogOnce("story-complete", "标记收集包完成失败：" + ex.Message, LogLevel.Warn); }

        _storyBundlesDoneToday++;
        StoryBundleCounts(cc, out int doneBundles, out int totalBundles);
        Log("story", $"🎉 收集包「{meta?.DisplayName ?? bundle.label ?? idx.ToString()}」凑齐啦！社区中心收集包进度 {doneBundles}/{totalBundles}。", true);
        StoryClaimRewards(cc, area);

        bool all = true;
        foreach (var b in menu.bundles) if (b != null && !b.complete) { all = false; break; }
        if (all && !cc.areasComplete[area])
        {
            try
            {
                cc.markAreaAsComplete(area);
                cc.areaCompleteReward(area);
            }
            catch (Exception ex) { ModEntry.LogOnce("story-area", "区域完成处理失败：" + ex.Message, LogLevel.Warn); }
            areaCompleted(true);
        }
        yield return WaitTicks(6);
    }

    /// <summary>领取本区域已凑齐收集包的奖励（等价于原版纸条菜单里的「领取奖励」按钮 + 物品进背包）。</summary>
    private void StoryClaimRewards(CommunityCenter cc, int area)
    {
        try
        {
            var p = Game1.player;
            if (p == null) return;
            var rewards = new List<Item>();
            JunimoNoteMenu.GetBundleRewards(area, rewards);
            foreach (var reward in rewards)
            {
                if (reward == null) continue;
                string rn = reward.DisplayName;
                int rs = reward.Stack;
                if (p.addItemToInventoryBool(reward))
                {
                    try { cc.bundleRewards[reward.SpecialVariable] = false; } catch { }
                    Log("story", $"🎁 领取收集包奖励：{rn}×{rs} 已经放进背包～");
                }
                else
                {
                    Log("story", $"背包满啦，收集包奖励「{rn}」先留在社区中心，下次再来领～");
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("story-reward", "领取收集包奖励失败：" + ex.Message, LogLevel.Warn); }
    }

    // =====================================================================
    // 3) 巫师塔：解读祝尼魔文字的魔法药水
    // =====================================================================

    private IEnumerator StoryVisitWizard()
    {
        if (_quitRequested || !Context.IsWorldReady) yield break;
        int stamp = StoryDayStamp();
        if (_storyWizardTriedDay == stamp) yield break;
        if (Game1.timeOfDay >= 1900 || Game1.isFestival()) yield break;
        _storyWizardTriedDay = stamp;

        SetMode("story", "主线·巫师塔", "巫师来信说可以去他的塔里坐坐！", "正在穿过煤矿森林去西北角的巫师塔。");
        // 先走到煤矿森林（森林地图加载后，巫师塔的门/传送点才能被寻路识别），再从森林进巫师塔
        if (Game1.currentLocation?.NameOrUniqueName != "Forest" && Game1.currentLocation?.NameOrUniqueName != "WizardHouse")
            yield return GoToLocation("Forest");
        if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == "Forest")
            yield return GoToLocation("WizardHouse");
        else if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName != "WizardHouse")
            yield return GoToLocation("WizardHouse");
        yield return WaitStorySettle(18000);
        if (!Context.IsWorldReady) yield break;

        if (StoryCanReadJunimo())
        {
            if (!_storyWizardLogged)
            {
                _storyWizardLogged = true;
                Log("story", "🧙 拜访了巫师塔！巫师给鱼鱼喝下能读懂祝尼魔文字的魔法药水，现在能看懂收集包纸条啦～", true);
            }
        }
        else
        {
            WarnOnce("story_wizard_fail_" + stamp, "去巫师塔了但剧情好像没触发/没拿到药水，明天再试试……");
            _mod.Monitor.Log($"[story] 巫师塔：loc={Game1.currentLocation?.NameOrUniqueName} time={Game1.timeOfDay} canRead={StoryCanReadJunimo()} wizardMail={StoryHasMail("wizardJunimoNote")} mail=[{string.Join(",", Game1.player.mailReceived)}] events=[{string.Join(",", Game1.player.eventsSeen)}]", LogLevel.Info);
        }
        if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation?.NameOrUniqueName != "Farm" && Game1.currentLocation is not FarmHouse)
            yield return GoToLocation("Farm");
    }

    // =====================================================================
    // 4) 去社区中心捐东西
    // =====================================================================

    private IEnumerator StoryVisitCommunityCenter()
    {
        if (_quitRequested || !Context.IsWorldReady) yield break;
        SetMode("story", "主线·社区中心", "带收集包的东西去社区中心咯～", "正在前往鹈鹕镇社区中心。");
        yield return GoToLocation("Town");
        yield return WaitStorySettle(3600);
        if (!Context.IsWorldReady || _quitRequested) yield break;
        yield return StoryTownToCcAndBack();
        if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation?.NameOrUniqueName != "Farm")
            yield return GoToLocation("Farm");
    }

    /// <summary>背包里有没有当前可见收集包能捐的东西/闲钱够捐金库/还没读过纸条。</summary>
    private bool StoryHasPendingDonations()
    {
        try
        {
            var cc = StoryCc();
            if (cc == null || !StoryCcUnlocked()) return false;
            if (!StoryMailReceived("seenJunimoNote")) return true;
            var p = Game1.player;
            if (p == null) return false;
            var states = cc.bundlesDict();
            foreach (var meta in StoryMeta().Values)
            {
                if (cc.areasComplete[meta.Area] || !cc.shouldNoteAppearInArea(meta.Area)) continue;
                if (!states.TryGetValue(meta.Index, out var bools)) continue;
                if (StoryBundleIsComplete(meta, bools)) continue;
                if (meta.IsMoney)
                {
                    if (p.Money - meta.Cost >= StoryVaultReserve) return true;
                    continue;
                }
                for (int i = 0; i < meta.Ingredients.Count && i < bools.Length; i++)
                {
                    if (bools[i]) continue;
                    var ing = meta.Ingredients[i];
                    foreach (var it in p.Items)
                    {
                        if (it == null || it.Stack < ing.Stack || StoryIsToolLike(it)) continue;
                        if (StoryItemMatches(it, ing)) return true;
                    }
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("story-pending", "检查可捐物品失败：" + ex.Message, LogLevel.Trace); }
        return false;
    }

    /// <summary>出货时跳过：还没解锁的收集包不用留；当前可见且没捐满的收集包需要的物品留着别卖。</summary>
    private bool IsStoryBundleItem(Item? it)
    {
        if (it == null || !_control.SdAutoStory || StoryIsToolLike(it)) return false;
        try
        {
            var cc = StoryCc();
            if (cc == null || !StoryCcUnlocked()) return false;
            var states = cc.bundlesDict();
            foreach (var meta in StoryMeta().Values)
            {
                if (meta.IsMoney || cc.areasComplete[meta.Area] || !cc.shouldNoteAppearInArea(meta.Area)) continue;
                if (!states.TryGetValue(meta.Index, out var bools)) continue;
                if (StoryBundleIsComplete(meta, bools)) continue;
                for (int i = 0; i < meta.Ingredients.Count && i < bools.Length; i++)
                {
                    if (bools[i]) continue;
                    if (StoryItemMatches(it, meta.Ingredients[i])) return true;
                }
            }
        }
        catch { }
        return false;
    }

    // =====================================================================
    // 5) 主线应季觅食采集
    // =====================================================================

    private Dictionary<string, int> StoryNeededSeasonForageMissing()
    {
        var need = new Dictionary<string, int>();
        try
        {
            if (!StoryCcUnlocked()) return need;
            var cc = StoryCc();
            if (cc == null) return need;
            string[] pool = Game1.season switch
            {
                Season.Spring => new[] { "16", "18", "20", "22" },
                Season.Summer => new[] { "396", "398", "402" },
                Season.Fall => new[] { "404", "406", "408", "410" },
                Season.Winter => new[] { "412", "414", "416", "418" },
                _ => Array.Empty<string>()
            };
            if (pool.Length == 0) return need;
            var poolSet = new HashSet<string>(pool);
            var states = cc.bundlesDict();
            foreach (var meta in StoryMeta().Values)
            {
                if (meta.IsMoney || cc.areasComplete[meta.Area] || !cc.shouldNoteAppearInArea(meta.Area)) continue;
                if (!states.TryGetValue(meta.Index, out var bools)) continue;
                if (StoryBundleIsComplete(meta, bools)) continue;
                for (int i = 0; i < meta.Ingredients.Count && i < bools.Length; i++)
                {
                    if (bools[i]) continue;
                    var ing = meta.Ingredients[i];
                    if (string.IsNullOrEmpty(ing.Id) || !poolSet.Contains(ing.Id)) continue;
                    need[ing.Id] = Math.Max(need.TryGetValue(ing.Id, out var c) ? c : 0, ing.Stack);
                }
            }
            var p = Game1.player;
            if (p == null) return need;
            foreach (var id in need.Keys.ToList())
            {
                int have = CountItem(p, "(O)" + id);
                int rem = need[id] - have;
                if (rem <= 0) need.Remove(id); else need[id] = rem;
            }
        }
        catch { }
        return need;
    }

    private IEnumerator StoryForageTrip()
    {
        var need = StoryNeededSeasonForageMissing();
        if (need.Count == 0) yield break;
        _didStoryForageToday = true;
        string[] maps = { "Forest", "BusStop", "Backwoods", "Mountain", "Town" };
        Log("story", $"🧺 收集包还需要应季觅食：{string.Join("、", need.Keys.Select(StoryObjectName))}，去附近转转～");
        SetMode("story", "主线·采集", "去附近找找收集包要用的东西～", "沿路捡收集包需要的应季觅食物。");
        foreach (string mapName in maps)
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (Game1.timeOfDay >= 1830) break;
            need = StoryNeededSeasonForageMissing();
            if (need.Count == 0) break;
            yield return GoToLocation(mapName);
            if (!Context.IsWorldReady) yield break;
            if (Game1.currentLocation?.NameOrUniqueName != mapName) continue;
            yield return WaitStorySettle(240);
            yield return StoryForageInLocation(mapName, need);
        }
        if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation?.NameOrUniqueName != "Farm")
            yield return GoToLocation("Farm");
    }

    private IEnumerator StoryForageInLocation(string mapName, Dictionary<string, int> need)
    {
        var p = Game1.player;
        if (p == null) yield break;
        _floorBlocked.Clear();
        int guard = 0;
        while (guard++ < 16 && Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == mapName)
        {
            if (_quitRequested || Game1.timeOfDay >= 1830) yield break;
            var loc = Game1.currentLocation;
            if (loc == null) yield break;

            // 1) 地上生成的应季觅食物
            (Point tile, Object obj)? pick = null;
            float best = float.MaxValue;
            foreach (var kv in loc.objects.Pairs)
            {
                var o = kv.Value;
                if (!GameUtil.IsPickupObject(loc, kv.Key, o)) continue;
                if (!need.ContainsKey(o.ItemId)) continue;
                var t = new Point((int)kv.Key.X, (int)kv.Key.Y);
                if (_floorBlocked.Contains("s" + t.X + "," + t.Y)) continue;
                float d = Math.Abs(t.X - p.TilePoint.X) + Math.Abs(t.Y - p.TilePoint.Y);
                if (d < best) { best = d; pick = (t, o); }
            }
            if (pick != null)
            {
                var tile = pick.Value.tile;
                var obj = pick.Value.obj;
                string itemName = obj.DisplayName;
                SetMode("story", "主线·采集", $"发现「{itemName}」！捡起来捡起来～", $"正在{GameUtil.LocationLabel(mapName)}捡收集包需要的 {itemName}。");
                yield return WalkNear(tile, includeSelf: true);
                if (!_lastWalkOk) { _floorBlocked.Add("s" + tile.X + "," + tile.Y); continue; }
                bool got = false;
                for (int i = 0; i < 3 && !got; i++)
                {
                    try { got = Game1.tryToCheckAt(new Vector2(tile.X, tile.Y), p); } catch { }
                    yield return WaitTicks(6);
                    if (!loc.objects.ContainsKey(new Vector2(tile.X, tile.Y))) got = true;
                }
                if (got && !loc.objects.ContainsKey(new Vector2(tile.X, tile.Y)))
                {
                    Day.Foraged++;
                    _pet.OnForaged(itemName);
                    Log("story", $"🧺 在{GameUtil.LocationLabel(mapName)}捡到了收集包要用的「{itemName}」！");
                    // 捡够了就把这个需求从本地 need 里划掉，别在同一张地图把多余的同类觅食也全捡光（会白跑很久）
                    string oid = obj.ItemId ?? "";
                    if (oid != "" && need.TryGetValue(oid, out int remNeed))
                    {
                        if (remNeed <= 1) need.Remove(oid);
                        else need[oid] = remNeed - 1;
                    }
                    if (need.Count == 0) break;
                }
                else _floorBlocked.Add("s" + tile.X + "," + tile.Y);
                yield return WaitTicks(2);
                continue;
            }

            // 2) 冬天缺雪山药(416)/冬根(412)：原版 checkForBuriedItem 在户外非农场地图锄地有 8% 概率翻出来，
            //    所以就在附近找可挖的土地（Diggable 且没被占用的格子）一锄一锄翻。
            if (need.ContainsKey("416") || need.ContainsKey("412"))
            {
                var hoe = GameUtil.FindHoe(p);
                if (hoe == null) break;
                if (p.Stamina <= 24) break;
                Point? digTile = null;
                float bestDig = float.MaxValue;
                int mw = loc.Map.Layers[0].LayerWidth, mh = loc.Map.Layers[0].LayerHeight;
                for (int ty = Math.Max(0, p.TilePoint.Y - 14); ty <= Math.Min(mh - 1, p.TilePoint.Y + 14); ty++)
                {
                    for (int tx = Math.Max(0, p.TilePoint.X - 18); tx <= Math.Min(mw - 1, p.TilePoint.X + 18); tx++)
                    {
                        if (_floorBlocked.Contains("d" + tx + "," + ty)) continue;
                        var v = new Vector2(tx, ty);
                        if (loc.objects.ContainsKey(v) || loc.terrainFeatures.ContainsKey(v)) continue;
                        if (loc.doesTileHaveProperty(tx, ty, "Diggable", "Back") == null) continue;
                        if (!TilePath.IsWalkable(loc, new Point(tx, ty))) continue;
                        bool adj = false;
                        foreach (var nb in TilePath.Neighbors4(new Point(tx, ty)))
                            if (TilePath.IsWalkable(loc, nb)) { adj = true; break; }
                        if (!adj) continue;
                        float d = Math.Abs(tx - p.TilePoint.X) + Math.Abs(ty - p.TilePoint.Y);
                        if (d < bestDig) { bestDig = d; digTile = new Point(tx, ty); }
                    }
                }
                if (digTile == null) break;
                var dt = digTile.Value;
                _floorBlocked.Add("d" + dt.X + "," + dt.Y);
                string wantName = need.ContainsKey("416") ? StoryObjectName("416") : StoryObjectName("412");
                SetMode("story", "主线·采集", $"锄锄地，说不定能翻出{wantName}！", $"正在{GameUtil.LocationLabel(mapName)}锄地找收集包要用的应季根茎。");
                yield return WalkNear(dt);
                if (!_lastWalkOk) continue;
                int dir = TilePath.DirTo(p.TilePoint, dt);
                if (dir >= 0) { p.FacingDirection = dir; yield return null; }
                int before416 = CountItem(p, "(O)416");
                int before412 = CountItem(p, "(O)412");
                yield return SwingToolAt(dt, hoe);
                yield return WaitTicks(35); // 等翻出来的东西飞进背包
                try { Game1.tryToCheckAt(new Vector2(dt.X, dt.Y), p); } catch { }
                yield return WaitTicks(8);
                int after416 = CountItem(p, "(O)416");
                int after412 = CountItem(p, "(O)412");
                if (after416 > before416)
                {
                    Day.Foraged += after416 - before416;
                    Log("story", $"🧺 在{GameUtil.LocationLabel(mapName)}锄地翻到了收集包要用的「{StoryObjectName("416")}」！");
                }
                else if (after412 > before412)
                {
                    Day.Foraged += after412 - before412;
                    Log("story", $"🧺 在{GameUtil.LocationLabel(mapName)}锄地翻到了「{StoryObjectName("412")}」～");
                }
                // 翻到目标后立刻把对应需求划掉（不依赖重算，避免继续白锄地）；同时用重算结果校准其它需求
                if (after416 > before416 || CountItem(p, "(O)416") > 0) need.Remove("416");
                if (after412 > before412 && !need.ContainsKey("416")) need.Remove("412");
                var latest = StoryNeededSeasonForageMissing();
                if (latest.Count == 0)
                {
                    need.Clear();
                    break;
                }
                need.Clear();
                foreach (var kv2 in latest) need[kv2.Key] = kv2.Value;
                if (need.Count == 0) break;
                continue;
            }
            break;
        }
    }

    // =====================================================================
    // 6) 门（地图 Action 里带 Warp 的格子）寻路支持：社区中心大门、巫师塔门等
    // =====================================================================

    private static string ParseDoorActionTarget(string action)
    {
        try
        {
            var toks = action.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length == 0) return "";
            switch (toks[0])
            {
                case "WarpCommunityCenter": return "CommunityCenter";
                case "Warp": return toks.Length >= 5 ? toks[3] : "";
                case "LockedDoorWarp":
                case "WarpMensLocker":
                case "WarpWomensLocker":
                    return toks.Length >= 4 ? toks[3] : "";
                default:
                    if (toks[0].StartsWith("Warp", StringComparison.OrdinalIgnoreCase) && toks[0] != "Warp_Sunroom_Door" && toks.Length >= 5)
                        return toks[3];
                    return "";
            }
        }
        catch { return ""; }
    }

    private static List<DoorWarpInfo> FindDoorWarps(GameLocation? loc)
    {
        if (loc == null) return new List<DoorWarpInfo>();
        string cacheKey = loc.NameOrUniqueName ?? loc.Name ?? "";
        if (_doorWarpCache.TryGetValue(cacheKey, out var cached)) return cached;
        var list = new List<DoorWarpInfo>();
        try
        {
            var map = loc.Map;
            if (map?.Layers != null && map.Layers.Count > 0)
            {
                int w = map.Layers[0].LayerWidth, h = map.Layers[0].LayerHeight;
                foreach (var layer in map.Layers)
                {
                    if (layer == null) continue;
                    string layerId = layer.Id;
                    if (string.IsNullOrEmpty(layerId)) continue;
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            string action = loc.doesTileHaveProperty(x, y, "Action", layerId);
                            if (!string.IsNullOrEmpty(action) && action.IndexOf("Warp", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string target = ParseDoorActionTarget(action);
                                if (!string.IsNullOrEmpty(target)) list.Add(new DoorWarpInfo(new Point(x, y), action, target, false));
                                continue;
                            }
                            string touch = loc.doesTileHaveProperty(x, y, "TouchAction", layerId);
                            if (!string.IsNullOrEmpty(touch) && touch.IndexOf("Warp", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string target = ParseDoorActionTarget(touch);
                                if (!string.IsNullOrEmpty(target)) list.Add(new DoorWarpInfo(new Point(x, y), touch, target, true));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("door-scan-" + cacheKey, "扫描地图门失败：" + ex.Message, LogLevel.Trace); }
        _doorWarpCache[cacheKey] = list;
        return list;
    }

    /// <summary>含「地图上的门」的寻路：先看直接传送点，再 BFS 传送点 + 门。</summary>
    private static NextHop? FindNextHop(GameLocation from, string targetName)
    {
        foreach (var w in from.warps)
        {
            if (w.npcOnly.Value) continue;
            if (string.Equals(w.TargetName, targetName, StringComparison.OrdinalIgnoreCase)) return new NextHop { Warp = w, TargetName = w.TargetName };
        }
        string fromName = from.NameOrUniqueName;
        var queue = new Queue<string>();
        var firstStep = new Dictionary<string, NextHop>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fromName };
        queue.Enqueue(fromName);
        while (queue.Count > 0)
        {
            string curName = queue.Dequeue();
            GameLocation? cur = string.Equals(curName, fromName, StringComparison.OrdinalIgnoreCase) ? from : Game1.getLocationFromName(curName);
            if (cur == null) continue;
            bool atStart = string.Equals(curName, fromName, StringComparison.OrdinalIgnoreCase);

            foreach (var w in cur.warps)
            {
                if (w.npcOnly.Value || string.IsNullOrEmpty(w.TargetName)) continue;
                if (!seen.Add(w.TargetName)) continue;
                var hop = atStart ? new NextHop { Warp = w, TargetName = w.TargetName } : firstStep[curName];
                firstStep[w.TargetName] = hop;
                if (string.Equals(w.TargetName, targetName, StringComparison.OrdinalIgnoreCase)) return hop;
                queue.Enqueue(w.TargetName);
            }
            foreach (var d in FindDoorWarps(cur))
            {
                if (string.IsNullOrEmpty(d.Target)) continue;
                if (!seen.Add(d.Target)) continue;
                var hop = atStart
                    ? new NextHop { DoorTile = d.Tile, DoorAction = d.Action, TargetName = d.Target }
                    : firstStep[curName];
                firstStep[d.Target] = hop;
                if (string.Equals(d.Target, targetName, StringComparison.OrdinalIgnoreCase)) return hop;
                queue.Enqueue(d.Target);
            }
        }
        return null;
    }

    private IEnumerator GoThroughDoor(GameLocation loc, NextHop hop)
    {
        _lastWalkOk = false;
        var p = Game1.player;
        bool isTouch = false;
        try { foreach (var d in FindDoorWarps(loc)) if (d.Tile == hop.DoorTile && d.Target == hop.TargetName) { isTouch = d.Touch; break; } } catch { }
        if (isTouch)
        {
            // TouchAction 门：踩上去就传送
            yield return WalkOnto(hop.DoorTile);
            for (int w = 0; w < 40 && Context.IsWorldReady && Game1.currentLocation == loc; w++) yield return null;
            if (Context.IsWorldReady && Game1.currentLocation != loc) { _lastWalkOk = true; yield break; }
            yield return WalkNear(hop.DoorTile);
        }
        else
        {
            yield return WalkNear(hop.DoorTile);
        }
        int attempts = 0;
        while (attempts++ < 5 && Context.IsWorldReady && Game1.currentLocation == loc)
        {
            if (Game1.dialogueUp || Game1.eventUp || Game1.fadeToBlack) { _walker.Stop(); yield return WaitTicks(20); continue; }
            if (p == null) yield break;
            int dist = Math.Abs(p.TilePoint.X - hop.DoorTile.X) + Math.Abs(p.TilePoint.Y - hop.DoorTile.Y);
            if (dist <= 1 && p.TilePoint != hop.DoorTile)
            {
                int dir = TilePath.DirTo(p.TilePoint, hop.DoorTile);
                if (dir >= 0) p.FacingDirection = dir;
                yield return null;
                if (attempts == 1)
                    _mod.Monitor.Log($"[door] 尝试门 ({hop.DoorTile.X},{hop.DoorTile.Y}) target={hop.TargetName} action={hop.DoorAction} player=({p.TilePoint.X},{p.TilePoint.Y})", LogLevel.Trace);
                try
                {
                    // 直接执行这扇门的原版 Action（和玩家对着门按交互键走的是同一段 performAction 逻辑；
                    // checkAction 里的 PickTile 在缩放/多格门上偶尔会选错邻居格，导致弹别人的上锁提示）
                    loc.performAction(hop.DoorAction ?? "", p, new xTile.Dimensions.Location(hop.DoorTile.X, hop.DoorTile.Y));
                }
                catch (Exception ex) { ModEntry.LogOnce("door-act-" + hop.DoorTile, "门的 performAction 失败：" + ex.Message, LogLevel.Trace); }
                // 等传送完成（室内门传送约 0.5~1.5 秒）；中途弹出对话/菜单/事件才算被挡住
                for (int w = 0; w < 70 && Context.IsWorldReady && Game1.currentLocation == loc; w++)
                {
                    if (Game1.dialogueUp || Game1.activeClickableMenu is DialogueBox || Game1.eventUp) break;
                    yield return null;
                }
                if (Context.IsWorldReady && Game1.currentLocation != loc) yield break;
                if (Game1.dialogueUp || Game1.activeClickableMenu is DialogueBox)
                {
                    string msg = "";
                    try
                    {
                        if (Game1.activeClickableMenu is DialogueBox dbox && dbox.dialogues != null && dbox.dialogues.Count > 0) msg = dbox.dialogues[0];
                        else if (Game1.currentObjectDialogue != null && Game1.currentObjectDialogue.Count > 0) msg = Game1.currentObjectDialogue.Peek();
                    }
                    catch { }
                    if (attempts == 1) _mod.Monitor.Log($"[door] 门 ({hop.DoorTile.X},{hop.DoorTile.Y}) 反馈对话：{msg}", LogLevel.Info);
                    yield return WaitTicks(24);
                }
            }
            else
            {
                yield return WalkNear(hop.DoorTile);
                if (!_lastWalkOk)
                {
                    // 再试一次：允许走到门格本身（有些门是踩上去触发的）
                    yield return WalkNear(hop.DoorTile, includeSelf: true);
                }
                yield return WaitTicks(8);
            }
        }
        // 兜底：只有「无条件传送」的门（普通 Warp 门 / 已解锁的社区中心门）才直接走同款传送；LockedDoorWarp 等保持让游戏判定
        if (Context.IsWorldReady && Game1.currentLocation == loc && hop.DoorAction != null)
        {
            string? warpTarget = null;
            int wx = 0, wy = 0;
            try
            {
                string act = hop.DoorAction.Trim();
                var toks = act.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (toks.Length > 0 && toks[0] == "WarpCommunityCenter" && StoryCcDoorUnlocked())
                {
                    warpTarget = "CommunityCenter"; wx = 32; wy = 23;
                }
                else if (toks.Length >= 5 && toks[0] == "Warp" && int.TryParse(toks[1], out int tx) && int.TryParse(toks[2], out int ty))
                {
                    warpTarget = toks[3]; wx = tx; wy = ty;
                }
            }
            catch { }
            if (warpTarget != null)
            {
                try { Game1.warpFarmer(warpTarget, wx, wy, false); } catch { }
                yield return WaitTicks(100);
            }
        }
        _lastWalkOk = Context.IsWorldReady && Game1.currentLocation != loc;
    }

    // =====================================================================
    // 7) 主线收集包种植/砍树辅助
    // =====================================================================

    /// <summary>建造收集包（木头 198 / 石头 99 / 硬木 10）还没凑齐木头时，多砍几棵树。</summary>
    private static bool NeedWoodForConstructionBundle()
    {
        try
        {
            var cc = StoryCc();
            var p = Game1.player;
            if (cc == null || p == null) return false;
            var metas = StoryMeta();
            StoryBundleMeta? cons = null;
            foreach (var m in metas.Values)
                if (m.Area == 1 && !m.IsMoney && m.Name.IndexOf("Construction", StringComparison.OrdinalIgnoreCase) >= 0) { cons = m; break; }
            if (cons == null) return false;
            var states = cc.bundlesDict();
            if (!states.TryGetValue(cons.Index, out var bools) || StoryBundleIsComplete(cons, bools)) return false;
            int woodNeeded = 0;
            for (int i = 0; i < cons.Ingredients.Count && i < bools.Length; i++)
            {
                if (bools[i]) continue;
                if (cons.Ingredients[i].Id == "388") woodNeeded += cons.Ingredients[i].Stack;
            }
            if (woodNeeded <= 0) return false;
            return CountItem(p, "(O)388") < woodNeeded;
        }
        catch { return false; }
    }

    // =====================================================================
    // 8) 实时实况（给 state_stardew.json / 面板 / 聊天提示）
    // =====================================================================

    public Dictionary<string, object?> BuildStorySnapshot()
    {
        var story = new Dictionary<string, object?>();
        bool unlocked = StoryCcUnlocked();
        bool noteRead = StoryMailReceived("seenJunimoNote");
        bool wizardMail = StoryHasMail("wizardJunimoNote");
        bool canRead = StoryCanReadJunimo();
        story["unlocked"] = unlocked;
        story["noteRead"] = noteRead;
        story["wizardPending"] = noteRead && !canRead;
        story["canReadJunimo"] = canRead;
        story["autoStory"] = _control.SdAutoStory;

        var goals = new List<string>();
        int areasDone = 0, bundlesDone = 0, bundlesTotal = 0;
        var incomplete = new List<Dictionary<string, object?>>();
        bool vaultAffordable = false;
        int vaultNextCost = 0;
        try
        {
            var cc = StoryCc();
            if (cc != null)
            {
                areasDone = StoryAreasDone(cc);
                var states = cc.bundlesDict();
                var metas = StoryMeta();
                var p = Game1.player;
                foreach (var meta in metas.Values.OrderBy(m => m.Index))
                {
                    bundlesTotal++;
                    bool hasState = states.TryGetValue(meta.Index, out var bools);
                    bool complete = hasState && StoryBundleIsComplete(meta, bools!);
                    if (complete) { bundlesDone++; continue; }
                    bool areaDone = false, available = false;
                    try { areaDone = cc.areasComplete[meta.Area]; } catch { }
                    try { available = !areaDone && cc.shouldNoteAppearInArea(meta.Area); } catch { }
                    int done = 0;
                    var needNames = new List<string>();
                    if (bools != null)
                    {
                        for (int i = 0; i < bools.Length; i++) if (bools[i]) done++;
                        for (int i = 0; i < meta.Ingredients.Count && i < bools.Length; i++)
                        {
                            if (bools[i]) continue;
                            var ing = meta.Ingredients[i];
                            string q = ing.Quality > 0 ? "（品质" + ing.Quality + "+）" : "";
                            needNames.Add($"{ing.Name}×{ing.Stack}{q}");
                        }
                    }
                    if (meta.IsMoney && available && p != null)
                    {
                        if (vaultNextCost == 0 || meta.Cost < vaultNextCost) vaultNextCost = meta.Cost;
                        if (p.Money - meta.Cost >= StoryVaultReserve) vaultAffordable = true;
                    }
                    if (available || meta.Area == 1)
                    {
                        incomplete.Add(new Dictionary<string, object?>
                        {
                            ["index"] = meta.Index,
                            ["area"] = meta.Area,
                            ["areaName"] = meta.AreaName,
                            ["name"] = meta.Name,
                            ["displayName"] = meta.DisplayName,
                            ["done"] = done,
                            ["slots"] = meta.Slots,
                            ["available"] = available,
                            ["need"] = needNames
                        });
                    }
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("story-snap", "生成主线实况失败：" + ex.Message, LogLevel.Trace); }

        story["areasCompleteCount"] = areasDone;
        story["areasTotal"] = 6;
        story["bundlesComplete"] = bundlesDone;
        story["bundlesTotal"] = bundlesTotal;
        story["vaultNextCost"] = vaultNextCost;
        story["vaultAffordable"] = vaultAffordable;
        story["bundles"] = incomplete;

        if (!unlocked) goals.Add("触发社区中心剧情：早上 8:00~13:00 从公交站走进鹈鹕镇");
        else if (!noteRead) goals.Add("进鹈鹕镇的社区中心，去西边工艺室读发光的祝尼魔纸条");
        else if (!canRead)
            goals.Add("去煤矿森林西北角的巫师塔找巫师，喝下读懂祝尼魔文字的魔法药水");
        if (unlocked && incomplete.Count > 0)
        {
            var avail = incomplete.Where(b => (bool)(b["available"] ?? false)).Take(4)
                .Select(b => $"「{b["displayName"]}」{b["done"]}/{b["slots"]}").ToList();
            if (avail.Count > 0) goals.Add("社区中心收集包：" + string.Join("、", avail));
        }
        if (vaultNextCost > 0) goals.Add($"社区中心金库下一个收集包需要 {vaultNextCost} 金（留够 {StoryVaultReserve} 金零花后自动捐）");
        if (areasDone >= 6) goals.Add("社区中心已全部修复，等待庆祝典礼！");
        story["nextGoals"] = goals;
        return story;
    }
}
