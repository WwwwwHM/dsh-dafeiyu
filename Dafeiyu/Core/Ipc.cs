using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Logging;
using StsLogger = MegaCrit.Sts2.Core.Logging.Logger;

namespace Dafeiyu.Core;

public static class AppPaths
{
    // 数据默认保存位置：开发机上沿用项目 data 目录（需与 fish_tank/server.py 保持一致）；
    // 其他电脑（Steam 创意工坊订阅者）写到 %LOCALAPPDATA%\Dafeiyu，可用环境变量 DAFEIYU_DATA_DIR 覆盖。
    private const string DevRoot = @"F:\Code\dsh-dafeiyu";
    private const string DevDataDir = @"F:\Code\dsh-dafeiyu\data";

    public static readonly string Dir = ResolveDir();

    private static string ResolveDir()
    {
        var env = System.Environment.GetEnvironmentVariable("DAFEIYU_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        try
        {
            if (Directory.Exists(DevRoot)) return DevDataDir;
            var local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local)) return Path.Combine(local, "Dafeiyu");
        }
        catch { }
        return Path.Combine(AppContext.BaseDirectory, "DafeiyuData");
    }

    public static string ControlFile => Path.Combine(Dir, "control.json");
    public static string StateFile => Path.Combine(Dir, "state.json");
    public static string PetFile => Path.Combine(Dir, "pet.json");
    public static string LogFile => Path.Combine(Dir, "dafeiyu.log");

    public static void EnsureDir()
    {
        try { Directory.CreateDirectory(Dir); } catch { }
    }

    public static void WriteAtomic(string path, string content)
    {
        EnsureDir();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        // Windows 上面板服务可能正好在读取 state.json，Move 替换偶尔会被拒绝，重试几次。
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
        MainFile.Logger.Info($"[{kind}] {text}");
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{kind}] {text}{System.Environment.NewLine}";
            if (File.Exists(AppPaths.LogFile) && new FileInfo(AppPaths.LogFile).Length > 2_000_000)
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
    private static FileStream? _lockStream;
    private static DateTime _lastWrite = DateTime.MinValue;

    public static ControlState Read()
    {
        try
        {
            if (!File.Exists(AppPaths.ControlFile))
            {
                return new ControlState();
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

    private static ControlState _cached = new();
}

public static class SingleInstance
{
    /// <summary>
    /// Best-effort single instance guard is intentionally omitted: the mod must never block game startup.
    /// </summary>
    public static void Touch() { }
}
