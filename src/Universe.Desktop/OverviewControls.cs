using Silk.NET.GLFW;
using Silk.NET.Windowing;
using Universe.Rendering;

namespace Universe.Desktop;

internal sealed unsafe class OverviewControls : IDisposable
{
    private readonly Glfw _glfw = Glfw.GetApi();
    private readonly IWindow _window;
    private readonly WindowHandle* _handle;
    private readonly SystemOverview _system;
    private readonly GlfwCallbacks.ScrollCallback _scroll;
    private readonly GlfwCallbacks.ScrollCallback? _previousScroll;
    private readonly GlfwCallbacks.KeyCallback _key;
    private readonly GlfwCallbacks.KeyCallback? _previousKey;
    private OverviewCamera _camera;
    private double _x, _y;
    private bool _orbiting, _panning;
    private int _selected;

    public OverviewControls(IWindow window, SystemOverview system)
    {
        _window = window;
        _system = system;
        _camera = OverviewCamera.Home(system);
        _handle = (WindowHandle*)window.Handle;
        _scroll = (_, _, y) => _camera = _camera.Zoom(y, system.Extent);
        _previousScroll = _glfw.SetScrollCallback(_handle, _scroll);
        _key = OnKey;
        _previousKey = _glfw.SetKeyCallback(_handle, _key);
        UpdateTitle();
    }

    public OverviewFrame Frame => new(_system, _camera, _system.Bodies[_selected].Id);

    public void Poll()
    {
        _glfw.GetCursorPos(_handle, out double x, out double y);
        bool orbit = _glfw.GetMouseButton(_handle, 0) == (int)InputAction.Press;
        bool pan = _glfw.GetMouseButton(_handle, 1) == (int)InputAction.Press;
        if (pan && _panning)
            _camera = _camera.Pan(x - _x, y - _y, _window.Size.Y);
        else if (orbit && _orbiting)
            _camera = _camera.Rotate(x - _x, y - _y);
        (_x, _y, _orbiting, _panning) = (x, y, orbit, pan);

    }

    private void OnKey(WindowHandle* window, Keys key, int scanCode, InputAction action, KeyModifiers modifiers)
    {
        if (action != InputAction.Press)
            return;
        switch (key)
        {
            case Keys.Tab:
                int step = (modifiers & KeyModifiers.Shift) != 0 ? -1 : 1;
                _selected = (_selected + step + _system.Bodies.Length) % _system.Bodies.Length;
                UpdateTitle();
                break;
            case Keys.F: _camera = _camera.Focus(_system.Bodies[_selected]); break;
            case Keys.Home: _camera = OverviewCamera.Home(_system); break;
            case Keys.Escape: _window.Close(); break;
        }
    }

    private void UpdateTitle() => _window.Title = FormattableString.Invariant(
        $"UniverseEngine · Seed {_system.Seed:R} · {_selected + 1}/{_system.Bodies.Length} · {OverviewScene.Describe(_system.Bodies[_selected])}");

    public void Dispose()
    {
        _glfw.SetScrollCallback(_handle, _previousScroll);
        _glfw.SetKeyCallback(_handle, _previousKey);
        GC.KeepAlive(_scroll);
        GC.KeepAlive(_key);
        _glfw.Dispose();
    }
}
