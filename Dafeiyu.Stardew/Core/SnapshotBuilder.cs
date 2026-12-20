using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

/// <summary>把星露谷的实时农场实况整理成面板要的 state_stardew.json。</summary>
internal static class SnapshotBuilder
{
    public const string ModVersion = "0.1.0";

    public static Dictionary<string, object?> Build(
        PetEngine pet,
        AutoFarmer farmer,
        EventLog log,
        ControlState control,
        bool effectiveEnabled,
        bool hotkeyPaused,
        bool controlConnected)
    {
        var p = pet.Profile;
        var root = new Dictionary<string, object?>
        {
            ["game"] = "stardew",
            ["timestamp"] = DateTime.Now.ToString("O"),
            ["modVersion"] = ModVersion,
            ["enabled"] = effectiveEnabled,
            ["paused"] = !effectiveEnabled,
            ["hotkeyPaused"] = hotkeyPaused,
            ["speed"] = string.IsNullOrEmpty(control.Speed) ? "normal" : control.Speed,
            ["controlConnected"] = controlConnected,
            ["inWorld"] = Context.IsWorldReady,
            ["inCombat"] = false,
            ["mode"] = farmer.Mode,
            ["modeLabel"] = farmer.ModeLabel,
            ["thought"] = farmer.Thought,
            ["statusLine"] = farmer.StatusLine,
            ["roomLabel"] = Context.IsWorldReady ? GameUtil.LocationLabel(Game1.currentLocation?.NameOrUniqueName ?? "") : "标题界面",
            ["task"] = new Dictionary<string, object?>
            {
                ["kind"] = farmer.TaskKind,
                ["label"] = farmer.TaskLabel,
                ["done"] = farmer.TaskDone,
                ["total"] = farmer.TaskTotal
            },
            ["pet"] = BuildPet(p, farmer, effectiveEnabled),
            ["lastEvents"] = log.Recent(30),
            ["diary"] = log.Recent(40).Where(e => e.Major).Select(e => new Dictionary<string, object?>
            {
                ["time"] = e.Time,
                ["kind"] = e.Kind,
                ["text"] = e.Text
            }).ToList(),
            ["daySummary"] = farmer.DaySummary(),
            ["lastDaySummary"] = farmer.LastDaySummary,
            ["stats"] = BuildStats(p, farmer)
        };

        if (Context.IsWorldReady)
        {
            try
            {
                root["player"] = BuildPlayer();
                root["calendar"] = BuildCalendar();
                root["farm"] = BuildFarm();
                root["inventory"] = BuildInventory();
                root["tools"] = BuildTools();
                root["story"] = farmer.BuildStorySnapshot();
                root["quests"] = farmer.BuildQuestsSnapshot();
            }
            catch (Exception ex)
            {
                root["snapshotError"] = ex.Message;
            }
        }
        return root;
    }

