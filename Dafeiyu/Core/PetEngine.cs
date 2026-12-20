using System.Text;
using System.Text.Json;

namespace Dafeiyu.Core;

public sealed class PetProfile
{
    public string Name { get; set; } = "大肥鱼";
    public int Level { get; set; } = 1;
    public double Xp { get; set; } = 0;
    public double Fullness { get; set; } = 72;
    public double Mood { get; set; } = 78;
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Runs { get; set; }
    public int Feeds { get; set; }
    public int Pets { get; set; }
    public int BestFloor { get; set; }
    public int TotalCardsPlayed { get; set; }
    public int TotalDamageDealt { get; set; }
    public int TotalKills { get; set; }
    public int CurrentStreak { get; set; }
    public int BestStreak { get; set; }
    public int TotalXp { get; set; }
    public int BestAct { get; set; }
    public double TotalPlaySeconds { get; set; }
    public string CreatedAt { get; set; } = DateTime.Now.ToString("O");
    public string LastFedAt { get; set; } = "";
    public string LastPetAt { get; set; } = "";
    public string LastTickAt { get; set; } = DateTime.Now.ToString("O");
    public int FeedCooldownRemaining { get; set; } = 0;
}

public sealed class PetEngine
{
    private readonly object _gate = new();
    private DateTime _lastPersist = DateTime.MinValue;
    private DateTime _lastTick = DateTime.Now;

    public PetProfile Profile { get; private set; } = new();

