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
        AdvanceCaptureWarmup();
        if (_uiEnabled) EnsureImGuiResources(diagnosticsUi!);
        if (framebufferWidth == 0 || framebufferHeight == 0 || !EnsureSwapchain(framebufferWidth, framebufferHeight))
            return null;
        if (diagnosticsUi is not null && _overviewTargets!.ImGuiPipeline.Handle == 0)
            _overviewTargets.ImGuiPipeline = CreateImGuiPipeline(_overviewTargets.Pass);
        if (_captureReady) EnsureCaptureBuffer();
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
        long presentStart = Stopwatch.GetTimestamp();
        Result presented = _swapchainApi.QueuePresent(_queue, &present);
        double presentMilliseconds = Stopwatch.GetElapsedTime(presentStart).TotalMilliseconds;
        double cpuMilliseconds = Stopwatch.GetElapsedTime(cpuStart).TotalMilliseconds;

        Fence fence = _submitted;
        long fenceStart = Stopwatch.GetTimestamp();
        Check(_vk.WaitForFences(_device, 1, &fence, true, WaitNanoseconds), "wait for frame submission");
        if (_captureReady) CompleteCapture();
        double fenceMilliseconds = Stopwatch.GetElapsedTime(fenceStart).TotalMilliseconds;
        if (overview is { TerrainShaderDiagnostics: true } diagnosticFrame)
            LastTerrainShaderEvidence = SummarizeTerrainShaderEvidence(diagnosticFrame);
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
        return new FrameTiming(cpuMilliseconds, elapsed * (double)_timestampPeriod / 1_000_000, imageBytes)
            { QueuePresentCallMilliseconds = presentMilliseconds, FenceWaitMilliseconds = fenceMilliseconds };
    }

    public object? LastTerrainShaderEvidence { get; private set; }

    private object SummarizeTerrainShaderEvidence(OverviewFrame frame)
    {
        var data = (TerrainVertexDiagnostic*)_overviewTerrainDiagnosticsMapped;
        int valid=0,suppressed=0,inside=0,positiveW=0;
        double minX=double.PositiveInfinity,minY=double.PositiveInfinity,maxX=double.NegativeInfinity,maxY=double.NegativeInfinity;
        double minR=double.PositiveInfinity,maxR=double.NegativeInfinity,minG=double.PositiveInfinity,maxG=double.NegativeInfinity,minB=double.PositiveInfinity,maxB=double.NegativeInfinity;
        double minElevation=double.PositiveInfinity,maxElevation=double.NegativeInfinity;
        for(int i=0;i<frame.TerrainPatches.Length;i++) for(int v=0;v<192;v++)
        {
            var d=data[i*192+v]; if(d.Identity.X<0.5f) continue;
            if(d.Weights1.W>0.5f){suppressed++;continue;} valid++;
            var c=d.ClipPosition; if(c.W>0){positiveW++;double x=c.X/c.W,y=c.Y/c.W;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);if(x>=-1&&x<=1&&y>=-1&&y<=1&&c.Z>=0&&c.Z<=c.W)inside++;}
            minElevation=Math.Min(minElevation,d.RelativePosition.W);maxElevation=Math.Max(maxElevation,d.RelativePosition.W);
            var m=d.Material;minR=Math.Min(minR,m.X);maxR=Math.Max(maxR,m.X);minG=Math.Min(minG,m.Y);maxG=Math.Max(maxG,m.Y);minB=Math.Min(minB,m.Z);maxB=Math.Max(maxB,m.Z);
        }
        var body=frame.System.Bodies.Single(b=>b.Id==frame.SelectedId);
        return new {drawPath="selected solid terrain tiles",selectedBody=body.Key,bodyId=frame.SelectedId.Value,uploadedPatchCount=frame.TerrainPatches.Length,
            lodDistribution=frame.TerrainPatches.GroupBy(p=>p.Level).OrderBy(g=>g.Key).ToDictionary(g=>g.Key,g=>g.Count()),
            vertexInvocations=frame.TerrainPatches.Length*192,validTerrainVertices=valid,suppressedStitchVertices=suppressed,positiveClipW=positiveW,insideClipVolume=inside,
            ndcBounds=new {minX,maxX,minY,maxY},elevationRangeM=new{min=minElevation,max=maxElevation},
            materialRange=new {r=new{min=minR,max=maxR},g=new{min=minG,max=maxG},b=new{min=minB,max=maxB}}};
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
