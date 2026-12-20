using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using Universe.Diagnostics;
using Universe.Rendering;

namespace Universe.Diagnostics.UI;

public readonly record struct UiInput(Vector2 MousePosition, bool Left, bool Right, bool Middle,
    float WheelX, float WheelY, IReadOnlyList<char> Text, IReadOnlyList<(int Key, bool Down)> Keys);

/// <summary>ImGui immediate-mode panels and backend-neutral draw packet for the Vulkan renderer.</summary>
public sealed unsafe class DiagnosticsUi : IDisposable
{
    private readonly nint _context;
    private bool _disposed;
    private nint _iniFilename;
    private bool _showInspector = true, _showPerformance = true, _showSeedExplorer = true;
    private int _seed;
    private OverviewConfiguration? _lastConfiguration;
    private double _stellarMass = 1, _metallicity, _diskPercent = 3, _lifetime = 3;
    private int _population;
    private int _terrainMode;
    private float _histogramScale=1;
    private int _morphologyVersion=1;
    public int MorphologyVersion => _morphologyVersion+1;
    private bool _showLodOverlay = true, _showPatchBoundaries = true;
    private bool _terrainDebugEnabled;
    private string _latitude = "0", _longitude = "0";
    private string _status = "Enter body-fixed latitude/longitude or pick a visible patch.";
    private readonly List<char> _pendingText = [];
    private readonly List<(int Key, bool Down)> _pendingKeys = [];
    public bool WantCaptureMouse { get; private set; }
    public bool WantCaptureKeyboard { get; private set; }
    public string? SelectedBody { get; private set; }
    public bool DiagnosticsEnabled { get; private set; } = true;
    public bool GpuCompareRequested { get; private set; }
    public (string Latitude, string Longitude)? CoordinateRequest { get; private set; }
    public int? RequestedSeed { get; private set; }
    public OverviewConfiguration? RequestedConfiguration { get; private set; }
    public bool ExportRequested { get; private set; }
    public bool? RequestedPaused { get; private set; }
    public int TerrainDebugMode => _terrainMode | (_showLodOverlay ? 256 : 0) | (_showPatchBoundaries ? 512 : 0);
    public bool TerrainDebugEnabled => _terrainDebugEnabled;
    public (string Latitude, string Longitude)? ConsumeCoordinateRequest() { var value = CoordinateRequest; CoordinateRequest = null; return value; }
    public bool ConsumeGpuCompareRequest() { bool value = GpuCompareRequested; GpuCompareRequested = false; return value; }
    public int? ConsumeSeedRequest() { var value = RequestedSeed; RequestedSeed = null; return value; }
    public string? ConsumeSelectedBody() { var value = SelectedBody; SelectedBody = null; return value; }
    public OverviewConfiguration? ConsumeConfigurationRequest() { var value = RequestedConfiguration; RequestedConfiguration = null; return value; }
    public bool ConsumeExportRequest() { bool value = ExportRequested; ExportRequested = false; return value; }
    public bool? ConsumePausedRequest() { var value = RequestedPaused; RequestedPaused = null; return value; }

    public void OnKey(string name, bool down)
    {
        ImGuiKey? key = name switch
        {
            "Tab" => ImGuiKey.Tab, "Left" => ImGuiKey.LeftArrow, "Right" => ImGuiKey.RightArrow,
            "Up" => ImGuiKey.UpArrow, "Down" => ImGuiKey.DownArrow, "PageUp" => ImGuiKey.PageUp,
            "PageDown" => ImGuiKey.PageDown, "Home" => ImGuiKey.Home, "End" => ImGuiKey.End,
            "Insert" => ImGuiKey.Insert, "Delete" => ImGuiKey.Delete, "Backspace" => ImGuiKey.Backspace,
            "Space" => ImGuiKey.Space, "Enter" => ImGuiKey.Enter, "Escape" => ImGuiKey.Escape,
            "A" => ImGuiKey.A, "C" => ImGuiKey.C, "V" => ImGuiKey.V, "X" => ImGuiKey.X, "Y" => ImGuiKey.Y, "Z" => ImGuiKey.Z,
            "LeftControl" => ImGuiKey.LeftCtrl, "RightControl" => ImGuiKey.RightCtrl,
            "LeftShift" => ImGuiKey.LeftShift, "RightShift" => ImGuiKey.RightShift,
            _ => null,
        };
        if (key is { } mapped) _pendingKeys.Add(((int)mapped, down));
    }

