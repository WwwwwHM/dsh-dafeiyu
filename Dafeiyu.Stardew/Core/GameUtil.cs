using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace Dafeiyu.Stardew.Core;

internal static class GameUtil
{
    public static string SeasonLabel(Season s) => s switch
    {
        Season.Spring => "春季",
        Season.Summer => "夏季",
        Season.Fall => "秋季",
        Season.Winter => "冬季",
        _ => s.ToString()
    };

    public static string SeasonEnglish(Season s) => s switch
    {
        Season.Spring => "spring",
        Season.Summer => "summer",
        Season.Fall => "fall",
        Season.Winter => "winter",
        _ => "spring"
    };

    public static string DayOfWeekLabel()
    {
        try
        {
            return Game1.Date.DayOfWeek switch
            {
                DayOfWeek.Monday => "周一",
                DayOfWeek.Tuesday => "周二",
                DayOfWeek.Wednesday => "周三",
                DayOfWeek.Thursday => "周四",
                DayOfWeek.Friday => "周五",
                DayOfWeek.Saturday => "周六",
                DayOfWeek.Sunday => "周日",
                _ => ""
            };
        }
        catch { return ""; }
    }

    public static string WeatherLabel()
    {
        try
        {
            var farm = Game1.getFarm();
            if (Game1.IsGreenRainingHere(farm)) return "绿雨";
            if (Game1.IsRainingHere(farm)) return Game1.IsLightningHere(farm) ? "雷雨" : "下雨";
            if (Game1.IsSnowingHere(farm)) return "下雪";
            if (Game1.IsDebrisWeatherHere()) return "大风";
            if (Game1.isFestival()) return "节日";
            return "晴天";
        }
        catch { return "晴天"; }
    }

    public static string WeatherKey()
    {
        try
        {
            var farm = Game1.getFarm();
            if (Game1.IsGreenRainingHere(farm)) return "green_rain";
            if (Game1.IsRainingHere(farm)) return Game1.IsLightningHere(farm) ? "storm" : "rain";
            if (Game1.IsSnowingHere(farm)) return "snow";
            if (Game1.IsDebrisWeatherHere()) return "wind";
            if (Game1.isFestival()) return "festival";
            return "sunny";
        }
        catch { return "sunny"; }
    }

    public static string WeatherEmoji(string key) => key switch
    {
        "rain" => "🌧️",
        "storm" => "⛈️",
        "snow" => "❄️",
        "wind" => "🍃",
        "green_rain" => "🌿",
        "festival" => "🎪",
        _ => "☀️"
    };

    public static string LocationLabel(string name) => name switch
    {
        "Farm" => "农场",
        "FarmHouse" => "农舍",
        "Backwoods" => "后山",
        "Town" => "鹈鹕镇",
        "SeedShop" => "皮埃尔杂货店",
        "ArchaeologyHouse" => "博物馆",
        "AdventureGuild" => "冒险家公会",
        "AnimalShop" => "玛妮牧场",
        "ScienceHouse" => "木匠铺",
        "Saloon" => "星之果实餐吧",
        "Blacksmith" => "铁匠铺",
        "FishShop" => "鱼店",
        "ManorHouse" => "镇长家",
        "JoshHouse" => "乔治家",
        "Forest" => "煤矿森林",
        "BusStop" => "巴士站",
        "Greenhouse" => "温室",
        "Coop" => "鸡舍",
        "Barn" => "畜棚",
        "BigCoop" => "大鸡舍",
        "BigBarn" => "大畜棚",
        "DeluxeCoop" => "高级鸡舍",
        "DeluxeBarn" => "高级畜棚",
        "Shed" => "小屋",
        "Cellar" => "地窖",
        _ => string.IsNullOrEmpty(name) ? "未知地点" : name
    };

    public static string TimeLabel(int timeOfDay) => $"{timeOfDay / 100:00}:{timeOfDay % 100:00}";

    public static int TimeMinutes(int timeOfDay) => (timeOfDay / 100) * 60 + (timeOfDay % 100);

    /// <summary>从玩家背包里找物品所在格。</summary>
    public static int IndexOf(Farmer p, Item item)
    {
        for (int i = 0; i < p.Items.Count; i++)
            if (ReferenceEquals(p.Items[i], item)) return i;
        return -1;
    }

    /// <summary>把背包里的物品选到手上（如果不在快捷栏 0-11，先和快捷栏最后一格/空格交换）。</summary>
    public static bool SelectItem(Farmer p, Item item)
    {
        if (item == null) return false;
        if (p.CurrentItem == item) return true;
        int idx = IndexOf(p, item);
        if (idx < 0) return false;
        if (idx >= 12)
        {
            int slot = -1;
            for (int i = 11; i >= 0; i--)
            {
                if (p.Items[i] == null) { slot = i; break; }
            }
            if (slot < 0) slot = 11;
            var tmp = p.Items[slot];
            p.Items[slot] = item;
            p.Items[idx] = tmp;
            idx = slot;
        }
        p.CurrentToolIndex = idx;
        return ReferenceEquals(p.CurrentItem, item);
    }

