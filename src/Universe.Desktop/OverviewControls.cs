using System.Diagnostics;
using Silk.NET.GLFW;
using Silk.NET.Windowing;
using Universe.Core;
using Universe.Rendering;
using Universe.Simulation;

namespace Universe.Desktop;

internal sealed unsafe class OverviewControls : IDisposable
{
    private const double DaySeconds = 86400;
    private readonly Glfw _glfw = Glfw.GetApi();
    private readonly IWindow _window;
    private readonly WindowHandle* _handle;
    private readonly OverviewSceneModel _scene;
    private readonly SimulationTime _clock = new();
    private readonly GlfwCallbacks.ScrollCallback _scroll;
    private readonly GlfwCallbacks.ScrollCallback? _previousScroll;
    private readonly GlfwCallbacks.KeyCallback _key;
    private readonly GlfwCallbacks.KeyCallback? _previousKey;
    private OverviewScaleMode _scaleMode;
    private OverviewCamera _camera;
    private StableId _selectedId;
    private double _x, _y;
    private bool _orbiting, _panning, _tracking;
    private long _lastPollTimestamp = Stopwatch.GetTimestamp();
    private long _lastTitleTimestamp;

    public OverviewControls(IWindow window, OverviewSceneModel scene, OverviewScaleMode scaleMode)
    {
        _window = window;
        _scene = scene;
        _scaleMode = scaleMode;
        _clock.TimeScale = DaySeconds * 3;
        var initial = CurrentSystem;
        _selectedId = initial.Bodies[0].Id;
        _camera = OverviewCamera.Home(initial);
        _handle = (WindowHandle*)window.Handle;
        _scroll = (_, _, y) => _camera = _camera.Zoom(y, CurrentSystem);
        _previousScroll = _glfw.SetScrollCallback(_handle, _scroll);
        _key = OnKey;
        _previousKey = _glfw.SetKeyCallback(_handle, _key);
        UpdateTitle(initial);
    }

    private SystemOverview CurrentSystem => _scene.Evaluate(_clock.Seconds, _scaleMode);

    public OverviewFrame Frame
    {
        get
        {
            SystemOverview system = CurrentSystem;
            if (_tracking && system.Bodies.FirstOrDefault(x => x.Id == _selectedId) is { } selected)
                _camera = _camera with { Target = selected.Position(_scaleMode) };
            return new(system, _camera, _selectedId, _tracking, _clock.IsPaused, _clock.TimeScale);
        }
    }

    public void Poll()
    {
        long now = Stopwatch.GetTimestamp();
        _clock.Advance(Stopwatch.GetElapsedTime(_lastPollTimestamp, now));
        _lastPollTimestamp = now;
        _glfw.GetCursorPos(_handle, out double x, out double y);
        bool orbit = _glfw.GetMouseButton(_handle, 0) == (int)InputAction.Press;
        bool pan = _glfw.GetMouseButton(_handle, 1) == (int)InputAction.Press;
        if (pan && _panning)
            _camera = _camera.Pan(x - _x, y - _y, _window.Size.Y);
        else if (orbit && _orbiting)
            _camera = _camera.Rotate(x - _x, y - _y);
        (_x, _y, _orbiting, _panning) = (x, y, orbit, pan);
        if (Stopwatch.GetElapsedTime(_lastTitleTimestamp, now) >= TimeSpan.FromMilliseconds(500))
        {
            UpdateTitle(CurrentSystem);
            _lastTitleTimestamp = now;
        }
    }

    private void OnKey(WindowHandle* window, Keys key, int scanCode, InputAction action, KeyModifiers modifiers)
    {
        if (action != InputAction.Press) return;
        var system = CurrentSystem;
        switch (key)
        {
            case Keys.Tab:
                int index = Array.FindIndex(system.Bodies.ToArray(), x => x.Id == _selectedId);
                int step = (modifiers & KeyModifiers.Shift) != 0 ? -1 : 1;
                _selectedId = system.Bodies[(index + step + system.Bodies.Length) % system.Bodies.Length].Id;
                break;
            case Keys.F:
                _camera = _camera.Focus(system.Bodies.Single(x => x.Id == _selectedId), _scaleMode);
                _tracking = false;
                break;
            case Keys.T: _tracking = !_tracking; break;
            case Keys.Space: _clock.IsPaused = !_clock.IsPaused; break;
            case Keys.Equal: _clock.TimeScale = Math.Clamp(_clock.TimeScale * 10, -1e12, 1e12); break;
            case Keys.Minus: _clock.TimeScale = Math.Clamp(_clock.TimeScale / 10, -1e12, 1e12); break;
            case Keys.Left: _clock.Seek(_clock.Seconds - DaySeconds); break;
            case Keys.Right: _clock.Seek(_clock.Seconds + DaySeconds); break;
            case Keys.R: _clock.Seek(0); break;
            case Keys.M:
                _scaleMode = _scaleMode == OverviewScaleMode.Compressed ? OverviewScaleMode.Physical : OverviewScaleMode.Compressed;
                _camera = OverviewCamera.Home(_scene.Evaluate(_clock.Seconds, _scaleMode));
                break;
            case Keys.Home:
                _clock.Seek(0);
                _tracking = false;
                _camera = OverviewCamera.Home(_scene.Evaluate(0, _scaleMode));
                break;
            case Keys.Escape: _window.Close(); return;
        }
        UpdateTitle(CurrentSystem);
    }

    private void UpdateTitle(SystemOverview system)
    {
        var configuration = system.Configuration;
        var selected = system.Bodies.SingleOrDefault(x => x.Id == _selectedId);
        string time = FormattableString.Invariant($"t={system.TimeSeconds / DaySeconds:F2} d, {( _clock.IsPaused ? "paused" : $"{_clock.TimeScale / DaySeconds:G3} sim d/s" )}");
        _window.Title = FormattableString.Invariant(
            $"UniverseEngine | seed {configuration.Seed} · {configuration.StellarMassSolar:G4} M☉ · [Fe/H] {configuration.MetallicityDex:G3} · disk {configuration.DiskPercent:G3}% · {configuration.DiskLifetimeMyr:G3} Myr · {configuration.Population} · {_scene.Multiplicity} | {system.ScaleMode} · {time} | {Describe(selected, system.ScaleMode)}");
        if (!system.IsPhysicalScale)
            _window.Title = _window.Title.Replace("Compressed", "Compressed markers", StringComparison.Ordinal);
    }

    private static string Describe(OverviewBody? body, OverviewScaleMode mode) =>
        body is { } value ? OverviewScene.Describe(value, mode) : "no selection";

    public void Dispose()
    {
        _glfw.SetScrollCallback(_handle, _previousScroll);
        _glfw.SetKeyCallback(_handle, _previousKey);
        GC.KeepAlive(_scroll);
        GC.KeepAlive(_key);
        _glfw.Dispose();
    }
}
