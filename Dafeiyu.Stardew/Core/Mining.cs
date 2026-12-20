using System.Collections;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Monsters;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

/// <summary>
/// 星露谷「下矿」模块：行前买便当/升级武器 → 走进山区矿井（首次触发玛隆剧情拿锈剑）→
/// 从已解锁的最深电梯层或第 1 层开始，逐层打怪、挖高价值矿点、找梯子下楼 →
/// 时间晚/体力低/血少/背包满/到达武器适合的深度上限时坐电梯回矿洞入口 → 走回农场出货。
/// 全部走游戏自身的商店、战斗、镐子、梯子/电梯与地图传送逻辑。
/// </summary>
internal sealed partial class AutoFarmer
{
    private bool _didMineToday;
    private int _minedRocksToday;
    private int _minedMonstersToday;
    private int _minedFloorsToday;
    private bool _mineDebugDumped;

    private static readonly string[] MiningThoughts =
    {
        "挖矿挖矿，铜矿铁矿都到碗里来～",
        "小心史莱姆……鱼鱼会挥剑的！",
        "矿井深处好像有亮晶晶的东西！",
        "一镐一镐挖出小鱼干钱～",
        "梯子梯子快出来，去下一层看看～",
    };

    // =====================================================================
    // 行前准备：背包升级 / 矿工便当 / 武器
    // =====================================================================

    /// <summary>
    /// 有钱时在皮埃尔杂货店的「升级背包」对话里升级容量（12→24 格 2000 金，24→36 格 10000 金）。
    /// 与游戏 Backpack_Purchase 相同的扣款与扩容逻辑，只是跳过举着新背包的展示动画。
    /// </summary>
    private void MaybeUpgradeBackpack()
    {
        try
        {
            var p = Game1.player;
            if (p == null) return;
            if (p.maxItems.Value == 12 && p.Money >= 2400)
            {
                p.Money -= 2000;
                p.increaseBackpackSize(12);
                Log("shop", "💼 找皮埃尔升级了大背包（24 格，花 2000 金），下矿能装更多战利品啦！", true);
            }
            if (p.maxItems.Value == 24 && p.Money >= 12500)
            {
                p.Money -= 10000;
                p.increaseBackpackSize(12);
                Log("shop", "💼 又升级了豪华背包（36 格，花 10000 金），再也不怕背包满啦～", true);
            }
        }
        catch (Exception ex) { WarnOnce("backpack_upgrade", "升级背包失败：" + ex.Message); }
    }

    private static bool IsFoodForMining(Object o)
    {
        try
        {
            if (o == null || o.bigCraftable.Value) return false;
            if (o.Category == Object.SeedsCategory || o.Category == -19) return false;
            if (o.questItem.Value) return false;
            int ed = o.Edibility;
            return ed > 8 && ed != -300;
        }
        catch { return false; }
    }

    private static int CountMiningFood(Farmer p)
    {
        int n = 0;
        foreach (var it in p.Items)
            if (it is Object o && IsFoodForMining(o)) n += Math.Max(1, o.Stack);
        return n;
    }

    /// <summary>在星之果实餐吧买点吃的带下矿（优先沙拉，其次按 回复体力/价格 性价比最高的食物）。</summary>
    private IEnumerator EnsureMiningFood()
    {
        var p = Game1.player;
        int have = CountMiningFood(p);
        if (have >= 10) yield break;
        if (p.Money < 260) yield break;
        int want = 10 - have;
        SetMode("mining", "买补给", "下矿前先买点吃的，饿着肚子可挖不动～", "正在餐吧买矿工便当。");
        yield return WaitPlayerFree(240);
        if (!Utility.TryOpenShopMenu("Saloon", (string)null))
        {
            WarnOnce("saloon_open", "打不开星之果实餐吧的商店（可能被节日占用）。");
            yield break;
        }
        yield return WaitTicks(15);
        var menu = Game1.activeClickableMenu as ShopMenu;
        if (menu != null)
        {
            Object? pick = null;
            double bestScore = -1;
            int pickPrice = 0;
            foreach (var kv in menu.itemPriceAndStock)
            {
                if (kv.Key is not Object o || kv.Value == null) continue;
                if (o.Stack <= 0 || !IsFoodForMining(o)) continue;
                int price = kv.Value.Price;
                if (price <= 0 || kv.Value.Stock == 0) continue;
                double sc = o.Edibility * 1000.0 / price;
                string nm = (o.Name ?? "") + "|" + (o.DisplayName ?? "");
                if (o.ItemId == "196" || nm.IndexOf("Salad", StringComparison.OrdinalIgnoreCase) >= 0 || nm.Contains("沙拉")) sc += 100000;
                if (sc > bestScore) { bestScore = sc; pick = o; pickPrice = price; }
            }
            if (pick != null && pickPrice > 0)
            {
                var info = menu.itemPriceAndStock[pick];
                int stock = info.Stock == int.MaxValue ? 9999 : Math.Max(0, info.Stock);
                int budget = Math.Max(0, p.Money - 400);
                int count = Math.Min(want, Math.Min(stock, budget / pickPrice));
                if (count > 0)
                {
                    string foodName = pick.DisplayName;
                    bool ok = TryPurchaseFromShop(menu, pick, count);
                    if (ok)
                    {
                        int heal = pick.Edibility;
                        Log("mine", $"🥗 下矿前在餐吧买了 {count} 份「{foodName}」（{pickPrice} 金/份，共 {count * pickPrice} 金；每份回复 {heal} 体力）当补给～", true);
                    }
                    else WarnOnce("saloon_buy_fail", "下矿补给购买失败（商店逻辑没有按预期工作）。");
                }
            }
            else
            {
                WarnOnce("saloon_no_food", "餐吧里没找到能带的食物……");
            }
            yield return WaitTicks(30);
            if (Game1.activeClickableMenu != null) { Game1.exitActiveMenu(); yield return WaitTicks(15); }
        }
    }