    private static Dictionary<string, object?> BuildPet(PetProfile p, AutoFarmer farmer, bool enabled)
    {
        string status;
        if (!enabled || farmer.Mode == "paused") status = "在打盹";
        else if (p.Fullness < 22) status = "饿得咕咕叫";
        else if (farmer.Mode is "watering" or "tilling" or "clearing" or "chopping") status = "在田里卖力干活";
        else if (farmer.Mode == "sleeping") status = "钻进被窝睡觉";
        else if (p.Mood >= 80) status = "开心地吐泡泡";
        else status = "在农场里忙来忙去";

        return new Dictionary<string, object?>
        {
            ["name"] = p.Name,
            ["level"] = p.Level,
            ["stage"] = PetEngine.StageName(p.Level),
            ["xp"] = Math.Round(p.Xp, 1),
            ["xpToNext"] = PetEngine.XpToNext(p.Level),
            ["totalXp"] = p.TotalXp,
            ["weightKg"] = PetEngine.WeightKg(p),
            ["fatness"] = Math.Round(PetEngine.Fatness(p), 1),
            ["fullness"] = Math.Round(p.Fullness, 1),
            ["mood"] = Math.Round(p.Mood, 1),
            ["status"] = status,
            ["hungry"] = p.Fullness < 25,
            ["feedCooldown"] = p.FeedCooldownRemaining,
            ["wins"] = 0,
            ["losses"] = 0,
            ["runs"] = p.DaysPlayed,
            ["feeds"] = p.Feeds,
            ["pets"] = p.Pets,
            ["bestFloor"] = p.DaysPlayed,
            ["bestAct"] = 0,
            ["currentStreak"] = 0,
            ["bestStreak"] = 0,
            ["totalCardsPlayed"] = p.TotalHarvested,
            ["totalDamageDealt"] = p.TotalEarned,
            ["totalKills"] = p.TotalCleared,
            ["totalPlaySeconds"] = Math.Round(p.TotalPlaySeconds),
            ["createdAt"] = p.CreatedAt,
            // 星露谷专属
            ["daysPlayed"] = p.DaysPlayed,
            ["totalHarvested"] = p.TotalHarvested,
            ["totalWatered"] = p.TotalWatered,
            ["totalPlanted"] = p.TotalPlanted,
            ["totalShipped"] = p.TotalShipped,
            ["totalEarned"] = p.TotalEarned,
            ["totalWood"] = p.TotalWood,
            ["totalStone"] = p.TotalStone,
            ["totalForaged"] = p.TotalForaged,
            ["totalCleared"] = p.TotalCleared,
            ["animalsPetted"] = p.AnimalsPetted,
            ["bestDayEarned"] = p.BestDayEarned,
            ["treesChopped"] = p.TreesChopped
        };
    }

    private static Dictionary<string, object?> BuildStats(PetProfile p, AutoFarmer farmer) => new()
    {
        ["daysPlayed"] = p.DaysPlayed,
        ["totalHarvested"] = p.TotalHarvested,
        ["totalShipped"] = p.TotalShipped,
        ["totalEarned"] = p.TotalEarned,
        ["totalWood"] = p.TotalWood,
        ["totalStone"] = p.TotalStone,
        ["totalForaged"] = p.TotalForaged,
        ["totalCleared"] = p.TotalCleared,
        ["animalsPetted"] = p.AnimalsPetted,
        ["bestDayEarned"] = p.BestDayEarned,
        ["todayHarvested"] = farmer.Day.Harvested,
        ["todayMinedRocks"] = farmer.Day.MinedRocks,
        ["todayMinedMonsters"] = farmer.Day.MinedMonsters,
        ["mineDeepest"] = farmer.Day.MineDeepest,
        ["todayShippedValue"] = farmer.Day.ShippedValue
    };

    private static Dictionary<string, object?> BuildPlayer()
    {
        var p = Game1.player;
        var loc = Game1.currentLocation;
        return new Dictionary<string, object?>
        {
            ["name"] = p.Name,
            ["farmName"] = p.farmName.Value,
            ["money"] = p.Money,
            ["energy"] = Math.Round(Math.Max(0, p.Stamina), 0),
            ["maxEnergy"] = p.MaxStamina,
            ["health"] = p.health,
            ["maxHealth"] = p.maxHealth,
            ["location"] = loc?.NameOrUniqueName ?? "",
            ["locationLabel"] = GameUtil.LocationLabel(loc?.NameOrUniqueName ?? ""),
            ["x"] = p.TilePoint.X,
            ["y"] = p.TilePoint.Y,
            ["farmingLevel"] = p.FarmingLevel,
            ["farmingXp"] = p.experiencePoints.Count > 0 ? p.experiencePoints[0] : 0,
            ["foragingLevel"] = p.ForagingLevel,
            ["fishingLevel"] = p.FishingLevel,
            ["miningLevel"] = p.MiningLevel,
            ["combatLevel"] = p.CombatLevel
        };
    }

    private static Dictionary<string, object?> BuildCalendar()
    {
        var date = Game1.Date;
        string weatherKey = GameUtil.WeatherKey();
        return new Dictionary<string, object?>
        {
            ["year"] = date.Year,
            ["season"] = GameUtil.SeasonEnglish(date.Season),
            ["seasonLabel"] = GameUtil.SeasonLabel(date.Season),
            ["day"] = date.DayOfMonth,
            ["dayOfWeek"] = date.DayOfWeek.ToString(),
            ["dayOfWeekLabel"] = GameUtil.DayOfWeekLabel(),
            ["time"] = GameUtil.TimeLabel(Game1.timeOfDay),
            ["timeMinutes"] = GameUtil.TimeMinutes(Game1.timeOfDay),
            ["weather"] = weatherKey,
            ["weatherLabel"] = GameUtil.WeatherLabel(),
            ["weatherEmoji"] = GameUtil.WeatherEmoji(weatherKey),
            ["daysPlayed"] = (int)Game1.stats.DaysPlayed
        };
    }

