using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Dafeiyu.Pet;

internal sealed class EventItem
{
    public string Time = "";
    public string Kind = "";
    public string Text = "";
    public bool Major;
}

/// <summary>control.json 里与悬浮控制条相关的字段（两个模式共用一份控制文件）。</summary>
internal sealed class ControlInfo
{
    public bool Enabled = true;
    public string Speed = "normal";
    public string Character = "random";
    public int Ascension = 0;
    public int Restart = 0;
    public bool SdAutoLoad = true;
    public bool SdAutoBuy = true;
    public bool SdAutoAnimals = true;
    public bool SdAutoForage = true;
    public bool SdAutoClear = true;
    public bool SdAutoFish = true;
    public bool SdAutoWine = true;
    public bool SdAutoMine = true;
    public bool SdAutoStory = true;
    public bool SdAutoQuests = true;
    public int SdMaxTiles = 48;
}

internal sealed class Snapshot
{
    public bool Reachable;      // 后端服务连上了
    public bool Fresh;          // 实况 8 秒内有更新
    public bool HasService;
    public bool FreshStardew;   // service.games.stardew.fresh
    public bool FreshSts2;      // service.games.sts2.fresh
    public bool InWorld;
    public ControlInfo Control = new();
    public string Game = "stardew";
    public string Mode = "offline";
    public string ModeLabel = "";
    public string Thought = "";
    public string StatusLine = "";
    public bool Paused = true;
    public bool Enabled = true;
    public bool InCombat;
    public string TaskLabel = "";
    public int TaskDone, TaskTotal;
    // 星露谷
    public int Year = 1, Day = 1, Money, Energy = 270, MaxEnergy = 270;
    public string SeasonLabel = "春季", Time = "06:00", WeatherLabel = "晴天", WeatherEmoji = "☀️", WeekLabel = "", LocationLabel = "农场";
    // 爬塔
    public string ActName = "", RoomLabel = "", CharacterName = "";
    public int Floor, Hp, MaxHp, Gold;
    // 鱼鱼养成
    public string PetName = "大肥鱼";
    public int Level = 1;
    public string Stage = "小鱼苗";
    public double Fullness = 72, Mood = 78;
    // 电脑操作（Computer Use）
    public bool ComputerActive;
    public string ComputerStatus = "";
    public string ComputerMessage = "";
    public string ComputerLastCommand = "";
    public int ComputerStep, ComputerMaxSteps, ComputerDoneCount;

    // 控制
    public int FeedCounter, PetCounter, QuitCounter;
    // 事件
    public List<EventItem> Events = new();
    public string TopMajorKey = "";
    public EventItem? TopMajor;

    public bool SleepingRequested => Paused || Mode is "sleeping" or "paused";
    public bool Working => Game == "stardew"
        ? Mode is "harvesting" or "planting" or "tilling" or "watering" or "shopping" or "animals" or "foraging" or "chopping" or "clearing" or "shipping" or "eating"
        : InCombat;
    public bool Hidden => Mode == "title" || Mode == "loading";
}

internal sealed class ApiClient : IDisposable
{
    public const string BaseUrl = "http://127.0.0.1:5188";
    private readonly HttpClient _http;
    private Process? _ownedServer;

