using System.Text.Json;
using Godot;

namespace SpireAutoPlay.Core;

public partial class AutoPlayController : Node
{
    private EventLog _log = null!;
    private AutoPilot _pilot = null!;
    private ControlState _control = new();
    private readonly CancellationTokenSource _cts = new();

    private bool _hotkeyPaused;
    private bool? _lastControlEnabled;
    private bool _f8Down;
    private double _controlTimer;
    private double _stateTimer;
    private bool _started;
    private long _lastStateErrorLog;

    private bool IsEnabled => !_hotkeyPaused && _control.Enabled;

    public override void _Ready()
    {
        try
        {
            AppPaths.EnsureDir();
            _log = new EventLog();
            _pilot = new AutoPilot(_log);
            PollControl();
            _started = true;
            _ = StartAutoLoopAsync();
            MainFile.Logger.Info("SpireAutoPlay controller ready.");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error("SpireAutoPlay controller init failed: " + ex);
        }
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
            // F8：暂停 / 继续自动爬塔。
            bool down = Input.IsKeyPressed(Key.F8);
            if (down && !_f8Down)
            {
                _hotkeyPaused = !_hotkeyPaused;
                _log.Add("control", _hotkeyPaused ? "F8：已暂停自动爬塔，交给你手动操作。" : "F8：继续自动爬塔。");
            }
            _f8Down = down;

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
                MainFile.Logger.Error("SpireAutoPlay process error: " + ex.Message);
            }
        }
    }

    private void PollControl()
    {
        var c = ControlReader.Read() ?? new ControlState();

        if (_lastControlEnabled.HasValue && c.Enabled != _lastControlEnabled.Value)
        {
            // 配置文件里的开关变化；清除本地 F8 暂停覆盖。
            _hotkeyPaused = false;
            _log.Add("control", c.Enabled ? "收到配置：继续自动爬塔。" : "收到配置：暂停自动爬塔。");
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
            var state = SnapshotBuilder.Build(_pilot, _log, _control, IsEnabled, _hotkeyPaused);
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
        try { _cts.Cancel(); } catch { }
    }
}
