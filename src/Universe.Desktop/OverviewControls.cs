using System.Diagnostics;
using Silk.NET.GLFW;
using Silk.NET.Windowing;
using Universe.Core;
using Universe.Rendering;
using Universe.Generation;
using Universe.Simulation;
using Universe.Terrain;
using System.Collections.Immutable;
using Universe.Diagnostics.UI;
using System.Numerics;

namespace Universe.Desktop;

internal sealed unsafe class OverviewControls : IDisposable
{
    private const double DaySeconds = 86400;
    private readonly Glfw _glfw = Glfw.GetApi();
    private readonly IWindow _window;
    private readonly WindowHandle* _handle;
    private OverviewSceneModel _scene;
    private readonly SimulationTime _clock = new();
    private readonly GlfwCallbacks.ScrollCallback _scroll;
    private readonly GlfwCallbacks.ScrollCallback? _previousScroll;
    private readonly GlfwCallbacks.KeyCallback _key;
    private readonly GlfwCallbacks.KeyCallback? _previousKey;
    private readonly GlfwCallbacks.CharCallback _char;
    private readonly GlfwCallbacks.CharCallback? _previousChar;
    private readonly DiagnosticsUi? _diagnosticsUi;
    private double _uiWheelY;
    private OverviewScaleMode _scaleMode;
    private OverviewCamera _camera;
    private StableId _selectedId;
    private double _x, _y;
    private bool _orbiting, _panning, _tracking;
    private bool _terrainDiagnostic;
    private bool _terrainCollectDiagnostics;
    private PlanetTileSelectionDiagnostics? _terrainSelectionDiagnostics;
    private int _terrainDebugMode;
    private long _lastPollTimestamp = Stopwatch.GetTimestamp();
    private long _lastTitleTimestamp;
    private readonly Dictionary<StableId, HashSet<PlanetTile>> _previousTerrainTiles = [];
    private SurfacePatch[] _terrainPatchScratch = new SurfacePatch[64];
    private ImmutableArray<SurfacePatch> _cachedTerrainPatches=[];
    private TerrainSelectionCacheKey? _terrainSelectionKey;
    private SystemOverview? _cachedSystem;
    private double _cachedTime=double.NaN;
    private OverviewScaleMode _cachedScale;
    private int _terrainPatchCount, _terrainTriangles, _terrainEvaluations, _terrainCulled;
    private int _terrainMinimumLevel,_terrainMaximumLevel;
    private double _terrainSelectionMilliseconds, _terrainCpuMilliseconds, _terrainGpuMilliseconds;
    private ulong _terrainGpuBytes, _terrainUploadBytes;
    public bool TerrainDiagnostic => _terrainDiagnostic;
    public bool IsPaused => _clock.IsPaused;
    public int TerrainPatchCount => _terrainPatchCount;
    public int TerrainTriangleCount => _terrainTriangles;

    public void SetPaused(bool paused)
    {
        _clock.IsPaused = paused;
        UpdateTitle(CurrentSystem);
    }
    private OverviewBody? _terrainBenchmarkBody;
    private int _terrainBenchmarkPhase=-1;
    private double _benchmarkClearanceM;
    private double _benchmarkElevationM;

    public void BeginTerrainBenchmark(bool collectDiagnostics=false)
    {
        _terrainCollectDiagnostics=collectDiagnostics;
        var system=CurrentSystem;
        _terrainBenchmarkBody=system.Bodies.FirstOrDefault(b=>b.Surface is { IsGasBody:false });
        if(_terrainBenchmarkBody is not { } body || body.Surface is null || body.Id.Value==0)
            throw new InvalidOperationException("No solid body is available for the terrain benchmark.");
        _selectedId=body.Id; _scaleMode=OverviewScaleMode.Physical;
        _clock.Seek(0); _clock.IsPaused=true; _tracking=true;
        _camera=_camera.Focus(body,_scaleMode) with { Distance=body.RadiusM*8, Yaw=.18, Pitch=.72 };
    }