    public ApiClient()
    {
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(60) };
    }

    public async Task<bool> HealthAsync(int timeoutMs = 900)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            using var resp = await _http.GetAsync("/api/health", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>确保本地后端（fish_tank/server.py）在运行；没运行就帮用户悄悄拉起来。</summary>
    public async Task EnsureServerAsync()
    {
        if (await HealthAsync()) return;
        try
        {
            var script = Paths.ServerScript;
            if (!File.Exists(script)) return;
            var psi = new ProcessStartInfo
            {
                FileName = FindPython(),
                Arguments = $"\"{script}\" --port 5188",
                WorkingDirectory = Paths.RepoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.Environment["DAFEIYU_DATA_DIR"] = Paths.DataDir;
            _ownedServer = Process.Start(psi);
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(250);
                if (await HealthAsync(700)) return;
            }
        }
        catch { /* 后端起不来也不影响桌宠本体 */ }
    }

    private static string FindPython()
    {
        // 优先用 PATH 里的 python；找不到再试常见位置
        foreach (var candidate in new[] { "python.exe", "python", "py.exe" })
        {
            try
            {
                var p = new ProcessStartInfo { FileName = candidate, Arguments = "--version", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using var proc = Process.Start(p);
                if (proc != null && proc.WaitForExit(1500) && proc.ExitCode == 0) return candidate;
            }
            catch { }
        }
        string fallback = @"F:\Python\Python311\python.exe";
        return File.Exists(fallback) ? fallback : "python";
    }

    public async Task<Snapshot?> FetchStateAsync()
    {
        try
        {
            using var resp = await _http.GetAsync("/api/state", HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) return null;
            string json = await resp.Content.ReadAsStringAsync();
            return ParseSnapshot(json);
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> PostAsync(string path, object? body = null)
    {
        try
        {
            string payload = body == null ? "{}" : JsonSerializer.Serialize(body);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(path, content);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public Task<bool> FeedAsync() => PostAsync("/api/feed");
    public Task<bool> PetAsync() => PostAsync("/api/pet");
    public Task<bool> SetEnabledAsync(bool enabled) => PostAsync("/api/control", new Dictionary<string, object> { ["enabled"] = enabled });
    /// <summary>通用修改 control.json（speed / character / ascension / sdAuto* / sdMaxTiles 等）。</summary>
    public Task<bool> SetControlAsync(Dictionary<string, object?> patch) => PostAsync("/api/control", patch);
    public Task<bool> RestartRunAsync() => PostAsync("/api/restart");
    public Task<bool> QuitGameAsync() => PostAsync("/api/quit");
    public Task<bool> StopComputerAsync() => PostAsync("/api/computer/stop");

    public async Task<(bool ok, string text, bool noKey, string image)> ChatAsync(string message, string game)
    {
        try
        {
            var body = new Dictionary<string, object> { ["message"] = message };
            if (game is "stardew" or "sts2") body["game"] = game;
            string payload = JsonSerializer.Serialize(body);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync("/api/chat", content);
            string raw = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            bool ok = resp.IsSuccessStatusCode && root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            if (ok && root.TryGetProperty("reply", out var reply))
            {
                string img = root.TryGetProperty("image", out var ip) && ip.ValueKind == JsonValueKind.String ? (ip.GetString() ?? "") : "";
                return (true, reply.GetString() ?? "", false, img);
            }
            string err = root.TryGetProperty("error", out var e) ? (e.GetString() ?? "对话失败") : $"对话失败（HTTP {(int)resp.StatusCode}）";
            bool noKey = root.TryGetProperty("code", out var c) && c.GetString() == "no_api_key";
            return (false, err, noKey, "");
        }
        catch (Exception ex)
        {
            return (false, "连不上本地鱼缸服务：" + ex.Message, false, "");
        }
    }

    /// <summary>打开游戏（已在运行则不重复启动，并恢复自动游玩）。</summary>
    public async Task<(bool ok, string message)> LaunchGameAsync(string game)
    {
        try
        {
            string payload = JsonSerializer.Serialize(new Dictionary<string, object> { ["game"] = game });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync("/api/launch", content);
            string raw = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            bool ok = resp.IsSuccessStatusCode && root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            string message = root.TryGetProperty("message", out var mp) ? (mp.GetString() ?? "") : "";
            return (ok, message);
        }
        catch (Exception ex)
        {
            return (false, "连不上本地后台：" + ex.Message);
        }
    }

    /// <summary>碎碎念 / 说梦话 / 配图说一句（服务端调 LLM；失败时调用方回落本地台词）。</summary>
    public async Task<(bool ok, string text, string image, bool noKey)> WhisperAsync(string kind, string? image, string game)
    {
        try
        {
            var body = new Dictionary<string, object> { ["kind"] = kind };
            if (!string.IsNullOrEmpty(image)) body["image"] = image;
            if (game is "stardew" or "sts2") body["game"] = game;
            string payload = JsonSerializer.Serialize(body);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync("/api/whisper", content);
            string raw = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            bool ok = resp.IsSuccessStatusCode && root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            if (ok)
            {
                string text = root.TryGetProperty("text", out var tp) ? (tp.GetString() ?? "") : "";
                string img = root.TryGetProperty("image", out var ip) && ip.ValueKind == JsonValueKind.String ? (ip.GetString() ?? "") : "";
                if (text.Length > 0) return (true, text, img, false);
            }
            bool noKey = root.TryGetProperty("code", out var c) && c.GetString() == "no_api_key";
            return (false, "", "", noKey);
        }
        catch
        {
            return (false, "", "", false);
        }
    }

    // ------------------------------------------------------------------
    // 解析 /api/state
    // ------------------------------------------------------------------

    internal static Snapshot? ParseSnapshot(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var s = new Snapshot { Reachable = true };
            s.Game = Str(r, "game") ?? "sts2";
            if (s.Game != "stardew") s.Game = "sts2";
            s.Mode = Str(r, "mode") ?? "offline";
            s.ModeLabel = Str(r, "modeLabel") ?? "";
            s.Thought = Str(r, "thought") ?? "";
            s.StatusLine = Str(r, "statusLine") ?? "";
            s.Paused = Bool(r, "paused");
            s.Enabled = !s.Paused;
            s.InWorld = Bool(r, "inWorld") || (s.Game == "sts2" && r.TryGetProperty("run", out var runEl) && runEl.ValueKind == JsonValueKind.Object);
            s.InCombat = Bool(r, "inCombat");

            // 时间戳新鲜度
            var ts = Str(r, "timestamp");
            if (DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            {
                s.Fresh = s.Mode != "offline" && Math.Abs((DateTimeOffset.Now - dt).TotalSeconds) <= 8;
            }

            if (r.TryGetProperty("task", out var task) && task.ValueKind == JsonValueKind.Object)
            {
                s.TaskLabel = Str(task, "label") ?? "";
                s.TaskDone = Int(task, "done");
                s.TaskTotal = Int(task, "total");
            }

            if (r.TryGetProperty("pet", out var pet) && pet.ValueKind == JsonValueKind.Object)
            {
                s.PetName = Str(pet, "name") ?? "大肥鱼";
                s.Level = Int(pet, "level", 1);
                s.Stage = Str(pet, "stage") ?? "小鱼苗";
                s.Fullness = Dbl(pet, "fullness", 72);
                s.Mood = Dbl(pet, "mood", 78);
            }

            if (r.TryGetProperty("controlFile", out var cf) && cf.ValueKind == JsonValueKind.Object)
            {
                s.FeedCounter = Int(cf, "feed");
                s.PetCounter = Int(cf, "pet");
                s.QuitCounter = Int(cf, "sdQuit");
                var c = s.Control;
                c.Enabled = !(cf.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False);
                c.Speed = Str(cf, "speed") ?? "normal";
                c.Character = Str(cf, "character") ?? "random";
                c.Ascension = Int(cf, "ascension");
                c.Restart = Int(cf, "restart");
                c.SdAutoLoad = BoolOr(cf, "sdAutoLoad", true);
                c.SdAutoBuy = BoolOr(cf, "sdAutoBuy", true);
                c.SdAutoAnimals = BoolOr(cf, "sdAutoAnimals", true);
                c.SdAutoForage = BoolOr(cf, "sdAutoForage", true);
                c.SdAutoClear = BoolOr(cf, "sdAutoClear", true);
                c.SdAutoFish = BoolOr(cf, "sdAutoFish", true);
                c.SdAutoWine = BoolOr(cf, "sdAutoWine", true);
                c.SdAutoMine = BoolOr(cf, "sdAutoMine", true);
                c.SdAutoStory = BoolOr(cf, "sdAutoStory", true);
                c.SdAutoQuests = BoolOr(cf, "sdAutoQuests", true);
                c.SdMaxTiles = Int(cf, "sdMaxTiles", 48);
            }
            if (r.TryGetProperty("service", out var svc) && svc.ValueKind == JsonValueKind.Object &&
                svc.TryGetProperty("games", out var games) && games.ValueKind == JsonValueKind.Object)
            {
                s.HasService = true;
                if (games.TryGetProperty("stardew", out var gsd) && gsd.ValueKind == JsonValueKind.Object)
                    s.FreshStardew = Bool(gsd, "fresh");
                if (games.TryGetProperty("sts2", out var gst) && gst.ValueKind == JsonValueKind.Object)
                    s.FreshSts2 = Bool(gst, "fresh");
            }
            if (!s.HasService)
            {
                s.FreshStardew = s.Game == "stardew" && s.Fresh;
                s.FreshSts2 = s.Game == "sts2" && s.Fresh;
            }

            if (s.Game == "stardew")
            {
                if (r.TryGetProperty("calendar", out var cal) && cal.ValueKind == JsonValueKind.Object)
                {
                    s.Year = Int(cal, "year", 1);
                    s.Day = Int(cal, "day", 1);
                    s.SeasonLabel = Str(cal, "seasonLabel") ?? "春季";
                    s.Time = Str(cal, "time") ?? "06:00";
                    s.WeatherLabel = Str(cal, "weatherLabel") ?? "晴天";
                    s.WeatherEmoji = Str(cal, "weatherEmoji") ?? "☀️";
                    s.WeekLabel = Str(cal, "dayOfWeekLabel") ?? "";
                }
                if (r.TryGetProperty("player", out var pl) && pl.ValueKind == JsonValueKind.Object)
                {
                    s.Money = Int(pl, "money");
                    s.Energy = Int(pl, "energy");
                    s.MaxEnergy = Int(pl, "maxEnergy", 270);
                    s.LocationLabel = Str(pl, "locationLabel") ?? "农场";
                }
            }
            else
            {
                s.Enabled = Bool(cf: r, "enabled");
                if (r.TryGetProperty("run", out var run) && run.ValueKind == JsonValueKind.Object)
                {
                    s.ActName = Str(run, "actName") ?? "";
                    s.RoomLabel = Str(run, "roomLabel") ?? "";
                    s.CharacterName = Str(run, "characterName") ?? "";
                    s.Floor = Int(run, "floor");
                    s.Hp = Int(run, "hp");
                    s.MaxHp = Int(run, "maxHp");
                    s.Gold = Int(run, "gold");
                }
            }

            if (r.TryGetProperty("lastEvents", out var evs) && evs.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in evs.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var item = new EventItem
                    {
                        Time = Str(e, "time") ?? "",
                        Kind = Str(e, "kind") ?? "",
                        Text = Str(e, "text") ?? "",
                        Major = Bool(e, "major"),
                    };
                    s.Events.Add(item);
                    if (s.Events.Count >= 20) break;
                }
            }
            s.TopMajor = s.Events.FirstOrDefault(e => e.Major);
            s.TopMajorKey = s.TopMajor == null ? "" : $"{s.Game}|{s.TopMajor.Time}|{s.TopMajor.Kind}|{s.TopMajor.Text}";
            if (r.TryGetProperty("computer", out var cu) && cu.ValueKind == JsonValueKind.Object)
            {
                s.ComputerActive = Bool(cu, "active");
                s.ComputerStatus = Str(cu, "status") ?? "";
                s.ComputerMessage = Str(cu, "message") ?? "";
                s.ComputerLastCommand = Str(cu, "lastCommand") ?? "";
                s.ComputerStep = Int(cu, "step");
                s.ComputerMaxSteps = Int(cu, "maxSteps");
                s.ComputerDoneCount = Int(cu, "doneCount");
            }
            return s;
        }
        catch
        {
            return null;
        }
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && v.GetString() == "true"));

    private static bool BoolOr(JsonElement o, string name, bool def)
    {
        if (!o.TryGetProperty(name, out var v)) return def;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        return def;
    }

    private static bool Bool(JsonElement cf, string name, bool _ = false) => Bool(cf, name);

    private static int Int(JsonElement o, string name, int def = 0)
    {
        if (!o.TryGetProperty(name, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return (int)Math.Round(d);
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
        return def;
    }

    private static double Dbl(JsonElement o, string name, double def = 0)
    {
        if (!o.TryGetProperty(name, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) return s;
        return def;
    }

    public void Dispose()
    {
        try { _http.Dispose(); } catch { }
        try
        {
            if (_ownedServer != null && !_ownedServer.HasExited)
            {
                _ownedServer.Kill(entireProcessTree: true);
            }
        }
        catch { }
    }
}
