using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text;
using System.Text.Json;

namespace Dafeiyu.Pet;

/// <summary>
/// 大肥鱼桌宠窗口：无边框、逐像素透明（UpdateLayeredWindow）、始终置顶、不抢游戏焦点。
/// 交互玩法移植自 dsh-pet：右/左键菜单（投喂 / 摸摸 / 吃白饭 / 游戏控制 / 对话 / 碎碎念 / 配图 / 睡觉 / 动作点播 / 显示位置 / 回到初始位置）、
/// 点击回应 + 音效 + Q 弹、拖拽弹簧跟随 + 甩抛/弹弓物理（重力/反弹/挤压/倾斜/撞击动画/抓取积分）、自主随机动画链与漫步、睡觉三段与拒绝台词、碎碎念与表情包气泡。
/// 同时保留原来的游戏联动：实时气泡（星露谷 / 爬塔想法 + 实况）、投喂、暂停、结束游戏。
/// </summary>
internal sealed class PetForm : Form
{
    private enum AnimKind { None, Chain, PreChain, Work, Sleep, OneShot, Drag, Walk, Baifan }
    private enum SleepPhase { None, Start, Loop, End }

    private sealed class WalkState
    {
        public string Anim = "";
        public double StartX, TargetX, StartY;
        public double LeadSec, TailSec, DurationMs;
        public double StartMs;
    }

    private sealed class ScorePopup
    {
        public double X, Y; // 屏幕坐标
        public int Score;
        public double Speed, Size;
        public double StartMs;
    }

    private sealed class Particle
    {
        public double X, Y, Vx, Vy, Life, StartMs; // X/Y 屏幕坐标
        public float Radius;
        public Color Color;
    }

    private sealed class BaifanState
    {
        public int Phase; // 0 跑向底部 / 1 期待 / 2 追饭 / 3 碗饭 / 4 饭团 / 5 吃饱
        public double PhaseStartMs, PhaseDurMs;
        public double StartX, StartY, TargetX, TargetY;
        public double PatrolDir = 1;
        public double PatrolMinX, PatrolMaxX;
    }

    private readonly record struct UiEvent(string Kind, string Anim, string Text);
    private readonly record struct ReleaseDecision(string Kind, double Vx, double Vy, double Power, double Dist);

    private static readonly Color[] BurstColors =
    {
        ColorTranslator.FromHtml("#ffb300"), ColorTranslator.FromHtml("#ff8f00"), ColorTranslator.FromHtml("#ff7043"),
        ColorTranslator.FromHtml("#f4511e"), ColorTranslator.FromHtml("#ffc400"), ColorTranslator.FromHtml("#ffd54f"),
        ColorTranslator.FromHtml("#ef5350"),
    };

    private readonly AnimationLibrary _lib = new();
    private readonly ApiClient _api = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Random _rng = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // 几何：舞台（宠物本体盒）在窗口内的位置。展示缩放 _petScale 在渲染时应用，
    // 舞台/窗口尺寸随之变化（气泡、文字、提示保持原尺寸清晰可读）。
    private readonly int _baseStageW, _baseStageH;
    private double _petScale = DefaultPetScale;
    // 窗口顶部为气泡预留的高度：够长的聊天回复完整换行显示（最多约 24 行/500 字）
    private const int TopPad = 480;
    private const int StageBottomGap = 6;
    private const double DefaultPetScale = 1.0, MinPetScale = 0.4, MaxPetScale = 2.0;
    private const double MinWinWidth = 360;
    private static readonly (string Label, double Scale)[] ScalePresets =
    {
        ("50% 迷你", 0.5), ("65% 小巧", 0.65), ("80% 偏小", 0.8), ("100% 标准", 1.0),
        ("125% 大", 1.25), ("150% 超大", 1.5), ("200% 巨大", 2.0),
    };
    private int StageW => Math.Max(48, (int)Math.Round(_baseStageW * _petScale));
    private int StageH => Math.Max(24, (int)Math.Round(_baseStageH * _petScale));
    private int WinW => Math.Max(StageW + 32, (int)MinWinWidth);
    private int WinH => StageH + TopPad + StageBottomGap;
    private int StageX => (WinW - StageW) / 2;
    private int StageY => TopPad;

    // 本体（舞台）左上角屏幕坐标（物理用 double，保证飞行平滑）
    private double _bx, _by;
    private int WinX => (int)Math.Round(_bx - StageX);
    private int WinY => (int)Math.Round(_by - StageY);
    private double NowMs => _clock.Elapsed.TotalMilliseconds;

    // 渲染缓冲（缩放改变窗口尺寸时会重新分配）
    private Bitmap _canvas = null!;
    private Graphics _g = null!;
    private readonly Font _textFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font _metaFont = new("Microsoft YaHei UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font _tipFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font _scoreFont = new("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font _scoreSubFont = new("Microsoft YaHei UI", 7.5f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly StringFormat _sf = new(StringFormat.GenericTypographic) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
    private readonly StringFormat _sfCenter = new(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
    private static readonly StringFormat GenericTypographicNoWrap = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
    private readonly SolidBrush _bubbleFill = new(Color.FromArgb(236, 7, 30, 44));
    private readonly Pen _bubbleBorder = new(Color.FromArgb(215, 102, 227, 212), 1.6f);
    private readonly SolidBrush _textBrush = new(Color.FromArgb(245, 248, 252));
    private readonly SolidBrush _metaBrush = new(Color.FromArgb(255, 150, 190, 208));
    private readonly SolidBrush _shadowBrush = new(Color.FromArgb(56, 0, 0, 0));
    private readonly SolidBrush _tipFill = new(Color.FromArgb(232, 7, 30, 44));
    private readonly Pen _tipBorder = new(Color.FromArgb(200, 102, 227, 212), 1.2f);
    private readonly SolidBrush _scoreFill = new(Color.FromArgb(247, 255, 255, 255));
    private readonly Pen _scoreBorder = new(Color.FromArgb(90, 255, 179, 0), 1.2f);
    private readonly SolidBrush _scoreValBrush = new(ColorTranslator.FromHtml("#ff8f00"));
    private readonly SolidBrush _scoreSubBrush = new(Color.FromArgb(160, 43, 43, 43));

    // 表情包缓存
    private readonly Dictionary<string, Bitmap> _memeCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _memeMissing = new(StringComparer.Ordinal);

    // 状态（后台线程轮询后整体替换）
    private volatile Snapshot _snap = new();
    private readonly ConcurrentQueue<UiEvent> _events = new();
    private int _lastFeedCounter = -1, _lastPetCounter = -1, _lastQuitCounter = -1;
    private int _lastComputerDone = -1;
    private string? _lastMajorKey;
    private long _lastLocalFeedMs, _lastLocalPetMs;

    // 动画状态
    private string _curAnim = "";
    private bool _curLoop;
    private double _curAnimStartMs;
    private AnimKind _animKind = AnimKind.None;
    private bool _facingRight;
    private SleepPhase _sleepPhase = SleepPhase.None;
    private bool _manualSleep, _wakeSuppressAuto;
    private double _sleepTalkDueMs;
    private double _nextWhisperMs;
    private bool _whisperBusy;

    // 气泡
    private string _speech = "";
    private string _speechImage = "";
    private double _speechUntilMs;
    // 默认关闭：不再把游戏状态/待机文字气泡常驻挂在头顶；只在说话、电脑操作、鼠标悬停时显示。
    // 想恢复以前一直显示状态气泡的效果，可在右键菜单勾选「💬 常驻状态气泡」。
    private bool _bubbleAlways;
    private ToolStripMenuItem _bubbleAlwaysItem = null!;

    // 拖拽 / 跟随
    private bool _mouseDown, _dragging, _dragSling, _hasLastPress, _pressScoreFired;
    private double _lastPressAtMs = -1e9;
    private double _justDraggedUntilMs = -1e9;
    private Point _downCursor;
    private double _pressOffX, _pressOffY, _anchorX, _anchorY;
    private readonly List<DragSample> _trail = new();
    private bool _followActive;
    private double _followVx, _followVy, _followTargetX, _followTargetY, _followLastMs;

    // 飞行 / 倾斜 / 挤压
    private bool _flying;
    private ThrowState _flight;
    private double _flightLastMs;
    private bool _flightPrevGrounded;
    private double _tiltDeg;
    private bool _squashActive;
    private double _squashStartMs;
    private double _squashDepth = Phys.SqSquash;

    // 漫步 / 吃白饭
    private WalkState? _walk;
    private BaifanState? _baifan;

    // 抓取积分 / 粒子 / 提示
    private ScorePopup? _scorePopup;
    private readonly List<Particle> _particles = new();

    // 菜单 / 聊天
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private ContextMenuStrip _menu = null!;
    private ToolStripMenuItem _feedItem = null!, _petItem = null!, _baifanItem = null!, _stopComputerItem = null!, _pauseItem = null!, _quitItem = null!;
    private ToolStripMenuItem _chatItem = null!, _whisperItem = null!, _sleepItem = null!;
    private readonly List<ToolStripMenuItem> _cornerItems = new();
    private ChatBoxForm? _chatBox;
    private bool _chatBusy;
    private double _lastReassertTopMs;
    private double _lastTickMs;
    private bool _started;

    // 缩放 / 隐藏 / 托盘 / 全局热键
    private ToolStripMenuItem _hideItem = null!;
    private readonly List<ToolStripMenuItem> _scaleHeaderItems = new();
    private readonly List<(ToolStripMenuItem Item, double Scale)> _scalePresetItems = new();
    private NotifyIcon? _tray;
    private Icon? _trayIcon;
    private ContextMenuStrip _trayMenu = null!;
    private ToolStripMenuItem _trayToggleItem = null!;
    // 悬浮控制条（两套游戏模式的悬浮 UI 按钮）
    private HudForm? _hud;
    private ToolStripMenuItem _hudToggleItem = null!, _trayHudItem = null!;
    private volatile bool _petHidden;
    private bool _hideHintShown;
    private bool _hotkeyRegistered;
    private const int ToggleHotkeyId = 0xDF01;
    private const uint HOTKEY_MOD_ALT = 0x0001, HOTKEY_MOD_CONTROL = 0x0002, HOTKEY_MOD_NOREPEAT = 0x4000;

    public PetForm()
    {
        PetLog.Write($"pet starting; root={Paths.RepoRoot}");
        _lib.Load();
        Sound.Init(Paths.AssetsDir);
        _baseStageW = _lib.StageWidth;
        _baseStageH = _lib.StageHeight;
        LoadSavedScale();

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(WinW, WinH);
        Cursor = Cursors.Hand;
        Text = "大肥鱼桌宠";
        DoubleBuffered = true;

        LoadWindowPosition();
        BuildMenu();
        BuildTrayIcon();
        _hud = new HudForm(_api);
        ReallocateCanvas();
        UpdateTrayState();
        PetLog.Write($"pet scale={Math.Round(_petScale * 100)}% stage={StageW}x{StageH} win={WinW}x{WinH} pos=({WinX},{WinY})");

        PlayAnim(PetConfig.Pick(PetConfig.Idle), false, AnimKind.PreChain, 0);
        _nextWhisperMs = 300_000;

        _timer.Tick += (_, _) => OnTick();
        Shown += async (_, _) =>
        {
            _timer.Start();
            try { if (_hud != null && _hud.VisiblePref) _hud.ShowHud(); } catch { }
            if (_started) return;
            _started = true;
            await _api.EnsureServerAsync();
            _ = Task.Run(() => PollLoopAsync(_cts.Token));
        };
        FormClosing += (_, _) =>
        {
            SaveWindowPosition();
            UnregisterToggleHotkey();
            try { _hud?.Shutdown(); } catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { _trayIcon?.Dispose(); } catch { }
            _cts.Cancel();
            _timer.Stop();
            try { _chatBox?.Close(); } catch { }
            try { _api.Dispose(); } catch { }
            try { _g?.Dispose(); } catch { }
            try { _canvas?.Dispose(); } catch { }
            foreach (var b in _memeCache.Values) { try { b.Dispose(); } catch { } }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && _hotkeyRegistered && m.WParam.ToInt64() == ToggleHotkeyId)
        {
            TogglePetVisible();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterToggleHotkey();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterToggleHotkey();
        base.OnHandleDestroyed(e);
    }

    // =====================================================================
    // 位置 / 几何
    // =====================================================================

    private Rectangle CurrentArea()
    {
        double cx = _bx + StageW / 2.0, cy = _by + StageH / 2.0;
        try { return Screen.FromPoint(new Point((int)Math.Round(cx), (int)Math.Round(cy))).WorkingArea; }
        catch { return Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040); }
    }

    private void LoadSavedScale()
    {
        _petScale = DefaultPetScale;
        _bubbleAlways = false;
        try
        {
            if (!File.Exists(Paths.WindowStateFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(Paths.WindowStateFile));
            var root = doc.RootElement;
            if (root.TryGetProperty("scale", out var sp) && sp.ValueKind == JsonValueKind.Number)
                _petScale = Math.Clamp(sp.GetDouble(), MinPetScale, MaxPetScale);
            if (root.TryGetProperty("bubbleAlways", out var bp) && (bp.ValueKind == JsonValueKind.True || bp.ValueKind == JsonValueKind.False))
                _bubbleAlways = bp.GetBoolean();
        }
        catch { _petScale = DefaultPetScale; _bubbleAlways = false; }
    }

    private void LoadWindowPosition()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        _bx = area.Right - StageW - 18;
        _by = area.Bottom - StageH - 12;
        try
        {
            if (File.Exists(Paths.WindowStateFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.WindowStateFile));
                var root = doc.RootElement;
                int wx = root.GetProperty("x").GetInt32() + StageX;
                // 旧版 pet_window.json 没有 topPad 字段（当时气泡区预留 300px），按 300 还原舞台位置，避免升级后桌宠跳位
                int savedTopPad = root.TryGetProperty("topPad", out var tp) && tp.ValueKind == JsonValueKind.Number ? tp.GetInt32() : 300;
                int wy = root.GetProperty("y").GetInt32() + savedTopPad;
                var vs = SystemInformation.VirtualScreen;
                _bx = Math.Clamp(wx, vs.Left - StageW + 80, vs.Right - 80);
                _by = Math.Clamp(wy, vs.Top - 40, vs.Bottom - 60);
                if (root.TryGetProperty("facing", out var fp) && fp.ValueKind == JsonValueKind.String)
                    _facingRight = fp.GetString() == "right";
            }
        }
        catch { }
    }

    private void SaveWindowPosition()
    {
        try
        {
            Directory.CreateDirectory(Paths.DataDir);
            var json = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["x"] = WinX, ["y"] = WinY, ["facing"] = _facingRight ? "right" : "left",
                ["scale"] = Math.Round(_petScale, 2, MidpointRounding.AwayFromZero),
                ["topPad"] = TopPad,
                ["bubbleAlways"] = _bubbleAlways,
            });
            File.WriteAllText(Paths.WindowStateFile, json, new UTF8Encoding(false));
        }
        catch { }
    }