    public void SetTerrainBenchmarkPose(int phase, int morphologyVersion)
    {
        if (_terrainBenchmarkBody is null) throw new InvalidOperationException("Terrain benchmark was not started.");
        var body = CurrentSystem.Bodies.Single(b => b.Id == _selectedId);
        bool moving = (phase & 1) != 0;
        if (_terrainBenchmarkPhase == phase && !moving) return;
        if (_terrainBenchmarkPhase != phase)
        {
            _terrainBenchmarkPhase = phase;
            _camera = _camera with { Yaw = .18, Pitch = .72 };
        }
        double clearance = (phase / 2) switch { 0 => body.RadiusM * 7, 1 => 20_000, _ => 200 };
        _camera = _camera with { Target = body.PhysicalPosition, Distance = body.RadiusM };
        if (moving) _camera = _camera.Rotate(-.6, .08);
        Vector3d radial = (1 / body.RadiusM) * (_camera.Position - _camera.Target);
        var direction = body.BodyFixedToWorld.ApplyInverse(radial);
        var descriptor = Program.CreateSurfaceDescriptor(body.Surface!.Value);
        double v1 = PlanetarySurface.Query(descriptor with { FieldVersion = 1 }, direction).ElevationM;
        double v2 = PlanetarySurface.Query(descriptor with { FieldVersion = 2 }, direction).ElevationM;
        _benchmarkElevationM = morphologyVersion == 1 ? v1 : v2;
        double altitude = phase < 2 ? clearance : Math.Max(v1, v2) + clearance;
        _benchmarkClearanceM = altitude - _benchmarkElevationM;
        _camera = _camera with { Distance = body.RadiusM + altitude };
        if (phase >= 2) AimTerrainPoseAtSurface(body, direction, altitude);
    }

    public object BenchmarkEvidence(OverviewFrame frame, int morphologyVersion)
    {
        var body = frame.System.Bodies.Single(b => b.Id == frame.SelectedId);
        var surface = body.Surface is { } s ? Program.CreateSurfaceDescriptor(s) : (SurfaceDescriptor?)null;
        double cameraRadiusM = VectorLength(frame.Camera.Position-body.PhysicalPosition);
        return new { morphologyVersion, seed = frame.System.Configuration.Seed, body = body.Key, bodyId = body.Id.Value,
            materialContrastMode = _terrainDebugMode,
            body.RadiusM, simulationSeconds = frame.System.TimeSeconds, camera = frame.Camera,
            composition = surface is { } d ? new { d.IsGasBody,d.RadiusM,d.SurfaceTemperatureK,d.Water,d.IceFraction,d.Geo,d.Age,d.Morph,d.Erosion,d.Volcanic,d.ContinentRelief,d.MountainRelief,d.ValleyDepth } : null,
            radialAltitudeM = cameraRadiusM - body.RadiusM,
            selectorModeledCameraRadiusM = body.RadiusM + (cameraRadiusM-body.RadiusM),
            sampledElevationM = _benchmarkElevationM, canonicalClearanceM = _benchmarkClearanceM,
            lodDistribution = frame.TerrainPatches.GroupBy(p => p.Level).OrderBy(g=>g.Key).ToDictionary(g => g.Key, g => g.Count()),
            tileIds = frame.TerrainPatches.Select(p=>new { p.Face,p.Level,p.X,p.Y,p.StitchEdges }).ToArray(),
            cameraRadialBodyFixed = body.BodyFixedToWorld.ApplyInverse((1/VectorLength(frame.Camera.Position-body.PhysicalPosition))*(frame.Camera.Position-body.PhysicalPosition)),
            cameraForwardBodyFixed = body.BodyFixedToWorld.ApplyInverse((1/VectorLength(frame.Camera.Target-frame.Camera.Position))*(frame.Camera.Target-frame.Camera.Position)),
            viewportHeight = 1080, aspectRatio = 16.0/9.0, verticalFovRadians = Math.PI/4,
            selector = _terrainSelectionDiagnostics,
            terrainOverlayEnabled = frame.TerrainDiagnostic, bodyFixedToWorld = new[] { body.BodyFixedToWorld.Components.X, body.BodyFixedToWorld.Components.Y, body.BodyFixedToWorld.Components.Z, body.BodyFixedToWorld.Components.W } };
    }

