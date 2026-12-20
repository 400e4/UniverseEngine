using System.Diagnostics;
using Silk.NET.Vulkan;
using Universe.Rendering;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private const ulong WaitNanoseconds = 5_000_000_000;
    private CommandPool _commandPool;
    private CommandBuffer _command;
    private Semaphore _imageAvailable;
    private Fence _submitted;
    private QueryPool _timestamps;

    private Semaphore CreateSemaphore()
    {
        var createInfo = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        Check(_vk.CreateSemaphore(_device, &createInfo, null, out Semaphore semaphore), "create semaphore");
        return semaphore;
    }

    private void CreateFrameResources()
    {
        var poolInfo = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = _queueFamily,
            Flags = CommandPoolCreateFlags.TransientBit,
        };
        Check(_vk.CreateCommandPool(_device, &poolInfo, null, out _commandPool), "create command pool");
        var allocate = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = _commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };
        Check(_vk.AllocateCommandBuffers(_device, &allocate, out _command), "allocate command buffer");
        _imageAvailable = CreateSemaphore();
        var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        Check(_vk.CreateFence(_device, &fenceInfo, null, out _submitted), "create submission fence");
        var queryInfo = new QueryPoolCreateInfo
        {
            SType = StructureType.QueryPoolCreateInfo,
            QueryType = QueryType.Timestamp,
            QueryCount = 2,
        };
        Check(_vk.CreateQueryPool(_device, &queryInfo, null, out _timestamps), "create timestamp pool");
    }

    private void DestroyFrameResources()
    {
        if (_timestamps.Handle != 0)
            _vk.DestroyQueryPool(_device, _timestamps, null);
        if (_submitted.Handle != 0)
            _vk.DestroyFence(_device, _submitted, null);
        if (_imageAvailable.Handle != 0)
            _vk.DestroySemaphore(_device, _imageAvailable, null);
        if (_commandPool.Handle != 0)
            _vk.DestroyCommandPool(_device, _commandPool, null);
    }

    /// <summary>Returns a timing for a presented frame, or null while its surface is unavailable.</summary>
    public FrameTiming? Render(uint framebufferWidth, uint framebufferHeight, OverviewFrame? overview = null,
        DiagnosticsUiFrame? diagnosticsUi = null)
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_drawOverview != overview.HasValue)
            throw new ArgumentException("A scene frame is required for the overview pipeline only.", nameof(overview));
        _uiFrame = diagnosticsUi;
        _uiEnabled = diagnosticsUi is not null;
        if (_uiEnabled) EnsureImGuiResources(diagnosticsUi!);
        if (framebufferWidth == 0 || framebufferHeight == 0 || !EnsureSwapchain(framebufferWidth, framebufferHeight))
            return null;
        if (diagnosticsUi is not null && _overviewTargets!.ImGuiPipeline.Handle == 0)
            _overviewTargets.ImGuiPipeline = CreateImGuiPipeline(_overviewTargets.Pass);
        if (overview is { } overviewFrame)
        {
            EnsureOverviewSurfaceData(overviewFrame.System);
            EnsureOverviewPatchData(overviewFrame);
        }

        uint imageIndex;
        Result acquired = _swapchainApi.AcquireNextImage(_device, _swapchain, WaitNanoseconds, _imageAvailable,
            default, &imageIndex);
        if (acquired == Result.ErrorOutOfDateKhr)
        {
            _recreate = true;
            return null;
        }

        if (acquired != Result.SuboptimalKhr)
            Check(acquired, "acquire swapchain image");

        long cpuStart = Stopwatch.GetTimestamp();
        if (overview is { } scene)
            RecordOverview(imageIndex, scene, diagnosticsUi);
        else
            RecordClear(_images[imageIndex]);
        CommandBuffer command = _command;
        Semaphore available = _imageAvailable;
        // Reacquiring this swapchain image guarantees the previous present consumed its wait semaphore.
        Semaphore ready = _presentReady[imageIndex];
        PipelineStageFlags acquiredStage = _drawOverview ? PipelineStageFlags.ColorAttachmentOutputBit
            : PipelineStageFlags.TransferBit;
        var submit = new SubmitInfo
        {
            SType = StructureType.SubmitInfo,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &available,
            PWaitDstStageMask = &acquiredStage,
            CommandBufferCount = 1,
            PCommandBuffers = &command,
            SignalSemaphoreCount = 1,
            PSignalSemaphores = &ready,
        };
        Check(_vk.QueueSubmit(_queue, 1, &submit, _submitted), "submit frame commands");

        SwapchainKHR swapchain = _swapchain;
        var present = new PresentInfoKHR
        {
            SType = StructureType.PresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &ready,
            SwapchainCount = 1,
            PSwapchains = &swapchain,
            PImageIndices = &imageIndex,
        };
        Result presented = _swapchainApi.QueuePresent(_queue, &present);
        double cpuMilliseconds = Stopwatch.GetElapsedTime(cpuStart).TotalMilliseconds;

        Fence fence = _submitted;
        Check(_vk.WaitForFences(_device, 1, &fence, true, WaitNanoseconds), "wait for frame submission");
        Check(_vk.ResetFences(_device, 1, &fence), "reset submission fence");

        _recreate = acquired == Result.SuboptimalKhr || presented is Result.SuboptimalKhr or Result.ErrorOutOfDateKhr;
        if (presented == Result.ErrorOutOfDateKhr)
            return null;
        if (presented != Result.SuboptimalKhr)
            Check(presented, "present smoke image");

        ulong* values = stackalloc ulong[2];
        Check(_vk.GetQueryPoolResults(_device, _timestamps, 0, 2, 2 * sizeof(ulong), values, sizeof(ulong),
            QueryResultFlags.Result64Bit), "read GPU timestamps");
        ulong mask = ulong.MaxValue >> (64 - (int)_timestampBits);
        ulong elapsed = unchecked(values[1] - values[0]) & mask;
        ulong imageBytes = (ulong)_extent.Width * _extent.Height * 4 * (ulong)_images.Length;
        return new FrameTiming(cpuMilliseconds, elapsed * (double)_timestampPeriod / 1_000_000, imageBytes);
    }

    private void BeginFrameCommands()
    {
        Check(_vk.ResetCommandPool(_device, _commandPool, 0), "reset command pool");
        var begin = new CommandBufferBeginInfo
        {
            SType = StructureType.CommandBufferBeginInfo,
            Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
        };
        Check(_vk.BeginCommandBuffer(_command, &begin), "begin frame commands");
        _vk.CmdResetQueryPool(_command, _timestamps, 0, 2);
    }

    private void RecordClear(Image image)
    {
        BeginFrameCommands();
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var barrier = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = range,
            OldLayout = ImageLayout.Undefined,
            NewLayout = ImageLayout.TransferDstOptimal,
            DstAccessMask = AccessFlags.TransferWriteBit,
        };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &barrier);
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TransferBit, _timestamps, 0);

        var color = new ClearColorValue { Float32_0 = 0.035f, Float32_1 = 0.15f, Float32_2 = 0.25f, Float32_3 = 1 };
        _vk.CmdClearColorImage(_command, image, ImageLayout.TransferDstOptimal, &color, 1, &range);
        _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TransferBit, _timestamps, 1);

        barrier.OldLayout = ImageLayout.TransferDstOptimal;
        barrier.NewLayout = ImageLayout.PresentSrcKhr;
        barrier.SrcAccessMask = AccessFlags.TransferWriteBit;
        barrier.DstAccessMask = 0;
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit,
            0, 0, null, 0, null, 1, &barrier);
        Check(_vk.EndCommandBuffer(_command), "finish smoke commands");
    }
}