    private static double WeaponScore(MeleeWeapon w)
    {
        try { return (w.minDamage.Value + w.maxDamage.Value) * 0.5; }
        catch { return 0; }
    }

    private static MeleeWeapon? FindBestMineWeapon(Farmer p)
    {
        MeleeWeapon? best = null;
        double bestScore = -1;
        foreach (var it in p.Items)
        {
            if (it is not MeleeWeapon w) continue;
            try
            {
                if (w.isScythe()) continue;
                double sc = WeaponScore(w);
                if (sc > bestScore) { bestScore = sc; best = w; }
            }
            catch { }
        }
        return best;
    }

    /// <summary>
    /// 解锁冒险家公会（首次进矿剧情后拿到任务 16 或已有 guildMember）后，去公会商店挑一把能买得起的最好用的剑。
    /// 走真实的商店库存与扣款逻辑（和买种子一样远程开店，不管公会门的营业时间）。
    /// </summary>
    private IEnumerator MaybeUpgradeWeapon()
    {
        var p = Game1.player;
        var cur = FindBestMineWeapon(p);
        double curScore = cur != null ? WeaponScore(cur) : 0;
        if (curScore >= 16) yield break; // 已经接近/超过水晶匕首、骨剑级别，先不花冤枉钱
        if (p.Money < 900) yield break;
        yield return WaitPlayerFree(240);
        // 直接按冒险家公会商店的库存与条件购买（店内武器是否上架由游戏 ShopBuilder 的 Condition 决定，如矿层进度）
        if (!Utility.TryOpenShopMenu("AdventureShop", "Marlon"))
        {
            if (!Utility.TryOpenShopMenu("AdventureShop", (string)null))
            {
                WarnOnce("weapon_shop_open", "打不开冒险家公会商店……今天先用着旧武器。");
                yield break;
            }
        }
        yield return WaitTicks(15);
        var menu = Game1.activeClickableMenu as ShopMenu;
        if (menu == null)
        {
            WarnOnce("weapon_shop_menu", "冒险家公会商店菜单没有打开……");
            yield break;
        }
        MeleeWeapon? pick = null;
        double best = curScore + 1.0;
        foreach (var kv in menu.itemPriceAndStock)
        {
            if (kv.Key is not MeleeWeapon w || kv.Value == null) continue;
            try
            {
                // MeleeWeapon.ReloadData 会把数据里的 Type 0（挥砍剑，如木剑/银剑/弯刀）转成游戏内 type=3；
                // 以前写成 !=0 把真正的剑全跳过了，一把都买不到。这里只买剑（type 3）且排除镰刀。
                if (w.isScythe() || w.type.Value != 3) continue;
            }
            catch { continue; }
            int price = kv.Value.Price;
            if (price <= 0 || kv.Value.Stock == 0) continue;
            if (p.Money - price < 900) continue; // 留点钱买吃的
            double sc = WeaponScore(w);
            if (sc > best) { best = sc; pick = w; }
        }
        if (pick != null)
        {
            string wname = pick.DisplayName;
            int price = menu.itemPriceAndStock[pick].Price;
            int lo = 0, hi = 0;
            try { lo = pick.minDamage.Value; hi = pick.maxDamage.Value; } catch { }
            int moneyBefore = p.Money;
            bool ok = TryPurchaseFromShop(menu, pick, 1);
            if (ok) Log("mine", $"🗡️ 在冒险家公会买了新武器「{wname}」（{price} 金，伤害 {lo}-{hi}）！", true);
            else WarnOnce("weapon_buy_fail", $"武器购买失败（商店逻辑没有按预期工作；金币 {moneyBefore}->{p.Money}，背包武器 {FindBestMineWeapon(p)?.DisplayName ?? "无"}）。");
        }
        else
        {
            WarnOnce("weapon_no_pick", $"冒险家公会商店里暂时没有更合适的剑（现在评分 {curScore:0.0}，金币 {p.Money}）。");
        }
        yield return WaitTicks(30);
        if (Game1.activeClickableMenu != null) { Game1.exitActiveMenu(); yield return WaitTicks(15); }
    }

    // =====================================================================
    // 下矿主流程
    // =====================================================================

    private IEnumerator WaitMiningEventsFree(int maxTicks = 2400)
    {
        int guard = 0;
        while (Context.IsWorldReady && guard++ < maxTicks)
        {
            bool busy = Game1.eventUp || Game1.dialogueUp || Game1.fadeToBlack ||
                        (Game1.activeClickableMenu != null && Game1.activeClickableMenu is not ShopMenu) ||
                        Game1.player == null || !Game1.player.CanMove || Game1.player.UsingTool;
            if (!busy) break;
            yield return null;
        }
        yield return WaitPlayerFree(240);
    }