    private static double VectorLength(Vector3d v)=>Math.Sqrt(v.X*v.X+v.Y*v.Y+v.Z*v.Z);

    private void AimTerrainPoseAtSurface(OverviewBody body, Vector3d bodyFixedRadial, double radialAltitudeM)
    {
        const double downwardAngleRadians = Math.PI / 15; // 12 degrees below the local horizon.
        Vector3d radialWorld = body.BodyFixedToWorld.Apply(bodyFixedRadial);
        Vector3d tangentFixed = Vector3d.Cross(new(0, 1, 0), bodyFixedRadial);
        if (VectorLength(tangentFixed) < 1e-9) tangentFixed = Vector3d.Cross(new(1, 0, 0), bodyFixedRadial);
        tangentFixed = (1 / VectorLength(tangentFixed)) * tangentFixed;
        Vector3d tangentWorld = body.BodyFixedToWorld.Apply(tangentFixed);
        Vector3d viewDirection = Math.Cos(downwardAngleRadians) * tangentWorld - Math.Sin(downwardAngleRadians) * radialWorld;
        Vector3d cameraPosition = body.PhysicalPosition + (body.RadiusM + radialAltitudeM) * radialWorld;
        double surfaceRadius = body.RadiusM + _benchmarkElevationM;
        double cameraRadius = surfaceRadius + _benchmarkClearanceM;
        double underRoot = surfaceRadius * surfaceRadius - cameraRadius * cameraRadius * Math.Cos(downwardAngleRadians) * Math.Cos(downwardAngleRadians);
        if (underRoot <= 0) return;
        double targetDistance = cameraRadius * Math.Sin(downwardAngleRadians) - Math.Sqrt(underRoot);
        if (!double.IsFinite(targetDistance) || targetDistance <= 0) return;
        Vector3d target = cameraPosition + targetDistance * viewDirection;
        Vector3d back = (-1 / targetDistance) * (target - cameraPosition);
        _camera = _camera with { Target = target, Distance = targetDistance,
            Yaw = Math.Atan2(back.X, back.Z), Pitch = Math.Asin(Math.Clamp(back.Y, -1, 1)) };
        _tracking = false;
    }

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
        _diagnosticsUi = null;
        _scroll = (_, _, y) => { _uiWheelY += y; if (_diagnosticsUi?.WantCaptureMouse != true) _camera = _camera.Zoom(y, CurrentSystem); };
        _previousScroll = _glfw.SetScrollCallback(_handle, _scroll);
        _key = OnKey;
        _previousKey = _glfw.SetKeyCallback(_handle, _key);
        _char = OnChar;
        _previousChar = _glfw.SetCharCallback(_handle, _char);
        UpdateTitle(initial);
    }

    public OverviewControls(IWindow window, OverviewSceneModel scene, OverviewScaleMode scaleMode, DiagnosticsUi diagnosticsUi)
        : this(window, scene, scaleMode)
    {
        _diagnosticsUi = diagnosticsUi;
    }

    public UiInput UiInput()
    {
        _glfw.GetCursorPos(_handle, out double x, out double y);
        double wheel = _uiWheelY; _uiWheelY = 0;
        return _diagnosticsUi!.CreateInput(new((float)x, (float)y),
            _glfw.GetMouseButton(_handle, 0) == (int)InputAction.Press,
            _glfw.GetMouseButton(_handle, 1) == (int)InputAction.Press,
            _glfw.GetMouseButton(_handle, 2) == (int)InputAction.Press, 0, (float)wheel);
    }

    public void SelectBody(string key)
    {
        var body = CurrentSystem.Bodies.FirstOrDefault(x => x.Key == key);
        if (body.Id.Value == 0) return;
        if (body.Surface is { IsGasBody: false })
        {
            _scaleMode = OverviewScaleMode.Physical;
        }
        _selectedId = body.Id;
        _camera = _camera.Focus(body, _scaleMode);
        _terrainSelectionKey = null;
        _tracking = false;
        UpdateTitle(CurrentSystem);
    }

    public void SetTerrainDebugMode(int mode, bool enabled)
    {
        int clampedMode = Math.Clamp(mode, 0, 1023);
        if (_terrainDebugMode == clampedMode && _terrainDiagnostic == enabled) return;
        _terrainDebugMode = clampedMode;
        // Overlay changes must never modify camera, scale, tracking or physical terrain enablement.
        _terrainDiagnostic = enabled;
        UpdateTitle(CurrentSystem);
    }

    public void ApplySeed(int seed)
    {
        var config = CurrentSystem.Configuration;
        ApplyConfiguration(config with { Seed = seed });
    }

    public bool ApplyConfiguration(OverviewConfiguration config)
    {
        if (config.StellarMassSolar is < .08 or > 60 || config.MetallicityDex is < -2.5 or > .7
            || config.DiskPercent is < .1 or > 10 || config.DiskLifetimeMyr is < .5 or > 10
            || Math.Abs((double)config.Seed) > 9007199254740991) return false;
        var input = new StellarGenerationInput(config.Seed, config.Population == OverviewPopulationMode.Procedural,
            config.StellarMassSolar * StellarUnits.SolarMassKg, config.MetallicityDex, config.DiskPercent,
            config.DiskLifetimeMyr * StellarUnits.MyrSeconds);
        _scene = OverviewScene.Create(input);
        _cachedSystem = null;
        _cachedTime = double.NaN;
        _clock.Seek(0);
        var system = CurrentSystem;
        _selectedId = system.Bodies[0].Id;
        _camera = OverviewCamera.Home(system);
        _tracking = false;
        _terrainSelectionKey = null;
        UpdateTitle(system);
        return true;
    }

    private void OnChar(WindowHandle* window, uint codepoint)
    {
        if (codepoint <= char.MaxValue) _diagnosticsUi?.OnText((char)codepoint);
        _previousChar?.Invoke(window, codepoint);
    }

    private SystemOverview CurrentSystem
    {
        get
        {
            if(_cachedSystem is not null && _cachedTime==_clock.Seconds && _cachedScale==_scaleMode) return _cachedSystem;
            _cachedTime=_clock.Seconds;_cachedScale=_scaleMode;_cachedSystem=_scene.Evaluate(_cachedTime,_cachedScale);
            return _cachedSystem;
        }
    }

    public OverviewFrame Frame
    {
        get
        {
            SystemOverview system = CurrentSystem;
            if (_tracking && system.Bodies.FirstOrDefault(x => x.Id == _selectedId) is { } selected)
                _camera = _camera with { Target = selected.Position(_scaleMode) };
            ImmutableArray<SurfacePatch> patches = [];
            if (system.IsPhysicalScale && system.Bodies.FirstOrDefault(x => x.Id == _selectedId) is { } target &&
                target.Surface is { IsGasBody: false })
            {
                var extent = _window.FramebufferSize;
                var key=new TerrainSelectionCacheKey(target.Id,_camera,target.Position(OverviewScaleMode.Physical),
                    target.BodyFixedToWorld,Math.Max(1,extent.X),Math.Max(1,extent.Y));
                if(_terrainSelectionKey==key) patches=_cachedTerrainPatches;
                else
                {
                    long selectionStart=Stopwatch.GetTimestamp();
                    Vector3d offset = _camera.Position - target.Position(OverviewScaleMode.Physical);
                    double distance = Math.Sqrt(offset.X*offset.X+offset.Y*offset.Y+offset.Z*offset.Z);
                    Vector3d radialFixed = target.BodyFixedToWorld.ApplyInverse((1/distance)*offset);
                    Vector3d forwardWorld=_camera.Target-_camera.Position;
                    double forwardLength=Math.Sqrt(forwardWorld.X*forwardWorld.X+forwardWorld.Y*forwardWorld.Y+forwardWorld.Z*forwardWorld.Z);
                    Vector3d forwardFixed=target.BodyFixedToWorld.ApplyInverse((1/forwardLength)*forwardWorld);
                    double radialAltitude = AdaptivePlanetaryGeometry.RadialAltitudeFromDistance(target.RadiusM,distance);
                    // Selection geometry must use the actual radial position, including
                    // negative datum clearance when terrain rises above the camera.
                    var selection = AdaptivePlanetaryGeometry.Select(target.RadiusM, radialAltitude,
                        Math.PI/4, Math.Max(1,extent.Y), 2, 12, 64, .15, radialFixed,
                        _previousTerrainTiles.GetValueOrDefault(target.Id),forwardFixed,(double)Math.Max(1,extent.X)/Math.Max(1,extent.Y),
                        _terrainCollectDiagnostics);
                    _terrainSelectionDiagnostics=selection.Diagnostics;
                    if(!_previousTerrainTiles.TryGetValue(target.Id,out var oldTiles)) _previousTerrainTiles[target.Id]=oldTiles=[];
                    oldTiles.Clear();foreach(var tile in selection.Tiles)oldTiles.Add(tile);
                    _terrainSelectionMilliseconds=Stopwatch.GetElapsedTime(selectionStart).TotalMilliseconds;
                    _terrainEvaluations=selection.Evaluations; _terrainCulled=selection.Culled;
                    if(_terrainPatchScratch.Length<selection.Tiles.Count)_terrainPatchScratch=new SurfacePatch[64];
                    var selectedTiles=selection.Tiles.ToHashSet();
                    for(int i=0;i<selection.Tiles.Count;i++)
                    {var t=selection.Tiles[i];_terrainPatchScratch[i]=new(t.Face,t.Level,t.X,t.Y,
                        AdaptivePlanetaryGeometry.Bounds(t).CenterDirection,
                        AdaptivePlanetaryGeometry.StitchMask(t,selectedTiles,12));}
                    _cachedTerrainPatches=ImmutableArray.Create(_terrainPatchScratch,0,selection.Tiles.Count);
                    _terrainSelectionKey=key; patches=_cachedTerrainPatches;
                    _terrainPatchCount=patches.Length; _terrainTriangles=patches.Length*4*4*2;
                    int stitchedEdges=0;
                    foreach(var patch in patches)
                        for(int edge=0;edge<4;edge++) if((patch.StitchEdges&(1<<edge))!=0) stitchedEdges++;
                    _terrainTriangles+=stitchedEdges*4;
                    _terrainMinimumLevel=selection.Tiles.Count==0?0:selection.Tiles[0].Level;
                    _terrainMaximumLevel=0;
                    foreach(var tile in selection.Tiles){_terrainMinimumLevel=Math.Min(_terrainMinimumLevel,tile.Level);_terrainMaximumLevel=Math.Max(_terrainMaximumLevel,tile.Level);}
                }
            }
            else _terrainSelectionKey=null;
            return new(system, _camera, _selectedId, _tracking, _clock.IsPaused, _clock.TimeScale,
                _terrainDiagnostic, patches, _terrainDebugMode, _terrainCollectDiagnostics,
                _terrainBenchmarkBody is not null ? _benchmarkClearanceM : _camera.Distance - system.Bodies.First(b=>b.Id==_selectedId).RadiusM);
        }
    }

    private readonly record struct TerrainSelectionCacheKey(StableId Id,OverviewCamera Camera,Vector3d Position,
        Universe.Core.Rotation3d Orientation,int Width,int Height);

    public void ReportTerrainPerformance(double cpuMs,double gpuMs,ulong gpuBytes,ulong uploadBytes)
    {
        _terrainCpuMilliseconds=cpuMs; _terrainGpuMilliseconds=gpuMs;
        _terrainGpuBytes=gpuBytes; _terrainUploadBytes=uploadBytes;
        if(_terrainDiagnostic) UpdateTitle(CurrentSystem);
    }

    public void Poll()
    {
        long now = Stopwatch.GetTimestamp();
        _clock.Advance(Stopwatch.GetElapsedTime(_lastPollTimestamp, now));
        _lastPollTimestamp = now;
        _glfw.GetCursorPos(_handle, out double x, out double y);
        bool captured = _diagnosticsUi?.WantCaptureMouse == true;
        bool orbit = !captured && _glfw.GetMouseButton(_handle, 0) == (int)InputAction.Press;
        bool pan = !captured && _glfw.GetMouseButton(_handle, 1) == (int)InputAction.Press;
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
        _diagnosticsUi?.OnKey(key.ToString(), action != InputAction.Release);
        if (_diagnosticsUi?.WantCaptureKeyboard == true && key != Keys.Escape) return;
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
            case Keys.G:
                _terrainDiagnostic = !_terrainDiagnostic;
                break;
            case Keys.T: _tracking = !_tracking; break;
            case Keys.LeftBracket when _scaleMode == OverviewScaleMode.Physical:
                double surfaceClearance=system.Bodies.Single(x=>x.Id==_selectedId).RadiusM + 200;
                _camera = _camera with { Distance = Math.Max(surfaceClearance, _camera.Distance * .5) };
                break;
            case Keys.RightBracket when _scaleMode == OverviewScaleMode.Physical: _camera = _camera with { Distance = Math.Min(system.Extent * 15, _camera.Distance * 2) }; break;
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
            $"UniverseEngine{(_terrainDiagnostic ? FormattableString.Invariant($" | TERRAIN GPU · G exits · [ ] altitude · {_terrainPatchCount} patches L{_terrainMinimumLevel}-{_terrainMaximumLevel}/{_terrainTriangles} tris · select {_terrainSelectionMilliseconds:F2} ms ({_terrainEvaluations} eval, {_terrainCulled} culled) · CPU/GPU {_terrainCpuMilliseconds:F2}/{_terrainGpuMilliseconds:F2} ms · GPU {_terrainGpuBytes/1048576.0:F1} MiB · uploads {_terrainUploadBytes} B") : "")} | seed {configuration.Seed} · {configuration.StellarMassSolar:G4} M☉ · [Fe/H] {configuration.MetallicityDex:G3} · disk {configuration.DiskPercent:G3}% · {configuration.DiskLifetimeMyr:G3} Myr · {configuration.Population} · {_scene.Multiplicity} | {system.ScaleMode} · {time} | {Describe(selected, system.ScaleMode)}");
        if (!system.IsPhysicalScale)
            _window.Title = _window.Title.Replace("Compressed", "Compressed markers", StringComparison.Ordinal);
    }

    private static string Describe(OverviewBody? body, OverviewScaleMode mode) =>
        body is { } value ? OverviewScene.Describe(value, mode) : "no selection";

    public void Dispose()
    {
        _glfw.SetScrollCallback(_handle, _previousScroll);
        _glfw.SetKeyCallback(_handle, _previousKey);
        _glfw.SetCharCallback(_handle, _previousChar);
        GC.KeepAlive(_scroll);
        GC.KeepAlive(_key);
        GC.KeepAlive(_char);
        _glfw.Dispose();
    }
}
