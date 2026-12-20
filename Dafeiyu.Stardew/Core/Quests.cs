using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

/// <summary>
/// 星露谷「自动做任务」模块（AutoFarmer 的新 partial）：
/// 1) 任务日志里的任务：
///    - 社交/介绍（SocializeQuest）：去镇上挨家挨户和还没打过招呼的镇民聊天；
///    - 打造（CraftingQuest，如「开始铸造」熔炉）：缺的材料去铁匠铺等商店买，走原版 CraftingRecipe 打造逻辑；
///    - 熔炼（ItemHarvestQuest 铜锭等）：把熔炉摆在农舍旁，放矿石+煤，等炼好后取出来；
///    - 地点（GoSomewhereQuest，如「考古发现」去博物馆）：走到目标地点；
///    - 冬日谜团（id 31）：去镇上广场西边的灌木丛互动，触发原版神秘身影过场拿放大镜；
///    - 交付/收集/打怪/钓鱼类任务：凑齐后去找对应 NPC（拿着物品送礼/交付，或空手回话领奖励）；
///    - 矿场深处/深入地底等：由自动下矿自然完成（更新武器后能下得更深）；
///    - 完成后的金钱奖励：按原版任务日志点「领取奖励」同样的逻辑领掉；
/// 2) 公告栏每日求助（Billboard）：先判断鱼鱼做不做得到，能做就走到公告栏前打开原版 Billboard 菜单点「接受」；
///    之后自动买交付物（商店逻辑）、送货、收集资源、打怪或回话；做不了的不乱接；
/// 3) 特别订单（SpecialOrdersBoard）：打开原版特别订单板，挑当前能做的订单（如巫师「奇特物质」），
///    接取后按目标推进（送到 NPC、杀怪由下矿完成），完成后领奖励。
/// 全部走游戏自身的菜单、任务、对话、商店与打造逻辑，不直接改任务数据。
/// </summary>
internal sealed partial class AutoFarmer
{
    private bool _didQuestRoutineToday;
    private bool _didGiftForQuestToday;
    private bool _questMorningLogged;
    private int _questsDoneToday;
    private string _questSkipLogDay = "";
    private readonly HashSet<string> _questNpcTriedToday = new();
    private readonly Dictionary<string, int> _questNpcTriesToday = new();

    private static readonly string[] QuestBuyShops = { "Blacksmith", "Saloon", "SeedShop", "FishShop", "AnimalShop", "Carpenter" };

    // =====================================================================
    // 小工具
    // =====================================================================

