using System.Numerics;
using System.Runtime.InteropServices;

namespace Universe.Rendering;

/// <summary>Backend-neutral draw packet produced by the isolated Dear ImGui UI assembly.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct DiagnosticsUiVertex(Vector2 Position, Vector2 Uv, uint Color);
public readonly record struct DiagnosticsUiCommand(uint ElementCount, uint IndexOffset, uint VertexOffset,
    Vector4 ClipRectangle, nint TextureId);
public sealed record DiagnosticsUiList(DiagnosticsUiVertex[] Vertices, ushort[] Indices,
    DiagnosticsUiCommand[] Commands);
public sealed record DiagnosticsUiFrame(Vector2 DisplaySize, Vector2 FramebufferScale, byte[] FontRgba,
    int FontWidth, int FontHeight, IReadOnlyList<DiagnosticsUiList> Lists,
    bool WantCaptureMouse, bool WantCaptureKeyboard);