    private IEnumerator WaitEnterMineFloor(int targetFloor, int maxTicks = 1500)
    {
        var p = Game1.player;
        int guard = 0, calm = 0, atFloorTicks = 0;
        while (Context.IsWorldReady && guard++ < maxTicks)
        {
            if (Game1.currentLocation is not MineShaft && Game1.currentLocation != null) break; // 已经不在矿井里（被传出/退出）
            bool atFloor = Game1.currentLocation is MineShaft s && s.mineLevel == targetFloor;
            if (atFloor) atFloorTicks++;
            bool ok = atFloor && !Game1.fadeToBlack && !Game1.eventUp && !Game1.dialogueUp && p != null && p.CanMove && !p.UsingTool && p.movementDirections.Count == 0;
            // 1.6 的矿井层是异步加载生成的：刚切层时地图/石头可能还没生成好（会误判「没梯子也没石头」），
            // 所以至少在新楼层待满 25 帧、且能看到石头/怪物/梯子等内容后，再连续稳定 10 帧才算就绪。
            bool hasContent = false;
            if (atFloor && ok)
            {
                try
                {
                    var ms = (MineShaft)Game1.currentLocation;
                    hasContent = atFloorTicks > 25 && (ms.stonesLeftOnThisLevel > 0 || ms.objects.Pairs.Any() ||
                                                      FindMineTile(ms, 173) != null || FindMineTile(ms, 115) != null || FindMineTile(ms, 112) != null);
                }
                catch { hasContent = true; }
            }
            if (ok && hasContent) { if (++calm >= 10) break; }
            else calm = 0;
            yield return null;
        }
        yield return WaitPlayerFree(240);
        yield return WaitTicks(18); // 等淡入淡出与刚进入时的短暂硬直彻底结束，避免走路被判卡住
    }

    /// <summary>等玩家在当前矿井层能正常行动（传送淡入淡出/事件/硬直都结束），避免把“正在传送”误判成走不过去。</summary>
    private IEnumerator WaitMineReady(int maxTicks = 360)
    {
        var p = Game1.player;
        int guard = 0;
        while (Context.IsWorldReady && guard++ < maxTicks)
        {
            bool busy = Game1.fadeToBlack || Game1.eventUp || Game1.dialogueUp || p == null ||
                        !p.CanMove || p.UsingTool || p.movementDirections.Count > 0 ||
                        (Game1.activeClickableMenu != null && Game1.activeClickableMenu is not ShopMenu);
            if (!busy) break;
            yield return null;
        }
        yield return WaitPlayerFree(180);
        yield return WaitTicks(2);
    }

    private static int MineDepthCap(MeleeWeapon? w)
    {
        // 都是 5 的倍数：到了上限那层正好可以先坐电梯走（收工/升级前不白跑）
        double sc = w != null ? WeaponScore(w) : 0;
        if (sc >= 14) return 100;
        if (sc >= 10) return 75;
        if (sc >= 7) return 55;
        if (sc >= 5) return 40;
        return 25;
    }

    private bool ShouldLeaveMine(MineShaft shaft)
    {
        var p = Game1.player;
        if (p == null) return true;
        if (Game1.timeOfDay >= 1600) return true;   // 16:00 收工：还要下到 5 的倍数层坐电梯 + 走回农场（约 1.5~2 游戏小时），别拖到半夜
        if (p.health <= 26) return true;
        if (p.Stamina <= 10) return true;
        if (p.freeSpotsInInventory() <= 0) return true;
        if (_minedRocksToday >= 110) return true;
        return false;
    }

    private string LeaveReason(MineShaft shaft)
    {
        var p = Game1.player;
        if (Game1.timeOfDay >= 1600) return "已经 16:00 啦，该回农场休息了";
        if (p.health <= 26) return "血量太低，先撤回农场";
        if (p.Stamina <= 10) return "体力用完啦，先回农场";
        if (p.freeSpotsInInventory() <= 0) return "背包满啦，先回农场出货";
        if (_minedRocksToday >= 110) return $"今天已经挖了 {_minedRocksToday} 块矿，见好就收～";
        return "收工";
    }

