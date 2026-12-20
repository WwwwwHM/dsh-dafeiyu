using System.Text;
using System.Text.Json;

namespace Dafeiyu.Stardew.Core;

/// <summary>星露谷的大肥鱼养成档案（独立保存为 pet_stardew.json，避免与爬塔档案互相覆盖）。</summary>
public sealed class PetProfile
{
    public string Name { get; set; } = "大肥鱼";
    public int Level { get; set; } = 1;
    public double Xp { get; set; } = 0;
    public double Fullness { get; set; } = 72;
    public double Mood { get; set; } = 78;
    public int Feeds { get; set; }
    public int Pets { get; set; }
    public int TotalXp { get; set; }
    public double TotalPlaySeconds { get; set; }
    public int FeedCooldownRemaining { get; set; }
    public string CreatedAt { get; set; } = DateTime.Now.ToString("O");
    public string LastFedAt { get; set; } = "";
    public string LastPetAt { get; set; } = "";
    public string LastTickAt { get; set; } = DateTime.Now.ToString("O");

    // ---- 星露谷专属战绩 ----
    public int DaysPlayed { get; set; }
    public int TotalHarvested { get; set; }
    public int TotalWatered { get; set; }
    public int TotalPlanted { get; set; }
    public int TotalShipped { get; set; }
    public int TotalEarned { get; set; }
    public int TotalWood { get; set; }
    public int TotalStone { get; set; }
    public int TotalForaged { get; set; }
    public int TotalCleared { get; set; }
    public int AnimalsPetted { get; set; }
    public int BestDayEarned { get; set; }
    public int SeedsBought { get; set; }
    public int TreesChopped { get; set; }
}

public sealed class PetEngine
{
    private readonly object _gate = new();
    private DateTime _lastPersist = DateTime.MinValue;
    private DateTime _lastTick = DateTime.Now;
    private EventLog? _events;

    public PetProfile Profile { get; private set; } = new();

    public PetEngine()
    {
        Load();
        _lastTick = DateTime.Now;
        if (string.IsNullOrEmpty(Profile.LastTickAt)) Profile.LastTickAt = DateTime.Now.ToString("O");
    }

    public void AttachLog(EventLog log) => _events = log;