    private static Dictionary<string, object?> BuildFarm()
    {
        var farm = Game1.getFarm();
        int tilled = 0, planted = 0, watered = 0, ready = 0, needWater = 0, emptyTilled = 0, dead = 0;
        var cropGroups = new Dictionary<string, (string name, int count, int ready, int needWater, int stage, int maxStage)>();
        var plots = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var (tile, soil) in GameUtil.AllSoil(farm))
            {
                tilled++;
                var crop = soil.crop;
                if (crop == null) { emptyTilled++; continue; }
                planted++;
                bool isWatered = soil.isWatered();
                if (isWatered) watered++;
                if (crop.dead.Value)
                {
                    dead++;
                    continue;
                }
                bool isReady = false;
                try { isReady = soil.readyForHarvest(); } catch { }
                bool needs = false;
                try { needs = soil.needsWatering() && !isWatered; } catch { }
                if (isReady) ready++;
                if (needs) needWater++;
                string name = GameUtil.CropName(crop);
                var (stage, maxStage) = GameUtil.CropStage(crop);
                if (!cropGroups.TryGetValue(name, out var g))
                    g = (name, 0, 0, 0, stage, maxStage);
                g.count++;
                if (isReady) g.ready++;
                if (needs) g.needWater++;
                g.stage = Math.Min(g.stage, stage);
                g.maxStage = Math.Max(g.maxStage, maxStage);
                cropGroups[name] = g;
                if (plots.Count < 160)
                {
                    plots.Add(new Dictionary<string, object?>
                    {
                        ["x"] = (int)tile.X,
                        ["y"] = (int)tile.Y,
                        ["crop"] = name,
                        ["stage"] = stage,
                        ["maxStage"] = maxStage,
                        ["ready"] = isReady,
                        ["watered"] = isWatered,
                        ["needWater"] = needs
                    });
                }
            }
        }
        catch { }

        int weeds = 0, stones = 0, twigs = 0, grass = 0;
        try
        {
            foreach (var o in farm.objects.Values)
            {
                if (o == null) continue;
                if (o.IsWeeds()) weeds++;
                else if (o.IsBreakableStone()) stones++;
                else if (o.IsTwig()) twigs++;
            }
        }
        catch { }
        try
        {
            // 地形的野草（Grass terrain feature，1~4 簇；秋季会变成大片金黄色草丛，用镰刀割）
            foreach (var tf in farm.terrainFeatures.Values)
            {
                if (tf is Grass) grass++;
            }
        }
        catch { }

        int trees = 0, matureTrees = 0;
        try
        {
            foreach (var tf in farm.terrainFeatures.Values)
            {
                if (tf is Tree t && !t.stump.Value)
                {
                    trees++;
                    if (t.growthStage.Value >= 3) matureTrees++;
                }
            }
        }
        catch { }

        var animals = new List<Dictionary<string, object?>>();
        try
        {
            void AddAnimals(GameLocation? loc, string where)
            {
                if (loc == null) return;
                foreach (var a in loc.animals.Values)
                {
                    if (a == null) continue;
                    string produce = "";
                    try
                    {
                        if (!string.IsNullOrEmpty(a.currentProduce.Value))
                        {
                            var it = ItemRegistry.Create(a.currentProduce.Value);
                            if (it != null) produce = it.DisplayName;
                        }
                    }
                    catch { }
                    animals.Add(new Dictionary<string, object?>
                    {
                        ["name"] = a.displayName,
                        ["type"] = a.displayType,
                        ["where"] = where,
                        ["hearts"] = (int)Math.Floor(a.friendshipTowardFarmer.Value / 250.0),
                        ["friendship"] = a.friendshipTowardFarmer.Value,
                        ["petted"] = a.wasPet.Value || a.wasAutoPet.Value,
                        ["produce"] = produce
                    });
                }
            }
            AddAnimals(farm, "农场");
            foreach (var b in farm.buildings)
            {
                if (b.indoors.Value is AnimalHouse ah)
                {
                    string label = b.buildingType.Value switch
                    {
                        "Coop" => "鸡舍",
                        "BigCoop" => "大鸡舍",
                        "DeluxeCoop" => "高级鸡舍",
                        "Barn" => "畜棚",
                        "BigBarn" => "大畜棚",
                        "DeluxeBarn" => "高级畜棚",
                        _ => b.buildingType.Value
                    };
                    AddAnimals(ah, label);
                }
            }
        }
        catch { }

        int hay = 0;
        try { hay = farm.piecesOfHay.Value; } catch { }

        bool hasBin = false;
        int binCount = 0;
        try
        {
            var bin = farm.buildings.FirstOrDefault(b => b.buildingType.Value == "Shipping Bin");
            hasBin = bin != null;
            if (hasBin)
            {
                var inv = farm.getShippingBin(Game1.player);
                binCount = inv.Count(i => i != null);
            }
        }
        catch { }

        return new Dictionary<string, object?>
        {
            ["tilled"] = tilled,
            ["planted"] = planted,
            ["watered"] = watered,
            ["ready"] = ready,
            ["needWater"] = needWater,
            ["emptyTilled"] = emptyTilled,
            ["dead"] = dead,
            ["maxTiles"] = 0,
            ["crops"] = cropGroups.Values.Select(g => new Dictionary<string, object?>
            {
                ["name"] = g.name,
                ["count"] = g.count,
                ["ready"] = g.ready,
                ["needWater"] = g.needWater,
                ["stage"] = g.stage,
                ["maxStage"] = g.maxStage
            }).OrderByDescending(g => (int)g["count"]!).ToList(),
            ["plots"] = plots,
            ["debris"] = new Dictionary<string, object?> { ["weeds"] = weeds, ["stones"] = stones, ["twigs"] = twigs, ["grass"] = grass },
            ["trees"] = trees,
            ["matureTrees"] = matureTrees,
            ["animals"] = animals,
            ["hay"] = hay,
            ["hasShippingBin"] = hasBin,
            ["shippingBinItems"] = binCount
        };
    }

    private static List<Dictionary<string, object?>> BuildInventory()
    {
        var list = new List<Dictionary<string, object?>>();
        var p = Game1.player;
        var seen = new Dictionary<string, Dictionary<string, object?>>();
        foreach (var it in p.Items)
        {
            if (it == null || it.Stack <= 0) continue;
            if (it is Tool)
            {
                list.Add(new Dictionary<string, object?> { ["name"] = it.DisplayName, ["count"] = 1, ["kind"] = "tool" });
                continue;
            }
            string kind = "item";
            if (it is Object o)
            {
                if (o.Category == Object.SeedsCategory) kind = "seed";
                else if (o.Category == -19) kind = "fertilizer";
                else if (o.Edibility > 0) kind = "food";
                else if (o.Category == -4) kind = "fish";
                else if (o.Category == -75 || o.Category == -79 || o.Category == -80 || o.Category == -81) kind = "crop";
            }
            list.Add(new Dictionary<string, object?>
            {
                ["name"] = it.DisplayName,
                ["count"] = it.Stack,
                ["kind"] = kind,
                ["id"] = it.ItemId
            });
        }
        return list.Take(36).ToList();
    }

    private static Dictionary<string, object?> BuildTools()
    {
        var p = Game1.player;
        var can = GameUtil.FindWateringCan(p);
        return new Dictionary<string, object?>
        {
            ["wateringCan"] = can == null ? null : new Dictionary<string, object?>
            {
                ["name"] = can.DisplayName,
                ["water"] = can.WaterLeft,
                ["maxWater"] = can.waterCanMax,
                ["bottomless"] = can.IsBottomless
            },
            ["hasHoe"] = GameUtil.FindHoe(p) != null,
            ["hasAxe"] = GameUtil.FindAxe(p) != null,
            ["hasPickaxe"] = GameUtil.FindPickaxe(p) != null,
            ["hasScythe"] = GameUtil.FindScythe(p) != null
        };
    }
}