    private IEnumerator GoMiningUntilWrapUp()
    {
        _didMineToday = false;
        if (!_control.SdAutoMine) yield break;
        if (!Context.IsWorldReady) yield break;
        var p = Game1.player;
        if (p == null) yield break;
        if (p.health <= 20) yield break;
        if (Game1.timeOfDay >= 1530) yield break; // 太晚了，今天先不下矿（走回家还要 1.5 小时）

        // 0) 当前不在农场/矿井时先回农场（一般不会）
        if (Game1.currentLocation is not MineShaft && Game1.currentLocation?.NameOrUniqueName != "Mine" && Game1.currentLocation?.NameOrUniqueName != "Farm")
        {
            yield return GoToLocation("Farm");
            if (Game1.currentLocation?.NameOrUniqueName != "Farm") yield break;
            p = Game1.player;
        }

        // 1) 买矿工便当；已经有武器的话看看公会商店有没有更好的剑
        yield return EnsureMiningFood();
        if (FindBestMineWeapon(p) != null) yield return MaybeUpgradeWeapon();

        _didMineToday = true;
        // 2) 去山区矿井入口（首次进入会触发玛隆剧情送锈剑 + 接任务 16）
        SetMode("mining", "下矿", "去矿井挖矿咯！", "正从农场出发去山区的矿井。");
        yield return GoToLocation("Mine");
        if (Game1.currentLocation is not MineShaft && Game1.currentLocation?.NameOrUniqueName != "Mine")
        {
            WarnOnce("mine_travel_fail", "没能走到矿井入口……");
            yield break;
        }
        yield return WaitMiningEventsFree(2400);
        if (!Context.IsWorldReady) yield break;
        p = Game1.player;

        if (Game1.currentLocation is MineShaft alreadyShaft && alreadyShaft.mineLevel >= 1 && alreadyShaft.mineLevel <= 120)
        {
            // 已经在矿井层里（少见），直接继续
        }
        else
        {
            var weapon = FindBestMineWeapon(p);
            if (weapon == null)
            {
                WarnOnce("mine_no_weapon", "没有武器，鱼鱼不敢下矿打怪……");
                Log("mine", "还没有武器（进矿剧情没拿到锈剑？），今天先不下矿了。", true);
                yield return GoToLocation("Farm");
                yield break;
            }
            yield return MaybeUpgradeWeapon(); // 拿到锈剑/任务 16 后看看公会商店
            weapon = FindBestMineWeapon(p) ?? weapon;

            int lowest = 1;
            try { lowest = Math.Min(MineShaft.lowestLevelReached, 120); } catch { }
            int startFloor = lowest >= 5 ? (lowest / 5) * 5 : 1;
            if (startFloor < 1) startFloor = 1;
            if (startFloor > 120) startFloor = 120;
            int wlo = 0, whi = 0;
            try { wlo = weapon.minDamage.Value; whi = weapon.maxDamage.Value; } catch { }
            Log("mine", $"⛏️ 下矿啦：从第 {startFloor} 层开始（已解锁最深 {lowest} 层；武器「{weapon.DisplayName}」伤害 {wlo}-{whi}）。", true);
            SetMode("mining", "下矿", "坐电梯下矿咯！", $"正在进入矿井第 {startFloor} 层。");
            yield return WaitPlayerFree(240);
            if (Game1.activeClickableMenu != null) { Game1.exitActiveMenu(); yield return WaitTicks(10); }
            p.ridingMineElevator = startFloor >= 5;
            Game1.enterMine(startFloor);
            yield return WaitEnterMineFloor(startFloor);
        }

        if (Game1.currentLocation is not MineShaft shaft0 || shaft0.mineLevel < 1 || shaft0.mineLevel > 120)
        {
            WarnOnce("mine_enter_fail", "没能进入矿井深处……");
            yield return ReturnToFarmFromMines();
            yield break;
        }

        // 3) 逐层挖矿/打怪/下楼，直到该收工
        bool leaveWanted = false;
        int depthCap = MineDepthCap(FindBestMineWeapon(p));
        while (Context.IsWorldReady)
        {
            if (Game1.currentLocation is not MineShaft shaft || shaft.mineLevel < 1 || shaft.mineLevel > 120) break;
            // 应急：已经折腾到 23:00 还在矿里没坐成电梯的话，直接从矿洞入口传送出去赶回家，免得 2 点晕倒在外面掉钱
            if (Game1.timeOfDay >= 2300)
            {
                yield return EmergencyExitMine("已经 23:00 还在矿井里，鱼鱼先直接回矿洞入口赶回家睡觉，免得半夜晕倒！");
                break;
            }
            int floor = shaft.mineLevel;
            if (floor > Day.MineDeepest) Day.MineDeepest = floor;
            _minedFloorsToday++;
            _extraBlocked.Clear();
            if (!_mineDebugDumped) DumpMineDebug(shaft);

            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();
            if (!leaveWanted && ShouldLeaveMine(shaft))
            {
                leaveWanted = true;
                Log("mine", $"准备收工：{LeaveReason(shaft)}。");
            }
            if (!leaveWanted && floor >= depthCap)
            {
                leaveWanted = true;
                Log("mine", $"已经下到第 {floor} 层（当前武器适合的深度上限约 {depthCap} 层），准备收工回家～");
            }

            yield return MineFloorWork(shaft, floor, leaveWanted);
            if (!Context.IsWorldReady) break;
            if (Game1.currentLocation is not MineShaft shaftSame) break;
            if (shaftSame.mineLevel != floor) continue; // 层数意外变化就按新层接着来

            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();
            if (!leaveWanted && ShouldLeaveMine(shaftSame))
            {
                leaveWanted = true;
                Log("mine", $"准备收工：{LeaveReason(shaftSame)}。");
            }
            if (floor >= 120) leaveWanted = true;

            if (leaveWanted && (floor % 5 == 0 || floor >= 120))
            {
                yield return ExitMineViaElevator(shaftSame);
                break;
            }
            // 下到下一层（准备收工时就专心找梯子下到 5 的倍数层，别再恋战）
            yield return GoDownOneFloor(shaftSame, floor, leaveWanted);
            yield return WaitEnterMineFloor(floor + 1);
            if (Game1.currentLocation is not MineShaft) break;
        }

        // 4) 回到农场（DayRoutine 里随后会 ShipLoot 把矿石/宝石卖掉）
        yield return ReturnToFarmFromMines();
        if (_minedFloorsToday > 0 && (Day.MinedRocks > 0 || Day.MinedMonsters > 0 || Day.MineDeepest > 0))
            Log("mine", $"⛏️ 今天下矿小结：挖了 {Day.MinedRocks} 块矿、打跑 {Day.MinedMonsters} 只怪、下到第 {Day.MineDeepest} 层（共经过 {_minedFloorsToday} 层）。", true);
    }

    private IEnumerator ReturnToFarmFromMines()
    {
        if (!Context.IsWorldReady) yield break;
        if (Game1.currentLocation is MineShaft)
        {
            _walker.Stop(); VirtualInput.Clear();
            try { Game1.player.ridingMineElevator = false; } catch { }
            try { Game1.warpFarmer("Mine", 17, 4, true); } catch { }
            int g = 0;
            while (Context.IsWorldReady && Game1.currentLocation is MineShaft && g++ < 300) yield return null;
            yield return WaitTicks(15);
            yield return WaitPlayerFree(300);
            yield return WaitMiningEventsFree(120);
        }
        if (Context.IsWorldReady && Game1.currentLocation?.NameOrUniqueName != "Farm" && Game1.currentLocation is not FarmHouse)
        {
            SetMode("mining", "回农场", "回农场咯～", "正在从山区走回农场。");
            yield return GoToLocation("Farm");
        }
    }