    public static Tool? FindTool(Farmer p, Func<Tool, bool> pred)
    {
        foreach (var it in p.Items)
            if (it is Tool t && pred(t)) return t;
        return null;
    }

    public static WateringCan? FindWateringCan(Farmer p) => FindTool(p, t => t is WateringCan) as WateringCan;
    public static Hoe? FindHoe(Farmer p) => FindTool(p, t => t is Hoe) as Hoe;
    public static Axe? FindAxe(Farmer p) => FindTool(p, t => t is Axe) as Axe;
    public static Pickaxe? FindPickaxe(Farmer p) => FindTool(p, t => t is Pickaxe) as Pickaxe;
    public static Tool? FindScythe(Farmer p) => FindTool(p, t => t is MeleeWeapon m && m.isScythe());

    public static Object? FindSeeds(Farmer p)
    {
        foreach (var it in p.Items)
            if (it is Object o && o.Category == Object.SeedsCategory && o.Stack > 0) return o;
        return null;
    }

    public static bool IsSeed(Item? item) => item is Object o && o.Category == Object.SeedsCategory;

    public static IEnumerable<(Vector2 tile, HoeDirt soil)> AllSoil(GameLocation loc)
    {
        foreach (var kv in loc.terrainFeatures.Pairs)
        {
            if (kv.Value is HoeDirt soil)
                yield return (kv.Key, soil);
        }
    }

    /// <summary>当前季节能种、且不是藤架（不挡路）的作物数据。</summary>
    public static bool IsGoodSeedForSeason(string seedId, Season season, out CropData? data)
    {
        data = null;
        try
        {
            if (!Crop.TryGetData(seedId, out var d) || d == null) return false;
            if (d.Seasons == null || !d.Seasons.Contains(season)) return false;
            if (d.IsRaised) return false;
            data = d;
            return true;
        }
        catch { return false; }
    }

    /// <summary>种子物品对应的作物收获物名字（比如「防风草种子」→「防风草」）。</summary>
    public static string HarvestNameForSeed(string seedItemId, Season season)
    {
        try
        {
            if (Crop.TryGetData(seedItemId, out var d) && d != null && !string.IsNullOrEmpty(d.HarvestItemId))
            {
                var harvest = ItemRegistry.Create(d.HarvestItemId);
                if (harvest != null) return harvest.DisplayName;
            }
        }
        catch { }
        return "作物";
    }

    public static string CropName(Crop? crop)
    {
        if (crop == null) return "";
        try
        {
            if (!string.IsNullOrEmpty(crop.indexOfHarvest.Value))
            {
                var it = ItemRegistry.Create(crop.indexOfHarvest.Value);
                if (it != null) return it.DisplayName;
            }
            var data = crop.GetData();
            if (data != null && !string.IsNullOrEmpty(data.HarvestItemId))
            {
                var it = ItemRegistry.Create(data.HarvestItemId);
                if (it != null) return it.DisplayName;
            }
        }
        catch { }
        return "作物";
    }

    /// <summary>作物阶段描述。</summary>
    public static (int stage, int maxStage) CropStage(Crop crop)
    {
        try
        {
            int max = Math.Max(1, crop.phaseDays.Count - 1);
            int cur = Math.Clamp(crop.currentPhase.Value, 0, max);
            return (cur, max);
        }
        catch { return (0, 1); }
    }

    public static bool IsAdjacent(Point a, Point b) =>
        Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) == 1;

    /// <summary>能捡起的生成物（觅食、掉落物）。</summary>
    public static bool IsPickupObject(GameLocation loc, Vector2 tile, Object? obj)
    {
        if (obj == null) return false;
        try
        {
            if (!obj.IsSpawnedObject) return false;
            if (obj.SpecialVariable == 724519) return false; // 农场里的野生种子作物，让它们长着
            return true;
        }
        catch { return false; }
    }

    /// <summary>农场杂物：树枝、石头、杂草。</summary>
    public static bool IsDebrisObject(Object obj)
    {
        try
        {
            return obj.IsTwig() || obj.IsBreakableStone() || obj.IsWeeds();
        }
        catch { return false; }
    }

    public static string DebrisKind(Object obj)
    {
        try
        {
            if (obj.IsTwig()) return "twig";
            if (obj.IsBreakableStone()) return "stone";
            if (obj.IsWeeds()) return "weeds";
        }
        catch { }
        return "debris";
    }
}
