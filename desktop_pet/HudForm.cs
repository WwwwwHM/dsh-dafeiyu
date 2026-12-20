using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;

namespace Dafeiyu.Pet;

/// <summary>
/// 大肥鱼悬浮控制条：一个不抢焦点、始终置顶的小面板，同时支持「星露谷物语」与「杀戮尖塔 2」两个模式：
/// 显示当前实况，提供暂停/继续、结束游戏（星露谷）/ 重开一局（尖塔 2）、启动游戏，
/// 以及速度、自动开关（买种子/照顾动物/采集砍树/清理开垦/自动钓鱼/自动酿酒）、最多耕地、角色、进阶等调整项。
/// 通过本地后台 /api/control、/api/restart、/api/quit、/api/launch 与两个 Mod 通信。
/// </summary>
internal sealed class HudForm : Form
{
    private const int FullW = 392;
    private const int CollapsedW = 304;
    private const int CollapsedH = 38;
    private const int Pad = 12;
    private const int Radius = 14;

    private static readonly Color C_bg = Color.FromArgb(7, 30, 44);
    private static readonly Color C_panel = Color.FromArgb(14, 44, 62);
    private static readonly Color C_panelBorder = Color.FromArgb(46, 86, 104);
    private static readonly Color C_hover = Color.FromArgb(24, 62, 82);
    private static readonly Color C_cyan = Color.FromArgb(102, 227, 212);
    private static readonly Color C_cyanDim = Color.FromArgb(150, 208, 204);
    private static readonly Color C_border = Color.FromArgb(210, 92, 196, 186);
    private static readonly Color C_text = Color.FromArgb(245, 248, 252);
    private static readonly Color C_sub = Color.FromArgb(158, 192, 210);
    private static readonly Color C_muted = Color.FromArgb(106, 138, 156);
    private static readonly Color C_green = Color.FromArgb(112, 231, 145);
    private static readonly Color C_amber = Color.FromArgb(255, 196, 96);
    private static readonly Color C_danger = Color.FromArgb(255, 150, 132);
    private static readonly Color C_primary = Color.FromArgb(102, 227, 212);
    private static readonly Color C_primaryHover = Color.FromArgb(142, 240, 228);
    private static readonly Color C_tabSel = Color.FromArgb(22, 80, 92);
    private static readonly Color C_chipOn = Color.FromArgb(24, 86, 94);
    private static readonly Color C_primaryText = Color.FromArgb(6, 26, 32);

    private sealed class Hit
    {
        public Rectangle R;
        public string Kind = "";
        public string Arg = "";
        public string Label = "";
        public string Style = "button"; // icon / tab / button / chip / char / segment / step
        public string Icon = "";        // pause / play / stop / restart / launch
        public bool Disabled;
        public bool Selected;
        public bool AwaitingConfirm;
        public bool Hover;
        public bool HasDot;
        public bool DotOn;
    }

    private sealed class MenuEntry
    {
        public string Key = "";
        public string Label = "";
    }

    private sealed class StepEntry
    {
        public string Key = "";
        public string Label = "";
    }

    private static readonly MenuEntry[] Speeds =
    {
        new() { Key = "relaxed", Label = "悠闲" },
        new() { Key = "normal", Label = "正常" },
        new() { Key = "fast", Label = "快速" },
        new() { Key = "turbo", Label = "极速" },
    };

    private static readonly MenuEntry[] StardewToggles =
    {
        new() { Key = "sdAutoBuy", Label = "买种子" },
        new() { Key = "sdAutoAnimals", Label = "照顾动物" },
        new() { Key = "sdAutoForage", Label = "采集砍树" },
        new() { Key = "sdAutoClear", Label = "清理开垦" },
        new() { Key = "sdAutoFish", Label = "自动钓鱼" },
        new() { Key = "sdAutoWine", Label = "自动酿酒" },
        new() { Key = "sdAutoMine", Label = "自动下矿" },
        new() { Key = "sdAutoStory", Label = "推进主线" },
        new() { Key = "sdAutoQuests", Label = "自动任务" },
    };

    private static readonly MenuEntry[] Sts2Characters =
    {
        new() { Key = "random", Label = "随机" },
        new() { Key = "ironclad", Label = "铁甲战士" },
        new() { Key = "silent", Label = "静默猎手" },
        new() { Key = "defect", Label = "故障机器人" },
        new() { Key = "regent", Label = "储君" },
        new() { Key = "necrobinder", Label = "亡灵契约师" },
    };