    /// <summary>紧急撤离：用游戏自己的出口传送直接回矿洞入口（电梯层优先坐电梯），避免血少晕倒在矿里掉钱掉东西。</summary>
    private IEnumerator EmergencyExitMine(string why)
    {
        if (!Context.IsWorldReady || Game1.currentLocation is not MineShaft cur) yield break;
        WarnOnce("mine_emergency_exit_" + why.GetHashCode(), why);
        if (cur.mineLevel % 5 == 0) { yield return ExitMineViaElevator(cur); yield break; }
        _walker.Stop(); VirtualInput.Clear();
        try { Game1.player.ridingMineElevator = false; Game1.warpFarmer("Mine", 17, 4, true); } catch { }
        int g = 0;
        while (Context.IsWorldReady && Game1.currentLocation is MineShaft && g++ < 300) yield return null;
        yield return WaitTicks(15);
        yield return WaitPlayerFree(300);
        yield return WaitMiningEventsFree(120);
    }

    private IEnumerator ExitMineViaElevator(MineShaft shaft)
    {
        var p = Game1.player;
        SetMode("mining", "收工回城", "收工啦！坐电梯回矿洞入口～", "正在从电梯返回矿洞入口。");
        _walker.Stop(); VirtualInput.Clear();
        yield return WaitPlayerFree(120);
        if (Game1.activeClickableMenu != null) { try { Game1.exitActiveMenu(); } catch { } yield return WaitTicks(8); }
        try { p.ridingMineElevator = false; Game1.warpFarmer("Mine", 17, 4, true); } catch { }
        int g = 0;
        while (Context.IsWorldReady && Game1.currentLocation is MineShaft && g++ < 300) yield return null;
        yield return WaitTicks(15);
        yield return WaitPlayerFree(300);
        yield return WaitMiningEventsFree(120);
    }

    // =====================================================================
    // 每层：挖高价值矿点 + 打怪
    // =====================================================================

    private IEnumerator MineFloorWork(MineShaft shaft, int floor, bool leavingSoon)
    {
        if (leavingSoon) yield break;
        _floorBlocked.Clear();
        var p = Game1.player;
        int guard = 0, work = 0;
        const int maxRocksThisFloor = 14;
        var skipMonsters = new HashSet<Monster>();
        while (guard++ < 90 && Context.IsWorldReady && Game1.currentLocation == shaft && work < maxRocksThisFloor)
        {
            yield return WaitMineReady(240);
            if (!Context.IsWorldReady || Game1.currentLocation != shaft) break;
            if (ShouldLeaveMine(shaft)) break; // 到收工时间/血少/背包满等，立刻停手交给主循环下到 5 的倍数层坐电梯
            if (p.health <= 26 || p.Stamina <= 6) break;
            if (p.freeSpotsInInventory() <= 0) break;
            if (Game1.timeOfDay >= 2030) break;
            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();

            // 附近有怪先打（打不到/打不过的暂时跳过）
            var threat = NearestMonster(shaft, 7, skipMonsters);
            if (threat != null)
            {
                yield return FightMonster(threat, shaft);
                if (Context.IsWorldReady && Game1.currentLocation == shaft && shaft.characters.Contains(threat) && threat.Health > 0)
                    skipMonsters.Add(threat);
                continue;
            }

            // 只挑非普通石头的高价值矿点（铜/铁/金/宝石/晶球/煤等）
            if (!TryPickMineRock(shaft, out _, out var rockTile, highValueOnly: true)) break;
            yield return MineRock(shaft, rockTile, floor);
            work++;
        }
        _walker.Stop();
        VirtualInput.Clear();
    }

    private IEnumerator MineRock(MineShaft shaft, Point tile, int floor)
    {
        var p = Game1.player;
        var pick = GameUtil.FindPickaxe(p);
        if (pick == null) { WarnOnce("mine_no_pick", "背包里找不到十字镐……"); yield break; }
        var key = "m" + tile.X + "," + tile.Y;
        if (!_floorBlocked.Add(key)) yield break;

        string rockName = "矿石";
        try
        {
            if (shaft.objects.TryGetValue(new Vector2(tile.X, tile.Y), out var ro) && ro != null)
                rockName = ro.DisplayName ?? ro.Name ?? rockName;
        }
        catch { }
        SetMode("mining", "挖矿", MiningThoughts[(_tickCounter / 29) % MiningThoughts.Length],
            $"正在矿井第 {floor} 层挖「{rockName}」（今日已挖 {Day.MinedRocks} 块，生命 {p.health}）。");
        TaskKind = "mining"; TaskLabel = "挖矿"; TaskDone = Day.MinedRocks; TaskTotal = Day.MinedRocks + 1;

        int hits = 0;
        bool removed = false;
        while (hits++ < 14 && Context.IsWorldReady && Game1.currentLocation == shaft)
        {
            if (!shaft.objects.TryGetValue(new Vector2(tile.X, tile.Y), out var cur) || cur == null) { removed = true; break; }
            if (p.health <= 26 || p.Stamina <= 4) break;
            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();
            yield return WaitMineReady(240);
            if (Game1.currentLocation != shaft) yield break;
            yield return WalkNear(tile);
            if (!_lastWalkOk) break;
            if (p.health <= 26) break;
            // 贴脸有怪先打
            var near = NearestMonster(shaft, 2, null);
            if (near != null)
            {
                yield return FightMonster(near, shaft);
                if (Game1.currentLocation != shaft) yield break;
            }
            yield return SwingToolAt(tile, pick);
            yield return WaitTicks(3);
            if (!shaft.objects.ContainsKey(new Vector2(tile.X, tile.Y))) { removed = true; break; }
        }
        if (removed)
        {
            Day.MinedRocks++;
            _minedRocksToday++;
            _mod.Monitor.Log($"[mine] 挖开 {rockName} @ floor {floor} ({tile.X},{tile.Y}) 今日第 {Day.MinedRocks} 块", LogLevel.Trace);
            // 等掉落物飞进口袋
            yield return WaitTicks(20);
        }
        else
        {
            _mod.Monitor.Log($"[mine] 没挖掉 {rockName} @ floor {floor} ({tile.X},{tile.Y}) hits={hits} walkOk={_lastWalkOk}", LogLevel.Trace);
        }
    }