    private static string QuestItemName(string qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedId)) return "?";
        try
        {
            var it = ItemRegistry.Create(qualifiedId);
            if (it != null && !string.IsNullOrWhiteSpace(it.DisplayName)) return it.DisplayName;
        }
        catch { }
        return qualifiedId;
    }

    private static string SafeQuestTitle(Quest? q)
    {
        if (q == null) return "任务";
        try
        {
            string t = q.questTitle;
            if (!string.IsNullOrWhiteSpace(t)) return t;
        }
        catch { }
        return string.IsNullOrEmpty(q.id.Value) ? "任务" : "任务#" + q.id.Value;
    }

    private static string SafeQuestObjective(Quest? q)
    {
        if (q == null) return "";
        try { return q.currentObjective ?? ""; } catch { return ""; }
    }

    private static string SafeOrderName(SpecialOrder? so)
    {
        if (so == null) return "特别订单";
        try
        {
            string n = so.GetName();
            if (!string.IsNullOrWhiteSpace(n)) return n;
        }
        catch { }
        return string.IsNullOrEmpty(so.questKey.Value) ? "特别订单" : so.questKey.Value;
    }

    private static string ShopLabel(string shopId) => shopId switch
    {
        "Blacksmith" => "铁匠铺",
        "Saloon" => "星之果实餐吧",
        "SeedShop" => "皮埃尔杂货店",
        "FishShop" => "鱼店",
        "AnimalShop" => "玛妮牧场",
        "Carpenter" => "木匠铺",
        "AdventureShop" => "冒险家公会",
        _ => shopId
    };

    private static string? ShopOwnerFor(string shopId) => shopId switch
    {
        "Blacksmith" => "Clint",
        "Saloon" => "Gus",
        "SeedShop" => "Pierre",
        "FishShop" => "Willy",
        "AnimalShop" => "Marnie",
        "Carpenter" => "Robin",
        _ => null
    };

    /// <summary>把手里拿着的东西换成工具/空手（免得和 NPC 说话时误送礼物）。</summary>
    private static void EnsureHandsNotObject(Farmer p)
    {
        if (p == null) return;
        if (p.CurrentItem is not Object) return;
        foreach (var it in p.Items)
        {
            if (it is Tool || it is MeleeWeapon)
            {
                if (GameUtil.SelectItem(p, it)) return;
            }
            if (it == null)
            {
                // 找到空槽位
                for (int i = 0; i < 12 && i < p.Items.Count; i++)
                {
                    if (p.Items[i] == null) { p.CurrentToolIndex = i; return; }
                }
            }
        }
    }

    private static Item? FindInventoryStack(Farmer p, string qualifiedId, int minStack)
    {
        if (p == null) return null;
        foreach (var it in p.Items)
        {
            if (it == null || it is Tool) continue;
            if (string.Equals(it.QualifiedItemId, qualifiedId, StringComparison.OrdinalIgnoreCase) && it.Stack >= minStack) return it;
        }
        return null;
    }

    private static bool IsQuestItemBuyable(string qualifiedId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(qualifiedId)) return false;
            var shops = DataLoader.Shops(Game1.content);
            foreach (var shopId in QuestBuyShops)
            {
                if (!shops.TryGetValue(shopId, out var sd) || sd?.Items == null) continue;
                foreach (var it in sd.Items)
                {
                    string id = (it?.ItemId ?? "").Trim();
                    if (id.Length == 0) continue;
                    if (id.StartsWith("RANDOM_ITEMS", StringComparison.OrdinalIgnoreCase) || id.StartsWith("ITEMS_SOLD", StringComparison.OrdinalIgnoreCase) || id.StartsWith("DISH_OF_THE_DAY", StringComparison.OrdinalIgnoreCase) || id.StartsWith("FLAVORED_ITEM", StringComparison.OrdinalIgnoreCase)) continue;
                    string qid = ItemRegistry.QualifyItemId(id) ?? id;
                    if (string.Equals(qid, qualifiedId, StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(id, qualifiedId, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
        }
        catch { }
        return false;
    }

    // =====================================================================
    // 每日入口（DayRoutine 在主线之后调用）
    // =====================================================================

    private IEnumerator QuestsMidDayRoutine()
    {
        if (!_control.SdAutoQuests || !Context.IsWorldReady || _quitRequested) yield break;
        if (_didQuestRoutineToday) yield break;
        _didQuestRoutineToday = true;
        bool festToday = false;
        try { festToday = Utility.isFestivalDay() || Game1.isFestival(); } catch { }
        if (festToday) yield break;
        var p = Game1.player;
        if (p == null) yield break;
        if (Game1.timeOfDay >= 2200) yield break;
        if (!_questMorningLogged)
        {
            _questMorningLogged = true;
            string dailyHint = "无";
            try { dailyHint = Game1.questOfTheDay != null && !Game1.questOfTheDay.accepted.Value ? "有" : "无"; } catch { }
            _mod.Monitor.Log($"[quest] 今天开始做任务：日志 {p.questLog.Count} 个，公告栏{dailyHint}新求助，特别订单 {p.team.specialOrders.Count} 个进行中。", LogLevel.Info);
        }

        // 0) 先把已完成任务的奖励领了
        ClaimCompletedQuestRewards();

        // 1) 打造任务（熔炉）+ 熔炉冶炼（打铁任务链）
        if (Game1.timeOfDay < 2100) yield return QuestCraftAndSmelt();
        if (!Context.IsWorldReady) yield break;

        // 2) 预购交付物 / 可购买的任务材料
        if (Game1.timeOfDay < 2100) yield return QuestBuyNeededItems();
        if (!Context.IsWorldReady) yield break;

        // 3) 地点任务（博物馆 / 冬日谜团灌木丛）
        if (Game1.timeOfDay < 2000) yield return QuestVisitPlaces();
        if (!Context.IsWorldReady) yield break;

        // 4) 公告栏 / 特别订单板（先去接任务）
        if (Game1.timeOfDay < 1900) yield return QuestAcceptBoards();
        if (!Context.IsWorldReady) yield break;

        // 5) 接完新任务后再看看能不能买齐交付物
        if (Game1.timeOfDay < 2100) yield return QuestBuyNeededItems();
        if (!Context.IsWorldReady) yield break;

        // 6) 交付 / 回话领奖
        if (Game1.timeOfDay < 2100) yield return QuestTurnInAndDeliver();
        if (!Context.IsWorldReady) yield break;

        // 7) 社交任务：介绍 / 每日打招呼；以及交友指南送礼
        if (Game1.timeOfDay < 2030) yield return QuestSocializeRoutine();
        if (!Context.IsWorldReady) yield break;

        // 8) 收尾：领奖励
        ClaimCompletedQuestRewards();

        if (Context.IsWorldReady && !_quitRequested && Game1.currentLocation?.NameOrUniqueName != "Farm" && Game1.currentLocation is not FarmHouse)
            yield return GoToLocation("Farm");
    }

    // =====================================================================
    // 领取奖励（与 QuestLog 里点击领奖框同一套逻辑）
    // =====================================================================

    private void ClaimCompletedQuestRewards()
    {
        var p = Game1.player;
        if (p == null) return;
        try
        {
            for (int i = p.questLog.Count - 1; i >= 0; i--)
            {
                var q = p.questLog[i];
                if (q == null) continue;
                if (!q.completed.Value) continue;
                string title = SafeQuestTitle(q);
                if (q.moneyReward.Value > 0)
                {
                    int money = q.moneyReward.Value;
                    p.Money += money;
                    Game1.playSound("purchaseRepeat");
                    q.OnMoneyRewardClaimed();
                    Log("quest", $"🎁 领取任务奖励：「{title}」{money} 金已经到账～", true);
                    _questsDoneToday++;
                }
                try { q.OnLeaveQuestPage(); } catch { }
            }
            // 特别订单（任务日志里的「特别订单」页）：完成后按原版领奖逻辑领钱，其余奖励原版 Update 会自动发
            foreach (var so in p.team.specialOrders.ToList())
            {
                if (so == null) continue;
                if (so.questState.Value == SpecialOrderStatus.Complete)
                {
                    try
                    {
                        if (so.HasMoneyReward())
                        {
                            int money = so.GetMoneyReward();
                            string name = SafeOrderName(so);
                            p.Money += money;
                            Game1.playSound("purchaseRepeat");
                            so.OnMoneyRewardClaimed();
                            Log("quest", $"🏅 特别订单「{name}」完成啦！领取报酬 {money} 金～", true);
                            _questsDoneToday++;
                        }
                    }
                    catch (Exception ex) { ModEntry.LogOnce("quest-so-claim", "领取特别订单奖励失败：" + ex.Message, LogLevel.Trace); }
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("quest-claim", "领取任务奖励失败：" + ex.Message, LogLevel.Trace); }
    }

    // =====================================================================
    // 商店买任务物品（走原版 ShopMenu 的 tryToPurchaseItem 逻辑）
    // =====================================================================

    private IEnumerator QuestBuyItem(string qualifiedId, int targetTotal, string reason)
    {
        var p = Game1.player;
        if (p == null) yield break;
        int have = CountItem(p, qualifiedId);
        if (have >= targetTotal) yield break;
        yield return QuestBuyExact(qualifiedId, targetTotal - have, reason);
    }

    private IEnumerator QuestBuyExact(string qualifiedId, int need, string reason)
    {
        if (need <= 0) yield break;
        foreach (var shopId in QuestBuyShops)
        {
            if (!Context.IsWorldReady || _quitRequested || need <= 0) yield break;
            if (Game1.timeOfDay >= 2200) yield break;
            int haveBefore = CountItem(Game1.player, qualifiedId);
            yield return WaitPlayerFree(180);
            if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(10); }
            bool opened = false;
            try { opened = Utility.TryOpenShopMenu(shopId, (string)null); } catch { }
            if (!opened)
            {
                string? owner = ShopOwnerFor(shopId);
                if (owner != null) { try { opened = Utility.TryOpenShopMenu(shopId, owner); } catch { } }
            }
            if (!opened) continue;
            yield return WaitTicks(12);
            if (Game1.activeClickableMenu is not ShopMenu menu) continue;
            ISalable? pick = null;
            int price = 0, stock = 0;
            try
            {
                foreach (var kv in menu.itemPriceAndStock)
                {
                    if (kv.Key is not Item it || it.IsRecipe) continue;
                    string qid = it.QualifiedItemId ?? "";
                    string uid = it.ItemId ?? "";
                    bool match = string.Equals(qid, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(uid, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("(O)" + uid, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("(BC)" + uid, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("(O)" + qualifiedId, qid, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                    if (kv.Value == null) continue;
                    if (menu.currency != 0 || kv.Value.TradeItem != null) continue; // 只花金币
                    int pr = kv.Value.Price;
                    if (pr <= 0) continue;
                    int st = kv.Value.Stock == int.MaxValue ? 9999 : Math.Max(0, kv.Value.Stock);
                    if (st <= 0) continue;
                    pick = it; price = pr; stock = st; break;
                }
            }
            catch { }
            if (pick != null)
            {
                long budget = Game1.player.Money - 450;
                int count = (int)Math.Min(need, Math.Min(stock, Math.Max(0, budget) / Math.Max(1, price)));
                if (count > 0)
                {
                    string itemName = QuestItemName(qualifiedId);
                    bool ok = TryPurchaseFromShop(menu, pick, count);
                    yield return WaitTicks(18);
                    if (ok && CountItem(Game1.player, qualifiedId) > haveBefore)
                    {
                        Log("quest", $"🛒 为了{reason}，在{ShopLabel(shopId)}买了 {count} 个「{itemName}」（共 {count * price} 金）～");
                        need -= count;
                    }
                }
            }
            if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(12); }
        }
    }

    private IEnumerator QuestBuyNeededItems()
    {
        var p = Game1.player;
        if (p == null) yield break;
        foreach (var q in p.questLog.ToList())
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (q == null || q.completed.Value) continue;
            if (Game1.timeOfDay >= 2000) yield break;
            if (q is ItemDeliveryQuest idq)
            {
                string itemId = idq.ItemId.Value ?? "";
                int need = Math.Max(1, idq.number.Value);
                if (CountItem(p, itemId) >= need) continue;
                if (!IsQuestItemBuyable(itemId)) continue;
                yield return QuestBuyItem(itemId, need, $"任务「{SafeQuestTitle(q)}」");
            }
            else if (q is ResourceCollectionQuest rq)
            {
                string itemId = rq.ItemId.Value ?? "";
                int missing = Math.Max(0, rq.number.Value - rq.numberCollected.Value);
                if (missing <= 0) continue;
                // 资源求助只买便宜的基础资源（铜矿/煤）；木头石头和贵的铁矿金矿交给采集/下矿
                if (itemId == "(O)378" || itemId == "(O)382")
                {
                    int price = itemId == "(O)378" ? 150 : 250;
                    if (Game1.player.Money - price * missing >= 450)
                        yield return QuestBuyExact(itemId, missing, $"任务「{SafeQuestTitle(q)}」");
                }
            }
        }
    }

    // =====================================================================
    // 打造任务（熔炉）与熔炉冶炼（打铁）
    // =====================================================================

    private static CraftingRecipe? FindRecipeForItem(string qualifiedId)
    {
        try
        {
            var all = CraftingRecipe.craftingRecipes;
            if (all == null) return null;
            foreach (var key in all.Keys)
            {
                try
                {
                    if (!Game1.player.craftingRecipes.ContainsKey(key)) continue;
                    var recipe = new CraftingRecipe(key);
                    if (recipe.isCookingRecipe) continue;
                    var it = recipe.createItem();
                    if (it == null) continue;
                    if (string.Equals(it.QualifiedItemId, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("(BC)" + it.ItemId, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals("(O)" + it.ItemId, qualifiedId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(it.ItemId, qualifiedId, StringComparison.OrdinalIgnoreCase))
                        return recipe;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private IEnumerator QuestCraftAndSmelt()
    {
        var p = Game1.player;
        if (p == null) yield break;
        foreach (var q in p.questLog.ToList())
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (q is not CraftingQuest cq || cq.completed.Value) continue;
            string targetId = cq.ItemId.Value ?? "";
            if (string.IsNullOrWhiteSpace(targetId)) continue;
            string targetName = QuestItemName(targetId);
            CraftingRecipe? recipe = FindRecipeForItem(targetId);
            if (recipe == null)
            {
                WarnOnce("quest_recipe_missing_" + targetId, $"任务「{SafeQuestTitle(q)}」需要的配方（{targetName}）还没学会……");
                continue;
            }
            // 缺的材料先看能不能在商店买到（如铁匠铺的铜矿石）
            foreach (var kv in recipe.recipeList)
            {
                string ingId = kv.Key ?? "";
                int need = kv.Value;
                if (!int.TryParse(ingId, out int num) || num <= 0) continue;
                int have = 0;
                try { have = p.getItemCount(ingId); } catch { have = CountItem(p, "(O)" + ingId); }
                if (have >= need) continue;
                string qid = "(O)" + ingId;
                if (!IsQuestItemBuyable(qid)) continue;
                yield return QuestBuyItem(qid, need, $"打造{targetName}");
                if (!Context.IsWorldReady) yield break;
            }
            bool haveAll = false;
            try { haveAll = recipe.doesFarmerHaveIngredientsInInventory(); } catch { }
            if (!haveAll)
            {
                var miss = new List<string>();
                foreach (var kv in recipe.recipeList)
                {
                    int have = 0;
                    try { have = p.getItemCount(kv.Key); } catch { }
                    if (have < kv.Value) miss.Add($"{QuestItemName("(O)" + kv.Key)} {have}/{kv.Value}");
                }
                WarnOnce("quest_craft_need_" + targetId + "_" + string.Join("_", miss), $"任务「{SafeQuestTitle(q)}」打造{targetName}还差材料：{string.Join("、", miss)}（下矿/采集慢慢凑）。");
                continue;
            }
            // 和 CraftingPage.clickCraftingRecipe 相同的打造逻辑
            Item? crafted = null;
            try
            {
                crafted = recipe.createItem();
                if (crafted == null) continue;
                recipe.consumeIngredients(new List<IInventory>());
                p.NotifyQuests(quest => quest.OnRecipeCrafted(recipe, crafted));
                bool added = p.addItemToInventoryBool(crafted);
                if (!added)
                {
                    try { Game1.createItemDebris(crafted, p.getStandingPosition(), p.FacingDirection, p.currentLocation); } catch { }
                }
                if (p.craftingRecipes.ContainsKey(recipe.name)) p.craftingRecipes[recipe.name] += recipe.numberProducedPerCraft;
                try { Game1.stats.checkForCraftingAchievements(); } catch { }
                Game1.playSound("coin");
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("quest-craft", "打造任务物品失败：" + ex.Message, LogLevel.Warn);
                continue;
            }
            Log("quest", $"🔨 亲手打造了「{crafted.DisplayName}」！任务「{SafeQuestTitle(q)}」{(cq.completed.Value ? "完成" : "推进")}啦～", true);
            _questsDoneToday++;
            ClaimCompletedQuestRewards();
            yield return WaitTicks(12);
        }
        yield return QuestFurnaceWork();
    }

    private static bool IsFurnaceObj(Object? o)
    {
        try { return o != null && o.QualifiedItemId == "(BC)13"; } catch { return false; }
    }

    private static Point? FindFurnaceSpot(Farm farm, Point near)
    {
        try
        {
            var warpTiles = new HashSet<Point>();
            foreach (var w in farm.warps) warpTiles.Add(new Point(w.X, w.Y));
            Point origin = near;
            for (int r = 1; r <= 10; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) + Math.Abs(dy) != r) continue;
                        int tx = origin.X + dx, ty = origin.Y + dy;
                        var tile = new Point(tx, ty);
                        var v = new Vector2(tx, ty);
                        if (!farm.isTileOnMap(tx, ty)) continue;
                        if (farm.objects.ContainsKey(v) || farm.terrainFeatures.ContainsKey(v)) continue;
                        if (!TilePath.IsWalkable(farm, tile)) continue;
                        if (farm.doesTileHaveProperty(tx, ty, "NoFurniture", "Back") != null) continue;
                        // 别放到出货箱/建筑门口正前方或任何传送门/农舍门口附近（不然走过去容易被门传送进屋里）
                        if (farm.buildings.Any(b => b.getPointForHumanDoor() == tile || b.tileX.Value == tx && b.tileY.Value == ty)) continue;
                        bool nearWarp = false;
                        foreach (var wt in warpTiles)
                        {
                            if (Math.Abs(wt.X - tx) + Math.Abs(wt.Y - ty) <= 3) { nearWarp = true; break; }
                        }
                        if (nearWarp) continue;
                        if (farm.warps.Any(w => Math.Abs(w.TargetX - tx) + Math.Abs(w.TargetY - ty) <= 1)) continue;
                        bool adjacentWalkable = false;
                        foreach (var nb in TilePath.Neighbors4(tile))
                        {
                            if (warpTiles.Contains(nb)) continue;
                            if (TilePath.IsWalkable(farm, nb)) { adjacentWalkable = true; break; }
                        }
                        if (!adjacentWalkable) continue;
                        return tile;
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private void BlockFarmWarpTiles(Farm farm)
    {
        try
        {
            foreach (var w in farm.warps) _extraBlocked.Add(new Point(w.X, w.Y));
        }
        catch { }
    }

    private IEnumerator QuestFurnaceWork()
    {
        var p = Game1.player;
        if (p == null) yield break;
        bool barQuest = false;
        try
        {
            foreach (var q in p.questLog)
            {
                if (q is ItemHarvestQuest hq && !hq.completed.Value)
                {
                    string id = hq.ItemId.Value ?? "";
                    if (id == "(O)334" || id == "(O)335" || id == "(O)336" || id == "(O)337") { barQuest = true; break; }
                }
            }
        }
        catch { }

        var farm = Game1.getFarm();
        Object? furnace = null;
        Vector2 ftile = default;
        try
        {
            foreach (var kv in farm.objects.Pairs)
            {
                if (IsFurnaceObj(kv.Value)) { furnace = kv.Value; ftile = kv.Key; break; }
            }
        }
        catch { }

        if (furnace == null)
        {
            Object? invFurnace = null;
            foreach (var it in p.Items)
            {
                if (it is Object o && IsFurnaceObj(o)) { invFurnace = o; break; }
            }
            if (invFurnace == null) yield break;
            if (Game1.currentLocation?.NameOrUniqueName != "Farm")
            {
                yield return GoToLocation("Farm");
                if (!Context.IsWorldReady || Game1.currentLocation?.NameOrUniqueName != "Farm") yield break;
            }
            var spot = FindFurnaceSpot(farm, p.TilePoint);
            if (spot == null) { WarnOnce("quest_furnace_spot", "附近找不到空地摆熔炉……"); yield break; }
            Point tile = spot.Value;
            int idx = GameUtil.IndexOf(p, invFurnace);
            SetMode("quest", "做任务·摆熔炉", "把熔炉摆在旁边空地上，生火炼铜锭～", "正在把熔炉摆好。");
            bool placed = false;
            string placeErr = "";
            try
            {
                placed = invFurnace.placementAction(farm, tile.X * 64 + 32, tile.Y * 64 + 32, p);
                if (placed)
                {
                    var v = new Vector2(tile.X, tile.Y);
                    if (!farm.objects.ContainsKey(v)) farm.objects.Add(v, invFurnace);
                    if (idx >= 0 && ReferenceEquals(p.Items[idx], invFurnace))
                        p.Items[idx] = invFurnace.ConsumeStack(1);
                    ftile = v;
                    Object? placedObj = null;
                    if (farm.objects.TryGetValue(v, out var fo)) placedObj = fo;
                    furnace = placedObj ?? invFurnace;
                }
            }
            catch (Exception ex) { placeErr = ex.Message; }
            if (placeErr != "") ModEntry.LogOnce("quest-furnace-place", "摆熔炉失败：" + placeErr, LogLevel.Warn);
            if (placed)
            {
                Log("quest", "🧱 把熔炉摆在了农舍旁边！", true);
                yield return WaitTicks(10);
            }
            if (!placed || furnace == null) yield break;
        }

        // 走到熔炉旁看能不能收/炼
        if (Game1.currentLocation?.NameOrUniqueName != "Farm") yield break;
        _extraBlocked.Clear();
        BlockFarmWarpTiles(farm);
        yield return WalkNear(new Point((int)ftile.X, (int)ftile.Y));
        _extraBlocked.Clear();
        if (!_lastWalkOk) yield break;
        int dir = TilePath.DirTo(p.TilePoint, new Point((int)ftile.X, (int)ftile.Y));
        if (dir >= 0) p.FacingDirection = dir;
        yield return null;

        bool ready = false;
        try { ready = furnace.readyForHarvest.Value; } catch { }
        if (ready)
        {
            string pname = "金属锭";
            try { pname = furnace.heldObject.Value?.DisplayName ?? "金属锭"; } catch { }
            string takeErr = "";
            bool ok = false;
            try { ok = furnace.checkForAction(p); } catch (Exception ex) { takeErr = ex.Message; }
            if (takeErr != "") ModEntry.LogOnce("quest-furnace-take", "取出熔炉产物失败：" + takeErr, LogLevel.Trace);
            if (ok)
            {
                Log("quest", $"🔥 从熔炉里取出了「{pname}」！", true);
                yield return WaitTicks(8);
                ClaimCompletedQuestRewards();
            }
            yield break;
        }

        bool empty = false;
        try { empty = furnace.heldObject.Value == null && furnace.MinutesUntilReady <= 0; } catch { }
        if (!(empty && barQuest)) yield break;

        // 炼铜锭需要 5 铜矿石 + 1 煤；不够就去铁匠铺买
        if (CountItem(p, "(O)378") < 5 && IsQuestItemBuyable("(O)378"))
        {
            yield return QuestBuyItem("(O)378", 5, "熔炼铜锭");
            if (!Context.IsWorldReady) yield break;
            dir = TilePath.DirTo(p.TilePoint, new Point((int)ftile.X, (int)ftile.Y));
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;
        }
        if (CountItem(p, "(O)382") < 1 && IsQuestItemBuyable("(O)382"))
        {
            yield return QuestBuyItem("(O)382", 1, "熔炼铜锭的煤炭");
            if (!Context.IsWorldReady) yield break;
            dir = TilePath.DirTo(p.TilePoint, new Point((int)ftile.X, (int)ftile.Y));
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;
        }
        Object? ore = null;
        foreach (var it in p.Items)
        {
            if (it is Object o && o.QualifiedItemId == "(O)378" && o.Stack >= 5) { ore = o; break; }
        }
        if (ore == null)
        {
            WarnOnce("quest_furnace_ore", "熔炉还缺 5 块铜矿石和煤炭来炼铜锭……");
            yield break;
        }
        bool can = false;
        try { can = furnace.performObjectDropInAction(ore, true, p); } catch { }
        if (!can) yield break;
        string loadErr = "";
        bool loaded = false;
        try { loaded = furnace.performObjectDropInAction(ore, false, p); } catch (Exception ex) { loadErr = ex.Message; }
        if (loadErr != "") ModEntry.LogOnce("quest-furnace-load", "熔炉放矿失败：" + loadErr, LogLevel.Warn);
        if (!loaded) yield break;
        SetMode("quest", "做任务·炼铜锭", "熔炉咕嘟咕嘟……铜锭快炼好啦～", "正在等熔炉把铜矿石炼成铜锭。");
        Log("quest", "🔥 往熔炉里放了 5 块铜矿石和煤，开始炼铜锭啦～");
        int guard = 0;
        while (Context.IsWorldReady && guard++ < 2800 && !_quitRequested && Game1.currentLocation == farm)
        {
            bool isReady = false;
            int remain = 0;
            try { isReady = furnace.readyForHarvest.Value; remain = furnace.MinutesUntilReady; } catch { break; }
            if (isReady || remain <= 0) break;
            yield return null;
        }
        bool doneReady = false;
        try { doneReady = furnace.readyForHarvest.Value; } catch { }
        if (Context.IsWorldReady && Game1.currentLocation == farm && doneReady)
        {
            string pname = "金属锭";
            try { pname = furnace.heldObject.Value?.DisplayName ?? "金属锭"; } catch { }
            bool ok2 = false;
            try { ok2 = furnace.checkForAction(p); } catch { }
            if (ok2)
            {
                Log("quest", $"🔥 铜锭炼好啦！从熔炉里取出了「{pname}」～", true);
                yield return WaitTicks(8);
                ClaimCompletedQuestRewards();
            }
        }
    }

    // =====================================================================
    // 地点任务 / 冬日谜团
    // =====================================================================

    private IEnumerator QuestVisitPlaces()
    {
        var p = Game1.player;
        if (p == null) yield break;

        // 1) 冬日谜团（任务 31）：冬天巴士站见过影子后，去镇上广场西边 (28,14) 的灌木丛互动
        if (p.hasQuest("31") && !p.hasMagnifyingGlass)
        {
            bool seen = false;
            try { seen = p.eventsSeen.Contains("520702"); } catch { }
            if (seen)
            {
                SetMode("quest", "做任务·冬日谜团", "镇上广场的灌木丛后面好像藏着什么……", "正在前往鹈鹕镇广场找那个模糊的身影。");
                if (Game1.currentLocation?.NameOrUniqueName != "Town")
                {
                    yield return GoToLocation("Town");
                    if (!Context.IsWorldReady) yield break;
                }
                if (Game1.currentLocation?.NameOrUniqueName == "Town")
                {
                    var bushTile = new Point(28, 14);
                    _extraBlocked.Clear();
                    yield return WalkNear(bushTile);
                    if (_lastWalkOk)
                    {
                        int dir = TilePath.DirTo(p.TilePoint, bushTile);
                        if (dir >= 0) p.FacingDirection = dir;
                        yield return null;
                        var town = Game1.currentLocation;
                        bool triggered = false;
                        try
                        {
                            if (town.terrainFeatures.TryGetValue(new Vector2(28, 14), out var tf) && tf is Bush bush)
                            {
                                triggered = bush.performUseAction(new Vector2(28, 14));
                            }
                            if (!triggered)
                            {
                                try { triggered = Game1.tryToCheckAt(new Vector2(28, 14), p); } catch { }
                            }
                        }
                        catch (Exception ex) { ModEntry.LogOnce("quest-winter-bush", "灌木丛互动失败：" + ex.Message, LogLevel.Trace); }
                        if (triggered)
                        {
                            // 等神秘身影过场对话全部放完
                            int guard = 0;
                            while (Context.IsWorldReady && guard++ < 2600 && !_quitRequested && (p.hasQuest("31") || Game1.dialogueUp || Game1.eventUp || Game1.activeClickableMenu is DialogueBox || Game1.fadeToBlack || !p.CanMove))
                                yield return null;
                            yield return WaitStorySettle(600);
                            yield return WaitTicks(60);
                            if (!p.hasQuest("31") && p.hasMagnifyingGlass)
                            {
                                _questsDoneToday++;
                                Log("quest", "🔍 在镇上广场的灌木丛后面找到了神秘身影！拿到了「放大镜」，冬日谜团解开了～", true);
                            }
                            else if (p.hasQuest("31"))
                            {
                                WarnOnce("quest_winter_fail", "去灌木丛互动了但冬日谜团还没解开……明天再试试。");
                            }
                        }
                    }
                }
            }
        }

        // 2) GoSomewhereQuest（比如「考古发现」去博物馆）
        foreach (var q in p.questLog.ToList())
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (q is not GoSomewhereQuest gq || q.completed.Value) continue;
            string where = gq.whereToGo.Value ?? "";
            if (string.IsNullOrWhiteSpace(where)) continue;
            if (Game1.timeOfDay >= 2200) break;
            string label = GameUtil.LocationLabel(where);
            if (label == where) label = where;
            string title = SafeQuestTitle(q);
            SetMode("quest", "做任务·" + title, $"去{ label }看看～", $"正在前往{label}完成「{title}」。");
            if (Game1.currentLocation?.NameOrUniqueName == where)
            {
                try { p.NotifyQuests(quest => quest.OnWarped(Game1.currentLocation)); } catch { }
                yield return WaitTicks(20);
            }
            else
            {
                yield return GoToLocation(where);
                yield return WaitTicks(80);
                if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == where && !q.completed.Value)
                {
                    try { p.NotifyQuests(quest => quest.OnWarped(Game1.currentLocation)); } catch { }
                    yield return WaitTicks(20);
                }
            }
            if (q.completed.Value)
            {
                _questsDoneToday++;
                Log("quest", $"📍 来到了{label}，完成了任务「{title}」！", true);
                ClaimCompletedQuestRewards();
            }
            else
            {
                WarnOnce("quest_goto_fail_" + q.id.Value, $"没能到{label}完成任务「{title}」……");
            }
        }
    }

    // =====================================================================
    // 公告栏每日求助 / 特别订单板
    // =====================================================================

    private bool CanSolveDailyQuest(Quest? q)
    {
        if (q == null) return false;
        try
        {
            foreach (var active in Game1.player.questLog)
                if (ReferenceEquals(active, q) || (q.id.Value != "" && active.id.Value == q.id.Value && active.dailyQuest.Value == q.dailyQuest.Value)) return true;
            switch (q)
            {
                case ItemDeliveryQuest idq:
                    {
                        string itemId = idq.ItemId.Value ?? "";
                        int need = Math.Max(1, idq.number.Value);
                        if (itemId != "" && CountItem(Game1.player, itemId) >= need) return true;
                        return IsQuestItemBuyable(itemId);
                    }
                case ResourceCollectionQuest rq:
                    {
                        string rid = rq.ItemId.Value ?? "";
                        if (rid == "(O)388" || rid == "(O)390" || rid == "(O)378" || rid == "(O)380" || rid == "(O)382" || rid == "(O)384") return true;
                        return IsQuestItemBuyable(rid);
                    }
                case SlayMonsterQuest:
                    return true;
                case CraftingQuest:
                    {
                        // 只有已经知道配方、或能靠商店补材料的才接
                        return true;
                    }
                case SocializeQuest:
                    return true;
                case GoSomewhereQuest:
                    return true;
                case FishingQuest:
                    return false; // 暂时不接要专门去钓特定鱼的求助
                default:
                    return false;
            }
        }
        catch { return false; }
    }

    private string DailyQuestSummary(Quest q)
    {
        try
        {
            string title = SafeQuestTitle(q);
            string obj = SafeQuestObjective(q);
            return string.IsNullOrWhiteSpace(obj) ? $"「{title}」" : $"「{title}」——{obj}";
        }
        catch { return "新的求助"; }
    }

    private IEnumerator QuestAcceptBoards()
    {
        var p = Game1.player;
        if (p == null) yield break;

        Quest? qotd = null;
        bool dailyWanted = false;
        try
        {
            qotd = Game1.questOfTheDay;
            if (Game1.CanAcceptDailyQuest() && qotd != null)
            {
                dailyWanted = CanSolveDailyQuest(qotd);
                if (!dailyWanted)
                {
                    string stamp = $"{Game1.year}-{Game1.season}-{Game1.dayOfMonth}";
                    if (_questSkipLogDay != stamp)
                    {
                        _questSkipLogDay = stamp;
                        Log("quest", $"📋 今天公告栏的求助{DailyQuestSummary(qotd)}鱼鱼暂时还做不了，先不接啦～");
                    }
                }
            }
        }
        catch { }

        bool specialWanted = false;
        try
        {
            if (SpecialOrder.IsSpecialOrdersBoardUnlocked() && !p.team.acceptedSpecialOrderTypes.Contains("") && p.team.availableSpecialOrders.Count > 0)
            {
                foreach (var so in p.team.availableSpecialOrders)
                {
                    if (so != null && (so.orderType.Value ?? "") == "" && ScoreSpecialOrder(so) > 0) { specialWanted = true; break; }
                }
            }
        }
        catch { }

        if (!dailyWanted && !specialWanted) yield break;
        if (Game1.timeOfDay >= 2000) yield break;

        SetMode("quest", "做任务·看公告栏", "去镇上看看公告栏和特别订单板～", "正在前往鹈鹕镇的公告栏。");
        if (Game1.currentLocation?.NameOrUniqueName != "Town")
        {
            yield return GoToLocation("Town");
            if (!Context.IsWorldReady) yield break;
        }
        if (Game1.currentLocation?.NameOrUniqueName != "Town" || Game1.currentLocation is not Town town) yield break;

        // --- 公告栏每日求助（Action Billboard 3） ---
        if (dailyWanted && qotd != null)
        {
            bool canAccept = false;
            try { canAccept = Game1.CanAcceptDailyQuest(); } catch { }
            if (canAccept)
            {
                yield return WalkNear(new Point(42, 56));
                SetMode("quest", "做任务·看公告栏", "公告栏上贴着新的求助呢！", "正在看公告栏上的求助。");
                try { town.performAction("Billboard 3", p, new xTile.Dimensions.Location(42, 56)); }
                catch (Exception ex) { ModEntry.LogOnce("quest-billboard-open", "打开公告栏失败：" + ex.Message, LogLevel.Trace); }
                yield return WaitTicks(12);
                if (Game1.activeClickableMenu is Billboard board)
                {
                    try
                    {
                        var b = board.acceptQuestButton?.bounds ?? Rectangle.Empty;
                        if (b.Width > 0) board.receiveLeftClick(b.Center.X, b.Center.Y);
                    }
                    catch (Exception ex) { ModEntry.LogOnce("quest-billboard-click", "点击接受求助失败：" + ex.Message, LogLevel.Trace); }
                    yield return WaitTicks(12);
                    if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(12); }
                }
                else if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(8); }
                bool accepted = false;
                try { accepted = qotd.accepted.Value; } catch { }
                if (accepted)
                    Log("quest", $"📋 接了公告栏的新求助：{DailyQuestSummary(qotd)}（2 天内完成）～", true);
            }
        }

        // --- 特别订单板（Action SpecialOrders） ---
        if (specialWanted)
        {
            bool blocked = false;
            try { blocked = p.team.acceptedSpecialOrderTypes.Contains(""); } catch { blocked = true; }
            if (!blocked)
            {
                yield return WalkNear(new Point(62, 93));
                SetMode("quest", "做任务·特别订单", "去特别订单板看看有没有能帮忙的～", "正在打开镇上的特别订单板。");
                bool called = false;
                try { town.performAction("SpecialOrders", p, new xTile.Dimensions.Location(62, 93)); called = true; }
                catch (Exception ex) { ModEntry.LogOnce("quest-so-open", "打开特别订单板失败：" + ex.Message, LogLevel.Trace); }
                int g = 0;
                while (Context.IsWorldReady && g++ < 90 && Game1.activeClickableMenu is not SpecialOrdersBoard)
                {
                    if (Game1.dialogueUp || Game1.eventUp) break;
                    yield return null;
                }
                if (Game1.activeClickableMenu is SpecialOrdersBoard sb)
                {
                    int leftScore = ScoreSpecialOrder(sb.leftOrder);
                    int rightScore = ScoreSpecialOrder(sb.rightOrder);
                    string pickedName = "";
                    try
                    {
                        if (leftScore > 0 && leftScore >= rightScore)
                        {
                            var b = sb.acceptLeftQuestButton?.bounds ?? Rectangle.Empty;
                            pickedName = SafeOrderName(sb.leftOrder);
                            if (b.Width > 0) sb.receiveLeftClick(b.Center.X, b.Center.Y);
                        }
                        else if (rightScore > 0)
                        {
                            var b = sb.acceptRightQuestButton?.bounds ?? Rectangle.Empty;
                            pickedName = SafeOrderName(sb.rightOrder);
                            if (b.Width > 0) sb.receiveLeftClick(b.Center.X, b.Center.Y);
                        }
                    }
                    catch (Exception ex) { ModEntry.LogOnce("quest-so-click", "接特别订单失败：" + ex.Message, LogLevel.Trace); }
                    yield return WaitTicks(12);
                    if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(12); }
                    if (pickedName != "")
                        Log("quest", $"📜 接了特别订单「{pickedName}」！鱼鱼会按目标慢慢完成它～", true);
                    else
                        WarnOnce("quest_so_none", "特别订单板上暂时没有鱼鱼现在能做的订单，先不接～");
                }
                else
                {
                    if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(8); }
                    if (called) WarnOnce("quest_so_board_fail", "特别订单板没有打开（可能被锁住了）……");
                }
            }
        }
    }

    /// <summary>给特别订单打分：可接的返回正分，不支持/太难的返回 -1 或低分。</summary>
    private int ScoreSpecialOrder(SpecialOrder? so)
    {
        if (so == null) return -1;
        try
        {
            if ((so.orderType.Value ?? "") != "") return -1;
            if (so.objectives == null || so.objectives.Count == 0) return -1;
            int score = 10;
            foreach (var obj in so.objectives)
            {
                if (obj == null) return -1;
                if (obj is DeliverObjective d)
                {
                    var tagParts = new List<string>();
                    try { foreach (string? t in d.acceptableContextTagSets) if (t != null) tagParts.Add(t); } catch { }
                    string tags = string.Join(",", tagParts);
                    if (tags.IndexOf("item_ectoplasm", StringComparison.OrdinalIgnoreCase) >= 0) score += 60;
                    else if (HasItemForDeliverObjective(Game1.player, d)) score += 50;
                    else score += 10;
                }
                else if (obj is SlayObjective s)
                {
                    var names = new List<string>();
                    try { foreach (string? t in s.targetNames) if (t != null) names.Add(t); } catch { }
                    string target = string.Join(",", names);
                    if (target.IndexOf("Prismatic", StringComparison.OrdinalIgnoreCase) >= 0) score -= 15;
                    else score += 20;
                }
                else if (obj is ReachMineFloorObjective)
                {
                    score += 15;
                }
                else if (obj is CollectObjective || obj is DonateObjective || obj is FishObjective || obj is GiftObjective || obj is ShipObjective || obj is JKScoreObjective)
                {
                    return -1;
                }
                else
                {
                    return -1;
                }
            }
            return score;
        }
        catch { return -1; }
    }

    // =====================================================================
    // NPC 定位 / 追踪 / 对话
    // =====================================================================

    private static (GameLocation loc, string locName, NPC npc)? FindNpcByName(string name)
    {
        try
        {
            foreach (var loc in Game1.locations)
            {
                if (loc == null) continue;
                foreach (var c in loc.characters)
                {
                    if (c is NPC npc && npc is not Monster && npc.Name == name && !npc.IsInvisible)
                        return (loc, loc.NameOrUniqueName ?? loc.Name ?? "", npc);
                }
            }
        }
        catch { }
        return null;
    }

    private static NPC? FindNpcInLocation(GameLocation? loc, string name)
    {
        if (loc == null) return null;
        try
        {
            foreach (var c in loc.characters)
                if (c is NPC npc && npc is not Monster && npc.Name == name && !npc.IsInvisible) return npc;
        }
        catch { }
        return null;
    }

    /// <summary>走到指定 NPC 身边，面朝他/她，触发一次 checkAction（和玩家按交互键同一段对话/交付逻辑）。</summary>
    private IEnumerator GoTalkToNpc(string npcName, Item? offerItem = null, bool emptyHands = true)
    {
        _lastWalkOk = false;
        var p = Game1.player;
        if (p == null) yield break;
        for (int attempt = 0; attempt < 4 && Context.IsWorldReady && !_quitRequested; attempt++)
        {
            var found = FindNpcByName(npcName);
            if (found == null) yield break;
            string locName = found.Value.locName;
            var npc = found.Value.npc;
            if (Game1.currentLocation?.NameOrUniqueName != locName)
            {
                yield return GoToLocation(locName);
                if (!Context.IsWorldReady) yield break;
                if (Game1.currentLocation?.NameOrUniqueName != locName) yield break;
                continue;
            }
            npc = FindNpcInLocation(Game1.currentLocation, npcName);
            if (npc == null) continue;
            var tile = npc.TilePoint;
            int dist = Math.Abs(p.TilePoint.X - tile.X) + Math.Abs(p.TilePoint.Y - tile.Y);
            if (dist > 1)
            {
                _extraBlocked.Clear();
                yield return WalkNear(tile, includeSelf: false);
                if (!Context.IsWorldReady) yield break;
                if (Game1.currentLocation?.NameOrUniqueName != locName) continue;
                continue;
            }
            // 站到 NPC 身边了：面朝 NPC，递东西/空手交互
            if (offerItem != null)
            {
                // offerItem 可能是一叠物品；指针仍有效就选中它
                int idx = GameUtil.IndexOf(p, offerItem);
                if (idx < 0)
                {
                    offerItem = FindInventoryStack(p, offerItem.QualifiedItemId, 1) ?? null;
                    if (offerItem == null) yield break;
                }
                if (!GameUtil.SelectItem(p, offerItem)) yield break;
            }
            if (emptyHands && p.CurrentItem is Object) EnsureHandsNotObject(p);
            int dir = TilePath.DirTo(p.TilePoint, tile);
            if (dir >= 0) p.FacingDirection = dir;
            yield return null;
            if (Game1.dialogueUp || Game1.eventUp || Game1.activeClickableMenu != null)
            {
                yield return WaitPlayerFree(900);
                if (!Context.IsWorldReady) yield break;
            }
            bool ok = false;
            try { ok = npc.checkAction(p, Game1.currentLocation); }
            catch (Exception ex) { ModEntry.LogOnce("quest-npc-act-" + npcName, "和 NPC 对话失败：" + ex.Message, LogLevel.Trace); }
            yield return WaitTicks(4);
            // 等对话/过场自动翻完（Tick 的 AdvanceBlockingDialogue 会翻页）
            int guard = 0;
            while (Context.IsWorldReady && guard++ < 1200 && (Game1.dialogueUp || Game1.eventUp || Game1.activeClickableMenu != null || Game1.fadeToBlack || !p.CanMove))
            {
                if (Game1.activeClickableMenu is ShopMenu || Game1.activeClickableMenu is SpecialOrdersBoard || Game1.activeClickableMenu is Billboard) break;
                yield return null;
            }
            yield return WaitTicks(3);
            _lastWalkOk = true;
            yield break;
        }
    }

    // =====================================================================
    // 交付 / 回话任务 + 特别订单交付
    // =====================================================================

    private static bool ItemMatchesDeliverObjective(Item item, DeliverObjective d)
    {
        try
        {
            var tags = item.GetContextTags();
            foreach (string? set in d.acceptableContextTagSets)
            {
                if (string.IsNullOrEmpty(set)) continue;
                bool bad = false;
                foreach (var group in set.Split(','))
                {
                    if (!ItemContextTagManager.DoAnyTagsMatch(group.Split('/'), tags)) { bad = true; break; }
                }
                if (!bad) return true;
            }
        }
        catch { }
        return false;
    }

    private static Item? FindItemForDeliverObjective(Farmer p, DeliverObjective d)
    {
        try
        {
            int remaining = Math.Max(1, d.GetMaxCount() - d.GetCount());
            foreach (var it in p.Items)
            {
                if (it == null || it is Tool) continue;
                if (it.Stack < remaining) continue;
                if (ItemMatchesDeliverObjective(it, d)) return it;
            }
        }
        catch { }
        return null;
    }

    private static bool HasItemForDeliverObjective(Farmer p, DeliverObjective d) => FindItemForDeliverObjective(p, d) != null;

    private IEnumerator QuestTurnInAndDeliver()
    {
        var p = Game1.player;
        if (p == null) yield break;
        foreach (var q in p.questLog.ToList())
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (q == null || q.completed.Value) continue;
            if (Game1.timeOfDay >= 2200) yield break;
            string title = SafeQuestTitle(q);
            if (q is ItemDeliveryQuest idq)
            {
                string target = idq.target.Value ?? "";
                string itemId = idq.ItemId.Value ?? "";
                int need = Math.Max(1, idq.number.Value);
                if (target == "" || target == "null" || itemId == "") continue;
                var stack = FindInventoryStack(p, itemId, need);
                if (stack == null) continue;
                string itemName = QuestItemName(itemId);
                SetMode("quest", "做任务·" + title, $"把「{itemName}」送给{target}去～", $"正在把「{itemName}」交给{target}完成任务「{title}」。");
                yield return GoTalkToNpc(target, stack, emptyHands: false);
                if (!Context.IsWorldReady) yield break;
                EnsureHandsNotObject(p);
                if (idq.completed.Value)
                {
                    _questsDoneToday++;
                    Log("quest", $"🎁 把「{itemName}」交给了{target}，完成任务「{title}」！", true);
                    ClaimCompletedQuestRewards();
                }
            }
            else if (q is ResourceCollectionQuest rq)
            {
                string target = rq.target.Value ?? "";
                if (target == "" || target == "null") continue;
                if (rq.numberCollected.Value < rq.number.Value) continue;
                SetMode("quest", "做任务·" + title, $"材料凑齐啦，去找{target}交差～", $"正在去找{target}完成「{title}」。");
                yield return GoTalkToNpc(target, null, emptyHands: true);
                if (!Context.IsWorldReady) yield break;
                if (rq.completed.Value)
                {
                    _questsDoneToday++;
                    Log("quest", $"🎁 找{target}完成了任务「{title}」！", true);
                    ClaimCompletedQuestRewards();
                }
            }
            else if (q is SlayMonsterQuest mq)
            {
                string target = mq.target.Value ?? "";
                if (target == "" || target == "null") continue;
                if (mq.numberKilled.Value < mq.numberToKill.Value) continue;
                SetMode("quest", "做任务·" + title, $"打跑怪物啦，去找{target}交差～", $"正在去找{target}完成「{title}」。");
                yield return GoTalkToNpc(target, null, emptyHands: true);
                if (!Context.IsWorldReady) yield break;
                if (mq.completed.Value)
                {
                    _questsDoneToday++;
                    Log("quest", $"🎁 找{target}完成了任务「{title}」！", true);
                    ClaimCompletedQuestRewards();
                }
            }
            else if (q is FishingQuest fq)
            {
                string target = fq.target.Value ?? "";
                if (target == "" || target == "null") continue;
                if (fq.numberFished.Value < fq.numberToFish.Value) continue;
                SetMode("quest", "做任务·" + title, $"鱼钓够啦，去找{target}交差～", $"正在去找{target}完成「{title}」。");
                yield return GoTalkToNpc(target, null, emptyHands: true);
                if (!Context.IsWorldReady) yield break;
                if (fq.completed.Value)
                {
                    _questsDoneToday++;
                    Log("quest", $"🎁 找{target}完成了任务「{title}」！", true);
                    ClaimCompletedQuestRewards();
                }
            }
        }

        // 特别订单：把背包里符合条件的物品送给目标 NPC
        foreach (var so in p.team.specialOrders.ToList())
        {
            if (!Context.IsWorldReady || _quitRequested) yield break;
            if (so == null || so.questState.Value != SpecialOrderStatus.InProgress) continue;
            string oname = SafeOrderName(so);
            foreach (var obj in so.objectives.ToList())
            {
                if (!Context.IsWorldReady || _quitRequested) yield break;
                if (obj is not DeliverObjective d || d.IsComplete()) continue;
                var item = FindItemForDeliverObjective(p, d);
                if (item == null) continue;
                string target = d.targetName.Value ?? "";
                if (target == "") continue;
                string itemName = "";
                try { itemName = item.DisplayName ?? "物品"; } catch { itemName = "物品"; }
                SetMode("quest", "做任务·" + oname, $"把「{itemName}」送给{target}～", $"正在完成特别订单「{oname}」：把「{itemName}」交给{target}。");
                yield return GoTalkToNpc(target, item, emptyHands: false);
                if (!Context.IsWorldReady) yield break;
                EnsureHandsNotObject(p);
                if (d.IsComplete())
                {
                    Log("quest", $"📜 特别订单「{oname}」：把「{itemName}」交给了{target}！", true);
                }
            }
        }
    }

    // =====================================================================
    // 社交任务（介绍）+ 交友指南送礼
    // =====================================================================

    private SocializeQuest? FindActiveSocializeQuest()
    {
        try
        {
            foreach (var q in Game1.player.questLog)
                if (q is SocializeQuest s && !s.completed.Value && s.whoToGreet.Count > 0) return s;
        }
        catch { }
        return null;
    }

    private IEnumerator QuestSocializeRoutine()
    {
        var p = Game1.player;
        if (p == null) yield break;
        bool loggedDone = false;
        int guard = 0;
        while (Context.IsWorldReady && guard++ < 60 && Game1.timeOfDay < 2030 && !_quitRequested)
        {
            var sq = FindActiveSocializeQuest();
            if (sq == null) break;
            var names = sq.whoToGreet.ToList();
            if (names.Count == 0) break;
            int before = names.Count;
            string currentMap = Game1.currentLocation?.NameOrUniqueName ?? "";
            string? nextName = null;
            string? nextMap = null;
            bool alreadyHere = false;
            foreach (var n in names)
            {
                if (FindNpcInLocation(Game1.currentLocation, n) == null) continue;
                if (_questNpcTriesToday.TryGetValue(n, out int t) && t >= 2) continue;
                nextName = n; nextMap = currentMap; alreadyHere = true; break;
            }
            if (nextName == null)
            {
                foreach (var n in names)
                {
                    if (_questNpcTriedToday.Contains(n)) continue;
                    var f = FindNpcByName(n);
                    if (f == null) continue;
                    nextName = n; nextMap = f.Value.locName; break;
                }
            }
            if (nextName == null) break;
            if (!alreadyHere)
            {
                _questNpcTriedToday.Add(nextName);
                SetMode("quest", "做任务·介绍", $"去和{nextName}打个招呼～", $"介绍任务还剩 {names.Count} 位镇民，正在去找{nextName}。");
                if (Game1.currentLocation?.NameOrUniqueName != nextMap)
                {
                    yield return GoToLocation(nextMap!);
                    if (!Context.IsWorldReady) yield break;
                }
                if (Game1.currentLocation?.NameOrUniqueName != nextMap)
                {
                    _questNpcTriesToday[nextName] = 2;
                    continue;
                }
                if (FindNpcInLocation(Game1.currentLocation, nextName) == null) continue;
            }
            SetMode("quest", "做任务·介绍", $"和{nextName}打个招呼～还差 {names.Count} 位镇民。", $"正在和{nextName}打招呼（介绍任务还剩 {names.Count} 位镇民）。");
            yield return GoTalkToNpc(nextName, null, emptyHands: true);
            if (!Context.IsWorldReady) yield break;
            if (sq.completed.Value)
            {
                _questsDoneToday++;
                Log("quest", "👋 和镇上所有人都打过招呼啦！任务「介绍」完成～", true);
                ClaimCompletedQuestRewards();
                loggedDone = true;
                break;
            }
            if (sq.whoToGreet.Contains(nextName))
            {
                _questNpcTriesToday[nextName] = (_questNpcTriesToday.TryGetValue(nextName, out int t0) ? t0 : 0) + 1;
            }
            int after = sq.whoToGreet.Count;
            if (after < before)
            {
                _mod.Monitor.Log($"[quest] 和 {nextName} 打过招呼了！介绍任务进度 {sq.total.Value - after}/{sq.total.Value}（还差 {after} 位）", LogLevel.Info);
            }
        }
        if (!loggedDone)
        {
            var activeSq = FindActiveSocializeQuest();
            if (activeSq != null && Game1.timeOfDay < 2030)
            {
                try
                {
                    var left = activeSq.whoToGreet.Take(8).ToList();
                    if (left.Count > 0)
                        Log("quest", $"👋 介绍任务还剩 {activeSq.whoToGreet.Count} 位镇民没打招呼（{string.Join("、", left)}…），明天继续～");
                }
                catch { }
            }
        }

        // 交友指南（任务 25）：送某个人一份礼物
        if (p.hasQuest("25") && !_didGiftForQuestToday && Game1.timeOfDay < 2000)
        {
            _didGiftForQuestToday = true;
            Object? gift = null;
            double bestPrice = double.MaxValue;
            foreach (var it in p.Items)
            {
                if (it is not Object o || o.Stack <= 0) continue;
                if (o.questItem.Value || o.Category == Object.SeedsCategory || o.Category == -19) continue;
                if (o.QualifiedItemId == "(O)434") continue; // 星之果实留着
                bool okGift = false;
                try { okGift = o.canBeGivenAsGift(); } catch { }
                if (!okGift) continue;
                double price = 0;
                try { price = o.sellToStorePrice(); } catch { }
                if (KeepIds.Contains(o.ItemId)) price += 100000; // 尽量别把留着盖东西的材料送人
                if (price < bestPrice) { bestPrice = price; gift = o; }
            }
            if (gift != null)
            {
                string? target = null;
                try
                {
                    if (Game1.currentLocation != null)
                        foreach (var c in Game1.currentLocation.characters)
                            if (c is NPC npc && npc is not Monster && npc.IsVillager && !npc.IsInvisible) { target = npc.Name; break; }
                }
                catch { }
                if (target == null)
                {
                    yield return GoToLocation("Town");
                    if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName == "Town")
                    {
                        try
                        {
                            foreach (var c in Game1.currentLocation.characters)
                                if (c is NPC npc && npc is not Monster && npc.IsVillager && !npc.IsInvisible) { target = npc.Name; break; }
                        }
                        catch { }
                    }
                }
                if (target != null && Context.IsWorldReady)
                {
                    string giftName = gift.DisplayName;
                    SetMode("quest", "做任务·交友指南", $"给{target}送一份{giftName}表达心意～", "正在给镇民送礼物完成「交友指南」。");
                    yield return GoTalkToNpc(target, gift, emptyHands: false);
                    if (!Context.IsWorldReady) yield break;
                    EnsureHandsNotObject(p);
                    if (!p.hasQuest("25"))
                    {
                        _questsDoneToday++;
                        Log("quest", $"🎁 给{target}送了礼物，任务「交友指南」完成啦～", true);
                        ClaimCompletedQuestRewards();
                    }
                }
            }
        }
    }

    /// <summary>出货时跳过：当前进行中的任务（交付物、打造材料、熔炼矿石、特别订单交付物）需要的物品留着别卖。</summary>
    private bool IsQuestNeededItem(Item? it)
    {
        if (it == null || !_control.SdAutoQuests || StoryIsToolLike(it)) return false;
        var p = Game1.player;
        if (p == null) return false;
        try
        {
            foreach (var q in p.questLog)
            {
                if (q == null || q.completed.Value) continue;
                if (q is ItemDeliveryQuest idq)
                {
                    string id = idq.ItemId.Value ?? "";
                    if (id != "" && string.Equals(it.QualifiedItemId, id, StringComparison.OrdinalIgnoreCase)
                        && CountItem(p, id) <= Math.Max(1, idq.number.Value) + 4) return true;
                }
                else if (q is CraftingQuest cq)
                {
                    var recipe = FindRecipeForItem(cq.ItemId.Value ?? "");
                    if (recipe != null)
                    {
                        foreach (var kv in recipe.recipeList)
                        {
                            if (string.Equals(it.ItemId, kv.Key, StringComparison.OrdinalIgnoreCase)) return true;
                            if (it.Category.ToString() == kv.Key) return true;
                        }
                    }
                }
                else if (q is ItemHarvestQuest hq)
                {
                    string id = hq.ItemId.Value ?? "";
                    if (id == "(O)334" || id == "(O)335" || id == "(O)336" || id == "(O)337")
                    {
                        if (it.QualifiedItemId == "(O)378" || it.QualifiedItemId == "(O)380" || it.QualifiedItemId == "(O)384" || it.QualifiedItemId == "(O)386" || it.QualifiedItemId == "(O)382") return true;
                    }
                }
            }
            foreach (var so in p.team.specialOrders.ToList())
            {
                if (so == null || so.questState.Value != SpecialOrderStatus.InProgress) continue;
                foreach (var obj in so.objectives.ToList())
                {
                    if (obj is DeliverObjective d && !d.IsComplete() && ItemMatchesDeliverObjective(it, d)) return true;
                }
            }
        }
        catch { }
        return false;
    }

    // =====================================================================
    // 实时实况：给 state_stardew.json / 面板 / 聊天提示
    // =====================================================================

    public Dictionary<string, object?> BuildQuestsSnapshot()
    {
        var snap = new Dictionary<string, object?>();
        var p = Game1.player;
        snap["autoQuests"] = _control.SdAutoQuests;
        var goals = new List<string>();
        var logList = new List<Dictionary<string, object?>>();
        var orderList = new List<Dictionary<string, object?>>();

        try
        {
            // 公告栏每日求助
            var daily = new Dictionary<string, object?>();
            Quest? qotd = null;
            try { qotd = Game1.questOfTheDay; } catch { }
            if (qotd != null)
            {
                bool accepted = qotd.accepted.Value;
                bool completed = qotd.completed.Value;
                daily["accepted"] = accepted;
                daily["completed"] = completed;
                daily["available"] = !accepted && Game1.CanAcceptDailyQuest();
                daily["title"] = SafeQuestTitle(qotd);
                daily["objective"] = SafeQuestObjective(qotd);
                daily["kind"] = QuestKindForSnapshot(qotd);
                daily["reward"] = qotd.moneyReward.Value;
                daily["daysLeft"] = qotd.daysLeft.Value;
                daily["canSolve"] = CanSolveDailyQuest(qotd);
                daily["describe"] = DailyQuestSummary(qotd);
                if (daily["available"] as bool? == true)
                    goals.Add($"公告栏有新的求助：{DailyQuestSummary(qotd)}（{(daily["canSolve"] as bool? == true ? "鱼鱼可以去接" : "暂时做不了")}）");
                else if (accepted && !completed)
                    goals.Add($"公告栏求助进行中：{DailyQuestSummary(qotd)}（还剩 {qotd.daysLeft.Value} 天）");
            }
            snap["daily"] = qotd != null ? daily : null;
        }
        catch (Exception ex) { ModEntry.LogOnce("quest-snap-daily", "生成公告栏实况失败：" + ex.Message, LogLevel.Trace); snap["daily"] = null; }

        try
        {
            if (p != null)
            {
                foreach (var q in p.questLog.ToList())
                {
                    if (q == null) continue;
                    var d = new Dictionary<string, object?>
                    {
                        ["id"] = q.id.Value,
                        ["kind"] = QuestKindForSnapshot(q),
                        ["title"] = SafeQuestTitle(q),
                        ["objective"] = SafeQuestObjective(q),
                        ["completed"] = q.completed.Value,
                        ["daily"] = q.dailyQuest.Value,
                        ["moneyReward"] = q.moneyReward.Value,
                        ["daysLeft"] = q.daysLeft.Value
                    };
                    try
                    {
                        if (q is SocializeQuest sq)
                        {
                            d["progress"] = sq.total.Value - sq.whoToGreet.Count;
                            d["total"] = sq.total.Value;
                            d["remaining"] = sq.whoToGreet.Take(12).ToList();
                        }
                        else if (q is ItemDeliveryQuest idq)
                        {
                            d["target"] = idq.target.Value;
                            d["itemId"] = idq.ItemId.Value;
                            d["itemName"] = QuestItemName(idq.ItemId.Value ?? "");
                            d["need"] = idq.number.Value;
                            d["have"] = CountItem(p, idq.ItemId.Value ?? "");
                        }
                        else if (q is ResourceCollectionQuest rq)
                        {
                            d["target"] = rq.target.Value;
                            d["itemId"] = rq.ItemId.Value;
                            d["itemName"] = QuestItemName(rq.ItemId.Value ?? "");
                            d["progress"] = rq.numberCollected.Value;
                            d["total"] = rq.number.Value;
                        }
                        else if (q is SlayMonsterQuest mq)
                        {
                            d["target"] = mq.target.Value;
                            d["monster"] = mq.monsterName.Value;
                            d["progress"] = mq.numberKilled.Value;
                            d["total"] = mq.numberToKill.Value;
                        }
                        else if (q is FishingQuest fq)
                        {
                            d["target"] = fq.target.Value;
                            d["itemId"] = fq.ItemId.Value;
                            d["fishName"] = QuestItemName(fq.ItemId.Value ?? "");
                            d["progress"] = fq.numberFished.Value;
                            d["total"] = fq.numberToFish.Value;
                        }
                        else if (q is CraftingQuest cq)
                        {
                            d["itemId"] = cq.ItemId.Value;
                            d["itemName"] = QuestItemName(cq.ItemId.Value ?? "");
                        }
                        else if (q is GoSomewhereQuest gq)
                        {
                            d["whereToGo"] = gq.whereToGo.Value;
                        }
                        else if (q is ItemHarvestQuest hq)
                        {
                            d["itemId"] = hq.ItemId.Value;
                            d["itemName"] = QuestItemName(hq.ItemId.Value ?? "");
                            d["total"] = hq.Number.Value;
                        }
                    }
                    catch { }
                    logList.Add(d);
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("quest-snap-log", "生成任务日志实况失败：" + ex.Message, LogLevel.Trace); }
        snap["log"] = logList;

        try
        {
            if (p != null)
            {
                foreach (var so in p.team.specialOrders.ToList())
                {
                    if (so == null) continue;
                    var od = new Dictionary<string, object?>
                    {
                        ["key"] = so.questKey.Value,
                        ["name"] = SafeOrderName(so),
                        ["requester"] = so.requester.Value,
                        ["state"] = so.questState.Value.ToString(),
                        ["daysLeft"] = so.GetDaysLeft(),
                        ["moneyReward"] = so.GetMoneyReward()
                    };
                    var objs = new List<Dictionary<string, object?>>();
                    try
                    {
                        var descs = so.GetObjectiveDescriptions();
                        for (int i = 0; i < so.objectives.Count; i++)
                        {
                            var ob = so.objectives[i];
                            objs.Add(new Dictionary<string, object?>
                            {
                                ["type"] = ob?.GetType().Name ?? "",
                                ["description"] = i < descs.Count ? descs[i] : "",
                                ["progress"] = ob?.GetCount() ?? 0,
                                ["total"] = ob?.GetMaxCount() ?? 0,
                                ["complete"] = ob?.IsComplete() ?? false
                            });
                        }
                    }
                    catch { }
                    od["objectives"] = objs;
                    orderList.Add(od);
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("quest-snap-so", "生成特别订单实况失败：" + ex.Message, LogLevel.Trace); }
        snap["specialOrders"] = orderList;

        // 下一步提示
        try
        {
            if (logList.Count > 0 || goals.Count > 0)
            {
                foreach (var d in logList)
                {
                    if (d["completed"] as bool? == true) continue;
                    string kind = d["kind"] as string ?? "";
                    string title = d["title"] as string ?? "任务";
                    switch (kind)
                    {
                        case "socialize":
                            {
                                int rem = (d.TryGetValue("remaining", out var r) && r is List<string> rl) ? rl.Count : 0;
                                int prog = d["progress"] as int? ?? 0;
                                int total = d["total"] as int? ?? 0;
                                goals.Add($"{title}：已和 {prog}/{total} 人打过招呼，还剩 {Math.Max(0, total - prog)} 位镇民（{(rem > 0 ? string.Join("、", (List<string>)d["remaining"]!) : "…")}）");
                                break;
                            }
                        case "crafting":
                            {
                                string itemName = d["itemName"] as string ?? "物品";
                                string hint = itemName == "熔炉" ? "（要 20 铜矿石 + 25 石头）" : "";
                                goals.Add($"{title}：在背包里打造「{itemName}」{hint}");
                                break;
                            }
                        case "delivery":
                            goals.Add($"{title}：把「{d["itemName"]}」×{d["need"]} 交给 {d["target"]}（背包有 {d["have"]} 个）");
                            break;
                        case "collect":
                            goals.Add($"{title}：收集 {d["itemName"]} {d["progress"]}/{d["total"]}，凑齐后找 {d["target"]} 交差");
                            break;
                        case "monster":
                            goals.Add($"{title}：打跑 {d["monster"]} {d["progress"]}/{d["total"]}");
                            break;
                        case "fishing":
                            goals.Add($"{title}：钓 {d["fishName"]} {d["progress"]}/{d["total"]}，然后回去找 {d["target"]}");
                            break;
                        case "location":
                            {
                                string where = d["whereToGo"] as string ?? "";
                                string label = GameUtil.LocationLabel(where);
                                if (label == where) label = where;
                                goals.Add($"{title}：去{label}拜访");
                                break;
                            }
                        case "harvest":
                            goals.Add($"{title}：冶炼/获得「{d["itemName"]}」（熔炉里炼好取出来）");
                            break;
                        case "basic":
                            if (d["id"] as string == "17")
                            {
                                int lowest = 0;
                                try { lowest = MineShaft.lowestLevelReached; } catch { }
                                goals.Add($"{title}：在矿场中达到 40 层（目前最深 {lowest} 层，自动下矿会继续往下挖）");
                            }
                            else if (d["id"] as string == "31")
                            {
                                goals.Add($"{title}：去鹈鹕镇广场西边的灌木丛（28,14）找那个模糊的身影");
                            }
                            else if (d["id"] as string == "25")
                            {
                                goals.Add($"{title}：给任意一位镇民送一份礼物");
                            }
                            else
                            {
                                goals.Add($"{title}：{d["objective"]}");
                            }
                            break;
                        default:
                            goals.Add($"{title}：{d["objective"]}");
                            break;
                    }
                }
                foreach (var od in orderList)
                {
                    if ((od["state"] as string) != "InProgress") continue;
                    var objs = od["objectives"] as List<Dictionary<string, object?>>;
                    var parts = new List<string>();
                    if (objs != null)
                    {
                        foreach (var ob in objs)
                        {
                            string desc = ob["description"] as string ?? "";
                            int cnt = ob["progress"] as int? ?? 0;
                            int max = ob["total"] as int? ?? 0;
                            parts.Add(max > 1 || cnt > 0 ? $"{desc}（{cnt}/{max}）" : desc);
                        }
                    }
                    goals.Add($"特别订单「{od["name"]}」（还剩 {od["daysLeft"]} 天）：{string.Join("；", parts)}");
                }
            }
        }
        catch (Exception ex) { ModEntry.LogOnce("quest-snap-goals", "生成任务下一步失败：" + ex.Message, LogLevel.Trace); }
        snap["nextGoals"] = goals;
        snap["todayDone"] = _questsDoneToday;

        try
        {
            var stats = new Dictionary<string, object?>
            {
                ["billboardDone"] = Game1.stats.Get("BillboardQuestsDone"),
                ["questsCompleted"] = Game1.stats.QuestsCompleted
            };
            snap["stats"] = stats;
        }
        catch { }
        return snap;
    }

    private static string QuestKindForSnapshot(Quest q)
    {
        return q switch
        {
            SocializeQuest => "socialize",
            CraftingQuest => "crafting",
            ItemDeliveryQuest => "delivery",
            SlayMonsterQuest => "monster",
            FishingQuest => "fishing",
            GoSomewhereQuest => "location",
            ResourceCollectionQuest => "collect",
            ItemHarvestQuest => "harvest",
            _ => "basic"
        };
    }
}