    public PetEngine()
    {
        Load();
        _lastTick = DateTime.Now;
        if (string.IsNullOrEmpty(Profile.LastTickAt)) Profile.LastTickAt = DateTime.Now.ToString("O");
    }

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
            MainFile.Logger.Warn("读取 pet.json 失败，使用新档案: " + ex.Message);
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
                MainFile.Logger.Warn("保存 pet.json 失败: " + ex.Message);
            }
        }
    }

    public static double XpToNext(int level)
    {
        return 50 + Math.Max(0, level - 1) * 35;
    }

    public static string StageName(int level)
    {
        return level switch
        {
            <= 2 => "小鱼苗",
            <= 4 => "小胖鱼",
            <= 6 => "圆滚滚",
            <= 9 => "大肥鱼",
            <= 13 => "胖头鱼王",
            _ => "深海鲸王"
        };
    }

    public static double WeightKg(PetProfile p)
    {
        return Math.Round(0.8 + p.Level * 0.55 + p.Fullness / 100.0 * 0.9 + p.Wins * 0.12, 1);
    }

    public static double Fatness(PetProfile p)
    {
        return Math.Clamp(22 + p.Level * 7.0 + p.Fullness * 0.22 + p.Wins * 1.5, 10, 100);
    }

    public string StatusText(double nowSeconds, bool inCombat, bool paused)
    {
        var p = Profile;
        if (paused) return "鱼鱼在打盹";
        if (p.Fullness < 22) return "饿得咕咕叫";
        if (inCombat) return "正在和怪物搏斗";
        if (p.Mood >= 80) return "开心地吐泡泡";
        if (p.Mood < 40) return "有点闷闷不乐";
        return "悠闲地游来游去";
    }

    public void Tick(bool running)
    {
        var now = DateTime.Now;
        var elapsed = (now - _lastTick).TotalSeconds;
        if (elapsed <= 0) return;
        _lastTick = now;
        double deltaSeconds;
        lock (_gate)
        {
            // 离线时间也计入饥饿，但最多按 12 小时结算，避免一打开游戏就饿扁。
            deltaSeconds = Math.Min(elapsed, 12 * 3600);
            var p = Profile;
            var beforeFullness = p.Fullness;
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
            if (beforeFullness >= 22 && p.Fullness < 22)
            {
                // 饿了的提示由外部事件记录，避免重复。
            }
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
            _events?.Add("feed", wasFull ? "鱼鱼已经圆滚滚啦，还是努力吞下了一口鱼食～" : $"投喂成功！{p.Name} 吃得尾巴直摇（饱食 {Math.Round(p.Fullness)}%）");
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
            _events?.Add("pet", $"摸了摸{ p.Name }的脑袋，它舒服地眯起了眼睛（心情 {Math.Round(p.Mood)}%）");
        }
    }

    public void Rename(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var trimmed = name.Trim();
        if (trimmed.Length > 12) trimmed = trimmed[..12];
        lock (_gate)
        {
            Profile.Name = trimmed;
            Save();
        }
    }

    private EventLog? _events;
    public void AttachLog(EventLog log) => _events = log;

    public void AddXp(double amount, string? reason)
    {
        lock (_gate)
        {
            AddXpLocked(amount, reason);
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

    public void OnRunStart(string characterName)
    {
        lock (_gate)
        {
            Profile.Runs++;
            _events?.Add("run", $"新的一局开始：{characterName}，{Profile.Name} 摆好尾巴准备爬塔！", major: true);
        }
    }

    public void OnBossDefeated(string bossName, int act)
    {
        lock (_gate)
        {
            Profile.BestAct = Math.Max(Profile.BestAct, act + 1);
            AddXpLocked(40, null);
            Profile.Mood = Math.Min(100, Profile.Mood + 10);
            _events?.Add("boss", $"击败了第 {act + 1} 幕首领「{bossName}」！鱼鱼兴奋地绕缸游了三圈。", major: true);
        }
    }

    public void OnEliteDefeated(string name)
    {
        lock (_gate)
        {
            AddXpLocked(16, null);
            Profile.Mood = Math.Min(100, Profile.Mood + 4);
            _events?.Add("elite", $"啃掉了精英「{name}」，获得了 16 点经验。");
        }
    }

    public void OnFloorCleared(int totalFloor, int hp, int maxHp)
    {
        lock (_gate)
        {
            Profile.BestFloor = Math.Max(Profile.BestFloor, totalFloor);
            AddXpLocked(10, null);
            _events?.Add("floor", $"通过第 {totalFloor} 层，鱼鱼饱餐了一顿经验（HP {hp}/{maxHp}）。");
        }
    }

    public void OnCardPlayed(int? expectedDamage = null)
    {
        lock (_gate)
        {
            Profile.TotalCardsPlayed++;
            if (expectedDamage.HasValue && expectedDamage.Value > 0)
            {
                Profile.TotalDamageDealt += expectedDamage.Value;
            }
        }
    }

    public void OnKill()
    {
        lock (_gate)
        {
            Profile.TotalKills++;
            Profile.Mood = Math.Min(100, Profile.Mood + 1.5);
        }
    }

    public void OnRunEnd(bool victory, int totalFloor, int actIndex, string characterName, string detail)
    {
        lock (_gate)
        {
            var p = Profile;
            p.BestFloor = Math.Max(p.BestFloor, totalFloor);
            p.BestAct = Math.Max(p.BestAct, Math.Min(actIndex + 1, 3));
            if (victory)
            {
                p.Wins++;
                p.CurrentStreak++;
                p.BestStreak = Math.Max(p.BestStreak, p.CurrentStreak);
                p.Mood = Math.Min(100, p.Mood + 20);
                AddXpLocked(150, null);
                _events?.Add("win", $"通关啦！！{p.Name} 用 {characterName} 登顶第 {totalFloor} 层，{detail} 鱼缸里下起了金色鱼食雨！", major: true);
            }
            else
            {
                p.Losses++;
                p.CurrentStreak = 0;
                p.Mood = Math.Max(12, p.Mood - 9);
                _events?.Add("loss", $"倒在了第 {totalFloor} 层（{characterName}，{detail}）。{p.Name} 鼓起腮帮子，决定再来一局！", major: true);
            }
            Save();
        }
    }
}