    /// <summary>寻找/走下本层的梯子；没有梯子就砸石头（优先高价值矿点）直到梯子出现。</summary>
    private IEnumerator GoDownOneFloor(MineShaft shaft, int floor, bool leavingSoon = false)
    {
        var p = Game1.player;
        _floorBlocked.Clear();
        var skipMonsters = new HashSet<Monster>();
        int guard = 0;
        int ladderFails = 0;
        while (guard++ < 60 && Context.IsWorldReady && Game1.currentLocation == shaft)
        {
            yield return WaitMineReady(300);
            if (Context.IsWorldReady && Game1.currentLocation != shaft) yield break;

            // 先回血：血 ≤55 就吃矿工便当；吃了还 ≤26 就直接撤回矿洞入口，别硬撑着被怪打晕（晕倒会被扣钱）
            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();
            if (p.health <= 26 || p.Stamina <= 6)
            {
                yield return EmergencyExitMine($"在第 {floor} 层血量/体力太低（生命 {p.health}，体力 {(int)p.Stamina}），鱼鱼先直接回矿洞入口！");
                yield break;
            }
            // 收工赶路时也不完全无视怪物：3 格内的怪先清掉，免得一边赶路一边被围殴
            var threat = NearestMonster(shaft, leavingSoon ? 3.5 : 5.0, skipMonsters);
            if (threat != null)
            {
                yield return FightMonster(threat, shaft);
                if (Context.IsWorldReady && Game1.currentLocation == shaft && shaft.characters.Contains(threat) && threat.Health > 0)
                    skipMonsters.Add(threat);
                continue;
            }

            var ladder = FindMineTile(shaft, 173);
            if (ladder != null && ladderFails < 4)
            {
                SetMode("mining", "下一层", "找到下楼的梯子啦！去下一层看看～", $"正在矿井第 {floor} 层走向梯子。");
                yield return WalkNear(ladder.Value);
                if (Context.IsWorldReady && Game1.currentLocation != shaft) yield break; // 已经踩上传送/换层
                if (_lastWalkOk && Context.IsWorldReady && Game1.currentLocation == shaft)
                {
                    int dir = TilePath.DirTo(p.TilePoint, ladder.Value);
                    if (dir >= 0) { p.FacingDirection = dir; yield return null; }
                    // 只按一次交互键：梯子格 173 的 checkAction 会调用 Game1.enterMine(当前层+1)。
                    // 注意别再连按：淡入淡出期间重复调用会把换层传送触发好几次，导致玩家硬直/多刷一层。
                    try { Game1.tryToCheckAt(new Vector2(ladder.Value.X, ladder.Value.Y), p); } catch { }
                    int w = 0;
                    while (w++ < 180 && Context.IsWorldReady && Game1.currentLocation == shaft && !Game1.fadeToBlack) yield return null;
                    if (!Context.IsWorldReady) yield break;
                    if (Game1.currentLocation != shaft || Game1.fadeToBlack) yield break; // 换层已开始，交给 WaitEnterMineFloor 等新楼层
                    // 没反应（极少数情况）：直接调用与梯子格完全相同的逻辑（只调一次）
                    _mod.Monitor.Log($"[mine] tryToCheckAt 梯子没触发换层，直接 enterMine floor={floor + 1}", LogLevel.Trace);
                    p.ridingMineElevator = false;
                    Game1.enterMine(shaft.mineLevel + 1);
                    yield break;
                }
                else
                {
                    ladderFails++;
                    _mod.Monitor.Log($"[mine] 走向梯子失败 floor={floor} ladder=({ladder.Value.X},{ladder.Value.Y}) walkOk={_lastWalkOk} fails={ladderFails}", LogLevel.Trace);
                    // 走不到梯子：继续往下，砸开靠近的石头清路再试
                }
            }

            if (p.health <= 26 || p.Stamina <= 6) break;
            if (p.health <= 55 || p.Stamina <= 35) yield return EatMiningFood();
            if (p.health <= 26 || p.Stamina <= 6) break;

            // 还没有梯子（或梯子暂时走不到）：砸石头找（高价值矿点优先，其次普通石头）
            if (!TryPickMineRock(shaft, out _, out var rockTile, highValueOnly: true) &&
                !TryPickMineRock(shaft, out _, out rockTile, highValueOnly: false))
            {
                if (ladder == null)
                {
                    _mod.Monitor.Log($"[mine] floor {floor} 没梯子也没石头了", LogLevel.Trace);
                    break;
                }
                ladderFails = 4; // 有梯子但被彻底挡死：不再死循环，走兜底
                continue;
            }
            yield return MineRock(shaft, rockTile, floor);
        }

        // 兜底：还困在这一层（找不到梯子/石头被挡）→ 用游戏自己的出口传送回矿洞入口
        if (Context.IsWorldReady && Game1.currentLocation == shaft)
        {
            WarnOnce("mine_find_ladder_fail", "在第 " + floor + " 层找不到下楼的梯子，鱼鱼先回矿洞入口了……");
            if (shaft.mineLevel % 5 == 0) yield return ExitMineViaElevator(shaft);
            else
            {
                try { Game1.player.ridingMineElevator = false; Game1.warpFarmer("Mine", 17, 4, true); } catch { }
                int w = 0;
                while (Context.IsWorldReady && Game1.currentLocation is MineShaft && w++ < 300) yield return null;
                yield return WaitTicks(15);
                yield return WaitPlayerFree(300);
            }
        }
    }

