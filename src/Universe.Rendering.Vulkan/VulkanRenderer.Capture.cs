using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Vulkan;

namespace Universe.Rendering.Vulkan;

public sealed unsafe partial class VulkanRenderer
{
    private string? _capturePath;
    private Silk.NET.Vulkan.Buffer _captureBuffer;
    private DeviceMemory _captureMemory;
    private void* _captureMapped;
    private Format _captureFormat;
    private int _captureWarmupRemaining;
    private bool _captureReady;

    public string? CompletedCapturePath { get; private set; }

    public void RequestScreenshot(string path, int warmupFrames = 120)
    {
        AssertOwnerThread();
        if (!_drawOverview) throw new InvalidOperationException("Screenshot readback requires the overview renderer.");
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A screenshot path is required.", nameof(path));
        if (_capturePath is not null || CompletedCapturePath is not null) throw new InvalidOperationException("A screenshot was already requested.");
        if (warmupFrames < 0) throw new ArgumentOutOfRangeException(nameof(warmupFrames));
        _capturePath = Path.GetFullPath(path);
        _captureWarmupRemaining = warmupFrames;
        _recreate = true;
    }

    private void EnsureCaptureBuffer()
    {
        if (_captureBuffer.Handle != 0) return;
        Check(_surfaceApi.GetPhysicalDeviceSurfaceCapabilities(_physicalDevice, _surface, out var caps), "query screenshot surface capabilities");
        if (!caps.SupportedUsageFlags.HasFlag(ImageUsageFlags.TransferSrcBit))
            throw new InvalidOperationException("The Vulkan surface does not support swapchain image readback.");
        _captureFormat = _swapchainFormat;
        ulong bytes = (ulong)_extent.Width * _extent.Height * 4;
        var info = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = bytes,
            Usage = BufferUsageFlags.TransferDstBit, SharingMode = SharingMode.Exclusive };
        Check(_vk.CreateBuffer(_device, &info, null, out _captureBuffer), "create screenshot readback buffer");
        _vk.GetBufferMemoryRequirements(_device, _captureBuffer, out var requirements);
        _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice, out var properties);
        for (uint i = 0; i < properties.MemoryTypeCount; i++)
        {
            if ((requirements.MemoryTypeBits & (1u << (int)i)) == 0) continue;
            var flags = properties.MemoryTypes[(int)i].PropertyFlags;
            if (!flags.HasFlag(MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)) continue;
            var allocation = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo,
                AllocationSize = requirements.Size, MemoryTypeIndex = i };
            Check(_vk.AllocateMemory(_device, &allocation, null, out _captureMemory), "allocate screenshot readback memory");
            Check(_vk.BindBufferMemory(_device, _captureBuffer, _captureMemory, 0), "bind screenshot readback memory");
            void* mapped = null;
            Check(_vk.MapMemory(_device, _captureMemory, 0, bytes, 0, &mapped), "map screenshot readback memory");
            _captureMapped = mapped;
            return;
        }
        DestroyCaptureBuffer();
        throw new InvalidOperationException("No host-visible coherent memory type supports screenshot readback.");
    }

    private void RecordCaptureCopy(Image image)
    {
        if (!_captureReady) return;
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var barrier = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, Image = image,
            SubresourceRange = range, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            OldLayout = ImageLayout.PresentSrcKhr, NewLayout = ImageLayout.TransferSrcOptimal,
            SrcAccessMask = AccessFlags.ColorAttachmentWriteBit, DstAccessMask = AccessFlags.TransferReadBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &barrier);
        var copy = new BufferImageCopy { ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1),
            ImageExtent = new Extent3D(_extent.Width, _extent.Height, 1) };
        _vk.CmdCopyImageToBuffer(_command, image, ImageLayout.TransferSrcOptimal, _captureBuffer, 1, &copy);
        barrier.OldLayout = ImageLayout.TransferSrcOptimal; barrier.NewLayout = ImageLayout.PresentSrcKhr;
        barrier.SrcAccessMask = AccessFlags.TransferReadBit; barrier.DstAccessMask = 0;
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit,
            0, 0, null, 0, null, 1, &barrier);
    }

    private void CompleteCapture()
    {
        byte[] rgba = new byte[checked((int)((ulong)_extent.Width * _extent.Height * 4))];
        Marshal.Copy((nint)_captureMapped, rgba, 0, rgba.Length);
        bool bgra = _captureFormat is Format.B8G8R8A8Srgb or Format.B8G8R8A8Unorm;
        if (bgra)
            for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        WritePng(_capturePath!, (int)_extent.Width, (int)_extent.Height, rgba);
        CompletedCapturePath = _capturePath;
        _capturePath = null;
        _captureReady = false;
        DestroyCaptureBuffer();
        Console.WriteLine($"Vulkan screenshot: {CompletedCapturePath}");
    }

    private void AdvanceCaptureWarmup()
    {
        if (_capturePath is null || _captureReady) return;
        if (_captureWarmupRemaining-- <= 0) _captureReady = true;
    }

    private static void WritePng(string path, int width, int height, byte[] rgba)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        WriteBig(header, 0, (uint)width); WriteBig(header, 4, (uint)height);
        header[8] = 8; header[9] = 6;
        WriteChunk(file, "IHDR", header);
        using var raw = new MemoryStream();
        for (int y = 0; y < height; y++) { raw.WriteByte(0); raw.Write(rgba, y * width * 4, width * 4); }
        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true)) raw.CopyTo(zlib);
        WriteChunk(file, "IDAT", compressed.ToArray());
        WriteChunk(file, "IEND", ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4]; WriteBig(length, 0, (uint)data.Length); output.Write(length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type); output.Write(typeBytes); output.Write(data);
        uint crc = 0xffffffff;
        foreach (byte value in typeBytes) crc = CrcStep(crc, value);
        foreach (byte value in data) crc = CrcStep(crc, value);
        Span<byte> checksum = stackalloc byte[4]; WriteBig(checksum, 0, ~crc); output.Write(checksum);
    }

    private static uint CrcStep(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
        return crc;
    }

    private static void WriteBig(Span<byte> destination, int offset, uint value)
    { destination[offset] = (byte)(value >> 24); destination[offset + 1] = (byte)(value >> 16); destination[offset + 2] = (byte)(value >> 8); destination[offset + 3] = (byte)value; }

    private void DestroyCaptureBuffer()
    {
        if (_captureMapped != null && _captureMemory.Handle != 0) _vk.UnmapMemory(_device, _captureMemory);
        if (_captureBuffer.Handle != 0) _vk.DestroyBuffer(_device, _captureBuffer, null);
        if (_captureMemory.Handle != 0) _vk.FreeMemory(_device, _captureMemory, null);
        _captureMapped = null; _captureBuffer = default; _captureMemory = default;
    }
}
