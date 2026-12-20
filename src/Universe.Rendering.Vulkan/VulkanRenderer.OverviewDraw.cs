using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Universe.Core;
using Universe.Rendering;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    // GLSL reads four column vectors from the row-major Numerics matrix, transposing it for column-vector multiplication.
    [StructLayout(LayoutKind.Sequential)]
    private struct OverviewDraw
    {
        public Matrix4x4 Projection;
        public Vector4 CenterRadius;
        public Vector4 Color;
        public Vector4 Shape;
        public Vector4 Light;
    }

    private void RecordOverview(uint imageIndex, OverviewFrame frame, DiagnosticsUiFrame? diagnosticsUi)
    {
        var targets = _overviewTargets!;
        BeginFrameCommands();
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TopOfPipeBit, _timestamps, 0);
        if (diagnosticsUi is not null)
        {
            RecordImGuiTextureUpload(diagnosticsUi);
            PrepareImGuiBuffers(diagnosticsUi);
        }

        var clears = stackalloc ClearValue[2];
        clears[0] = new ClearValue { Color = new() { Float32_0 = .003f, Float32_1 = .006f, Float32_2 = .015f, Float32_3 = 1 } };
        clears[1] = new ClearValue { DepthStencil = new(1, 0) };
        var bounds = new Rect2D(default, _extent);
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = targets.Pass, Framebuffer = targets.Framebuffers[imageIndex],
            RenderArea = bounds, ClearValueCount = 2, PClearValues = clears,
        };
        var viewport = new Viewport(0, 0, _extent.Width, _extent.Height, 0, 1);
        _vk.CmdBeginRenderPass(_command, &pass, SubpassContents.Inline);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, targets.Pipeline);
        var surfaceSet = _overviewSurfaceSet;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _overviewLayout, 0, 1, &surfaceSet, 0, null);
        _vk.CmdSetViewport(_command, 0, 1, &viewport);
        _vk.CmdSetScissor(_command, 0, 1, &bounds);

        var camera = frame.Camera;
        var draw = new OverviewDraw
        {
            Projection = camera.ViewProjection((double)_extent.Width / _extent.Height, frame.System),
        };
        float gamma = targets.ManualGamma ? 1 : 0;
        float guideHalfWidth = (float)(camera.WorldUnitsPerPixel(_extent.Height) * .65);
        foreach (var guide in frame.System.OrbitGuides)
        {
            draw.CenterRadius = new(camera.Relative(frame.System.IsPhysicalScale
                ? guide.PhysicalParentPosition : guide.OverviewParentPosition),
                (float)guide.Elements.SemiMajorAxisMetres);
            draw.Color = new(.18f, .24f, .34f, 1);
            draw.Shape = new(frame.System.IsPhysicalScale ? 3 : 4, (float)guide.Elements.Eccentricity,
                (float)guide.Elements.AscendingNodeRadians, (float)guide.Elements.InclinationRadians);
            draw.Light = new((float)guide.Elements.ArgumentOfPeriapsisRadians, guideHalfWidth, 0, gamma);
            DrawOverviewPrimitive(&draw, 128 * 6);
        }

        for (int bodyIndex = 0; bodyIndex < frame.System.Bodies.Length; bodyIndex++)
        {
            var body = frame.System.Bodies[bodyIndex];
            bool star = body.IsStar;
            bool selected = body.Id == frame.SelectedId;
            var center = camera.Relative(body.Position(frame.System.ScaleMode));
            if (body.Ring is { } ring)
            {
                draw.CenterRadius = new(center, (float)(frame.System.IsPhysicalScale ? ring.OuterRadiusM : ring.OverviewOuterRadius));
                draw.Color = new(ring.Color * .65f, 1);
                draw.Shape = new(2, (float)(frame.System.IsPhysicalScale ? ring.InnerRadiusM : ring.OverviewInnerRadius), 0, 0);
                draw.Light = new((float)ring.Normal.X, (float)ring.Normal.Y, (float)ring.Normal.Z, gamma);
                DrawOverviewPrimitive(&draw, 128 * 6);
            }
            Vector3 light = Vector3.Zero;
            if (!star)
            {
                Vector3 lightPosition = camera.Relative(frame.System.IsPhysicalScale
                    ? body.PhysicalLightPosition : body.OverviewLightPosition);
                Vector3 delta = lightPosition - center;
                if (delta.LengthSquared() > 0) light = Vector3.Normalize(delta);
            }
            double radius = body.DrawRadius(frame.System.ScaleMode);
            if (!frame.System.IsPhysicalScale)
            {
                double markerPixels = body.IsStar ? 6 : body.Key.Contains(".L", StringComparison.Ordinal) ? 2.5 : 4;
                radius = Math.Max(radius, camera.WorldUnitsPerPixel(_extent.Height) * markerPixels);
            }
            draw.CenterRadius = new(center, (float)radius);
            draw.Color = new(body.Color, (float)body.RotationPhaseRadians);
            draw.Shape = new(0, 0, star ? 1 : 0, (selected ? 1 : 0) | (frame.TerrainShaderDiagnostics ? 1024 : 0));
            draw.Light = new(light, gamma);
            if (frame.DrawSelectedTerrain && selected && body.Surface is { IsGasBody: false } && frame.System.IsPhysicalScale)
            {
                DrawTerrainTiles(frame, body, bodyIndex, ref draw, gamma);
                continue;
            }
            else
                DrawOverviewPrimitive(&draw, 28 * 18 * 6);
        }
        if (diagnosticsUi is not null) DrawImGui(diagnosticsUi);
        _vk.CmdEndRenderPass(_command);
        if (_capturePath is not null)
            RecordCaptureCopy(_images[imageIndex]);
        if(frame.TerrainShaderDiagnostics)
        {
            var memoryBarrier = new MemoryBarrier { SType=StructureType.MemoryBarrier, SrcAccessMask=AccessFlags.ShaderWriteBit, DstAccessMask=AccessFlags.HostReadBit };
            _vk.CmdPipelineBarrier(_command,PipelineStageFlags.VertexShaderBit,PipelineStageFlags.HostBit,0,1,&memoryBarrier,0,null,0,null);
        }
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _timestamps, 1);
        Check(_vk.EndCommandBuffer(_command), "finish overview commands");
    }

    private int LastTerrainPatchCount { get; set; }
    private int LastTerrainTriangleCount { get; set; }

    private void DrawTerrainTiles(OverviewFrame frame, OverviewBody body, int bodyIndex, ref OverviewDraw draw, float gamma)
    {
        LastTerrainPatchCount = frame.TerrainPatches.IsDefault ? 0 : frame.TerrainPatches.Length;
        LastTerrainTriangleCount = LastTerrainPatchCount * 4 * 4 * 2;
        foreach(var patch in frame.TerrainPatches)
            for(int edge=0;edge<4;edge++) if((patch.StitchEdges&(1<<edge))!=0) LastTerrainTriangleCount+=4;
        double surfaceClearance = double.IsFinite(frame.TerrainCameraClearanceM)
            ? frame.TerrainCameraClearanceM : frame.Camera.Distance - body.RadiusM;
        var projection = frame.Camera.ViewProjection((double)_extent.Width/_extent.Height, frame.System,
            Math.Max(.01, surfaceClearance), body.RadiusM * 2.5);
        draw.Projection = projection;
        draw.Shape = new(5,0,0,(frame.TerrainDiagnostic ? frame.TerrainDebugMode : 0) | (frame.TerrainShaderDiagnostics ? 1024 : 0));
        draw.Color = new(body.Color,0);
        Vector3 sun = frame.Camera.Relative(body.PhysicalLightPosition) - frame.Camera.Relative(body.PhysicalPosition);
        if (sun.LengthSquared() > 0) sun = Vector3.Normalize(sun); else sun = Vector3.UnitY;
        draw.Light = new(sun,gamma);
        OverviewDraw terrainDraw=draw;
        DrawOverviewPrimitive(&terrainDraw,4*4*6 + 4*4*6,0,(uint)LastTerrainPatchCount);
    }

    private void DrawOverviewPrimitive(OverviewDraw* draw, uint vertices, uint firstInstance = 0,uint instances=1)
    {
        _vk.CmdPushConstants(_command, _overviewLayout, OverviewStages, 0, (uint)sizeof(OverviewDraw), draw);
        _vk.CmdDraw(_command, vertices, instances, 0, firstInstance);
    }
}
