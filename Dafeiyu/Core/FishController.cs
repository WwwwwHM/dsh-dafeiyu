using System.Text.Json;
using Godot;

namespace Dafeiyu.Core;

public partial class FishController : Node
{
    private PetEngine _pet = null!;
    private EventLog _log = null!;
    private AutoPilot _pilot = null!;
    private ControlState _control = new();
    private readonly CancellationTokenSource _cts = new();

    private bool _hotkeyPaused;
    private bool? _lastControlEnabled;
    private bool _f8Down;
    private bool _controlConnected;
    private double _controlTimer;
    private double _stateTimer;
    private double _petTimer;
    private bool _started;
    private long _lastStateErrorLog;

    private bool IsEnabled => !_hotkeyPaused && _control.Enabled;

    public override void _Ready()
    {
        try
        {
            AppPaths.EnsureDir();
            _log = new EventLog();
            _pet = new PetEngine();
            _pet.AttachLog(_log);
            _pilot = new AutoPilot(_pet, _log);
            PollControl();
            _lastControlFeedAndPetInit();
            _started = true;
            _ = StartAutoLoopAsync();
            MainFile.Logger.Info("Dafeiyu controller ready.");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error("Dafeiyu controller init failed: " + ex);
        }
    }

    private void _lastControlFeedAndPetInit()
    {
        // ApplyControl ignores the initial counters because AutoPilot starts with -1,
        // so no feeding/petting happens merely because the mod just started.
    }

    private async Task StartAutoLoopAsync()
    {
        try
        {
            await Task.Delay(1200, _cts.Token);
            await _pilot.RunLoopAsync(() => IsEnabled, _cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            MainFile.Logger.Error("Auto loop crashed: " + ex);
            try { _log.Add("error", "自动爬塔循环异常退出：" + ex.Message); } catch { }
        }
    }

    public override void _Process(double delta)
    {
        if (!_started) return;
        try
        {
            // F8: pause/resume toggle.
            bool down = Input.IsKeyPressed(Key.F8);
            if (down && !_f8Down)
            {
                _hotkeyPaused = !_hotkeyPaused;
                _log.Add("control", _hotkeyPaused ? "F8：鱼鱼暂停了，手动模式交给你。" : "F8：鱼鱼继续自动爬塔！");
            }
            _f8Down = down;

            _petTimer += delta;
            if (_petTimer >= 1.0)
            {
                _petTimer = 0;
                _pet.Tick(IsEnabled && _pilot.Mode is not ("main_menu" or "loading"));
            }

            _controlTimer += delta;
            if (_controlTimer >= 0.35)
            {
                _controlTimer = 0;
                PollControl();
            }

            _stateTimer += delta;
            if (_stateTimer >= 0.3)
            {
                _stateTimer = 0;
                WriteState();
            }
        }
        catch (Exception ex)
        {
            var now = System.Environment.TickCount64;
            if (now - _lastStateErrorLog > 5000)
            {
                _lastStateErrorLog = now;
                MainFile.Logger.Error("Dafeiyu process error: " + ex.Message);
            }
        }
    }

    private void PollControl()
    {
        bool exists = File.Exists(AppPaths.ControlFile);
        _controlConnected = exists;
        var c = ControlReader.Read();
        if (c == null) c = new ControlState();

        if (_lastControlEnabled.HasValue && c.Enabled != _lastControlEnabled.Value)
        {
            // Dashboard changed the switch; clear any local hotkey override.
            _hotkeyPaused = false;
            _log.Add("control", c.Enabled ? "收到指令：继续爬塔！" : "收到指令：暂停自动爬塔。");
        }
        _lastControlEnabled = c.Enabled;
        _control = c;
        _pilot?.SetCharacterPreference(c.Character);
        _pilot?.SetAscensionPreference(c.Ascension);
        _pilot?.ApplyControl(c);
    }

    private void WriteState()
    {
        try
        {
            var state = SnapshotBuilder.Build(_pet, _pilot, _log, _control, IsEnabled, _hotkeyPaused, _controlConnected);
            var json = JsonSerializer.Serialize(state, JsonOpts.Pretty);
            AppPaths.WriteAtomic(AppPaths.StateFile, json);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error("state write failed: " + ex.Message);
        }
    }

    public override void _ExitTree()
    {
        try
        {
            _cts.Cancel();
            _pet?.Save();
        }
        catch { }
    }
}