    private void GoToCorner(string corner, bool save = true)
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        const int margin = 24;
        double x = corner switch
        {
            "bottom-right" or "top-right" => area.Right - StageW - margin,
            _ => area.Left + margin,
        };
        double y = corner switch
        {
            "top-left" or "top-right" => area.Top + margin,
            _ => area.Bottom - StageH - margin,
        };
        StopFlight(save: false);
        StopWalk(resume: false);
        _followActive = false;
        _baifan = null;
        _bx = x; _by = y;
        if (_sleepPhase == SleepPhase.None && _animKind is AnimKind.Walk or AnimKind.Baifan)
            PlayAnim(PetConfig.Pick(PetConfig.Idle), false, AnimKind.PreChain, NowMs);
        if (save) SaveWindowPosition();
        Render(NowMs);
    }

    private void GoHome()
    {
        GoToCorner("bottom-right");
    }

    private string CurrentCorner()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        const int margin = 24;
        double left = area.Left + margin, right = area.Right - StageW - margin;
        double top = area.Top + margin, bottom = area.Bottom - StageH - margin;
        bool isLeft = Math.Abs(_bx - left) < 40, isRight = Math.Abs(_bx - right) < 40;
        bool isTop = Math.Abs(_by - top) < 40, isBottom = Math.Abs(_by - bottom) < 40;
        if (isBottom && isRight) return "bottom-right";
        if (isBottom && isLeft) return "bottom-left";
        if (isTop && isRight) return "top-right";
        if (isTop && isLeft) return "top-left";
        return "";
    }

    /// <summary>是否落在宠物身体的命中区（相对舞台：左右 10%~90%、上下 5%~100%）。</summary>
    private bool IsOverPet(Point screen)
    {
        double lx = screen.X - _bx, ly = screen.Y - _by;
        return lx >= StageW * 0.10 && lx <= StageW * 0.90 && ly >= StageH * 0.05 && ly <= StageH * 1.02;
    }

    private void ClampReachableBox()
    {
        var area = CurrentArea();
        const double minReach = 24;
        double minX = area.Left - StageW * 0.90 + minReach;
        double maxX = area.Right - StageW * 0.10 - minReach;
        double minY = area.Top - StageH * 1.02 + minReach;
        double maxY = area.Bottom - StageH * 0.05 - minReach;
        if (minX > maxX) { double mid = (area.Left + area.Right - StageW) / 2; minX = maxX = mid; }
        if (minY > maxY) { double mid = (area.Top + area.Bottom - StageH) / 2; minY = maxY = mid; }
        _bx = Math.Clamp(_bx, minX, maxX);
        _by = Math.Clamp(_by, minY, maxY);
    }

    // =====================================================================
    // 轮询后端状态
    // =====================================================================

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Snapshot? s = null;
            try { s = await _api.FetchStateAsync(); } catch { }
            if (s == null)
            {
                _snap = new Snapshot { Reachable = false };
            }
            else
            {
                _snap = s;
                DetectEvents(s);
            }
            try { await Task.Delay(380, ct); } catch { break; }
        }
    }

    private void DetectEvents(Snapshot s)
    {
        if (_lastFeedCounter < 0)
        {
            _lastFeedCounter = s.FeedCounter;
            _lastPetCounter = s.PetCounter;
            _lastQuitCounter = s.QuitCounter;
            _lastComputerDone = s.ComputerDoneCount;
            _lastMajorKey = s.TopMajorKey;
            return;
        }
        if (s.ComputerDoneCount > _lastComputerDone)
        {
            _lastComputerDone = s.ComputerDoneCount;
            if (!_petHidden)
            {
                string cuMsg = string.IsNullOrWhiteSpace(s.ComputerMessage) ? "电脑操作结束啦～" : s.ComputerMessage;
                _events.Enqueue(new UiEvent("computer", "点击回应-元气挥手", Shorten(cuMsg, 240)));
            }
        }
        if (s.FeedCounter > _lastFeedCounter)
        {
            _lastFeedCounter = s.FeedCounter;
            if (!_petHidden && Environment.TickCount64 - _lastLocalFeedMs > 2500)
                _events.Enqueue(new UiEvent("feed", "大口吃零食", "投喂成功！真香～"));
        }
        if (s.PetCounter > _lastPetCounter)
        {
            _lastPetCounter = s.PetCounter;
            if (!_petHidden && Environment.TickCount64 - _lastLocalPetMs > 2500)
                _events.Enqueue(new UiEvent("pet", PetConfig.Pick(PetConfig.Clicks), "摸摸～ 鱼鱼舒服地眯起了眼睛"));
        }
        if (!string.IsNullOrEmpty(s.TopMajorKey) && s.TopMajorKey != _lastMajorKey)
        {
            _lastMajorKey = s.TopMajorKey;
            var ev = s.TopMajor;
            if (ev != null && !_petHidden)
            {
                string anim = ev.Kind switch
                {
                    "loss" => "点击回应-害羞惊讶",
                    "levelup" => "工作状态-雀跃庆祝",
                    _ => "优雅女仆舞",
                };
                _events.Enqueue(new UiEvent("major", anim, Shorten(ev.Text, 200)));
            }
        }
    }

    // =====================================================================
    // 每帧主循环
    // =====================================================================

    private void OnTick()
    {
        double now = NowMs;
        double dt = Math.Min(0.05, Math.Max(0.0, (now - _lastTickMs) / 1000.0));
        _lastTickMs = now;
        DrainEvents(now);

        bool autoSleep = _snap.Reachable && _snap.SleepingRequested;
        if (!autoSleep) _wakeSuppressAuto = false;

        UpdateSleep(now);
        SyncBaseStates(now);
        UpdateFollow(now);
        TickFlight(now);
        UpdateAnimation(now, dt);
        // 飞行停止后身体缓动回正
        if (!_flying && Math.Abs(_tiltDeg) > 0.001)
        {
            _tiltDeg = Phys.EaseTiltDeg(_tiltDeg, 0, Math.Max(dt, 0.016));
            if (Math.Abs(_tiltDeg) < 0.05) _tiltDeg = 0;
        }
        UpdateWhisperTimers(now);
        UpdateEffects(now);
        Render(now);

        if (now - _lastReassertTopMs > 2000)
        {
            _lastReassertTopMs = now;
            try { Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); } catch { }
        }
    }

    private void DrainEvents(double now)
    {
        while (_events.TryDequeue(out var ev))
        {
            if (_sleepPhase != SleepPhase.None) continue; // 睡觉时不被打扰
            StopWalk(resume: false);
            _baifan = null;
            PlayAnim(ev.Anim, false, AnimKind.OneShot, now);
            Speak(ev.Text, 7000, now);
        }
    }

    // =====================================================================
    // 动画状态机
    // =====================================================================

    private bool WantSleep => _manualSleep || (_snap.Reachable && _snap.SleepingRequested && !_wakeSuppressAuto);
    private bool Sleeping => _sleepPhase != SleepPhase.None;
    private bool WantWork => _snap.Reachable && _snap.Fresh && _snap.Working;

    private void PlayAnim(string name, bool loop, AnimKind kind, double now)
    {
        if (!_lib.Has(name))
        {
            if (_lib.Has(PetConfig.Idle[0])) name = PetConfig.Idle[0];
            else if (_lib.Has(_curAnim)) { /* keep */ }
            else return;
        }
        _curAnim = name;
        _curLoop = loop;
        _curAnimStartMs = now;
        _animKind = kind;
    }

    private double CurAnimDurationMs()
    {
        var info = _lib.Info(_curAnim);
        return info != null ? info.DurationMs : 1000;
    }

    private void WakePet()
    {
        _manualSleep = false;
        if (_snap.Reachable && _snap.SleepingRequested && !_wakeSuppressAuto) _wakeSuppressAuto = true;
    }

    private void UpdateSleep(double now)
    {
        bool want = WantSleep;
        if (want && _sleepPhase == SleepPhase.None)
        {
            _sleepPhase = SleepPhase.Start;
            _baifan = null;
            StopWalk(resume: false);
            _followActive = false;
            _sleepTalkDueMs = now + 60_000;
            PlayAnim(PetConfig.Pick(PetConfig.SleepStartAnims), false, AnimKind.Sleep, now);
            Speak(PetConfig.Pick(PetConfig.SleepStartTexts), 5000, now);
            PetLog.Write("sleep: start");
        }
        else if (!want && _sleepPhase != SleepPhase.None)
        {
            if (_sleepPhase == SleepPhase.Start)
            {
                // 入睡过渡中醒来：不播「起来」
                _sleepPhase = SleepPhase.None;
                if (_animKind == AnimKind.Sleep) _animKind = AnimKind.OneShot;
                PetLog.Write("sleep: cancelled in start");
            }
            else if (_sleepPhase == SleepPhase.Loop)
            {
                _sleepPhase = SleepPhase.End;
                PlayAnim(PetConfig.Pick(PetConfig.SleepEndAnims), false, AnimKind.Sleep, now);
                Speak(PetConfig.Pick(PetConfig.SleepEndTexts), 5000, now);
                PetLog.Write("sleep: wake");
            }
        }
    }

    private void StartWork(double now)
    {
        StopWalk(resume: false);
        _baifan = null;
        PlayAnim(PetConfig.WorkStatusAnims[1], true, AnimKind.Work, now);
    }

    private void SyncBaseStates(double now)
    {
        if (_sleepPhase != SleepPhase.None) return;
        bool busy = _dragging || _flying || _walk != null || _baifan != null;
        bool wantWork = WantWork;
        if (wantWork)
        {
            if (!busy && _animKind is AnimKind.Chain or AnimKind.PreChain or AnimKind.Walk or AnimKind.None or AnimKind.Baifan)
                StartWork(now);
        }
        else if (_animKind == AnimKind.Work)
        {
            PlayAnim(PetConfig.Pick(PetConfig.Idle), false, AnimKind.PreChain, now);
        }
    }

    private void AfterOneShot(double now)
    {
        if (_sleepPhase != SleepPhase.None) return;
        if (WantWork && !_dragging && !_flying && _walk == null) { StartWork(now); return; }
        PlayAnim(PetConfig.Pick(PetConfig.Idle, _curAnim), false, AnimKind.PreChain, now);
    }

    private void AfterSleepWake(double now)
    {
        if (WantWork && !_dragging && !_flying && _walk == null) { StartWork(now); return; }
        PickNextChain(now);
    }

    private string PickCategoryAction()
    {
        var cats = PetConfig.Categories.Where(c => c.Actions.Length > 0)
            .Where(c => !(c.NoMirror && _facingRight)).ToList();
        if (cats.Count == 0) cats = PetConfig.Categories.Where(c => c.Actions.Length > 0).ToList();
        if (cats.Count == 0) return PetConfig.Pick(PetConfig.Idle, _curAnim);
        double total = cats.Sum(c => c.Weight);
        double t = _rng.NextDouble() * Math.Max(0.001, total);
        foreach (var c in cats)
        {
            t -= c.Weight;
            if (t <= 0) return PetConfig.Pick(c.Actions, _curAnim);
        }
        return PetConfig.Pick(cats[^1].Actions, _curAnim);
    }

    private void PickNextChain(double now)
    {
        if (_sleepPhase != SleepPhase.None || _dragging || _baifan != null || _walk != null) return;
        if (WantWork) { StartWork(now); return; }
        double roll = _rng.NextDouble();
        // 权重：待机 10 / 转向 5 / 漫步 5 / 随机动作（各分类）80
        if (roll < 0.10)
        {
            PlayAnim(PetConfig.Pick(PetConfig.Idle, _curAnim), false, AnimKind.Chain, now);
            return;
        }
        if (roll < 0.15)
        {
            PlayAnim(PetConfig.Pick(PetConfig.Turn, _curAnim), false, AnimKind.Chain, now);
            return;
        }
        if (roll < 0.20 && !_flying)
        {
            if (TryWalk(null, now)) return;
        }
        PlayAnim(PickCategoryAction(), false, AnimKind.Chain, now);
    }

    private void UpdateAnimation(double now, double dt)
    {
        if (_walk != null) { UpdateWalk(now); return; }
        if (_baifan != null) { UpdateBaifan(now, dt); return; }
        if (_curAnim.Length == 0) { PickNextChain(now); return; }
        if (_curLoop) return;
        if (now - _curAnimStartMs < CurAnimDurationMs() - 15) return;
        HandleAnimEnded(now);
    }

    private void HandleAnimEnded(double now)
    {
        switch (_animKind)
        {
            case AnimKind.Sleep:
                if (_sleepPhase == SleepPhase.Start)
                {
                    _sleepPhase = SleepPhase.Loop;
                    PlayAnim(PetConfig.Pick(PetConfig.SleepLoopAnims), true, AnimKind.Sleep, now);
                }
                else if (_sleepPhase == SleepPhase.End)
                {
                    _sleepPhase = SleepPhase.None;
                    AfterSleepWake(now);
                }
                break;
            case AnimKind.OneShot:
                if (PetConfig.IsTurn(_curAnim)) _facingRight = !_facingRight;
                AfterOneShot(now);
                break;
            case AnimKind.Work:
                break;
            case AnimKind.Drag:
                break;
            default:
                if (PetConfig.IsTurn(_curAnim)) _facingRight = !_facingRight;
                PickNextChain(now);
                break;
        }
    }

    // =====================================================================
    // 自主漫步
    // =====================================================================

    /// <summary>尝试发起一次走位：成功/占用中返回 true，无法移动返回 false（调用方退回原地动作）。</summary>
    private bool TryWalk(string? preferred, double now)
    {
        if (_walk != null || _flying) return true; // 占用中
        MoveAction? chosen = preferred != null
            ? PetConfig.Moves.FirstOrDefault(a => a.Name == preferred)
            : PetConfig.Moves[_rng.Next(PetConfig.Moves.Length)];
        if (chosen == null || !_lib.Has(chosen.Name)) return false;
        double dir = _facingRight ? 1 : -1;
        double scale = StageW / PetConfig.PetRefWidth;
        double dist = (chosen.MinDist + _rng.NextDouble() * (chosen.MaxDist - chosen.MinDist)) * scale;
        double cx = _bx + StageW / 2.0;
        double targetCx = cx + dir * dist;
        var area = CurrentArea();
        double margin = chosen.Margin;
        if (targetCx - StageW / 2.0 < area.Left + margin) return false;
        if (targetCx + StageW / 2.0 > area.Right - margin) return false;
        var info = _lib.Info(chosen.Name)!;
        _walk = new WalkState
        {
            Anim = chosen.Name,
            StartX = _bx,
            StartY = _by,
            TargetX = targetCx - StageW / 2.0,
            LeadSec = chosen.LeadSec,
            TailSec = chosen.TailSec,
            DurationMs = info.DurationMs,
            StartMs = now,
        };
        PlayAnim(chosen.Name, false, AnimKind.Walk, now);
        return true;
    }

    private void UpdateWalk(double now)
    {
        var w = _walk;
        if (w == null) return;
        double tSec = (now - w.StartMs) / 1000.0;
        double durSec = w.DurationMs / 1000.0;
        double travel = Math.Max(0.1, durSec - w.LeadSec - w.TailSec);
        double u;
        if (tSec <= w.LeadSec) u = 0;
        else if (tSec >= durSec - w.TailSec) u = 1;
        else u = (tSec - w.LeadSec) / travel;
        _bx = w.StartX + (w.TargetX - w.StartX) * Math.Clamp(u, 0, 1);
        _by = w.StartY;
        if (tSec >= durSec - 0.005)
        {
            _bx = w.TargetX;
            _by = w.StartY;
            _walk = null;
            SaveWindowPosition();
            PickNextChain(now);
        }
    }

    private void StopWalk(bool resume)
    {
        if (_walk == null) return;
        _walk = null;
        if (resume && _sleepPhase == SleepPhase.None && _animKind == AnimKind.Walk)
            PlayAnim(PetConfig.Pick(PetConfig.Idle, _curAnim), false, AnimKind.PreChain, NowMs);
    }

    // =====================================================================
    // 吃白饭（简化演出：跑向屏幕底部 → 期待开饭 → 追饭 → 碗饭 → 饭团 → 吃饱）
    // =====================================================================

    private void StartBaifan()
    {
        if (!SleepAllowedCheck()) return;
        if (_baifan != null) return;
        double now = NowMs;
        StopFlight(save: false);
        StopWalk(resume: false);
        _followActive = false;
        var area = CurrentArea();
        double targetX = area.Left + area.Width / 2.0 - StageW / 2.0;
        double targetY = area.Bottom - 26 - StageH;
        double dist = Math.Sqrt(Math.Pow(targetX - _bx, 2) + Math.Pow(targetY - _by, 2));
        double travelSec = Math.Clamp(dist / 290.0, 0.6, 3.2);
        _facingRight = targetX >= _bx;
        _baifan = new BaifanState
        {
            Phase = 0, PhaseStartMs = now, PhaseDurMs = travelSec * 1000,
            StartX = _bx, StartY = _by, TargetX = targetX, TargetY = targetY,
        };
        PlayAnim(PetConfig.BaifanAnims[0], true, AnimKind.Baifan, now);
        Speak(PetConfig.Pick(PetConfig.BaifanStart), 2400, now);
        PetLog.Write("baifan start");
    }

    private void BeginBaifanPhase(BaifanState b, int phase, double now, double durMs, string anim, string[] lines)
    {
        b.Phase = phase;
        b.PhaseStartMs = now;
        b.PhaseDurMs = durMs;
        PlayAnim(anim, true, AnimKind.Baifan, now);
        if (lines.Length > 0) Speak(PetConfig.Pick(lines), Math.Max(1400, (int)(durMs - 200)), now);
    }

    private void UpdateBaifan(double now, double dt)
    {
        var b = _baifan;
        if (b == null) return;
        double t = (now - b.PhaseStartMs) / Math.Max(1, b.PhaseDurMs);
        switch (b.Phase)
        {
            case 0: // 跑向屏幕底部
            {
                double u = Math.Clamp(t, 0, 1);
                _bx = b.StartX + (b.TargetX - b.StartX) * u;
                _by = b.StartY + (b.TargetY - b.StartY) * u;
                if (t >= 1)
                {
                    _by = b.TargetY;
                    BeginBaifanPhase(b, 1, now, 2400, PetConfig.BaifanAnims[2], PetConfig.BaifanExpect);
                }
                break;
            }
            case 1: // 期待开饭
                if (t >= 1)
                {
                    b.Phase = 2;
                    b.PhaseStartMs = now;
                    b.PhaseDurMs = 3600;
                    var area = CurrentArea();
                    b.PatrolMinX = area.Left + 20;
                    b.PatrolMaxX = Math.Max(b.PatrolMinX, area.Right - StageW - 20);
                    b.PatrolDir = _rng.NextDouble() < 0.5 ? -1 : 1;
                    PlayAnim(PetConfig.BaifanAnims[1], true, AnimKind.Baifan, now);
                    Speak(PetConfig.Pick(PetConfig.BaifanDrop), 2200, now);
                }
                break;
            case 2: // 追饭（左右小跑）
            {
                _bx += b.PatrolDir * 209.0 * dt;
                if (_bx < b.PatrolMinX) { _bx = b.PatrolMinX; b.PatrolDir = 1; }
                if (_bx > b.PatrolMaxX) { _bx = b.PatrolMaxX; b.PatrolDir = -1; }
                _facingRight = b.PatrolDir > 0;
                if (t >= 1)
                {
                    BeginBaifanPhase(b, 3, now, 2800, PetConfig.BaifanAnims[3], PetConfig.BaifanBowl);
                }
                break;
            }
            case 3: // 碗饭
                if (t >= 1) BeginBaifanPhase(b, 4, now, 2800, PetConfig.BaifanAnims[4], PetConfig.BaifanBall);
                break;
            case 4: // 饭团
                if (t >= 1)
                {
                    b.Phase = 5;
                    b.PhaseStartMs = now;
                    b.PhaseDurMs = 1500;
                    PlayAnim(PetConfig.BaifanAnims[4], true, AnimKind.Baifan, now);
                    Speak(PetConfig.Pick(PetConfig.BaifanFull), 1600, now);
                }
                break;
            default: // 吃饱收场
                if (t >= 1)
                {
                    _baifan = null;
                    SaveWindowPosition();
                    if (_sleepPhase == SleepPhase.None)
                    {
                        if (WantWork) StartWork(now);
                        else PlayAnim(PetConfig.Pick(PetConfig.Idle), false, AnimKind.PreChain, now);
                    }
                }
                break;
        }
    }

    // =====================================================================
    // 拖拽跟随弹簧 / 飞行 / 倾斜 / 挤压
    // =====================================================================

    private void UpdateFollow(double now)
    {
        if (!_followActive || !_dragging) return;
        double dt = Math.Min((now - _followLastMs) / 1000.0, 1.0 / 30.0);
        if (dt <= 0) return;
        _followLastMs = now;
        _followVx = Phys.SpringStep(_followVx, _bx, _followTargetX, dt, Phys.ThrowPower);
        _followVy = Phys.SpringStep(_followVy, _by, _followTargetY, dt, Phys.ThrowPower);
        _bx += _followVx * dt;
        _by += _followVy * dt;
    }

    private void StopFlight(bool save = true)
    {
        if (!_flying) return;
        _flying = false;
        _flightPrevGrounded = false;
        if (save) SaveWindowPosition();
    }

    private void StartFlight(double bx, double by, double vx, double vy, double now)
    {
        _flying = true;
        _flight = new ThrowState(bx, by, vx, vy);
        _flightPrevGrounded = false;
        _flightLastMs = now;
    }

    private void TickFlight(double now)
    {
        if (!_flying) return;
        double dt = Math.Min(0.05, Math.Max(0, (now - _flightLastMs) / 1000.0));
        if (dt <= 0) return;
        _flightLastMs = now;
        var area = CurrentArea();
        double sideAllow = StageW * 0.08;
        var bounds = Phys.BoundsFor(area, StageW, StageH, sideAllow);
        double fallingVy = _flight.Vy;
        var res = Phys.ThrowFrame(_flight, dt, bounds);
        _flight = new ThrowState(res.X, res.Y, res.Vx, res.Vy);
        _bx = res.X;
        _by = res.Y;
        if (res.Hit != null) OnFlightImpact(res.Hit.Value.Edge, res.Hit.Value.Speed, now);
        bool hitFloor = res.Contacts.Contains(ContactEdge.Floor);
        bool nearFloor = _by >= bounds.MaxY - 1;
        if (!res.AtRest) _tiltDeg = Phys.FlightTiltDeg(res.Vx, res.Vy);
        if (hitFloor && !_flightPrevGrounded) StartSquash(Phys.LandingSquash(fallingVy), now);
        _flightPrevGrounded = (hitFloor || _flightPrevGrounded) && nearFloor;
        if (res.AtRest)
        {
            _flying = false;
            _flightPrevGrounded = false;
            SaveWindowPosition();
        }
    }

    private void OnFlightImpact(ContactEdge edge, double speed, double now)
    {
        if (_sleepPhase != SleepPhase.None) return;
        if (!Phys.ImpactAnimReady(PetConfig.Impacts, true, _curAnim, speed)) return;
        PlayAnim(PetConfig.Pick(PetConfig.Impacts), false, AnimKind.OneShot, now);
        StartSquash(Phys.SqSquash, now);
        PetLog.Write($"impact {edge} speed={speed:F0} -> {_curAnim}");
    }

    private void StartSquash(double depth, double now)
    {
        _squashActive = true;
        _squashStartMs = now;
        _squashDepth = depth;
    }

    // =====================================================================
    // 抓取积分 / 粒子 / 提示
    // =====================================================================

    private void SpawnScoreBurst(Point screenPt, double now)
    {
        for (int i = 0; i < 20; i++)
        {
            double angle = _rng.NextDouble() * Math.PI * 2;
            double speed = 120 + _rng.NextDouble() * (460 - 120);
            float r = (float)(3 + _rng.NextDouble() * 4);
            _particles.Add(new Particle
            {
                X = screenPt.X, Y = screenPt.Y,
                Vx = Math.Cos(angle) * speed,
                Vy = Math.Sin(angle) * speed - 80,
                Life = 500 + _rng.NextDouble() * 400,
                StartMs = now,
                Radius = r,
                Color = BurstColors[_rng.Next(BurstColors.Length)],
            });
        }
    }

    private void UpdateEffects(double now)
    {
        if (_particles.Count > 0)
            _particles.RemoveAll(p => now - p.StartMs >= p.Life);
        if (_scorePopup != null && now - _scorePopup.StartMs >= 2200) _scorePopup = null;
    }

    // =====================================================================
    // 碎碎念 / 说梦话 / 配图
    // =====================================================================

    private void UpdateWhisperTimers(double now)
    {
        if (_sleepPhase == SleepPhase.Loop)
        {
            if (now >= _sleepTalkDueMs && !_whisperBusy)
            {
                _sleepTalkDueMs = now + 60_000;
                _ = RequestWhisperAsync("sleepTalk", null, true);
            }
        }
        if (_sleepPhase == SleepPhase.None && now >= _nextWhisperMs)
        {
            _nextWhisperMs = now + 300_000;
            if (!_whisperBusy && !_chatBusy && !_dragging && !_flying && _baifan == null)
            {
                string meme = PetConfig.Pick(PetConfig.Memes).Name;
                _ = RequestWhisperAsync("whisper", meme, false);
            }
        }
    }

    private async Task RequestWhisperAsync(string kind, string? image, bool isSleepTalk)
    {
        if (_whisperBusy) return;
        _whisperBusy = true;
        try
        {
            var res = await _api.WhisperAsync(kind, image, _snap.Game);
            double now = NowMs;
            bool ok = res.ok && !string.IsNullOrWhiteSpace(res.text);
            string text;
            string imgName;
            if (ok)
            {
                text = res.text;
                imgName = res.image;
            }
            else if (isSleepTalk)
            {
                text = PetConfig.Pick(PetConfig.LocalSleepTalk);
                imgName = "";
            }
            else if (!string.IsNullOrEmpty(image))
            {
                text = PetConfig.MemeFallback.TryGetValue(image, out var fb) ? fb : $"「{image}」";
                imgName = image;
            }
            else
            {
                text = PetConfig.Pick(PetConfig.LocalWhispers);
                imgName = "";
            }

            if (isSleepTalk)
            {
                if (_sleepPhase != SleepPhase.None) Speak(text, 8000, now);
                return;
            }
            if (_petHidden) return; // 等回复期间隐藏到托盘了：不更新气泡
            if (_sleepPhase != SleepPhase.None) return; // 等回复期间睡着了：不再打扰
            FinishWhisperAnimation(text, imgName, now);
        }
        finally
        {
            _whisperBusy = false;
        }
    }

    private void FinishWhisperAnimation(string text, string image, double now)
    {
        StopWalk(resume: false);
        _baifan = null;
        PlayAnim(PetConfig.Pick(PetConfig.WhisperAnims, _curAnim), false, AnimKind.OneShot, now);
        Speak(text, 10000, now, image);
        PetLog.Write($"whisper image={image} text={Shorten(text, 40)}");
    }

    private void TriggerWhisperManual()
    {
        if (!SleepAllowedCheck()) return;
        if (_whisperBusy) { Speak("鱼鱼正在想呢…", 2500, NowMs); return; }
        double now = NowMs;
        _nextWhisperMs = now + 300_000;
        if (_sleepPhase == SleepPhase.None)
            PlayAnim(PetConfig.WorkStatusAnims[0], true, AnimKind.OneShot, now); // 思考冒泡
        string meme = PetConfig.Pick(PetConfig.Memes).Name;
        _ = RequestWhisperAsync("whisper", meme, false);
    }

    private void TriggerWhisperImage(string name)
    {
        if (!SleepAllowedCheck()) return;
        if (_whisperBusy) { Speak("鱼鱼正在想呢…", 2500, NowMs); return; }
        double now = NowMs;
        _nextWhisperMs = now + 300_000;
        if (_sleepPhase == SleepPhase.None)
            PlayAnim(PetConfig.WorkStatusAnims[0], true, AnimKind.OneShot, now);
        _ = RequestWhisperAsync("whisper", name, false);
    }

    // =====================================================================
    // 气泡文字
    // =====================================================================

    private void Speak(string text, double ms, double now, string image = "")
    {
        _speech = NormalizeSpeech(text, 500);
        if (_speech.Length == 0) return;
        _speechImage = image ?? "";
        // 话越长停留越久（约 7 字/秒 + 缓冲），保证长回复能完整看完
        double readMs = Math.Min(90000.0, _speech.Length * 140.0 + 1500.0);
        _speechUntilMs = now + Math.Max(ms, readMs);
    }

    private (string main, string meta, string image) BubbleContent(double now)
    {
        var s = _snap;
        string meta = "";
        if (s.Reachable && s.Fresh)
        {
            if (s.Game == "stardew")
                meta = $"{s.SeasonLabel} {s.Day} 日 {s.Time} · 体力 {s.Energy}/{s.MaxEnergy} · {s.Money} 金";
            else if (s.InWorld)
                meta = $"{s.ActName} 第{s.Floor}层 · HP {s.Hp}/{s.MaxHp} · {s.Gold} 金";
            else
                meta = s.ModeLabel;
        }
        // 1) 主动说话（聊天回复、点击回应、投喂/摸摸、碎碎念、重大事件、睡觉台词等）：总是显示，计时结束自动收起
        if (now < _speechUntilMs && _speech.Length > 0)
            return (_speech, meta, _speechImage);

        // 2) 电脑操作进行中：显示当前步骤/进度（操作完成后也会用一句话汇报）
        if (s.ComputerActive)
        {
            string cuText = !string.IsNullOrWhiteSpace(s.ComputerMessage) ? s.ComputerMessage
                : (!string.IsNullOrWhiteSpace(s.ComputerLastCommand) ? s.ComputerLastCommand : "正在帮主人操作电脑…");
            string cuMeta = s.ComputerMaxSteps > 0 ? $"电脑操作 · 第 {Math.Max(1, s.ComputerStep)}/{s.ComputerMaxSteps} 步" : "电脑操作中";
            return (NormalizeSpeech(cuText, 300), cuMeta, "");
        }

        // 3) 右键勾选了「常驻状态气泡」：保持旧版一直显示当前想法/状态的行为
        if (_bubbleAlways)
            return StatusBubbleContent(s, meta);

        // 4) 默认安静模式：只在鼠标移到桌宠身上时临时显示状态气泡，移开就收起（不再常驻挡视线）
        try
        {
            if (!_mouseDown && !_dragging && !_flying && !_menu.Visible && IsOverPet(Cursor.Position))
                return StatusBubbleContent(s, meta);
        }
        catch { }
        return ("", "", "");
    }

    /// <summary>游戏状态 / 待机说明气泡（常驻模式或鼠标悬停在桌宠身上时显示）。</summary>
    private (string main, string meta, string image) StatusBubbleContent(Snapshot s, string meta)
    {
        if ((Sleeping && _sleepPhase != SleepPhase.End) || WantSleep)
            return ("Zzz… 鱼鱼睡觉中，点一下或者右键可以叫醒我～", meta, "");
        if (!s.Reachable) return ("连不上本地后台…", "", "");
        if (!s.Fresh)
            return ("等主人打开游戏，鱼鱼随时开工～", "桌宠待机中", "");
        if (s.Mode == "paused" || (s.Paused && s.Mode != "sleeping"))
            return ("Zzz… 鱼鱼打个盹，右键可以叫醒我～", meta, "");
        if (s.Mode == "sleeping")
            return ("Zzz… 睡觉中，醒来继续干活～", meta, "");
        if (s.Mode == "title")
            return ("在标题界面等存档呢，右键可暂停/继续～", meta, "");
        if (s.Mode == "loading")
            return ("正在读取存档…", meta, "");
        string main = s.Thought;
        if (string.IsNullOrWhiteSpace(main)) main = s.StatusLine;
        if (string.IsNullOrWhiteSpace(main)) main = s.ModeLabel;
        return (main, meta, "");
    }

    // =====================================================================
    // 渲染（UpdateLayeredWindow）
    // =====================================================================

    private Bitmap? GetMemeBitmap(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (_memeCache.TryGetValue(name, out var bmp)) return bmp;
        if (_memeMissing.Contains(name)) return null;
        string path = Path.Combine(Paths.AssetsDir, "memes", name + ".png");
        if (!File.Exists(path)) { _memeMissing.Add(name); return null; }
        try
        {
            using var img = Image.FromFile(path);
            var copy = new Bitmap(img);
            _memeCache[name] = copy;
            return copy;
        }
        catch { _memeMissing.Add(name); return null; }
    }

    private void Render(double now = -1)
    {
        if (now < 0) now = NowMs;
        var g = _g;
        g.ResetTransform();
        g.Clear(Color.Transparent);

        // ---- 气泡 ----
        var (mainText, metaText, imgName) = BubbleContent(now);
        DrawBubble(g, mainText, metaText, imgName);

        // ---- 动画帧（含飞行倾斜 / 朝向镜像 / Q 弹挤压） ----
        var info = _lib.Info(_curAnim) ?? _lib.Info(PetConfig.Idle[0]);
        if (info != null)
        {
            var sheet = _lib.Sheet(info.Name);
            if (sheet != null)
            {
                double elapsed = Math.Max(0, now - _curAnimStartMs);
                int idx = (int)(elapsed / 1000.0 * info.Fps);
                if (_curLoop) idx = ((idx % info.Count) + info.Count) % info.Count;
                else idx = Math.Clamp(idx, 0, info.Count - 1);
                var src = info.FrameRect(idx);
                // 帧在舞台内按 _petScale 缩放渲染（_petScale == 1 时与原像素一一对应）
                float x = StageX + (float)(info.Ox * _petScale), y = StageY + (float)(info.Oy * _petScale);
                float w = (float)(info.Ow * _petScale), h = (float)(info.Oh * _petScale);

                double scaleY = 1.0;
                if (_squashActive)
                {
                    double u = (now - _squashStartMs) / Phys.SqDurationMs;
                    if (u >= 1) _squashActive = false;
                    else scaleY = Phys.SquashScale(u, _squashDepth);
                }
                bool scaled = Math.Abs(_petScale - 1.0) > 0.001;
                bool transformed = scaled || Math.Abs(_tiltDeg) > 0.01 || _facingRight || Math.Abs(scaleY - 1.0) > 0.001;
                var state = g.Save();
                if (transformed)
                {
                    float cx = x + w / 2f, cy = y + h / 2f;
                    g.TranslateTransform(cx, cy);
                    if (Math.Abs(_tiltDeg) > 0.01) g.RotateTransform((float)_tiltDeg);
                    if (_facingRight) g.ScaleTransform(-1, 1);
                    if (Math.Abs(scaleY - 1.0) > 0.001)
                    {
                        g.TranslateTransform(0, (float)((1 - scaleY) * h / 2.0));
                        g.ScaleTransform(1, (float)scaleY);
                    }
                    g.TranslateTransform(-cx, -cy);
                }
                g.InterpolationMode = transformed ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = transformed ? PixelOffsetMode.HighQuality : PixelOffsetMode.Half;
                try { g.DrawImage(sheet, new RectangleF(x, y, w, h), src, GraphicsUnit.Pixel); }
                catch { /* 窗口销毁过程中忽略 */ }
                g.Restore(state);
            }
        }

        // ---- 抓取粒子 ----
        int winX = WinX, winY = WinY;
        if (_particles.Count > 0)
        {
            foreach (var p in _particles)
            {
                double age = (now - p.StartMs) / 1000.0;
                double lifeSec = p.Life / 1000.0;
                double ratio = age / lifeSec;
                if (ratio >= 1) continue;
                float px = (float)(p.X - winX + p.Vx * age);
                float py = (float)(p.Y - winY + p.Vy * age + 0.5 * 700 * age * age);
                int alpha = (int)Math.Clamp(255 * (1 - ratio), 0, 255);
                using var br = new SolidBrush(Color.FromArgb(alpha, p.Color));
                g.FillEllipse(br, px - p.Radius, py - p.Radius, p.Radius * 2, p.Radius * 2);
            }
        }

        // ---- 抓取积分弹窗 ----
        if (_scorePopup != null)
        {
            DrawScorePopup(g, _scorePopup, now, winX, winY);
        }

        // ---- 悬浮显示名字 ----
        if (!_mouseDown && !_dragging && !_menu.Visible)
        {
            var cur = Cursor.Position;
            if (IsOverPet(cur))
                DrawTooltip(g, cur.X - winX, cur.Y - winY);
        }

        // ---- 提交分层窗口 ----
        try
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = _canvas.GetHbitmap(Color.FromArgb(0));
            IntPtr old = Native.SelectObject(memDc, hBitmap);
            var ptDst = new Native.POINT(winX, winY);
            var size = new Native.SIZE(WinW, WinH);
            var ptSrc = new Native.POINT(0, 0);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, Native.ULW_ALPHA);
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
        catch { /* 窗口销毁过程中忽略 */ }
    }

    private void DrawScorePopup(Graphics g, ScorePopup sp, double now, int winX, int winY)
    {
        double age = now - sp.StartMs;
        if (age < 0 || age >= 2200) return;
        const float pw = 128, ph = 50;
        float cx = (float)(sp.X - winX), cy = (float)(sp.Y - winY);
        float px = Math.Clamp(cx - pw / 2, 2, WinW - pw - 2);
        float py = Math.Clamp(cy - ph - 14, 2, WinH - ph - 2);
        // 入场 0.28s 缩放由 alpha 淡入近似
        float alpha = (float)Math.Clamp(age / 160.0, 0, 1);
        var state = g.Save();
        using var path = RoundedRect(new RectangleF(px, py, pw, ph), 12f);
        using var fill = new SolidBrush(Color.FromArgb((int)(247 * alpha), 255, 255, 255));
        using var border = new Pen(Color.FromArgb((int)(90 * alpha), 255, 179, 0), 1.2f);
        using var valBrush = new SolidBrush(Color.FromArgb((int)(255 * alpha), 255, 143, 0));
        using var subBrush = new SolidBrush(Color.FromArgb((int)(170 * alpha), 43, 43, 43));
        g.FillPath(fill, path);
        g.DrawPath(border, path);
        g.DrawString("+" + sp.Score, _scoreFont, valBrush, new RectangleF(px, py + 2, pw, 28), _sfCenter);
        string sub = $"速度 {Math.Round(sp.Speed)} · 大小 {Math.Round(sp.Size)}";
        g.DrawString(sub, _scoreSubFont, subBrush, new RectangleF(px, py + 29, pw, 16), _sfCenter);
        g.Restore(state);
    }

    private void DrawTooltip(Graphics g, float cursorX, float cursorY)
    {
        string text = PetConfig.PetName;
        float tw = g.MeasureString(text, _tipFont, int.MaxValue, _sf).Width;
        float w = tw + 18, h = 24;
        float x = cursorX + 16, y = cursorY + 18;
        if (x + w > WinW - 4) x = cursorX - w - 10;
        if (y + h > WinH - 4) y = cursorY - h - 10;
        x = Math.Clamp(x, 4, Math.Max(4, WinW - w - 4));
        y = Math.Clamp(y, 4, Math.Max(4, WinH - h - 4));
        using var path = RoundedRect(new RectangleF(x, y, w, h), 7f);
        g.FillPath(_tipFill, path);
        g.DrawPath(_tipBorder, path);
        g.DrawString(text, _tipFont, _textBrush, new RectangleF(x, y + 3, w, h), _sfCenter);
    }

    private void DrawBubble(Graphics g, string mainText, string metaText, string imageName)
    {
        var meme = GetMemeBitmap(imageName);
        if (string.IsNullOrWhiteSpace(mainText) && string.IsNullOrWhiteSpace(metaText) && meme == null) return;
        int maxTextW = 280;
        float lineH = _textFont.GetHeight(g) + 1.5f;
        float metaH = string.IsNullOrEmpty(metaText) ? 0 : _metaFont.GetHeight(g) + 3f;

        // 表情包配图：最大 156x128，保持比例
        float imgW = 0, imgH = 0;
        if (meme != null)
        {
            double scale = Math.Min(156.0 / meme.Width, 128.0 / meme.Height);
            scale = Math.Min(scale, 1.0);
            imgW = (float)(meme.Width * scale);
            imgH = (float)(meme.Height * scale);
        }

        int padX = 14, padTop = 9, padBottom = 9, tailH = 12;
        // 气泡底边（头顶上方；随缩放跟着头顶走）
        int bubbleBottom = StageY + (int)Math.Round(28 * _petScale);
        int maxBubbleH = Math.Max(60, bubbleBottom - 2); // 窗口内可容纳的最大气泡高度，避免顶到窗口上沿被裁切
        bool hasText = !string.IsNullOrWhiteSpace(mainText);
        float gapImg = imgH > 0 && hasText ? 6 : 0;
        float fixedH = padTop + padBottom + imgH + gapImg + (metaH > 0 ? metaH + 2 : 0);
        // 文字不再固定最多 4 行：按气泡可用高度完整换行显示（只有极长文本才在末尾省略）
        int maxLines = Math.Max(1, (int)Math.Floor((maxBubbleH - fixedH) / lineH));
        var lines = WrapText(g, mainText, _textFont, maxTextW, Math.Min(maxLines, 60));

        float textW = 0;
        foreach (var ln in lines) textW = Math.Max(textW, g.MeasureString(ln, _textFont, int.MaxValue, _sf).Width);
        float metaW = string.IsNullOrEmpty(metaText) ? 0 : g.MeasureString(metaText, _metaFont, int.MaxValue, _sf).Width;
        float contentW = Math.Max(Math.Max(textW, metaW), Math.Max(imgW, 46));
        int bw = (int)Math.Ceiling(contentW + padX * 2);
        bw = Math.Clamp(bw, 84, maxTextW + padX * 2);
        float innerH = imgH + gapImg + lines.Count * lineH + (metaH > 0 ? metaH + 2 : 0);
        int bh = (int)Math.Ceiling(padTop + innerH + padBottom);

        int wantBx = WinW / 2 - bw / 2, minBx = 4, maxBx = Math.Max(4, WinW - bw - 4);
        int bx = Math.Clamp(wantBx, minBx, maxBx);
        // 桌宠贴在屏幕左右边缘时（窗口有一部分在屏幕外），把气泡挪进屏幕可见范围，避免气泡被屏幕边缘裁掉
        var area = CurrentArea();
        int visL = Math.Max(0, area.Left - WinX), visR = Math.Min(WinW, area.Right - WinX); // 窗口里落在屏幕内的水平范围
        const int edgePad = 2; // 给边框/阴影留 2px，别贴着屏幕边缘
        if (visR - visL >= bw + edgePad * 2)
        {
            int lo = Math.Min(maxBx, Math.Max(minBx, visL + edgePad));
            int hi = Math.Max(lo, Math.Min(maxBx, visR - bw - edgePad));
            bx = Math.Clamp(wantBx, lo, hi);
        }
        else if (visR > visL)
        {
            // 窗口可见部分比气泡还窄：靠哪边可见就贴哪边
            bx = visL > 0 ? maxBx : minBx;
        }
        int by = Math.Max(2, bubbleBottom - bh);

        using var path = RoundedRect(new RectangleF(bx, by, bw, bh), 14f);
        using (var shadowPath = RoundedRect(new RectangleF(bx + 1, by + 3, bw, bh), 14f))
            g.FillPath(_shadowBrush, shadowPath);
        g.FillPath(_bubbleFill, path);
        g.DrawPath(_bubbleBorder, path);

        // 小尾巴指向头顶（气泡为避开屏幕边缘平移后，尾巴仍尽量朝桌宠中心）
        int cx = WinW / 2;
        cx = Math.Clamp(cx, bx + 22, bx + bw - 22);
        using (var tail = new GraphicsPath())
        {
            tail.AddPolygon(new[]
            {
                new PointF(cx - 8, by + bh - 1), new PointF(cx + 8, by + bh - 1), new PointF(cx, by + bh + tailH - 2),
            });
            g.FillPath(_bubbleFill, tail);
            g.DrawLine(_bubbleBorder, cx - 8, by + bh - 1, cx, by + bh + tailH - 2);
            g.DrawLine(_bubbleBorder, cx + 8, by + bh - 1, cx, by + bh + tailH - 2);
        }

        float ty = by + padTop;
        if (meme != null && imgW > 0 && imgH > 0)
        {
            float ix = bx + (bw - imgW) / 2f;
            var oldInterp = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(meme, ix, ty, imgW, imgH);
            g.InterpolationMode = oldInterp;
            ty += imgH + gapImg;
        }
        foreach (var ln in lines)
        {
            g.DrawString(ln, _textFont, _textBrush, bx + padX, ty, _sf);
            ty += lineH;
        }
        if (!string.IsNullOrEmpty(metaText))
        {
            ty += 2;
            g.DrawString(metaText, _metaFont, _metaBrush, bx + padX, ty, _sf);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static List<string> WrapText(Graphics g, string text, Font font, int maxWidth, int maxLines)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;
        var sb = new StringBuilder();
        foreach (var rawLine in text.Replace("\r", "").Split('\n'))
        {
            sb.Clear();
            foreach (char ch in rawLine)
            {
                string candidate = sb.ToString() + ch;
                if (sb.Length > 0 && g.MeasureString(candidate, font, int.MaxValue, GenericTypographicNoWrap).Width > maxWidth)
                {
                    lines.Add(sb.ToString());
                    sb.Clear();
                    if (lines.Count >= maxLines) break;
                }
                sb.Append(ch);
            }
            if (lines.Count >= maxLines) break;
            if (sb.Length > 0) lines.Add(sb.ToString());
            if (lines.Count >= maxLines) break;
        }
        if (lines.Count > maxLines) lines = lines.Take(maxLines).ToList();
        int totalChars = lines.Sum(l => l.Length);
        if (totalChars < text.Replace("\n", "").Length && lines.Count > 0)
        {
            string last = lines[^1];
            if (last.Length > 1) lines[^1] = last[..^1] + "…";
            else lines[^1] = last + "…";
        }
        return lines;
    }

    private static string Shorten(string text, int max)
    {
        text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length <= max ? text : text[..max] + "…";
    }

    /// <summary>气泡台词：保留换行（WrapText 支持分段），只做首尾去空白与超长截断。</summary>
    private static string NormalizeSpeech(string text, int max)
    {
        text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return text.Length <= max ? text : text[..max] + "…";
    }

    // =====================================================================
    // 鼠标交互（点击 / 拖拽 / 甩抛 / 弹弓 / 右键菜单）
    // =====================================================================

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var cur = Cursor.Position;
        if (e.Button == MouseButtons.Right)
        {
            if (_dragging || NowMs < _justDraggedUntilMs) return;
            if (!IsOverPet(cur)) return;
            _menu.Show(cur);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (_menu.Visible) return;
        if (!IsOverPet(cur)) return;

        double now = NowMs;
        // 抓取飞行中的宠物：速度够快就打分（随后这次点击不再播普通点击动画）
        double speed = _flying ? Math.Sqrt(_flight.Vx * _flight.Vx + _flight.Vy * _flight.Vy) : 0;
        _pressScoreFired = false;
        if (speed >= Phys.ScoreMinSpeed)
        {
            int score = Phys.ClickScore(speed, StageW);
            _scorePopup = new ScorePopup { X = cur.X, Y = cur.Y, Score = score, Speed = speed, Size = StageW, StartMs = now };
            SpawnScoreBurst(cur, now);
            _pressScoreFired = true;
            PetLog.Write($"grab score speed={speed:F0} -> +{score}");
        }
        StopFlight();
        StopWalk(resume: false);
        _baifan = null;
        _followActive = false;
        _followVx = 0; _followVy = 0;
        _trail.Clear();
        _mouseDown = true;
        _dragging = false;
        _downCursor = cur;
        double cx = _bx + StageW / 2.0, cy = _by + StageH / 2.0;
        _pressOffX = cur.X - cx;
        _pressOffY = cur.Y - cy;
        _anchorX = cx;
        _anchorY = cy;
        bool sling = _hasLastPress && now - _lastPressAtMs < Phys.SlingshotDoubleMs;
        _dragSling = sling;
        _lastPressAtMs = sling ? 0 : now;
        _hasLastPress = !sling;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mouseDown) return;
        var cur = Cursor.Position;
        double dx = cur.X - _downCursor.X, dy = cur.Y - _downCursor.Y;
        if (!_dragging)
        {
            if (Math.Sqrt(dx * dx + dy * dy) < Phys.DragThreshold) return;
            _dragging = true;
            if (_sleepPhase == SleepPhase.None)
                PlayAnim(PetConfig.Pick(PetConfig.DragAnims), true, AnimKind.Drag, NowMs);
            PetLog.Write("drag start");
        }
        double now = NowMs;
        _trail.Add(new DragSample(now, cur.X, cur.Y));
        Phys.TrimTrail(_trail, now);
        _followTargetX = cur.X - _pressOffX - StageW / 2.0;
        _followTargetY = cur.Y - _pressOffY - StageH / 2.0;
        if (!_followActive)
        {
            _followActive = true;
            _followLastMs = now;
            _followVx = 0; _followVy = 0;
        }
    }

    private void FinishPress()
    {
        if (!_mouseDown) return;
        double now = NowMs;
        var cur = Cursor.Position;
        _mouseDown = false;
        if (Capture) Capture = false;
        if (_dragging)
        {
            _dragging = false;
            _justDraggedUntilMs = now + 100;
            _followActive = false;
            double bx = _bx, by = _by;
            var decision = DecideRelease(bx, by, _anchorX, _anchorY, _dragSling, _trail, now);
            _trail.Clear();
            if (_sleepPhase == SleepPhase.None)
                PlayAnim(PetConfig.Pick(PetConfig.Idle, _curAnim), false, AnimKind.PreChain, now);
            if (decision.Kind == "place")
            {
                ClampReachableBox();
                SaveWindowPosition();
            }
            else
            {
                StartFlight(bx, by, decision.Vx, decision.Vy, now);
            }
            PetLog.Write($"drag release kind={decision.Kind} v=({decision.Vx:F0},{decision.Vy:F0}) power={decision.Power:F2}");
            return;
        }
        if (_pressScoreFired)
        {
            _pressScoreFired = false;
            return;
        }
        HandlePetClick();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) FinishPress();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _mouseDown) FinishPress();
    }

    private ReleaseDecision DecideRelease(double bx, double by, double anchorX, double anchorY, bool sling, List<DragSample> trail, double now)
    {
        double halfW = StageW / 2.0, halfH = StageH / 2.0;
        if (sling)
        {
            double pullX = bx + halfW - anchorX;
            double pullY = by + halfH - anchorY;
            double dist = Math.Sqrt(pullX * pullX + pullY * pullY);
            double power = Phys.SlingshotPower(dist, StageW);
            double angle = Phys.PullAngle(pullX, pullY);
            var v = Phys.SlingshotVelocity(angle, power, Phys.ThrowPower);
            return new ReleaseDecision("sling", v.vx, v.vy, power, dist);
        }
        var vel = Phys.EstimateReleaseVelocity(trail, now);
        if (vel.HasValue) return new ReleaseDecision("throw", vel.Value.vx, vel.Value.vy, 0, 0);
        return new ReleaseDecision("place", 0, 0, 0, 0);
    }

    private void HandlePetClick(bool fromMenu = false)
    {
        double now = NowMs;
        if (_chatBox != null && _chatBox.Visible && !fromMenu)
        {
            _chatBox.Hide();
            return;
        }
        // 睡着时点击：真的睡着了 → 叫醒（挤压 + 音效，不播点击回应动画）；入睡过渡中 → 取消入睡并按普通点击
        if (_sleepPhase != SleepPhase.None)
        {
            if (_sleepPhase == SleepPhase.Start)
            {
                WakePet();
            }
            else
            {
                Sound.PlayClick();
                StartSquash(Phys.SqSquash, now);
                WakePet();
                return;
            }
        }
        StopFlight();
        StopWalk(resume: false);
        _baifan = null;
        _followActive = false;
        Sound.PlayClick();
        StartSquash(Phys.SqSquash, now);
        string anim = PetConfig.Pick(PetConfig.Clicks, _curAnim);
        PlayAnim(anim, false, AnimKind.OneShot, now);
        Speak(PetConfig.Pick(PetConfig.PetClickLines), 4500, now);
        _lastLocalPetMs = Environment.TickCount64;
        _ = _api.PetAsync();
        PetLog.Write("click: " + anim);
    }

    // =====================================================================
    // 右键菜单
    // =====================================================================

    private static Image? LoadThumb(string name)
    {
        try
        {
            string path = Path.Combine(Paths.AssetsDir, "memes", name + ".png");
            if (!File.Exists(path)) return null;
            using var src = Image.FromFile(path);
            var bmp = new Bitmap(28, 28);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new Rectangle(0, 0, 28, 28));
            return bmp;
        }
        catch { return null; }
    }

    private ToolStripMenuItem BuildAnimMenu()
    {
        var root = new ToolStripMenuItem("🎬 动作");
        void AddGroup(string label, IEnumerable<string> names)
        {
            var sub = new ToolStripMenuItem(label);
            foreach (var n in names)
            {
                var it = new ToolStripMenuItem(n);
                string anim = n;
                it.Click += (_, _) => OnMenuAnim(anim);
                sub.DropDownItems.Add(it);
            }
            if (sub.DropDownItems.Count > 0) root.DropDownItems.Add(sub);
        }
        AddGroup("待机", PetConfig.Idle);
        AddGroup("转向", PetConfig.Turn);
        AddGroup("拖拽", PetConfig.DragAnims);
        AddGroup("点击回应", PetConfig.Clicks);
        AddGroup("撞击", PetConfig.Impacts);
        AddGroup("移动", PetConfig.Moves.Select(m => m.Name));
        foreach (var cat in PetConfig.Categories) AddGroup(cat.Id, cat.Actions);
        AddGroup("碎碎念", PetConfig.WhisperAnims);
        AddGroup("工作状态", PetConfig.WorkStatusAnims);
        AddGroup("睡觉", PetConfig.SleepStartAnims.Concat(PetConfig.SleepLoopAnims).Concat(PetConfig.SleepEndAnims));
        AddGroup("吃白饭", PetConfig.BaifanAnims);
        return root;
    }

    private void BuildMenu()
    {
        _menu = new ContextMenuStrip { ShowImageMargin = true, ImageScalingSize = new Size(28, 28), Font = new Font("Microsoft YaHei UI", 9.5f) };

        _feedItem = new ToolStripMenuItem("🍙 投喂零食");
        _petItem = new ToolStripMenuItem("🫳 摸摸头");
        _baifanItem = new ToolStripMenuItem("🍚 吃白饭");
        _stopComputerItem = new ToolStripMenuItem("🛑 停止电脑操作");
        _pauseItem = new ToolStripMenuItem("⏸ 暂停种田");
        _quitItem = new ToolStripMenuItem("⏹ 结束游戏（存档并退出）");
        _chatItem = new ToolStripMenuItem("💬 和鱼鱼聊天…");
        _whisperItem = new ToolStripMenuItem("💭 碎碎念");
        _bubbleAlwaysItem = new ToolStripMenuItem("💬 常驻状态气泡")
        {
            ToolTipText = "默认关闭：只在说话、操作电脑或鼠标悬停在桌宠身上时显示气泡；勾选后恢复一直显示状态气泡"
        };
        _bubbleAlwaysItem.Click += (_, _) =>
        {
            _bubbleAlways = !_bubbleAlways;
            _bubbleAlwaysItem.Checked = _bubbleAlways;
            SaveWindowPosition();
            PetLog.Write("menu: bubbleAlways=" + (_bubbleAlways ? "on" : "off"));
            Render(NowMs);
        };
        _sleepItem = new ToolStripMenuItem("😴 睡觉");

        _feedItem.Click += async (_, _) => await DoFeedAsync();
        _petItem.Click += (_, _) => { if (SleepAllowedCheck()) HandlePetClick(fromMenu: true); };
        _baifanItem.Click += (_, _) => StartBaifan();
        _stopComputerItem.Click += async (_, _) => await DoStopComputerAsync();
        _pauseItem.Click += async (_, _) => await DoTogglePauseAsync();
        _quitItem.Click += async (_, _) => await DoQuitGameAsync();
        _chatItem.Click += (_, _) => OpenChatBox();
        _whisperItem.Click += (_, _) => TriggerWhisperManual();
        _sleepItem.Click += (_, _) => ToggleSleepMenu();

        // 开始游戏子菜单（与对话里的「打开星露谷 / 打开杀戮尖塔2」同一套后端接口）
        var launchMenu = new ToolStripMenuItem("🎮 开始游戏");
        var launchStardew = new ToolStripMenuItem("🌱 星露谷物语（去种田）");
        launchStardew.Click += async (_, _) => await DoLaunchGameAsync("stardew");
        var launchSts2 = new ToolStripMenuItem("🗼 杀戮尖塔 2（去爬塔）");
        launchSts2.Click += async (_, _) => await DoLaunchGameAsync("sts2");
        launchMenu.DropDownItems.AddRange(new ToolStripItem[] { launchStardew, launchSts2 });

        // 配图子菜单：纳入对话的配图 / 其他
        var memeRoot = new ToolStripMenuItem("🖼 配图");
        var memeChat = new ToolStripMenuItem("纳入对话的配图");
        var memeOther = new ToolStripMenuItem("其他");
        for (int i = 0; i < PetConfig.Memes.Length; i++)
        {
            var m = PetConfig.Memes[i];
            var it = new ToolStripMenuItem(m.Name) { ToolTipText = m.Desc };
            var img = LoadThumb(m.Name);
            if (img != null) it.Image = img;
            string name = m.Name;
            it.Click += (_, _) => TriggerWhisperImage(name);
            (i < PetConfig.ChatImageLimit ? memeChat : memeOther).DropDownItems.Add(it);
        }
        if (memeChat.DropDownItems.Count > 0) memeRoot.DropDownItems.Add(memeChat);
        if (memeOther.DropDownItems.Count > 0) memeRoot.DropDownItems.Add(memeOther);

        var animMenu = BuildAnimMenu();
        var sizeMenu = BuildScaleSubmenu();
        _hideItem = new ToolStripMenuItem("🙈 隐藏桌宠");
        _hideItem.Click += (_, _) => HidePet();
        _hudToggleItem = new ToolStripMenuItem("🪟 悬浮控制条");
        _hudToggleItem.Click += (_, _) => ToggleHud();

        var displayMenu = new ToolStripMenuItem("📍 显示位置");
        foreach (var corner in PetConfig.Corners)
        {
            var it = new ToolStripMenuItem(PetConfig.CornerLabels[corner]);
            string c = corner;
            it.Click += (_, _) =>
            {
                if (!SleepAllowedCheck()) return;
                GoToCorner(c);
                PetLog.Write("display corner: " + c);
            };
            displayMenu.DropDownItems.Add(it);
            _cornerItems.Add(it);
        }

        var homeItem = new ToolStripMenuItem("🏠 回到初始位置");
        homeItem.Click += (_, _) => { GoHome(); PetLog.Write("home"); };
        var exitItem = new ToolStripMenuItem("❌ 退出桌宠");
        exitItem.Click += (_, _) => Close();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _feedItem, _petItem, _baifanItem, _stopComputerItem, new ToolStripSeparator(),
            _pauseItem, _quitItem, launchMenu, _hudToggleItem, new ToolStripSeparator(),
            _chatItem, _whisperItem, _bubbleAlwaysItem, memeRoot, _sleepItem, animMenu, new ToolStripSeparator(),
            sizeMenu, displayMenu, _hideItem, homeItem, new ToolStripSeparator(), exitItem,
        });

        _menu.Opening += (_, _) =>
        {
            PetLog.Write("menu opening");
            RefreshScaleMenuState();
            _hudToggleItem.Text = (_hud != null && _hud.IsHudVisible) ? "🪟 隐藏悬浮控制条" : "🪟 显示悬浮控制条";
            var s = _snap;
            bool sd = s.Game == "stardew";
            _pauseItem.Text = s.Paused ? (sd ? "▶ 继续种田" : "▶ 继续爬塔") : (sd ? "⏸ 暂停种田" : "⏸ 暂停爬塔");
            _pauseItem.Enabled = s.Reachable;
            _quitItem.Visible = sd;
            _quitItem.Enabled = s.Reachable && s.Fresh;
            _sleepItem.Text = Sleeping ? "☀️ 起来" : "😴 睡觉";
            _bubbleAlwaysItem.Checked = _bubbleAlways;
            _stopComputerItem.Visible = s.ComputerActive;
            _stopComputerItem.Enabled = s.ComputerActive;
            string corner = CurrentCorner();
            for (int i = 0; i < _cornerItems.Count; i++)
                _cornerItems[i].Checked = PetConfig.Corners[i] == corner;
            // 菜单弹出前停住飞行与漫步（与 dsh-pet 一致）
            StopFlight();
            StopWalk(resume: _sleepPhase == SleepPhase.None);
            _baifan = null;
            _followActive = false;
        };
    }

    /// <summary>睡着时打扰类操作只弹拒绝台词。返回 false 表示已拒绝。</summary>
    private bool SleepAllowedCheck()
    {
        if (_sleepPhase == SleepPhase.None) return true;
        Speak(PetConfig.Pick(PetConfig.SleepRefuseTexts), 5000, NowMs);
        return false;
    }

    private void ToggleSleepMenu()
    {
        double now = NowMs;
        if (Sleeping)
        {
            WakePet();
            PetLog.Write("menu: wake");
            Render(now);
        }
        else
        {
            _manualSleep = true;
            _wakeSuppressAuto = false;
            _nextWhisperMs = now + 300_000;
            PetLog.Write("menu: sleep");
        }
    }

    private void OnMenuAnim(string anim)
    {
        if (!SleepAllowedCheck()) return;
        double now = NowMs;
        StopFlight(save: false);
        _baifan = null;
        _followActive = false;
        if (PetConfig.IsNoMirror(anim) && _facingRight) _facingRight = false;
        // 点播移动动画：走真实位移；边界内挪不动时退化为纯播放
        if (PetConfig.FindMove(anim) != null)
        {
            if (TryWalk(anim, now)) { PetLog.Write("menu anim (walk): " + anim); return; }
            StopWalk(resume: false);
        }
        else
        {
            StopWalk(resume: false);
        }
        PlayAnim(anim, false, AnimKind.OneShot, now);
        PetLog.Write("menu anim: " + anim);
    }

    private async Task DoFeedAsync()
    {
        if (!SleepAllowedCheck()) return;
        double now = NowMs;
        PetLog.Write("menu: feed");
        _lastLocalFeedMs = Environment.TickCount64;
        bool ok = await _api.FeedAsync();
        now = NowMs;
        if (ok)
        {
            if (_sleepPhase == SleepPhase.None)
            {
                StopWalk(resume: false);
                _baifan = null;
                PlayAnim("大口吃零食", false, AnimKind.OneShot, now);
            }
            Speak("投喂成功！真香～ 鱼鱼吃得好开心", 7000, now);
        }
        else
        {
            Speak("投喂失败…连不上本地后台", 5000, now);
        }
    }

    private async Task DoStopComputerAsync()
    {
        bool ok = await _api.StopComputerAsync();
        double now = NowMs;
        Speak(ok ? "好～鱼鱼已经停下来啦。" : "现在没有在操作电脑哦～", 5000, now);
    }

    private async Task DoLaunchGameAsync(string game)
    {
        if (!SleepAllowedCheck()) return;
        PetLog.Write("menu: launch " + game);
        Speak(game == "stardew" ? "好呀！鱼鱼这就打开星露谷～" : "好呀！鱼鱼这就打开杀戮尖塔 2～", 4000, NowMs);
        var (ok, message) = await _api.LaunchGameAsync(game);
        double now = NowMs;
        if (_sleepPhase != SleepPhase.None) return;
        if (!string.IsNullOrEmpty(message)) Speak(message, ok ? 9000 : 7000, now);
        if (ok) PlayAnim("点击回应-元气挥手", false, AnimKind.OneShot, now);
    }

    private async Task DoTogglePauseAsync()
    {
        if (!SleepAllowedCheck()) return;
        var s = _snap;
        bool currentlyEnabled = !s.Paused;
        bool enable = !currentlyEnabled;
        bool ok = await _api.SetEnabledAsync(enable);
        double now = NowMs;
        if (ok)
        {
            _manualSleep = false;
            _wakeSuppressAuto = false;
            Speak(enable ? "鱼鱼醒来啦！继续加油干活～" : "鱼鱼先打个盹，交给主人啦～ Zzz", 6000, now);
        }
        else
        {
            Speak("指令发送失败…连不上本地后台", 5000, now);
        }
    }

    private async Task DoQuitGameAsync()
    {
        if (!SleepAllowedCheck()) return;
        var r = MessageBox.Show(this,
            "确定要让鱼鱼结束星露谷吗？\n\n鱼鱼会先走回农舍睡一觉（自动存档），醒来后安全退出游戏。",
            "大肥鱼桌宠", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.OK) return;
        bool ok = await _api.QuitGameAsync();
        double now = NowMs;
        if (ok) Speak("收工啦！鱼鱼回家睡觉存档，然后关游戏～", 9000, now);
        else Speak("指令发送失败…连不上本地后台", 5000, now);
    }

    // =====================================================================
    // 聊天小窗
    // =====================================================================

    private void OpenChatBox()
    {
        if (!SleepAllowedCheck()) return;
        PetLog.Write($"OpenChatBox busy={_chatBusy} pos=({WinX},{WinY})");
        if (_chatBusy) return;
        try
        {
            if (_chatBox == null || _chatBox.IsDisposed)
            {
                _chatBox = new ChatBoxForm();
                _chatBox.Submitted += async (text) => await HandleChatAsync(text);
            }
            if (_chatBox.Visible)
            {
                _chatBox.Hide();
                return;
            }
            int x = Math.Clamp(WinX + (WinW - _chatBox.Width) / 2, 10, Screen.PrimaryScreen!.WorkingArea.Right - _chatBox.Width - 10);
            // 保持和旧版一致：出现在桌宠头顶上方约 240px 处（不再随 TopPad 变大而跑到窗口最顶端）
            int y = WinY + StageY - 240;
            if (y < 10) y = WinY + WinH - _chatBox.Height - 10;
            _chatBox.Location = new Point(x, y);
            _chatBox.Show();
            _chatBox.Activate();
            _chatBox.FocusInput();
            PetLog.Write($"chatbox shown at ({x},{y}) visible={_chatBox.Visible}");
        }
        catch (Exception ex)
        {
            PetLog.Write("OpenChatBox error: " + ex);
            Speak("聊天窗口打不开：" + ex.Message, 6000, NowMs);
        }
    }

    private async Task HandleChatAsync(string message)
    {
        double now = NowMs;
        PetLog.Write($"chat submit: {message}");
        _chatBusy = true;
        _chatBox?.SetBusy(true);
        if (_sleepPhase == SleepPhase.None)
        {
            StopWalk(resume: false);
            _baifan = null;
            PlayAnim(PetConfig.WorkStatusAnims[0], true, AnimKind.OneShot, now); // 思考冒泡
        }
        Speak("让鱼鱼想一想…", 30000, now);
        var (ok, text, noKey, image) = await _api.ChatAsync(message, _snap.Game);
        PetLog.Write($"chat reply ok={ok} noKey={noKey} image={image} text={Shorten(text, 60)}");
        _chatBusy = false;
        _chatBox?.SetBusy(false);
        now = NowMs;
        _nextWhisperMs = now + 300_000;
        if (ok)
        {
            if (_sleepPhase == SleepPhase.None)
                PlayAnim(PetConfig.Pick(PetConfig.Clicks), false, AnimKind.OneShot, now);
            Speak(text, 15000, now, image);
        }
        else
        {
            string err = text.Length > 180 ? text[..180] + "…" : text;
            Speak(noKey ? "还没有配置聊天 API Key，先右键让主人配置一下吧～" : "呜…聊天失败了：" + err, 10000, now);
            if (_sleepPhase == SleepPhase.None)
                PlayAnim("点击回应-害羞惊讶", false, AnimKind.OneShot, now);
        }
    }

    // =====================================================================
    // 桌宠大小缩放 / 隐藏到托盘 / 系统托盘图标 / 全局热键
    // =====================================================================

    private void ReallocateCanvas()
    {
        var oldG = _g;
        var oldBmp = _canvas;
        _canvas = new Bitmap(WinW, WinH, PixelFormat.Format32bppPArgb);
        _g = Graphics.FromImage(_canvas);
        _g.SmoothingMode = SmoothingMode.AntiAlias;
        _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        _g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        if (oldG != null) { try { oldG.Dispose(); } catch { } }
        if (oldBmp != null) { try { oldBmp.Dispose(); } catch { } }
    }

    private void ApplyPetScale(double scale, bool save = true)
    {
        scale = Math.Round(Math.Clamp(scale, MinPetScale, MaxPetScale), 2, MidpointRounding.AwayFromZero);
        if (Math.Abs(scale - _petScale) < 0.0005)
        {
            RefreshScaleMenuState();
            return;
        }
        // 以底部中心（脚底）为锚点缩放：桌宠不会跳走，贴边/贴地的位置关系保持自然
        double oldW = StageW, oldH = StageH;
        double centerX = _bx + oldW / 2.0, bottom = _by + oldH;
        _mouseDown = false;
        _dragging = false;
        if (Capture) Capture = false;
        StopFlight(save: false);
        StopWalk(resume: false);
        _baifan = null;
        _followActive = false;
        _trail.Clear();

        _petScale = scale;
        _bx = centerX - StageW / 2.0;
        _by = bottom - StageH;
        ClampReachableBox();
        ReallocateCanvas();
        try { Size = new Size(WinW, WinH); } catch { }
        if (save) SaveWindowPosition();
        RefreshScaleMenuState();
        Render(NowMs);
        PetLog.Write($"scale -> {Math.Round(_petScale * 100)}% stage={StageW}x{StageH} win={WinW}x{WinH}");
    }

    private void StepPetScale(int direction)
    {
        double next = Math.Round((_petScale + direction * 0.1) * 100) / 100.0;
        if (Math.Abs(next - _petScale) < 0.001) next = _petScale + direction * 0.01;
        ApplyPetScale(next);
    }

    private ToolStripMenuItem BuildScaleSubmenu()
    {
        var root = new ToolStripMenuItem("📏 桌宠大小");
        var header = new ToolStripMenuItem("当前：100%") { Enabled = false };
        _scaleHeaderItems.Add(header);
        var zoomIn = new ToolStripMenuItem("➕ 放大一点");
        zoomIn.Click += (_, _) => StepPetScale(+1);
        var zoomOut = new ToolStripMenuItem("➖ 缩小一点");
        zoomOut.Click += (_, _) => StepPetScale(-1);
        root.DropDownItems.Add(header);
        root.DropDownItems.Add(zoomIn);
        root.DropDownItems.Add(zoomOut);
        root.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (label, scale) in ScalePresets)
        {
            double s = scale;
            var it = new ToolStripMenuItem(label) { Checked = Math.Abs(s - _petScale) < 0.005 };
            it.Click += (_, _) => ApplyPetScale(s);
            _scalePresetItems.Add((it, s));
            root.DropDownItems.Add(it);
        }
        root.DropDownItems.Add(new ToolStripSeparator());
        var reset = new ToolStripMenuItem("↩ 恢复默认大小（100%）");
        reset.Click += (_, _) => ApplyPetScale(DefaultPetScale);
        root.DropDownItems.Add(reset);
        RefreshScaleMenuState();
        return root;
    }

    private void RefreshScaleMenuState()
    {
        int percent = (int)Math.Round(_petScale * 100);
        foreach (var header in _scaleHeaderItems) header.Text = $"当前：{percent}%";
        foreach (var (item, scale) in _scalePresetItems) item.Checked = Math.Abs(scale - _petScale) < 0.005;
    }

    private static Icon? LoadTrayIcon()
    {
        try
        {
            string png = Path.Combine(Paths.AssetsDir, "img", "avatar.png");
            if (!File.Exists(png)) return null;
            using var src = new Bitmap(png);
            using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                int side = Math.Min(src.Width, src.Height);
                var srcRect = new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side);
                g.DrawImage(src, new Rectangle(0, 0, 32, 32), srcRect, GraphicsUnit.Pixel);
            }
            IntPtr h = bmp.GetHicon();
            try
            {
                using var tmp = Icon.FromHandle(h);
                return (Icon)tmp.Clone();
            }
            finally { Native.DestroyIcon(h); }
        }
        catch { return null; }
    }

    private void BuildTrayIcon()
    {
        try
        {
            _trayIcon = LoadTrayIcon();
            _trayMenu = new ContextMenuStrip { ShowImageMargin = false, Font = new Font("Microsoft YaHei UI", 9.5f) };
            _trayToggleItem = new ToolStripMenuItem("🙈 隐藏桌宠");
            _trayToggleItem.Click += (_, _) => TogglePetVisible();
            _trayHudItem = new ToolStripMenuItem("🪟 悬浮控制条");
            _trayHudItem.Click += (_, _) => ToggleHud();
            var traySizeMenu = BuildScaleSubmenu();
            var trayExitItem = new ToolStripMenuItem("❌ 退出桌宠");
            trayExitItem.Click += (_, _) => Close();
            _trayMenu.Items.AddRange(new ToolStripItem[]
            {
                _trayToggleItem, _trayHudItem, traySizeMenu, new ToolStripSeparator(), trayExitItem,
            });
            _trayMenu.Opening += (_, _) =>
            {
                UpdateTrayState();
                RefreshScaleMenuState();
            };
            _tray = new NotifyIcon
            {
                Icon = _trayIcon,
                Text = "大肥鱼桌宠",
                Visible = true,
                ContextMenuStrip = _trayMenu,
            };
            _tray.DoubleClick += (_, _) => TogglePetVisible();
        }
        catch (Exception ex)
        {
            PetLog.Write("tray init failed: " + ex.Message);
        }
    }

    private void UpdateTrayState()
    {
        string hotkey = _hotkeyRegistered ? "（Ctrl+Alt+H）" : "";
        if (_trayToggleItem != null)
            _trayToggleItem.Text = (_petHidden ? "👁 显示桌宠" : "🙈 隐藏桌宠") + hotkey;
        if (_hideItem != null)
            _hideItem.Text = "🙈 隐藏桌宠" + hotkey;
        string hudText = (_hud != null && _hud.IsHudVisible) ? "🪟 隐藏悬浮控制条" : "🪟 显示悬浮控制条";
        if (_trayHudItem != null) _trayHudItem.Text = hudText;
        if (_hudToggleItem != null) _hudToggleItem.Text = hudText;
        if (_tray != null)
        {
            try
            {
                _tray.Text = _petHidden
                    ? "大肥鱼桌宠 · 已隐藏" + (_hotkeyRegistered ? "（Ctrl+Alt+H 显示）" : "（双击显示）")
                    : "大肥鱼桌宠" + (_hotkeyRegistered ? "（Ctrl+Alt+H 隐藏）" : "（双击图标切换）");
            }
            catch { }
        }
    }

    private void RegisterToggleHotkey()
    {
        if (_hotkeyRegistered) return;
        try
        {
            _hotkeyRegistered = Native.RegisterHotKey(Handle, ToggleHotkeyId,
                HOTKEY_MOD_CONTROL | HOTKEY_MOD_ALT | HOTKEY_MOD_NOREPEAT, (uint)Keys.H);
            PetLog.Write(_hotkeyRegistered ? "hotkey registered: Ctrl+Alt+H" : "hotkey register failed (Ctrl+Alt+H may be in use)");
        }
        catch { _hotkeyRegistered = false; }
        UpdateTrayState();
    }

    private void UnregisterToggleHotkey()
    {
        if (!_hotkeyRegistered) return;
        _hotkeyRegistered = false;
        try { Native.UnregisterHotKey(Handle, ToggleHotkeyId); } catch { }
    }

    private void HidePet()
    {
        if (_petHidden) return;
        _petHidden = true;
        try { _menu.Close(); } catch { }
        try { _chatBox?.Hide(); } catch { }
        if (Capture) { _mouseDown = false; _dragging = false; Capture = false; }
        StopFlight();
        StopWalk(resume: false);
        _baifan = null;
        _followActive = false;
        // 丢掉隐藏期间可能积压的事件，避免重新显示时突然弹旧消息
        while (_events.TryDequeue(out _)) { }
        _timer.Stop();
        Hide();
        UpdateTrayState();
        PetLog.Write("pet hidden");
        if (!_hideHintShown && _tray != null)
        {
            _hideHintShown = true;
            try
            {
                string how = _hotkeyRegistered ? "双击托盘图标，或按 Ctrl+Alt+H" : "双击托盘图标";
                _tray.ShowBalloonTip(2500, "大肥鱼桌宠", $"鱼鱼藏到系统托盘啦～{how}叫她出来。", ToolTipIcon.Info);
            }
            catch { }
        }
    }

    private void ShowPet()
    {
        if (!_petHidden) return;
        _petHidden = false;
        ClampReachableBox();
        Location = new Point(WinX, WinY);
        Size = new Size(WinW, WinH);
        Show();
        _lastTickMs = NowMs;
        _lastReassertTopMs = 0;
        _timer.Start();
        try { Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); } catch { }
        UpdateTrayState();
        double now = NowMs;
        if (_sleepPhase == SleepPhase.None)
        {
            PlayAnim(PetConfig.Pick(PetConfig.Clicks), false, AnimKind.OneShot, now);
            Speak("鱼鱼回来啦～", 3500, now);
        }
        Render(now);
        PetLog.Write("pet shown");
    }

    private void TogglePetVisible()
    {
        if (_petHidden) ShowPet();
        else HidePet();
    }

    /// <summary>切换悬浮控制条（两个模式的悬浮 UI 按钮）：桌宠被隐藏到托盘时也能用托盘菜单开关。</summary>
    private void ToggleHud()
    {
        if (_hud == null) return;
        if (_hud.IsHudVisible) _hud.HideHud();
        else _hud.ShowHud();
        UpdateTrayState();
        PetLog.Write(_hud.IsHudVisible ? "hud shown" : "hud hidden");
    }
}