    // =====================================================================
    // 战斗
    // =====================================================================

    private static string MonsterName(Monster m)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(m.displayName)) return m.displayName;
        }
        catch { }
        try { return m.Name ?? "怪物"; } catch { return "怪物"; }
    }

    private static Monster? NearestMonster(GameLocation loc, double maxManhattan, HashSet<Monster>? skip)
    {
        Monster? best = null;
        double bestD = maxManhattan + 0.01;
        try
        {
            var pt = Game1.player.TilePoint;
            foreach (var c in loc.characters)
            {
                if (c is not Monster m || m.Health <= 0) continue;
                if (skip != null && skip.Contains(m)) continue;
                double d = Math.Abs(m.TilePoint.X - pt.X) + Math.Abs(m.TilePoint.Y - pt.Y);
                if (d < bestD) { bestD = d; best = m; }
            }
        }
        catch { }
        return best;
    }

    private static int FacingToward(Farmer p, Monster m)
    {
        int tdx = m.TilePoint.X - p.TilePoint.X, tdy = m.TilePoint.Y - p.TilePoint.Y;
        if (tdx == 0 && tdy == 0)
        {
            float dx = (m.Position.X + 32f) - (p.Position.X + 32f);
            float dy = (m.Position.Y + 32f) - (p.Position.Y + 32f);
            if (Math.Abs(dx) <= 8f && Math.Abs(dy) <= 8f) return p.FacingDirection;
            return Math.Abs(dx) >= Math.Abs(dy) ? (dx >= 0 ? 1 : 3) : (dy >= 0 ? 2 : 0);
        }
        if (Math.Abs(tdx) >= Math.Abs(tdy)) return tdx > 0 ? 1 : 3;
        return tdy > 0 ? 2 : 0;
    }

    /// <summary>
    /// 近战打怪：追到怪物所在格（原版近战只对四方向相邻/同格的怪物生效），贴近后挥剑直到怪物死亡，
    /// 血少会先吃便当回血；打不到/打不过会及时停手避免送人头。
    /// </summary>
    private IEnumerator FightMonster(Monster m, MineShaft shaft)
    {
        var p = Game1.player;
        int guard = 0;
        int lastHealth = m.Health;
        int noDamageSwings = 0;
        bool announced = false;
        while (guard++ < 1200 && Context.IsWorldReady && Game1.currentLocation == shaft)
        {
            if (!shaft.characters.Contains(m) || m.Health <= 0) break;
            if (p.health <= 25) break;
            if (p.health <= 52) { yield return EatMiningFood(); if (p.health <= 25) break; }
            var weapon = FindBestMineWeapon(p);
            if (weapon == null) break;
            if (!announced)
            {
                announced = true;
                SetMode("mining", "打怪", "有怪物！看鱼鱼把你打跑～", $"正在矿井第 {shaft.mineLevel} 层对付{MonsterName(m)}。");
            }

            int manh = Math.Abs(p.TilePoint.X - m.TilePoint.X) + Math.Abs(p.TilePoint.Y - m.TilePoint.Y);
            if (manh <= 1)
            {
                VirtualInput.Clear();
                yield return WaitPlayerFree(120);
                if (!shaft.characters.Contains(m) || m.Health <= 0 || p.health <= 25) break;
                if (!GameUtil.SelectItem(p, weapon)) break;
                int dir = FacingToward(p, m);
                p.FacingDirection = dir;
                p.Halt();
                yield return null;
                ToolUse.Begin(p, dir);
                int g2 = 0;
                while (g2++ < 100 && Context.IsWorldReady && Game1.currentLocation == shaft && (p.UsingTool || !p.CanMove)) yield return null;
                if (p.UsingTool || !p.CanMove) { try { p.completelyStopAnimatingOrDoingAction(); p.forceCanMove(); } catch { } }
                if (m.Health <= 0 || !shaft.characters.Contains(m)) break;
                if (m.Health < lastHealth || m.isInvincible()) noDamageSwings = 0; else noDamageSwings++;
                if (m.Health < lastHealth) lastHealth = m.Health;
                yield return WaitTicks(2);
                if (noDamageSwings >= 10)
                {
                    _mod.Monitor.Log($"[mine] 打不到 {MonsterName(m)}（连续 {noDamageSwings} 刀没掉血），先放过它", LogLevel.Trace);
                    break;
                }
                continue;
            }

            // 追击：走向怪物所在格；怪物所在格不可走时走向它旁边最近的可站格
            Point goal = m.TilePoint;
            if (!TilePath.IsWalkable(shaft, goal))
            {
                Point? alt = null;
                float bestD = float.MaxValue;
                foreach (var nb in TilePath.Neighbors4(goal))
                {
                    if (!TilePath.IsWalkable(shaft, nb)) continue;
                    float d = Math.Abs(nb.X - p.TilePoint.X) + Math.Abs(nb.Y - p.TilePoint.Y);
                    if (d < bestD) { bestD = d; alt = nb; }
                }
                if (alt == null) break;
                goal = alt.Value;
            }
            var path = TilePath.FindPath(shaft, p.TilePoint, goal, _extraBlocked);
            if (path == null || path.Count == 0) break;
            _walker.Begin(path, p, run: true);
            int g3 = 0;
            while (g3++ < 14 && Context.IsWorldReady && Game1.currentLocation == shaft)
            {
                if (!shaft.characters.Contains(m) || m.Health <= 0) break;
                if (Math.Abs(p.TilePoint.X - m.TilePoint.X) + Math.Abs(p.TilePoint.Y - m.TilePoint.Y) <= 1) break;
                if (p.health <= 25) break;
                if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp)
                {
                    VirtualInput.Clear();
                    yield return null;
                    continue;
                }
                var res = _walker.Step(p, (from, g) => TilePath.FindPath(shaft, from, g, _extraBlocked));
                yield return null;
                if (res != Walker.Result.Walking) break;
            }
            VirtualInput.Clear();
            yield return null;
        }
        _walker.Stop();
        VirtualInput.Clear();

        if (m.Health <= 0 || !shaft.characters.Contains(m))
        {
            _minedMonstersToday++;
            Day.MinedMonsters++;
            Log("mine", $"🗡️ 打跑了一只{MonsterName(m)}（今日第 {Day.MinedMonsters} 只）！");
            yield return WaitTicks(14);
        }
    }

    // =====================================================================
    // 吃东西回血/回体力
    // =====================================================================

    private IEnumerator EatMiningFood()
    {
        var p = Game1.player;
        if (p == null) yield break;
        Object? food = null;
        int best = 0;
        foreach (var it in p.Items)
        {
            if (it is Object o && IsFoodForMining(o) && o.Edibility > best) { best = o.Edibility; food = o; }
        }
        if (food == null) yield break;
        if (!GameUtil.SelectItem(p, food)) yield break;
        string fname = food.DisplayName;
        SetMode("eating", "吃东西", "啃口矿工便当回回血～", $"吃掉了「{fname}」，恢复生命和体力。");
        p.isEating = false;
        try { p.eatObject(food, overrideFullness: true); } catch { yield break; }
        int guard = 0;
        while ((p.isEating || !p.CanMove) && guard++ < 240) yield return null;
        yield return WaitTicks(6);
        yield return WaitPlayerFree(180);
        yield return WaitTicks(2);
    }

    // =====================================================================
    // 矿井地图/石头小工具
    // =====================================================================

    private static Point? FindMineTile(GameLocation loc, int tileIndex)
    {
        try
        {
            var map = loc.Map;
            if (map == null) return null;
            int w = map.Layers[0].LayerWidth, h = map.Layers[0].LayerHeight;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (loc.getTileIndexAt(x, y, "Buildings", "mine") == tileIndex) return new Point(x, y);
        }
        catch { }
        return null;
    }

    private static bool IsMineRock(Object o)
    {
        try { return o.IsBreakableStone(); } catch { return false; }
    }

    /// <summary>高价值矿点 = 非普通石头（普通石头 id 31~57 / 668 / 670 / 760 / 762 等；其他可挖矿石都算矿点，如 Copper Stone / 铁矿 / 金矿 / 宝石）。</summary>
    private static int MineRockPriority(Object o)
    {
        try
        {
            string id = o.ItemId ?? "";
            if (int.TryParse(id, out int n) && ((n >= 31 && n <= 57) || n == 668 || n == 670 || n == 760 || n == 762)) return 1;
            return 3;
        }
        catch { return 1; }
    }

    private bool TryPickMineRock(MineShaft shaft, out Object? rock, out Point tile, bool highValueOnly)
    {
        rock = null;
        tile = default;
        float best = float.MaxValue;
        var pt = Game1.player.TilePoint;
        try
        {
            foreach (var kv in shaft.objects.Pairs)
            {
                var o = kv.Value;
                if (o == null || !IsMineRock(o)) continue;
                var tp = new Point((int)kv.Key.X, (int)kv.Key.Y);
                if (_floorBlocked.Contains("m" + tp.X + "," + tp.Y)) continue;
                if (highValueOnly && MineRockPriority(o) < 3) continue;
                float d = Math.Abs(tp.X - pt.X) + Math.Abs(tp.Y - pt.Y);
                if (d < best) { best = d; rock = o; tile = tp; }
            }
        }
        catch { }
        return rock != null;
    }

    /// <summary>第一次进矿层时把本层对象/建筑格/怪物写进 SMAPI 日志，方便排查矿点 id 或梯子位置。</summary>
    private void DumpMineDebug(MineShaft shaft)
    {
        _mineDebugDumped = true;
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"[mine] dump floor={shaft.mineLevel} tiles: ladder173={FindMineTile(shaft, 173)?.ToString() ?? "-"} shaft174={FindMineTile(shaft, 174)?.ToString() ?? "-"} elevator112={FindMineTile(shaft, 112)?.ToString() ?? "-"} up115={FindMineTile(shaft, 115)?.ToString() ?? "-"} tileBeneathLadder={shaft.tileBeneathLadder} tileBeneathElevator={shaft.tileBeneathElevator} stonesLeft={shaft.stonesLeftOnThisLevel}");
            sb.Append(" objects:");
            int n = 0;
            foreach (var kv in shaft.objects.Pairs)
            {
                var o = kv.Value;
                if (o == null || n >= 26) continue;
                sb.Append($" [{kv.Key.X},{kv.Key.Y}:{o.ItemId}/{o.Name}/{(o.DisplayName ?? "")}/cat{o.Category}/m{o.MinutesUntilReady}/brk{IsMineRock(o)}/pri{MineRockPriority(o)}]");
                n++;
            }
            sb.Append(" monsters:");
            foreach (var c in shaft.characters)
                if (c is Monster mm) sb.Append($" [{MonsterName(mm)} hp{mm.Health} @ {mm.TilePoint.X},{mm.TilePoint.Y}]");
            _mod.Monitor.Log(sb.ToString(), LogLevel.Info);
        }
        catch { }
    }
}