    public void Load()
    {
        try
        {
            if (File.Exists(AppPaths.PetFile))
            {
                var json = File.ReadAllText(AppPaths.PetFile, Encoding.UTF8);
                Profile = JsonSerializer.Deserialize<PetProfile>(json, JsonOpts.Pretty) ?? new PetProfile();
                return;
            }
        }
        catch (Exception ex)
        {
            ModEntry.Log("读取 pet_stardew.json 失败，使用新档案: " + ex.Message, StardewModdingAPI.LogLevel.Warn);
        }
        Profile = new PetProfile();
        Save();
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                AppPaths.WriteAtomic(AppPaths.PetFile, JsonSerializer.Serialize(Profile, JsonOpts.Pretty));
                _lastPersist = DateTime.Now;
            }
            catch (Exception ex)
            {
                ModEntry.Log("保存 pet_stardew.json 失败: " + ex.Message, StardewModdingAPI.LogLevel.Warn);
            }
        }
    }

    public static double XpToNext(int level) => 50 + Math.Max(0, level - 1) * 35;

    public static string StageName(int level) => level switch
    {
        <= 2 => "小鱼苗",
        <= 4 => "小胖鱼",
        <= 6 => "圆滚滚",
        <= 9 => "大肥鱼",
        <= 13 => "胖头鱼王",
        _ => "深海鲸王"
    };

    public static double WeightKg(PetProfile p) =>
        Math.Round(0.8 + p.Level * 0.55 + p.Fullness / 100.0 * 0.9 + p.DaysPlayed * 0.03, 1);

    public static double Fatness(PetProfile p) =>
        Math.Clamp(22 + p.Level * 7.0 + p.Fullness * 0.22 + Math.Min(10, p.DaysPlayed * 0.2), 10, 100);

    /// <summary>按真实时间流逝结算饱食/心情（与爬塔版相同的节奏）。</summary>
    public void Tick(bool running)
    {
        var now = DateTime.Now;
        var elapsed = (now - _lastTick).TotalSeconds;
        if (elapsed <= 0) return;
        _lastTick = now;
        lock (_gate)
        {
            // 离线时间也计入饥饿，但最多按 12 小时结算，避免一打开游戏就饿扁。
            var deltaSeconds = Math.Min(elapsed, 12 * 3600);
            var p = Profile;
            p.Fullness = Math.Clamp(p.Fullness - deltaSeconds / 240.0, 0, 100); // 每 4 分钟掉 1 点饱食
            if (p.Fullness < 25)
            {
                p.Mood = Math.Clamp(p.Mood - deltaSeconds / 600.0, 0, 100);
            }
            else if (p.Fullness > 60)
            {
                p.Mood = Math.Clamp(p.Mood + deltaSeconds / 1200.0, 0, 100);
            }
            if (running) p.TotalPlaySeconds += Math.Min(elapsed, 5);
            if (p.FeedCooldownRemaining > 0)
            {
                p.FeedCooldownRemaining = Math.Max(0, p.FeedCooldownRemaining - (int)Math.Ceiling(elapsed));
            }
            p.LastTickAt = now.ToString("O");
        }
        if ((now - _lastPersist).TotalSeconds > 8)
        {
            Save();
        }
    }

    public bool Feed()
    {
        lock (_gate)
        {
            var p = Profile;
            if (p.FeedCooldownRemaining > 0) return false;
            bool wasFull = p.Fullness >= 94;
            p.Fullness = Math.Min(100, p.Fullness + 28);
            p.Mood = Math.Min(100, p.Mood + 6);
            p.Feeds++;
            p.LastFedAt = DateTime.Now.ToString("O");
            p.FeedCooldownRemaining = 8;
            AddXpLocked(3, null);
            Save();
            _events?.Add("feed", wasFull ? "鱼鱼已经圆滚滚啦，还是努力吞下了一口鱼食～" : $"投喂成功！{p.Name} 吃得尾巴直摇，干活更有劲了（饱食 {Math.Round(p.Fullness)}%）");
            return true;
        }
    }

    public void Pet()
    {
        lock (_gate)
        {
            var p = Profile;
            p.Mood = Math.Min(100, p.Mood + 7);
            p.Pets++;
            p.LastPetAt = DateTime.Now.ToString("O");
            AddXpLocked(1, null);
            Save();
            _events?.Add("pet", $"摸了摸{p.Name}的脑袋，它舒服地眯起了眼睛（心情 {Math.Round(p.Mood)}%）");
        }
    }

    public void Rename(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var trimmed = name.Trim();
        if (trimmed.Length > 12) trimmed = trimmed[..12];
        lock (_gate)
        {
            if (Profile.Name == trimmed) return;
            Profile.Name = trimmed;
            Save();
        }
    }

    public void AddXp(double amount, string? reason = null)
    {
        if (amount <= 0) return;
        lock (_gate)
        {
            AddXpLocked(amount, reason);
            if (amount >= 1) Save();
        }
    }

    private void AddXpLocked(double amount, string? reason)
    {
        if (amount <= 0) return;
        var p = Profile;
        p.Xp += amount;
        p.TotalXp += (int)Math.Round(amount);
        int levelUps = 0;
        while (p.Xp >= XpToNext(p.Level))
        {
            p.Xp -= XpToNext(p.Level);
            p.Level++;
            levelUps++;
        }
        if (levelUps > 0)
        {
            p.Mood = Math.Min(100, p.Mood + 8 * levelUps);
            _events?.Add("levelup", $"升级啦！{p.Name} 长到了 Lv.{p.Level}「{StageName(p.Level)}」，体重 {WeightKg(p):0.0} kg！", major: true);
        }
    }

    public void OnSeedPlanted(string cropName, int count = 1)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalPlanted += count;
            p.Mood = Math.Min(100, p.Mood + 0.4 * count);
            AddXpLocked(0.6 * count, null);
        }
    }

    public void OnWatered(int count = 1)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalWatered += count;
            AddXpLocked(0.12 * count, null);
        }
    }

    public void OnHarvested(string cropName, int count, int priceSum)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalHarvested += count;
            p.Mood = Math.Min(100, p.Mood + Math.Min(6, 0.6 * count));
            AddXpLocked(0.8 * count + Math.Min(6, priceSum / 80.0), null);
        }
    }

    public void OnForaged(string name, int count = 1)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalForaged += count;
            AddXpLocked(0.5 * count, null);
        }
    }

    public void OnCleared(string what, int count = 1)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalCleared += count;
            if (what == "wood") p.TotalWood += count;
            else if (what == "stone") p.TotalStone += count;
            AddXpLocked(0.25 * count, null);
        }
    }

    public void OnTreeChopped()
    {
        lock (_gate)
        {
            var p = Profile;
            p.TreesChopped++;
            p.Mood = Math.Min(100, p.Mood + 1.5);
            AddXpLocked(3, null);
        }
    }

    public void OnAnimalPetted(string animalName)
    {
        lock (_gate)
        {
            var p = Profile;
            p.AnimalsPetted++;
            AddXpLocked(0.8, null);
        }
    }

    public void OnSeedsBought(string itemName, int count, int cost)
    {
        lock (_gate)
        {
            var p = Profile;
            p.SeedsBought += count;
        }
    }

    public void OnShipped(int itemCount, int totalValue)
    {
        lock (_gate)
        {
            var p = Profile;
            p.TotalShipped += itemCount;
            AddXpLocked(Math.Min(12, 1 + totalValue / 120.0), null);
            Save();
        }
    }

    public void OnSleep(int dayEarned, int shippedValue)
    {
        lock (_gate)
        {
            var p = Profile;
            int dayNo = Math.Max(1, p.DaysPlayed + 1);
            p.DaysPlayed = dayNo;
            p.TotalEarned += Math.Max(0, dayEarned);
            p.BestDayEarned = Math.Max(p.BestDayEarned, dayEarned);
            p.Mood = Math.Min(100, p.Mood + 4);
            AddXpLocked(12, null);
            Save();
            _events?.Add("day", $"第 {dayNo} 天结束：今天出货 {shippedValue} 金，钱包 {dayEarned} 金进账。{p.Name} 钻进被窝，明天继续种田！", major: true);
        }
    }
}
