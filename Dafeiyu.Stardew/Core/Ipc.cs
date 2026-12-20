using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dafeiyu.Stardew.Core;

/// <summary>与鱼缸面板（fish_tank/server.py）以及杀戮尖塔2 Mod 共用的数据目录与文件路径。</summary>
public static class AppPaths
{
    // 数据默认保存到 F 盘，可用环境变量 DAFEIYU_DATA_DIR 覆盖（需与 fish_tank/server.py 保持一致）。
    private const string DefaultDataDir = @"F:\Code\dsh-dafeiyu\data";

    public static readonly string Dir = ResolveDir();

    private static string ResolveDir()
    {
        var env = Environment.GetEnvironmentVariable("DAFEIYU_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        return DefaultDataDir;
    }

    public static string ControlFile => Path.Combine(Dir, "control.json");
    public static string StateFile => Path.Combine(Dir, "state_stardew.json");
    public static string PetFile => Path.Combine(Dir, "pet_stardew.json");
    public static string LogFile => Path.Combine(Dir, "dafeiyu_stardew.log");

    public static void EnsureDir()
    {
        try { Directory.CreateDirectory(Dir); } catch { }
    }

    public static void WriteAtomic(string path, string content)
    {
        EnsureDir();
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
        }
        catch
        {
            try { File.WriteAllText(path, content, new UTF8Encoding(false)); } catch { }
            return;
        }
        // Windows 上面板服务可能正好在读取 state 文件，Move 替换偶尔会被拒绝，重试几次。
        for (int i = 0; i < 6; i++)
        {
            try
            {
                File.Move(tmp, path, true);
                return;
            }
            catch (IOException) { Thread.Sleep(8); }
            catch (UnauthorizedAccessException) { Thread.Sleep(12); }
        }
        try { File.WriteAllText(path, content, new UTF8Encoding(false)); } catch { }
        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
    }
}

/// <summary>control.json：面板写入，两个游戏的 Mod 都读取（未知字段会被忽略）。</summary>
public sealed class ControlState
{
    public bool Enabled { get; set; } = true;
    public string? Name { get; set; }
    public string Speed { get; set; } = "normal";
    public string Character { get; set; } = "random";
    public int Ascension { get; set; } = 0;
    public int Feed { get; set; } = 0;
    public int Pet { get; set; } = 0;
    public int Restart { get; set; } = 0;
    public string? UpdatedAt { get; set; }

    // ---- 星露谷专用选项 ----
    /// <summary>在标题界面自动读取名字含「大肥鱼」的最新存档。</summary>
    public bool SdAutoLoad { get; set; } = true;
    /// <summary>种子用完后自动去皮埃尔杂货店买当季种子。</summary>
    public bool SdAutoBuy { get; set; } = true;
    /// <summary>自动照顾动物（摸动物、收户外畜产品）。</summary>
    public bool SdAutoAnimals { get; set; } = true;
    /// <summary>自动采集觅食与砍树。</summary>
    public bool SdAutoForage { get; set; } = true;
    /// <summary>自动清理农场杂物（杂草/石头/树枝）并开垦新地。</summary>
    public bool SdAutoClear { get; set; } = true;
    /// <summary>农活干完后去农场池塘自动钓鱼赚钱。</summary>
    public bool SdAutoFish { get; set; } = true;
    /// <summary>自动照看酿酒小桶（收酒/果汁、给空桶补水果蔬菜）。</summary>
    public bool SdAutoWine { get; set; } = true;
    /// <summary>农活干完后去矿井自动挖矿、打怪、下楼。</summary>
    public bool SdAutoMine { get; set; } = true;
    /// <summary>自动推进社区中心主线（解锁剧情、读祝尼魔纸条、找巫师、捐收集包与金库）。</summary>
    public bool SdAutoStory { get; set; } = true;
    /// <summary>自动做任务：任务日志（介绍/打造/送东西/博物馆/冬日谜团等）、公告栏求助、特别订单。</summary>
    public bool SdAutoQuests { get; set; } = true;
    /// <summary>最多开垦多少格耕地。</summary>
    public int SdMaxTiles { get; set; } = 48;
    /// <summary>可选：指定要自动读取的存档文件夹名（留空则按名字匹配）。</summary>
    public string? SdSaveName { get; set; }
    /// <summary>面板「结束游戏」计数器：数值增加时，鱼鱼会先回家睡觉存档，醒来后退出游戏。</summary>
    public int SdQuit { get; set; } = 0;
}

public sealed class LogEvent
{
    public string Time { get; set; } = "";
    public string Kind { get; set; } = "info";
    public string Text { get; set; } = "";
    public bool Major { get; set; }
}

public static class JsonOpts
{
    public static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

public sealed class EventLog
{
    private readonly object _gate = new();
    private readonly LinkedList<LogEvent> _events = new();
    private const int MaxEvents = 60;
    private Action<string, string, bool>? _sink;

    public void AttachSink(Action<string, string, bool> sink) => _sink = sink;

    public void Add(string kind, string text, bool major = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var ev = new LogEvent
        {
            Time = DateTime.Now.ToString("HH:mm:ss"),
            Kind = kind,
            Text = text,
            Major = major
        };
        lock (_gate)
        {
            _events.AddFirst(ev);
            while (_events.Count > MaxEvents) _events.RemoveLast();
        }
        try { _sink?.Invoke(kind, text, major); } catch { }
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{kind}] {text}{Environment.NewLine}";
            if (File.Exists(AppPaths.LogFile) && new FileInfo(AppPaths.LogFile).Length > 1_500_000)
            {
                File.Move(AppPaths.LogFile, AppPaths.LogFile + ".old", true);
            }
            File.AppendAllText(AppPaths.LogFile, line, new UTF8Encoding(false));
        }
        catch { }
    }

    public List<LogEvent> Recent(int count = 30)
    {
        lock (_gate)
        {
            return _events.Take(count).ToList();
        }
    }
}

public static class ControlReader
{
    private static DateTime _lastWrite = DateTime.MinValue;
    private static ControlState _cached = new();

    public static ControlState Read()
    {
        try
        {
            if (!File.Exists(AppPaths.ControlFile))
            {
                return _cached;
            }
            var info = new FileInfo(AppPaths.ControlFile);
            if (info.LastWriteTimeUtc == _lastWrite)
            {
                return _cached;
            }
            var json = File.ReadAllText(AppPaths.ControlFile, Encoding.UTF8);
            var state = JsonSerializer.Deserialize<ControlState>(json, JsonOpts.Pretty) ?? new ControlState();
            _cached = state;
            _lastWrite = info.LastWriteTimeUtc;
            return state;
        }
        catch
        {
            return _cached;
        }
    }
}
