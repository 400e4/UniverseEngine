using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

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

    private void RecordOverview(uint imageIndex, OverviewFrame frame)
    {
        var targets = _overviewTargets!;
        BeginFrameCommands();
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TopOfPipeBit, _timestamps, 0);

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
        _vk.CmdSetViewport(_command, 0, 1, &viewport);
        _vk.CmdSetScissor(_command, 0, 1, &bounds);

        var camera = frame.Camera;
        var draw = new OverviewDraw
        {
            Projection = camera.ViewProjection((double)_extent.Width / _extent.Height, frame.System.Extent),
        };
        float gamma = targets.ManualGamma ? 1 : 0;
        float guideHalfWidth = (float)Math.Clamp(camera.Distance * .0018, .025, .24);
        foreach (var body in frame.System.Bodies.AsSpan())
        {
            bool star = body.DisplayOrbit == 0;
            bool selected = body.Id == frame.SelectedId;
            if (!star)
            {
                float orbit = (float)body.DisplayOrbit;
                float phase = (float)Math.Atan2(body.Position.Z, body.Position.X);
                float gap = (float)(1.25 * (body.Ring?.OuterRadius ?? body.DisplayRadius) / orbit);
                draw.CenterRadius = new(camera.Relative(default), orbit + guideHalfWidth);
                draw.Shape = new(1, orbit - guideHalfWidth, phase, gap);
                draw.Color = selected ? new(.19f, .42f, .69f, 1) : new(.026f, .050f, .087f, 1);
                draw.Light = new(0, 0, 0, gamma);
                DrawOverviewPrimitive(&draw, 128 * 6);
            }

            var center = camera.Relative(body.Position);
            if (body.Ring is { } ring)
            {
                draw.CenterRadius = new(center, (float)ring.OuterRadius);
                draw.Color = new(ring.Color * .65f, 1);
                draw.Shape = new(2, (float)ring.InnerRadius, 0, 0);
                DrawOverviewPrimitive(&draw, 128 * 6);
            }
            var light = star ? Vector3.Zero : Vector3.Normalize(new Vector3(
                -(float)body.Position.X, 0, -(float)body.Position.Z));
            draw.CenterRadius = new(center, (float)body.DisplayRadius);
            draw.Color = new(body.Color, 1);
            draw.Shape = new(0, 0, star ? 1 : 0, selected ? 1 : 0);
            draw.Light = new(light, gamma);
            DrawOverviewPrimitive(&draw, 28 * 18 * 6);
        }
        _vk.CmdEndRenderPass(_command);
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _timestamps, 1);
        Check(_vk.EndCommandBuffer(_command), "finish overview commands");
    }

    private void DrawOverviewPrimitive(OverviewDraw* draw, uint vertices)
    {
        _vk.CmdPushConstants(_command, _overviewLayout, OverviewStages, 0, (uint)sizeof(OverviewDraw), draw);
        _vk.CmdDraw(_command, vertices, 1, 0, 0);
    }
}