    private readonly ApiClient _api;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 300 };

    private readonly Font _fTitle = new("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    private readonly Font _fBtn = new("Microsoft YaHei UI", 9.25f, FontStyle.Bold);
    private readonly Font _fTab = new("Microsoft YaHei UI", 9.25f, FontStyle.Bold);
    private readonly Font _fStatus = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    private readonly Font _fSub = new("Microsoft YaHei UI", 8.25f, FontStyle.Regular);
    private readonly Font _fChip = new("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
    private readonly Font _fSmall = new("Microsoft YaHei UI", 8f, FontStyle.Bold);
    private readonly Font _fTiny = new("Microsoft YaHei UI", 7.25f, FontStyle.Bold);

    private readonly StringFormat _sfLeft = new(StringFormat.GenericTypographic)
    { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
    private readonly StringFormat _sfCenter = new(StringFormat.GenericTypographic)
    { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
    private readonly StringFormat _sfRight = new(StringFormat.GenericTypographic)
    { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };

    private Snapshot _snap = new();
    private string _tab = "stardew";
    private string _lastAutoGame = "";
    private bool _visiblePref = true;
    private bool _collapsed;
    private bool _shuttingDown;
    private bool _refreshing;
    private bool _busy;

    private string _pendingConfirm = "";
    private double _confirmUntilMs;
    private string _toast = "";
    private bool _toastOk = true;
    private double _toastUntilMs;
    private double _lastTopMs;

    private bool _moving;
    private Point _moveStartCursor;
    private Point _moveStartLoc;
    private Point _lastMousePos;
    private bool _mouseInside;
    private string _hoverSig = "";

    // 布局
    private readonly List<Hit> _hits = new();
    private Rectangle _rcTitle, _rcStatus, _rcSection, _rcSpeedLabel, _rcCharsLabel, _rcRow2Label, _rcRow2Value, _rcFooter;
    private string _statusLine1 = "", _statusLine2 = "", _titleText = "大肥鱼控制台";
    private Color _statusDot = C_muted;
    private string _row2ValueText = "";
    private string _footerText = "";
    private Color _footerColor = C_muted;

    public HudForm(ApiClient api)
    {
        _api = api;
        Text = "大肥鱼悬浮控制条";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Default;
        DoubleBuffered = true;
        BackColor = C_bg;
        LoadHudState();
        _poll.Tick += async (_, _) => await OnPollTickAsync();
    }

    public bool VisiblePref => _visiblePref;
    public bool IsHudVisible => Visible && !_shuttingDown;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _poll.Start();
        _ = RefreshAsync();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _poll.Stop();
        _poll.Dispose();
        foreach (var f in new[] { _fTitle, _fBtn, _fTab, _fStatus, _fSub, _fChip, _fSmall, _fTiny })
        { try { f.Dispose(); } catch { } }
        base.OnFormClosed(e);
    }

    // =====================================================================
    // 显示 / 隐藏 / 位置持久化
    // =====================================================================

    private void LoadHudState()
    {
        _visiblePref = true;
        _collapsed = false;
        bool hasPos = false;
        int x = 0, y = 0;
        try
        {
            if (File.Exists(Paths.HudStateFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.HudStateFile));
                var r = doc.RootElement;
                if (r.TryGetProperty("visible", out var vp) && vp.ValueKind == JsonValueKind.False) _visiblePref = false;
                if (r.TryGetProperty("collapsed", out var cp) && cp.ValueKind == JsonValueKind.True) _collapsed = true;
                if (r.TryGetProperty("tab", out var tp) && tp.ValueKind == JsonValueKind.String)
                {
                    string t = tp.GetString() ?? "";
                    if (t == "stardew" || t == "sts2") _tab = t;
                }
                if (r.TryGetProperty("x", out var xp) && xp.ValueKind == JsonValueKind.Number &&
                    r.TryGetProperty("y", out var yp) && yp.ValueKind == JsonValueKind.Number)
                {
                    x = xp.GetInt32(); y = yp.GetInt32(); hasPos = true;
                }
            }
        }
        catch { }
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        if (!hasPos)
        {
            x = area.Left + (area.Width - FullW) / 2;
            y = area.Top + 10;
        }
        var vs = SystemInformation.VirtualScreen;
        x = Math.Clamp(x, vs.Left - FullW + 80, vs.Right - 80);
        y = Math.Clamp(y, vs.Top, vs.Bottom - 48);
        Location = new Point(x, y);
        RebuildLayout();
    }

    private void SaveHudState()
    {
        try
        {
            Directory.CreateDirectory(Paths.DataDir);
            var json = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["x"] = Location.X,
                ["y"] = Location.Y,
                ["collapsed"] = _collapsed,
                ["visible"] = _visiblePref,
                ["tab"] = _tab,
            });
            File.WriteAllText(Paths.HudStateFile, json, new System.Text.UTF8Encoding(false));
        }
        catch { }
    }

    public void ShowHud()
    {
        if (_shuttingDown) return;
        _visiblePref = true;
        if (!Visible)
        {
            RebuildLayout();
            Show();
            _poll.Start();
            _ = RefreshAsync();
        }
        try { Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); } catch { }
        _lastTopMs = _clock.Elapsed.TotalMilliseconds;
        SaveHudState();
    }

    /// <summary>用户主动隐藏（点控制条 ✕ 或桌宠菜单切换）：记住隐藏状态，下次启动也保持隐藏。</summary>
    public void HideHud()
    {
        _visiblePref = false;
        _pendingConfirm = "";
        _poll.Stop();
        if (Visible) Hide();
        SaveHudState();
    }

    /// <summary>桌宠退出时调用：保存当前位置/收起状态（不改变用户的显示偏好），并销毁窗口。</summary>
    public void Shutdown()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        try { _poll.Stop(); } catch { }
        try { SaveHudState(); } catch { }
        try { Close(); } catch { }
    }

    // =====================================================================
    // 轮询后台实况
    // =====================================================================

    private async Task OnPollTickAsync()
    {
        if (!Visible) return;
        double now = _clock.Elapsed.TotalMilliseconds;
        if (now - _lastTopMs > 1600)
        {
            _lastTopMs = now;
            try { Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); } catch { }
        }
        if (_pendingConfirm.Length > 0 && now >= _confirmUntilMs)
        {
            _pendingConfirm = "";
            RebuildLayout();
            Invalidate();
        }
        if (_toast.Length > 0 && now >= _toastUntilMs)
        {
            _toast = "";
            RebuildLayout();
            Invalidate();
        }
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            Snapshot? s = null;
            try { s = await _api.FetchStateAsync(); } catch { }
            _snap = s ?? new Snapshot { Reachable = false };
            ApplyAutoTab();
            if (!IsDisposed && Visible)
            {
                RebuildLayout();
                Invalidate();
            }
        }
        finally { _refreshing = false; }
    }

    private void ApplyAutoTab()
    {
        string auto = _snap.Game == "sts2" ? "sts2" : "stardew";
        if (_lastAutoGame.Length == 0)
        {
            _lastAutoGame = auto;
            if (_snap.Reachable) _tab = auto;
        }
        else if (auto != _lastAutoGame)
        {
            _lastAutoGame = auto;
            if (_snap.Reachable) _tab = auto;
        }
    }

    // =====================================================================
    // 状态辅助
    // =====================================================================

    private bool Reachable => _snap.Reachable;
    private bool FreshStardew => _snap.HasService ? _snap.FreshStardew : (_snap.Game == "stardew" && _snap.Fresh);
    private bool FreshSts2 => _snap.HasService ? _snap.FreshSts2 : (_snap.Game == "sts2" && _snap.Fresh);
    private bool FreshSelected => _tab == "stardew" ? FreshStardew : FreshSts2;
    private string GameLabel => _tab == "stardew" ? "星露谷" : "尖塔 2";

    private bool GetToggle(string key)
    {
        var c = _snap.Control;
        return key switch
        {
            "sdAutoLoad" => c.SdAutoLoad,
            "sdAutoBuy" => c.SdAutoBuy,
            "sdAutoAnimals" => c.SdAutoAnimals,
            "sdAutoForage" => c.SdAutoForage,
            "sdAutoClear" => c.SdAutoClear,
            "sdAutoFish" => c.SdAutoFish,
            "sdAutoWine" => c.SdAutoWine,
            "sdAutoMine" => c.SdAutoMine,
            "sdAutoStory" => c.SdAutoStory,
            "sdAutoQuests" => c.SdAutoQuests,
            _ => false,
        };
    }

    private void ApplyLocalPatch(Dictionary<string, object?> patch)
    {
        var c = _snap.Control;
        foreach (var kv in patch)
        {
            bool b = kv.Value is bool bv && bv;
            int iv = kv.Value is int i ? i : 0;
            switch (kv.Key)
            {
                case "enabled": c.Enabled = b; break;
                case "speed": c.Speed = kv.Value?.ToString() ?? "normal"; break;
                case "character": c.Character = kv.Value?.ToString() ?? "random"; break;
                case "ascension": c.Ascension = iv; break;
                case "sdMaxTiles": c.SdMaxTiles = iv; break;
                case "sdAutoLoad": c.SdAutoLoad = b; break;
                case "sdAutoBuy": c.SdAutoBuy = b; break;
                case "sdAutoAnimals": c.SdAutoAnimals = b; break;
                case "sdAutoForage": c.SdAutoForage = b; break;
                case "sdAutoClear": c.SdAutoClear = b; break;
                case "sdAutoFish": c.SdAutoFish = b; break;
                case "sdAutoWine": c.SdAutoWine = b; break;
                case "sdAutoMine": c.SdAutoMine = b; break;
                case "sdAutoStory": c.SdAutoStory = b; break;
                case "sdAutoQuests": c.SdAutoQuests = b; break;
            }
        }
    }

    private void ShowToast(bool ok, string text)
    {
        _toast = Shorten(text, 46);
        _toastOk = ok;
        _toastUntilMs = _clock.Elapsed.TotalMilliseconds + 3200;
    }

    private static string Shorten(string text, int max)
    {
        text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length <= max ? text : text[..max] + "…";
    }

    private void ClearConfirm() { _pendingConfirm = ""; _confirmUntilMs = 0; }

    // =====================================================================
    // 布局
    // =====================================================================

    private void ApplyWindowSize(int w, int h)
    {
        if (Width == w && Height == h && Region != null) return;
        Size = new Size(w, h);
        using var path = RoundedPath(new RectangleF(0, 0, w, h), Radius);
        var old = Region;
        Region = new Region(path);
        try { old?.Dispose(); } catch { }
    }

    private void RebuildLayout()
    {
        _hits.Clear();
        double now = _clock.Elapsed.TotalMilliseconds;
        bool confirming = _pendingConfirm.Length > 0 && now < _confirmUntilMs;
        if (_pendingConfirm.Length > 0 && now >= _confirmUntilMs) _pendingConfirm = "";

        bool freshSd = FreshStardew;
        bool freshSts = FreshSts2;
        bool freshSel = _tab == "stardew" ? freshSd : freshSts;
        bool snapIsTab = _snap.Reachable && _snap.Game == _tab;

        if (_collapsed)
        {
            int w = CollapsedW, h = CollapsedH;
            _titleText = "";
            if (!Reachable) { _statusLine1 = "大肥鱼 · 连不上后台"; _statusDot = C_muted; }
            else
            {
                string mode = snapIsTab && freshSel ? (string.IsNullOrWhiteSpace(_snap.ModeLabel) ? _snap.Mode : _snap.ModeLabel) : (freshSel ? "运行中" : "未连接");
                if (snapIsTab && freshSel && !_snap.Control.Enabled) mode += "（已暂停）";
                _statusLine1 = $"大肥鱼 · {GameLabel} · {mode}";
                _statusDot = freshSel ? (_snap.Control.Enabled ? C_green : C_amber) : C_muted;
            }
            _hits.Add(new Hit { R = new Rectangle(0, 0, w, h), Kind = "expand", Style = "expand" });
            ApplyWindowSize(w, h);
            ComputeHover();
            return;
        }

        int W = FullW;
        int innerW = W - Pad * 2;
        int x0 = Pad, y = Pad;

        if (!Reachable)
        {
            _statusLine1 = "连不上本地后台";
            _statusLine2 = "请确认 fish_tank/server.py 正在运行";
            _statusDot = C_muted;
        }
        else if (freshSel && snapIsTab)
        {
            string mode = string.IsNullOrWhiteSpace(_snap.ModeLabel) ? _snap.Mode : _snap.ModeLabel;
            string task = _snap.TaskDone > 0 && _snap.TaskTotal > 0 ? $" {_snap.TaskDone}/{_snap.TaskTotal}" : "";
            string paused = _snap.Control.Enabled ? "" : " · 已暂停";
            if (_tab == "stardew")
            {
                _statusLine1 = $"{mode}{task} · {_snap.SeasonLabel}{_snap.Day}日 {_snap.Time}{paused}";
                _statusLine2 = $"体力 {_snap.Energy}/{_snap.MaxEnergy} · {_snap.Money} 金 · " +
                    (string.IsNullOrWhiteSpace(_snap.Thought) ? _snap.StatusLine : _snap.Thought);
            }
            else
            {
                string act = string.IsNullOrWhiteSpace(_snap.ActName) ? "爬塔中" : _snap.ActName;
                string room = string.IsNullOrWhiteSpace(_snap.RoomLabel) ? "" : " · " + _snap.RoomLabel;
                _statusLine1 = $"{mode}{task} · {act} 第{_snap.Floor}层{room}{paused}";
                _statusLine2 = $"HP {_snap.Hp}/{_snap.MaxHp} · {_snap.Gold} 金 · " +
                    (string.IsNullOrWhiteSpace(_snap.Thought) ? _snap.StatusLine : _snap.Thought);
            }
            _statusDot = _snap.Control.Enabled ? C_green : C_amber;
        }
        else if (freshSel)
        {
            _statusLine1 = GameLabel + " 正在运行";
            _statusLine2 = "切换到这一页可以调整它的自动设置";
            _statusDot = _snap.Control.Enabled ? C_green : C_amber;
        }
        else
        {
            _statusLine1 = "未检测到" + GameLabel;
            _statusLine2 = "点下方「启动游戏」让鱼鱼打开它";
            _statusDot = Color.FromArgb(126, 148, 164);
        }

        // 标题栏
        int headerH = 26;
        _titleText = "大肥鱼控制台";
        _rcTitle = new Rectangle(x0, y, innerW - 66, headerH);
        _hits.Add(new Hit { R = new Rectangle(W - Pad - 24 - 4 - 24, y + 1, 24, 24), Kind = "collapse", Style = "icon" });
        _hits.Add(new Hit { R = new Rectangle(W - Pad - 24, y + 1, 24, 24), Kind = "close", Style = "icon" });
        y += headerH + 6;

        // 模式页签
        int tabH = 30;
        int tabW = (innerW - 6) / 2;
        _hits.Add(new Hit
        {
            R = new Rectangle(x0, y, tabW, tabH), Kind = "tab", Arg = "stardew", Label = "星露谷", Style = "tab",
            Selected = _tab == "stardew", HasDot = true, DotOn = freshSd && Reachable,
        });
        _hits.Add(new Hit
        {
            R = new Rectangle(x0 + tabW + 6, y, innerW - tabW - 6, tabH), Kind = "tab", Arg = "sts2", Label = "尖塔 2", Style = "tab",
            Selected = _tab == "sts2", HasDot = true, DotOn = freshSts && Reachable,
        });
        y += tabH + 8;

        // 实况框
        _rcStatus = new Rectangle(x0, y, innerW, 50);
        y += 50 + 8;

        // 主按钮：暂停/继续、结束游戏/重开一局、启动游戏
        int btnH = 36;
        int wPause = 134, wQuit = 128, wLaunch = innerW - 134 - 128 - 12;
        bool isPaused = Reachable && !_snap.Control.Enabled;
        string verb = _tab == "stardew" ? "种田" : "爬塔";
        _hits.Add(new Hit
        {
            R = new Rectangle(x0, y, wPause, btnH), Kind = "pause", Label = isPaused ? "继续" + verb : "暂停" + verb,
            Icon = isPaused ? "play" : "pause", Style = "primary", Disabled = !Reachable,
        });
        if (_tab == "stardew")
        {
            bool awaitQ = confirming && _pendingConfirm == "quit";
            _hits.Add(new Hit
            {
                R = new Rectangle(x0 + wPause + 6, y, wQuit, btnH), Kind = "quit",
                Label = awaitQ ? "确认结束？" : "结束游戏", Icon = "stop", Style = "danger",
                Disabled = !Reachable || !freshSd, AwaitingConfirm = awaitQ,
            });
        }
        else
        {
            bool awaitR = confirming && _pendingConfirm == "restart";
            _hits.Add(new Hit
            {
                R = new Rectangle(x0 + wPause + 6, y, wQuit, btnH), Kind = "restart",
                Label = awaitR ? "确认重开？" : "重开一局", Icon = "restart", Style = "danger",
                Disabled = !Reachable || !freshSts, AwaitingConfirm = awaitR,
            });
        }
        _hits.Add(new Hit
        {
            R = new Rectangle(x0 + wPause + 6 + wQuit + 6, y, wLaunch, btnH), Kind = "launch",
            Label = freshSel ? "运行中" : "启动游戏", Icon = freshSel ? "dot" : "launch",
            Style = freshSel ? "buttonOff" : "button", Disabled = !Reachable || freshSel,
        });
        y += btnH + 10;

        // 其他调整
        _rcSection = new Rectangle(x0, y, innerW, 16);
        y += 16 + 4;

        // 速度
        int rowH = 30;
        int labelW = 66;
        _rcSpeedLabel = new Rectangle(x0, y, labelW, rowH - 2);
        int segX = x0 + labelW + 4;
        int segGap = 4;
        int segW = (x0 + innerW - segX - segGap * 3) / 4;
        for (int i = 0; i < Speeds.Length; i++)
        {
            var sp = Speeds[i];
            _hits.Add(new Hit
            {
                R = new Rectangle(segX + i * (segW + segGap), y, segW, rowH - 2), Kind = "speed", Arg = sp.Key, Label = sp.Label,
                Style = "segment", Selected = string.Equals(_snap.Control.Speed, sp.Key, StringComparison.OrdinalIgnoreCase), Disabled = !Reachable,
            });
        }
        y += rowH + 4;

        int chipH = 28;
        if (_tab == "stardew")
        {
            // 自动开关：2 列 × N 行（买种子/照顾动物/采集砍树/清理开垦/自动钓鱼/自动酿酒/自动下矿）
            int colGap = 6, rowGap = 4;
            int chipW = (innerW - colGap) / 2;
            for (int i = 0; i < StardewToggles.Length; i++)
            {
                var t = StardewToggles[i];
                int col = i % 2, row = i / 2;
                _hits.Add(new Hit
                {
                    R = new Rectangle(x0 + col * (chipW + colGap), y + row * (chipH + rowGap), chipW, chipH),
                    Kind = "chip", Arg = t.Key, Label = t.Label, Style = "chip",
                    Selected = GetToggle(t.Key), Disabled = !Reachable,
                });
            }
            int toggleRows = (StardewToggles.Length + 1) / 2;
            y += toggleRows * chipH + (toggleRows - 1) * rowGap + 6;

            // 最多耕地
            _rcRow2Label = new Rectangle(x0, y, 130, rowH - 2);
            int stepW = 28;
            int plusX = x0 + innerW - stepW;
            int valW = 68;
            int valX = plusX - 4 - valW;
            int minusX = valX - 4 - stepW;
            _hits.Add(new Hit { R = new Rectangle(minusX, y, stepW, stepW), Kind = "minus", Style = "step", Disabled = !Reachable || _snap.Control.SdMaxTiles <= 8 });
            _hits.Add(new Hit { R = new Rectangle(plusX, y, stepW, stepW), Kind = "plus", Style = "step", Disabled = !Reachable || _snap.Control.SdMaxTiles >= 120 });
            _rcRow2Value = new Rectangle(valX, y, valW, stepW);
            _row2ValueText = Math.Clamp(_snap.Control.SdMaxTiles, 8, 120) + " 格";
            y += stepW + 8;
        }
        else
        {
            // 角色：3 列 × 2 行
            _rcCharsLabel = new Rectangle(x0, y, innerW, 16);
            y += 16 + 2;
            int colGap = 4, rowGap = 4;
            int chipW = (innerW - colGap * 2) / 3;
            for (int i = 0; i < Sts2Characters.Length; i++)
            {
                var ch = Sts2Characters[i];
                int col = i % 3, row = i / 3;
                _hits.Add(new Hit
                {
                    R = new Rectangle(x0 + col * (chipW + colGap), y + row * (chipH + rowGap), chipW, chipH),
                    Kind = "char", Arg = ch.Key, Label = ch.Label, Style = "char",
                    Selected = string.Equals(_snap.Control.Character, ch.Key, StringComparison.OrdinalIgnoreCase), Disabled = !Reachable,
                });
            }
            y += 2 * chipH + rowGap + 8;

            // 进阶等级
            _rcRow2Label = new Rectangle(x0, y, 130, rowH - 2);
            int stepW = 28;
            int plusX = x0 + innerW - stepW;
            int valW = 68;
            int valX = plusX - 4 - valW;
            int minusX = valX - 4 - stepW;
            _hits.Add(new Hit { R = new Rectangle(minusX, y, stepW, stepW), Kind = "minus", Style = "step", Disabled = !Reachable || _snap.Control.Ascension <= 0 });
            _hits.Add(new Hit { R = new Rectangle(plusX, y, stepW, stepW), Kind = "plus", Style = "step", Disabled = !Reachable || _snap.Control.Ascension >= 20 });
            _rcRow2Value = new Rectangle(valX, y, valW, stepW);
            _row2ValueText = Math.Clamp(_snap.Control.Ascension, 0, 20) + " / 20";
            y += stepW + 8;
        }

        // 底部提示 / Toast
        _rcFooter = new Rectangle(x0, y, innerW, 16);
        if (now < _toastUntilMs && _toast.Length > 0)
        {
            _footerText = _toast;
            _footerColor = _toastOk ? C_green : C_danger;
        }
        else
        {
            _footerText = "拖动面板可移动 · 修改马上生效";
            _footerColor = C_muted;
        }
        y += 16 + Pad;
        ApplyWindowSize(W, y);
        ComputeHover();
    }

    private void ComputeHover()
    {
        Hit? hover = null;
        if (_mouseInside)
        {
            for (int i = _hits.Count - 1; i >= 0; i--)
                if (_hits[i].R.Contains(_lastMousePos)) { hover = _hits[i]; break; }
        }
        _hoverSig = hover == null ? "" : hover.Kind + "|" + hover.Arg;
        if (hover != null) hover.Hover = true;
    }

    // =====================================================================
    // 交互
    // =====================================================================

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        RebuildLayout();
        if (_collapsed)
        {
            _collapsed = false;
            SaveHudState();
            RebuildLayout();
            Invalidate();
            return;
        }
        Hit? hit = null;
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].R.Contains(e.Location)) { hit = _hits[i]; break; }
        if (hit != null)
        {
            _ = OnHitAsync(hit);
            return;
        }
        _moving = true;
        _moveStartCursor = Cursor.Position;
        _moveStartLoc = Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_moving)
        {
            var cur = Cursor.Position;
            var vs = SystemInformation.VirtualScreen;
            int nx = _moveStartLoc.X + (cur.X - _moveStartCursor.X);
            int ny = _moveStartLoc.Y + (cur.Y - _moveStartCursor.Y);
            nx = Math.Clamp(nx, vs.Left - Width + 90, vs.Right - 90);
            ny = Math.Clamp(ny, vs.Top, vs.Bottom - 44);
            Location = new Point(nx, ny);
            return;
        }
        _lastMousePos = e.Location;
        _mouseInside = true;
        string before = _hoverSig;
        RebuildLayout();
        if (before != _hoverSig || _collapsed) Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouseInside = false;
        if (_hoverSig.Length > 0) { _hoverSig = ""; if (!_collapsed) RebuildLayout(); Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_moving)
        {
            _moving = false;
            if (Capture) Capture = false;
            SaveHudState();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _moving)
        {
            _moving = false;
            SaveHudState();
        }
    }

    private async Task OnHitAsync(Hit hit)
    {
        if (hit.Disabled) return;
        if (hit.Kind != "quit" && hit.Kind != "restart") ClearConfirm();
        switch (hit.Kind)
        {
            case "collapse":
                _collapsed = true;
                ClearConfirm();
                SaveHudState();
                RebuildLayout();
                Invalidate();
                break;
            case "close":
                HideHud();
                break;
            case "tab":
                if (hit.Arg != _tab)
                {
                    _tab = hit.Arg;
                    ClearConfirm();
                    RebuildLayout();
                    Invalidate();
                }
                break;
            case "pause":
                if (_busy) return;
                await DoControlAsync(new Dictionary<string, object?> { ["enabled"] = !_snap.Control.Enabled },
                    !_snap.Control.Enabled ? "已继续自动游玩～" : "已暂停自动游玩～");
                break;
            case "quit":
            case "restart":
                await HandleConfirmAsync(hit.Kind);
                break;
            case "launch":
                await DoLaunchAsync();
                break;
            case "speed":
                if (_busy) return;
                await DoControlAsync(new Dictionary<string, object?> { ["speed"] = hit.Arg }, "速度已切换为「" + hit.Label + "」");
                break;
            case "chip":
                if (_busy) return;
                {
                    bool cur = GetToggle(hit.Arg);
                    await DoControlAsync(new Dictionary<string, object?> { [hit.Arg] = !cur },
                        (!cur ? "已开启「" : "已关闭「") + hit.Label + "」");
                }
                break;
            case "char":
                if (_busy) return;
                await DoControlAsync(new Dictionary<string, object?> { ["character"] = hit.Arg }, "下局角色已设为「" + hit.Label + "」");
                break;
            case "minus":
            case "plus":
                if (_busy) return;
                {
                    int dir = hit.Kind == "plus" ? 1 : -1;
                    if (_tab == "stardew")
                    {
                        int v = Math.Clamp(_snap.Control.SdMaxTiles + dir * 8, 8, 120);
                        if (v != _snap.Control.SdMaxTiles)
                            await DoControlAsync(new Dictionary<string, object?> { ["sdMaxTiles"] = v }, $"最多耕地已设为 {v} 格");
                    }
                    else
                    {
                        int v = Math.Clamp(_snap.Control.Ascension + dir, 0, 20);
                        if (v != _snap.Control.Ascension)
                            await DoControlAsync(new Dictionary<string, object?> { ["ascension"] = v }, $"进阶等级已设为 {v}");
                    }
                }
                break;
        }
    }

    private async Task DoControlAsync(Dictionary<string, object?> patch, string okMsg)
    {
        _busy = true;
        try
        {
            bool ok = await _api.SetControlAsync(patch);
            if (ok) ApplyLocalPatch(patch);
            ShowToast(ok, ok ? okMsg : "操作失败：连不上本地后台");
            RebuildLayout();
            Invalidate();
            if (ok) await RefreshAsync();
        }
        finally
        {
            _busy = false;
            if (!IsDisposed && Visible) { RebuildLayout(); Invalidate(); }
        }
    }

    private async Task HandleConfirmAsync(string kind)
    {
        if (_busy) return;
        double now = _clock.Elapsed.TotalMilliseconds;
        if (_pendingConfirm == kind && now < _confirmUntilMs)
        {
            ClearConfirm();
            _busy = true;
            try
            {
                if (kind == "quit")
                {
                    bool ok = await _api.QuitGameAsync();
                    ShowToast(ok, ok ? "已让鱼鱼回家睡觉存档，醒来后安全退出游戏～" : "操作失败：连不上本地后台");
                }
                else
                {
                    bool ok = await _api.RestartRunAsync();
                    ShowToast(ok, ok ? "已安排下一局重新开局～" : "操作失败：连不上本地后台");
                }
                if (!IsDisposed && Visible) { RebuildLayout(); Invalidate(); }
                await Task.Delay(120);
                await RefreshAsync();
            }
            finally { _busy = false; if (!IsDisposed && Visible) { RebuildLayout(); Invalidate(); } }
        }
        else
        {
            _pendingConfirm = kind;
            _confirmUntilMs = now + 3500;
            ShowToast(true, kind == "quit" ? "再点一次「结束游戏」确认（3 秒内有效）" : "再点一次「重开一局」确认（3 秒内有效）");
            RebuildLayout();
            Invalidate();
        }
    }

    private async Task DoLaunchAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            string game = _tab == "stardew" ? "stardew" : "sts2";
            ShowToast(true, "正在启动" + GameLabel + "…");
            RebuildLayout();
            Invalidate();
            var (ok, message) = await _api.LaunchGameAsync(game);
            string msg = string.IsNullOrWhiteSpace(message) ? (ok ? "已发送启动指令～" : "启动失败") : message;
            ShowToast(ok, Shorten(msg, 42));
            RebuildLayout();
            Invalidate();
            await Task.Delay(400);
            await RefreshAsync();
        }
        finally
        {
            _busy = false;
            if (!IsDisposed && Visible) { RebuildLayout(); Invalidate(); }
        }
    }

    // =====================================================================
    // 绘制
    // =====================================================================

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        RebuildLayout();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(C_bg);

        if (_collapsed) { PaintCollapsed(g); return; }

        using (var border = new Pen(C_border, 1.4f))
            DrawRound(g, border, new RectangleF(0.7f, 0.7f, FullW - 1.4f, Height - 1.4f), Radius);

        DrawString(g, _titleText, _fTitle, C_text, _rcTitle, _sfLeft);

        // 实况框
        FillRound(g, C_panel, _rcStatus, 10f);
        using (var pb = new Pen(C_panelBorder, 1f)) DrawRound(g, pb, _rcStatus, 10f);
        using (var dot = new SolidBrush(_statusDot))
            g.FillEllipse(dot, _rcStatus.X + 12, _rcStatus.Y + 15, 8, 8);
        DrawString(g, Ellipsize(g, _statusLine1, _fStatus, _rcStatus.Width - 42, _sfLeft), _fStatus, C_text,
            new RectangleF(_rcStatus.X + 26, _rcStatus.Y + 3, _rcStatus.Width - 36, 24), _sfLeft);
        DrawString(g, Ellipsize(g, _statusLine2, _fSub, _rcStatus.Width - 42, _sfLeft), _fSub, C_sub,
            new RectangleF(_rcStatus.X + 26, _rcStatus.Y + 25, _rcStatus.Width - 36, 20), _sfLeft);

        DrawString(g, "其他调整", _fSmall, C_cyanDim, _rcSection, _sfLeft);
        DrawString(g, "速度", _fSub, C_sub, _rcSpeedLabel, _sfLeft);
        if (_tab == "sts2") DrawString(g, "角色", _fSub, C_sub, _rcCharsLabel, _sfLeft);
        DrawString(g, _tab == "stardew" ? "最多耕地" : "进阶等级", _fSub, C_sub, _rcRow2Label, _sfLeft);
        DrawString(g, _row2ValueText, _fBtn, C_cyan, _rcRow2Value, _sfCenter);

        foreach (var h in _hits) DrawHit(g, h);

        // 底部
        if (_footerText.Length > 0)
            DrawString(g, Ellipsize(g, _footerText, _fTiny, _rcFooter.Width, _sfLeft), _fTiny, _footerColor, _rcFooter, _sfLeft);
    }

    private void PaintCollapsed(Graphics g)
    {
        using (var border = new Pen(C_border, 1.3f))
            DrawRound(g, border, new RectangleF(0.7f, 0.7f, CollapsedW - 1.4f, CollapsedH - 1.4f), Radius);
        using (var dot = new SolidBrush(_statusDot))
            g.FillEllipse(dot, 13, CollapsedH / 2f - 4, 8, 8);
        var textRect = new RectangleF(27, 0, CollapsedW - 27 - 58, CollapsedH);
        DrawString(g, Ellipsize(g, _statusLine1, _fBtn, textRect.Width, _sfLeft), _fBtn, C_text, textRect, _sfLeft);
        var expRect = new RectangleF(CollapsedW - 58, 0, 46, CollapsedH);
        DrawString(g, "展开", _fSub, C_cyan, expRect, _sfRight);
        float cx = CollapsedW - 9, cy = CollapsedH / 2f;
        using var pen = new Pen(C_cyan, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, cx - 2, cy - 4, cx + 2, cy);
        g.DrawLine(pen, cx + 2, cy, cx - 2, cy + 4);
    }

    private void DrawHit(Graphics g, Hit h)
    {
        switch (h.Style)
        {
            case "icon":
                {
                    if (h.Hover) FillRound(g, C_hover, h.R, 7f);
                    using var pen = new Pen(h.Hover ? C_cyan : C_sub, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    float cx = h.R.X + h.R.Width / 2f, cy = h.R.Y + h.R.Height / 2f;
                    if (h.Kind == "collapse") g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                    else
                    {
                        g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                        g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
                    }
                    break;
                }
            case "tab":
                {
                    Color fill = h.Selected ? C_tabSel : (h.Hover ? C_hover : C_panel);
                    Color border = h.Selected ? C_cyan : C_panelBorder;
                    FillRound(g, fill, h.R, 9f);
                    using (var pen = new Pen(border, h.Selected ? 1.4f : 1f)) DrawRound(g, pen, h.R, 9f);
                    float tw = g.MeasureString(h.Label, _fTab, int.MaxValue, _sfLeft).Width;
                    float total = 7 + 6 + tw;
                    float sx = h.R.X + (h.R.Width - total) / 2f;
                    float cy = h.R.Y + h.R.Height / 2f;
                    using (var b = new SolidBrush(h.HasDot && h.DotOn ? C_green : C_muted))
                        g.FillEllipse(b, sx, cy - 3.5f, 7, 7);
                    DrawString(g, h.Label, _fTab, h.Selected ? C_text : C_sub,
                        new RectangleF(sx + 13, h.R.Y, tw + 6, h.R.Height), _sfLeft);
                    break;
                }
            case "primary":
            case "danger":
            case "button":
            case "buttonOff":
                {
                    Color fill, border, text, iconC;
                    if (h.Disabled)
                    {
                        fill = Color.FromArgb(12, 38, 54); border = C_panelBorder; text = C_muted; iconC = C_muted;
                        if (h.AwaitingConfirm) { fill = Color.FromArgb(120, 46, 40); border = C_danger; text = Color.FromArgb(255, 226, 220); iconC = C_danger; }
                    }
                    else if (h.Style == "primary")
                    {
                        fill = h.Hover ? C_primaryHover : C_primary; border = C_primary; text = C_primaryText; iconC = C_primaryText;
                    }
                    else if (h.Style == "danger")
                    {
                        fill = h.AwaitingConfirm ? Color.FromArgb(164, 58, 48) : (h.Hover ? Color.FromArgb(92, 42, 40) : Color.FromArgb(60, 33, 36));
                        border = h.AwaitingConfirm ? Color.FromArgb(255, 176, 156) : Color.FromArgb(190, 96, 84);
                        text = Color.FromArgb(255, 226, 220); iconC = Color.FromArgb(255, 160, 140);
                    }
                    else
                    {
                        fill = h.Hover ? C_hover : C_panel; border = C_cyanDim; text = C_text; iconC = C_cyan;
                    }
                    FillRound(g, fill, h.R, 10f);
                    using (var pen = new Pen(border, 1.1f)) DrawRound(g, pen, h.R, 10f);
                    float tw = g.MeasureString(h.Label, _fBtn, int.MaxValue, _sfLeft).Width;
                    float iconW = string.IsNullOrEmpty(h.Icon) ? 0 : 11f;
                    float gap = iconW > 0 ? 6f : 0f;
                    float total = iconW + gap + tw;
                    float sx = h.R.X + (h.R.Width - total) / 2f;
                    float cy = h.R.Y + h.R.Height / 2f;
                    if (iconW > 0)
                    {
                        using var ib = new SolidBrush(iconC);
                        using var ip = new Pen(iconC, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        float ix = sx + 5f;
                        switch (h.Icon)
                        {
                            case "pause":
                                g.FillRectangle(ib, ix - 4.5f, cy - 5.5f, 3.2f, 11f);
                                g.FillRectangle(ib, ix + 1.3f, cy - 5.5f, 3.2f, 11f);
                                break;
                            case "play":
                                g.FillPolygon(ib, new[]
                                {
                                    new PointF(ix - 3f, cy - 5.5f), new PointF(ix - 3f, cy + 5.5f), new PointF(ix + 5.5f, cy),
                                });
                                break;
                            case "launch":
                                g.FillPolygon(ib, new[]
                                {
                                    new PointF(ix - 2f, cy - 5f), new PointF(ix + 5.5f, cy), new PointF(ix - 2f, cy + 5f),
                                });
                                break;
                            case "stop":
                                g.FillRectangle(ib, ix - 4.5f, cy - 4.5f, 9f, 9f);
                                break;
                            case "restart":
                                g.DrawArc(ip, ix - 4.8f, cy - 4.8f, 9.6f, 9.6f, -40f, 280f);
                                g.FillPolygon(ib, new[]
                                {
                                    new PointF(ix + 1.2f, cy - 7.2f), new PointF(ix + 5.6f, cy - 5.2f), new PointF(ix + 1.8f, cy - 1.6f),
                                });
                                break;
                            case "dot":
                                g.FillEllipse(ib, ix - 4f, cy - 4f, 8, 8);
                                break;
                        }
                    }
                    DrawString(g, h.Label, _fBtn, text,
                        new RectangleF(sx + iconW + gap, h.R.Y, tw + 6, h.R.Height), _sfLeft);
                    break;
                }
            case "chip":
                {
                    Color fill = h.Selected ? C_chipOn : (h.Hover ? C_hover : C_panel);
                    Color border = h.Selected ? C_cyan : C_panelBorder;
                    if (h.Disabled) { fill = Color.FromArgb(12, 38, 54); border = C_panelBorder; }
                    FillRound(g, fill, h.R, 8f);
                    using (var pen = new Pen(border, 1f)) DrawRound(g, pen, h.R, 8f);
                    Color text = h.Disabled ? C_muted : (h.Selected ? C_text : C_sub);
                    // 右侧开关小胶囊
                    var pill = new Rectangle(h.R.Right - 40, h.R.Y + (h.R.Height - 18) / 2, 30, 18);
                    Color pillFill = h.Selected && !h.Disabled ? Color.FromArgb(72, 162, 154) : Color.FromArgb(22, 48, 62);
                    Color pillText = h.Selected && !h.Disabled ? C_primaryText : C_muted;
                    FillRound(g, pillFill, pill, 9f);
                    DrawString(g, h.Selected ? "开" : "关", _fTiny, pillText, pill, _sfCenter);
                    var textRect = new RectangleF(h.R.X + 11, h.R.Y, h.R.Width - 56, h.R.Height);
                    DrawString(g, Ellipsize(g, h.Label, _fChip, textRect.Width, _sfLeft), _fChip, text, textRect, _sfLeft);
                    break;
                }
            case "char":
                {
                    Color fill = h.Selected ? C_tabSel : (h.Hover ? C_hover : C_panel);
                    Color border = h.Selected ? C_cyan : C_panelBorder;
                    FillRound(g, fill, h.R, 8f);
                    using (var pen = new Pen(border, h.Selected ? 1.3f : 1f)) DrawRound(g, pen, h.R, 8f);
                    DrawString(g, Ellipsize(g, h.Label, _fChip, h.R.Width - 12, _sfCenter), _fChip, h.Selected ? C_text : C_sub, h.R, _sfCenter);
                    break;
                }
            case "segment":
                {
                    Color fill = h.Selected ? C_tabSel : (h.Hover ? C_hover : C_panel);
                    Color border = h.Selected ? C_cyan : C_panelBorder;
                    FillRound(g, fill, h.R, 8f);
                    using (var pen = new Pen(border, 1f)) DrawRound(g, pen, h.R, 8f);
                    DrawString(g, h.Label, _fChip, h.Selected ? C_text : C_sub, h.R, _sfCenter);
                    break;
                }
            case "step":
                {
                    Color fill = h.Disabled ? Color.FromArgb(12, 38, 54) : (h.Hover ? C_hover : C_panel);
                    Color border = h.Disabled ? C_panelBorder : C_cyanDim;
                    Color fg = h.Disabled ? C_muted : C_cyan;
                    FillRound(g, fill, h.R, 7f);
                    using (var pen = new Pen(border, 1f)) DrawRound(g, pen, h.R, 7f);
                    using var lp = new Pen(fg, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    float cx = h.R.X + h.R.Width / 2f, cy = h.R.Y + h.R.Height / 2f;
                    g.DrawLine(lp, cx - 5, cy, cx + 5, cy);
                    if (h.Kind == "plus") g.DrawLine(lp, cx, cy - 5, cx, cy + 5);
                    break;
                }
            case "expand":
                break;
        }
    }

    private static void DrawString(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat sf)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, rect, sf);
    }

    private static string Ellipsize(Graphics g, string text, Font font, float maxWidth, StringFormat sf)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (g.MeasureString(text, font, int.MaxValue, sf).Width <= maxWidth) return text;
        string t = text;
        while (t.Length > 1 && g.MeasureString(t + "…", font, int.MaxValue, sf).Width > maxWidth) t = t[..^1];
        return t + "…";
    }

    private static void FillRound(Graphics g, Color color, Rectangle r, float radius)
    {
        using var path = RoundedPath(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static void DrawRound(Graphics g, Pen pen, RectangleF r, float radius)
    {
        using var path = RoundedPath(r, radius);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath RoundedPath(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