    public void OnText(char character) { if (!char.IsControl(character)) _pendingText.Add(character); }
    public void SetStatus(string value) => _status = value;
    public UiInput CreateInput(Vector2 mouse, bool left, bool right, bool middle, float wheelX, float wheelY)
    {
        var input = new UiInput(mouse, left, right, middle, wheelX, wheelY, _pendingText.ToArray(), _pendingKeys.ToArray());
        _pendingText.Clear(); _pendingKeys.Clear();
        return input;
    }
    private byte[]? _fontPixels;
    private int _fontWidth, _fontHeight;

    public DiagnosticsUi(int morphologyVersion = 2)
    {
        if (morphologyVersion is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(morphologyVersion));
        _morphologyVersion = morphologyVersion - 1;
        _context = ImGui.CreateContext();
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigDockingWithShift = false;
        string layoutDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniverseEngine");
        Directory.CreateDirectory(layoutDirectory);
        _iniFilename = Marshal.StringToCoTaskMemUTF8(Path.Combine(layoutDirectory, "diagnostics-layout.ini"));
        io.NativePtr->IniFilename = (byte*)_iniFilename;
        ImGui.StyleColorsDark();
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out _fontWidth, out _fontHeight, out int bytesPerPixel);
        _fontPixels = new ReadOnlySpan<byte>(pixels, checked(_fontWidth * _fontHeight * bytesPerPixel)).ToArray();
        io.Fonts.SetTexID(1);
    }

    public DiagnosticsUiFrame BuildFrame(float width, float height, float framebufferScaleX, float framebufferScaleY,
        float deltaSeconds, UiInput input, bool simulationPaused,
        string[] bodyLabels, string selectedBody, string summary, IReadOnlyList<DiagnosticField> fields,
        ReadOnlySpan<double> frameMs, bool diagnosticsEnabled, OverviewConfiguration configuration,
        string performanceDetails)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ImGui.SetCurrentContext(_context);
        var io = ImGui.GetIO();
        io.DisplaySize = new(width, height);
        io.DisplayFramebufferScale = new(Math.Max(1, framebufferScaleX), Math.Max(1, framebufferScaleY));
        io.DeltaTime = Math.Max(1f / 1000, deltaSeconds);
        io.AddMousePosEvent(input.MousePosition.X, input.MousePosition.Y);
        io.AddMouseButtonEvent(0, input.Left); io.AddMouseButtonEvent(1, input.Right); io.AddMouseButtonEvent(2, input.Middle);
        io.AddMouseWheelEvent(input.WheelX, input.WheelY);
        foreach (char c in input.Text) io.AddInputCharacter(c);
        foreach (var key in input.Keys) io.AddKeyEvent((ImGuiKey)key.Key, key.Down);

        ImGui.NewFrame();
        ImGui.DockSpaceOverViewport(0, ImGui.GetMainViewport(), ImGuiDockNodeFlags.PassthruCentralNode);
        if (_lastConfiguration != configuration)
        {
            _lastConfiguration = configuration;
            _seed = checked((int)configuration.Seed); _stellarMass = configuration.StellarMassSolar;
            _metallicity = configuration.MetallicityDex; _diskPercent = configuration.DiskPercent;
            _lifetime = configuration.DiskLifetimeMyr; _population = configuration.Population == OverviewPopulationMode.Procedural ? 0 : 1;
        }
        if (ImGui.BeginMainMenuBar())
        {
            if (ImGui.Button(simulationPaused ? "Resume days" : "Pause days"))
                RequestedPaused = !simulationPaused;
            ImGui.SameLine();
            if (ImGui.BeginMenu("Diagnostics"))
            {
                ImGui.MenuItem("Planetary Inspector", null, ref _showInspector);
                ImGui.MenuItem("Performance", null, ref _showPerformance);
                ImGui.MenuItem("Seed Explorer", null, ref _showSeedExplorer);
                ImGui.EndMenu();
            }
            ImGui.EndMainMenuBar();
        }
        if (_showInspector)
        {
            ImGui.SetNextWindowPos(new(20, 35), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new(470, 610), ImGuiCond.FirstUseEver);
        }
        if (_showInspector && ImGui.Begin("Planetary Inspector", ref _showInspector))
        {
            ImGui.TextUnformatted(summary);
            ImGui.Separator();
            ImGui.TextUnformatted("System body");
            ImGui.Combo("Inspection morphology", ref _morphologyVersion, "Legacy v1\0Multiscale v2\0", 2);
            ImGui.TextUnformatted("Query refreshes the 256 sample elevation distribution.");
            foreach (string body in bodyLabels)
                if (ImGui.Selectable(body, BodyKey(body) == selectedBody)) { _status = $"Selected {body}"; SelectedBody = BodyKey(body); }
            ImGui.InputText("Latitude (deg)", ref _latitude, 32);
            ImGui.InputText("Longitude (deg)", ref _longitude, 32);
            if (ImGui.Button("Query canonical CPU surface"))
            {
                CoordinateRequest = (_latitude, _longitude);
                _status = GeographicCoordinate.TryParse(_latitude, _longitude, out _)
                    ? "Coordinate accepted; inspect the listed canonical fields below."
                    : "Invalid coordinate. Latitude [-90,90], longitude [-180,180].";
            }
            ImGui.SameLine();
            if (ImGui.Button("Compare with GPU")) GpuCompareRequested = true;
            ImGui.TextWrapped(_status);
            ImGui.Separator();
            var distribution=fields.Where(f=>f.Name.StartsWith("elevationHistogram.",StringComparison.Ordinal)).Select(f=>(float)(f.Value??0)).ToArray();
            if(distribution.Length>0) {
                ImGui.SliderFloat("Histogram inspection scale",ref _histogramScale,.25f,4f);
                ImGui.PlotHistogram("Elevation distribution",ref distribution[0],distribution.Length,0,null,0,Math.Max(1,distribution.Max()/_histogramScale),new(0,65));
            }
            foreach (var field in fields)
            {
                string value = field.TextValue ?? (field.Value is { } number
                    ? number.ToString("G8", System.Globalization.CultureInfo.InvariantCulture)
                    : field.Explanation ?? "unavailable");
                ImGui.Text($"{field.Name}: {value} [{field.Availability}]");
            }
            if (ImGui.Button("Export reproducible JSON")) ExportRequested = true;
            ImGui.SameLine();
            if (ImGui.Button("Save atlas case")) ExportRequested = true;
        }
        ImGui.End();
        if (_showPerformance)
        {
            ImGui.SetNextWindowPos(new(510, 35), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new(420, 300), ImGuiCond.FirstUseEver);
        }
        if (_showPerformance && ImGui.Begin("Performance", ref _showPerformance))
        {
            if (ImGui.Checkbox("Diagnostics enabled", ref diagnosticsEnabled)) DiagnosticsEnabled = diagnosticsEnabled;
            if (frameMs.Length > 0)
            {
                float[] samples = frameMs.ToArray().Select(x => (float)x).ToArray();
                ImGui.PlotLines("Frame ms", ref samples[0], samples.Length, 0, null, 0, float.MaxValue, new(0, 70));
                ImGui.Text($"latest {samples[^1]:F2} ms · samples {samples.Length}");
            }
            else ImGui.TextUnformatted("Frame timing unavailable");
            ImGui.TextWrapped(performanceDetails);
        }
        ImGui.End();
        if (_showSeedExplorer)
        {
            ImGui.SetNextWindowPos(new(510, 355), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new(420, 200), ImGuiCond.FirstUseEver);
        }
        if (_showSeedExplorer && ImGui.Begin("Seed Explorer", ref _showSeedExplorer))
        {
            ImGui.InputInt("Seed", ref _seed);
            ImGui.InputDouble("Stellar mass (solar)", ref _stellarMass, .1, 1, "%.4f");
            ImGui.InputDouble("Metallicity (dex)", ref _metallicity, .1, .5, "%.3f");
            ImGui.InputDouble("Disk percent", ref _diskPercent, .1, 1, "%.3f");
            ImGui.InputDouble("Disk lifetime (Myr)", ref _lifetime, .1, 1, "%.3f");
            ImGui.Combo("Population", ref _population, "Procedural\0Manual\0", 2);
            if (ImGui.Button("Previous")) { _seed--; RequestedSeed = _seed; }
            ImGui.SameLine(); if (ImGui.Button("Next")) { _seed++; RequestedSeed = _seed; }
            ImGui.SameLine();
            if (ImGui.Button("Apply configuration"))
                RequestedConfiguration = new OverviewConfiguration(_seed, _stellarMass, _metallicity,
                    _diskPercent, _lifetime, _population == 0 ? OverviewPopulationMode.Procedural : OverviewPopulationMode.Manual);
            ImGui.SameLine(); if (ImGui.Button("Reset")) RequestedConfiguration = new OverviewConfiguration(42, 1, 0, 3, 3, OverviewPopulationMode.Procedural);
        }
        ImGui.End();
        ImGui.SetNextWindowPos(new(width * .68f, 35), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new(Math.Max(260, width * .30f), 270), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Planetary Atlas"))
        {
            ImGui.TextUnformatted("Representative seed atlas");
            foreach(int atlasSeed in new[]{0,14,31,42,99999}) { if(ImGui.SmallButton($"Seed {atlasSeed}")) RequestedSeed=atlasSeed; ImGui.SameLine(); }
            ImGui.NewLine();
            ImGui.TextUnformatted("Generated bodies · consistent focus distance · bounded to this system");
            foreach (string body in bodyLabels)
                if (ImGui.Selectable(body, BodyKey(body) == selectedBody)) SelectedBody = BodyKey(body);
        }
        ImGui.End();
        ImGui.SetNextWindowPos(new(width * .68f, 320), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new(Math.Max(260, width * .30f), 320), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Terrain Debug Layers"))
        {
            ImGui.Checkbox("Enable terrain debug", ref _terrainDebugEnabled);
            ImGui.Combo("Surface field", ref _terrainMode,
                "Albedo\0Provinces\0Coast field\0Crater contribution\0Cube face\0LOD level\0Patch boundaries\0Macro relief\0Regional basins\0Ridge chains\0Albedo linear\0Roughness\0Ice proxy\0Sediment proxy\0Iron proxy\0Volcanic proxy\0", 16);
            ImGui.Checkbox("LOD tint overlay", ref _showLodOverlay);
            ImGui.Checkbox("Patch boundary overlay", ref _showPatchBoundaries);
            ImGui.TextUnformatted("Culling counts: available from selector diagnostics. Residency visualization: unavailable (no terrain residency service in N3.3).");
        }
        ImGui.End();
        ImGui.Render();
        WantCaptureMouse = io.WantCaptureMouse;
        WantCaptureKeyboard = io.WantCaptureKeyboard;
        return CopyDrawData(ImGui.GetDrawData(), io.WantCaptureMouse, io.WantCaptureKeyboard);
    }

    private static string BodyKey(string label)
    {
        int separator = label.IndexOf(' ');
        return separator < 0 ? label : label[..separator];
    }

    private DiagnosticsUiFrame CopyDrawData(ImDrawDataPtr data, bool captureMouse, bool captureKeyboard)
    {
        if (_fontPixels is null)
            throw new InvalidOperationException("ImGui font atlas was not built during UI initialization.");
        var lists = new List<DiagnosticsUiList>(data.CmdListsCount);
        for (int listIndex = 0; listIndex < data.CmdListsCount; listIndex++)
        {
            ImDrawListPtr list = data.CmdLists[listIndex];
            var vertices = new DiagnosticsUiVertex[list.VtxBuffer.Size];
            ImDrawVert* sourceVertices = (ImDrawVert*)list.VtxBuffer.Data;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = new(sourceVertices[i].pos, sourceVertices[i].uv, sourceVertices[i].col);
            var indices = new ushort[list.IdxBuffer.Size];
            ushort* sourceIndices = (ushort*)list.IdxBuffer.Data;
            for (int i = 0; i < indices.Length; i++) indices[i] = sourceIndices[i];
            var commands = new DiagnosticsUiCommand[list.CmdBuffer.Size];
            for (int i = 0; i < commands.Length; i++)
            {
                var command = list.CmdBuffer[i];
                commands[i] = new(command.ElemCount, command.IdxOffset, command.VtxOffset, command.ClipRect, command.TextureId);
            }
            lists.Add(new DiagnosticsUiList(vertices, indices, commands));
        }
        return new(data.DisplaySize, data.FramebufferScale, _fontPixels, _fontWidth, _fontHeight,
            lists, captureMouse, captureKeyboard);
    }

    public void Dispose()
    {
        if (_disposed) return;
        ImGui.SetCurrentContext(_context);
        ImGui.DestroyContext(_context);
        if (_iniFilename != 0) Marshal.FreeCoTaskMem(_iniFilename);
        _disposed = true;
    }
}
