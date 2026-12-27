using System.Runtime.InteropServices;
using Aibou.Core.Memory;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Implements <see cref="IRhiDevice"/> targeting WebGPU (browser WebAssembly and VS Code Custom Editor viewports) via <see cref="IWebGpuNativeBridge"/>.
/// </summary>
public sealed class WebGpuRhiDevice : IRhiDevice
{
    private const int RootConstantSlotSize = 256;

    private sealed class BufferStaging
    {
        public readonly byte[] Shadow;
        public int DirtyMin;
        public int DirtyMax;
        public bool IsDirty;

        public BufferStaging(int sizeBytes)
        {
            Shadow = new byte[sizeBytes];
        }
    }

    private readonly IWebGpuNativeBridge _bridge;
    private readonly MemoryBudgetTracker? _budgets;
    private readonly string _canvasId;
    private readonly WebGpuCommandList _graphicsCmd;
    private readonly WebGpuCommandList _computeCmd;
    private readonly byte[] _rootConstantRingCpu;
    private readonly RhiBufferHandle _rootConstantRingGpu;
    private int _rootConstantRingCursor;
    private long _rootConstantRingOverflows;

    private readonly Dictionary<uint, ulong> _bufferSizes = new();
    private readonly Dictionary<uint, (MemoryDomain Domain, long Bytes)> _bufferBudgetSizes = new();
    private readonly Dictionary<uint, BufferStaging> _bufferStaging = new();
    private uint[] _dirtyBufferIds = new uint[32];
    private int _dirtyBufferCount;
    private readonly Dictionary<uint, BindlessDescriptorIndex> _bufferBindless = new();
    private readonly Dictionary<uint, BindlessDescriptorIndex> _textureBindless = new();
    private readonly Dictionary<uint, BindlessDescriptorIndex> _textureUavBindless = new();
    private readonly Dictionary<uint, (uint Width, uint Height, RhiFormat Format)> _textureDescs = new();
    private readonly Dictionary<uint, long> _textureBudgetSizes = new();
    private readonly Dictionary<uint, RhiShaderLayout> _pipelineShaderLayouts = new();

    private uint _nextBufferId = 1;
    private uint _nextTextureId = 1;
    private uint _nextPipelineId = 1;
    private uint _nextBindlessSlot;
    private RhiTextureHandle _backBuffer;
    private uint _width;
    private uint _height;
    private ulong _frameIndex;
    private ulong _currentFrameUploadBytes;
    private bool _disposed;
    internal RhiBufferHandle RootConstantRingBuffer => _rootConstantRingGpu;

    internal RhiShaderLayout? GetPipelineShaderLayout(uint pipelineHandle) =>
        _pipelineShaderLayouts.TryGetValue(pipelineHandle, out RhiShaderLayout? layout) ? layout : null;

    /// <summary>Gets the backend name.</summary>
    public string BackendName => "WebGPU";
    /// <summary>Gets the capabilities.</summary>
    public RhiDeviceCapabilities Capabilities { get; }
    /// <summary>Gets the current frame index.</summary>
    public ulong CurrentFrameIndex => _frameIndex;
    /// <summary>Gets the frame latency.</summary>
    public int FrameLatency => 2;
    /// <summary>Gets the has swap chain.</summary>
    public bool HasSwapChain => true;
    /// <summary>Gets the back buffer format.</summary>
    public RhiFormat BackBufferFormat => _bridge.PreferredCanvasFormat;
    /// <summary>Gets the last GPU frame time ms.</summary>
    public double LastGpuFrameTimeMs => 0.0;
    /// <summary>Gets the last frame fence wait ms.</summary>
    public double LastFrameFenceWaitMs => 0.0;
    /// <summary>Gets or sets the last frame upload bytes.</summary>
    public ulong LastFrameUploadBytes { get; private set; }
    /// <summary>Gets the last GPU pass timings.</summary>
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;
    /// <summary>Gets the pending deferred releases.</summary>
    public int PendingDeferredReleases => 0;

    /// <summary>
    /// Gets the total number of times the root-constant uniform ring wrapped around during a frame.
    /// </summary>
    public long RootConstantRingOverflows => _rootConstantRingOverflows;

    /// <summary>Initializes a new instance of <see cref="WebGpuRhiDevice"/>.</summary>
    public WebGpuRhiDevice(WebGpuRhiOptions options, MemoryBudgetTracker? budgets = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _bridge = options.Bridge ?? throw new InvalidOperationException(
            "WebGpuRhiOptions.Bridge is required. Supply a native bridge or explicitly select NullWebGpuBridge for headless validation.");
        _budgets = budgets;
        _canvasId = options.CanvasElementId;
        _width = options.InitialWidth;
        _height = options.InitialHeight;

        int ringSlots = System.Math.Max(256, options.RootConstantRingSlots);
        int ringCapacity = ringSlots * RootConstantSlotSize;
        _rootConstantRingCpu = new byte[ringCapacity];

        _graphicsCmd = new WebGpuCommandList(this, RhiQueueType.Graphics);
        _computeCmd = new WebGpuCommandList(this, RhiQueueType.Compute);

        Capabilities = new RhiDeviceCapabilities(
            _bridge.AdapterName,
            DedicatedVideoMemoryBytes: 0,
            IsSoftwareAdapter: _bridge.IsSoftwareAdapter,
            ShaderModelMajor: 1, // WGSL 1.0
            ShaderModelMinor: 0,
            BindlessTier: 1,
            MeshShaderTier: 0,
            RayTracingTier: 0,
            SupportsIndirectDraw: true,
            SupportsWaveOps: false)
        {
            ShaderTarget = RhiShaderTarget.Wgsl,
            MaxColorAttachments = WebGpuCommandList.MaxColorTargets,
            SupportsTextureCompressionBc = _bridge.SupportsTextureCompressionBc
        };

        bool initialized = false;
        try
        {
            _rootConstantRingGpu = CreateBuffer(new RhiBufferDesc(
                (ulong)ringCapacity,
                RhiBufferUsage.Constant | RhiBufferUsage.CopyDst,
                RhiHeapType.Upload,
                DebugName: "WebGpuRootConstantRing"));
            _backBuffer = CreateTexture(new RhiTextureDesc(_width, _height, BackBufferFormat, RhiTextureUsage.RenderTarget, DebugName: "WebGpuSwapChain"));
            _bridge.ConfigureSurface(_canvasId, _width, _height);
            initialized = true;
        }
        finally
        {
            if (!initialized)
            {
                Dispose();
            }
        }
    }

    internal uint WriteRootConstantsToRing(ReadOnlySpan<byte> payload, int alignment)
    {
        int alignedSize = (payload.Length + (alignment - 1)) & ~(alignment - 1);
        if (_rootConstantRingCursor + alignedSize > _rootConstantRingCpu.Length)
        {
            _rootConstantRingOverflows++;
            _rootConstantRingCursor = 0;
        }

        int offset = _rootConstantRingCursor;
        payload.CopyTo(_rootConstantRingCpu.AsSpan(offset, payload.Length));
        _rootConstantRingCursor += alignedSize;
        return (uint)offset;
    }

    /// <summary>Creates buffer.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Bridge creation uses backend-specific failures; rollback then rethrow to preserve the original error.")]
    public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
    {
        uint id = _nextBufferId++;
        // Match the native bridge's createBuffer in resources.js.
        const long minimumBufferBytes = 256;
        const long alignment = 16;
        long bytes = Math.Max(minimumBufferBytes, checked((long)desc.SizeBytes + alignment - 1) & -alignment);
        MemoryDomain domain = desc.HeapType == RhiHeapType.Default ? MemoryDomain.GpuResident : MemoryDomain.GpuUpload;
        _bufferBudgetSizes.EnsureCapacity(_bufferBudgetSizes.Count + 1);
        _budgets?.RecordAllocation(domain, bytes);
        bool bridgeCreated = false;
        try
        {
            _bridge.CreateBuffer(id, in desc);
            bridgeCreated = true;
            _bufferSizes[id] = desc.SizeBytes;
            _bufferBudgetSizes[id] = (domain, bytes);
            if ((desc.Usage & RhiBufferUsage.ShaderResource) != 0)
            {
                _bufferBindless[id] = new BindlessDescriptorIndex(_nextBindlessSlot++);
            }

            return new RhiBufferHandle(id);
        }
        catch
        {
            bool retired = !bridgeCreated;
            if (bridgeCreated)
            {
                try
                {
                    _bridge.DestroyBuffer(id);
                    retired = true;
                }
                catch
                {
                    // Preserve the create failure and retain the reservation until bridge disposal.
                }
            }

            _bufferSizes.Remove(id);
            _bufferBindless.Remove(id);
            if (retired)
            {
                _bufferBudgetSizes.Remove(id);
                _budgets?.RecordRelease(domain, bytes);
            }
            else
            {
                _bufferBudgetSizes[id] = (domain, bytes);
            }

            throw;
        }
    }

    /// <summary>Destroys buffer.</summary>
    public void DestroyBuffer(RhiBufferHandle handle)
    {
        if (_bufferSizes.TryGetValue(handle.Value, out ulong size))
        {
            _bridge.DestroyBuffer(handle.Value);
            _bufferSizes.Remove(handle.Value);
            _bufferStaging.Remove(handle.Value);
            _bufferBindless.Remove(handle.Value);
            if (_bufferBudgetSizes.Remove(handle.Value, out var budgetSize))
            {
                _budgets?.RecordRelease(budgetSize.Domain, budgetSize.Bytes);
            }
        }
    }

    /// <summary>Uploads the supplied unmanaged elements to a GPU buffer at a byte offset.</summary>
    public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(data);
        if (bytes.IsEmpty)
        {
            return;
        }

        _currentFrameUploadBytes += (ulong)bytes.Length;

        if (!_bufferSizes.TryGetValue(handle.Value, out ulong bufSize))
        {
            _bridge.WriteBuffer(handle.Value, bytes, dstOffsetBytes);
            return;
        }

        int offset = (int)dstOffsetBytes;
        int end = offset + bytes.Length;
        if (offset < 0 || (ulong)end > bufSize || bufSize > int.MaxValue)
        {
            _bridge.WriteBuffer(handle.Value, bytes, dstOffsetBytes);
            return;
        }

        if (!_bufferStaging.TryGetValue(handle.Value, out var staging))
        {
            staging = new BufferStaging((int)bufSize);
            _bufferStaging[handle.Value] = staging;
        }

        bytes.CopyTo(staging.Shadow.AsSpan(offset, bytes.Length));

        if (!staging.IsDirty)
        {
            staging.IsDirty = true;
            staging.DirtyMin = offset;
            staging.DirtyMax = end;
            if (_dirtyBufferCount == _dirtyBufferIds.Length)
            {
                Array.Resize(ref _dirtyBufferIds, _dirtyBufferIds.Length * 2);
            }
            _dirtyBufferIds[_dirtyBufferCount++] = handle.Value;
        }
        else
        {
            if (offset < staging.DirtyMin)
            {
                staging.DirtyMin = offset;
            }

            if (end > staging.DirtyMax)
            {
                staging.DirtyMax = end;
            }
        }
    }

    /// <summary>Creates texture.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Bridge creation uses backend-specific failures; rollback then rethrow to preserve the original error.")]
    public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
    {
        if (desc.SampleCount != 1)
        {
            throw new NotSupportedException("The WebGPU backend currently supports only single-sample textures.");
        }

        if (IsBcFormat(desc.Format) && !Capabilities.SupportsTextureCompressionBc)
        {
            throw new NotSupportedException("The WebGPU adapter does not support texture-compression-bc.");
        }
        if (desc.Format is RhiFormat.ETC2_R8G8B8A8_UNorm or RhiFormat.ASTC_4x4_UNorm)
        {
            throw new NotSupportedException("ETC2 and ASTC texture uploads are not implemented by the WebGPU backend.");
        }

        uint id = _nextTextureId++;
        long estimatedBytes = EstimateTextureBytes(desc);
        _textureBudgetSizes.EnsureCapacity(_textureBudgetSizes.Count + 1);
        _budgets?.RecordAllocation(MemoryDomain.GpuResident, estimatedBytes);
        bool bridgeCreated = false;
        try
        {
            _bridge.CreateTexture(id, in desc);
            bridgeCreated = true;
            _textureDescs[id] = (desc.Width, desc.Height, desc.Format);
            _textureBudgetSizes[id] = estimatedBytes;
            if ((desc.Usage & RhiTextureUsage.ShaderResource) != 0)
            {
                _textureBindless[id] = new BindlessDescriptorIndex(_nextBindlessSlot++);
            }

            if ((desc.Usage & RhiTextureUsage.UnorderedAccess) != 0)
            {
                _textureUavBindless[id] = new BindlessDescriptorIndex(_nextBindlessSlot++);
            }

            return new RhiTextureHandle(id);
        }
        catch
        {
            bool retired = !bridgeCreated;
            if (bridgeCreated)
            {
                try
                {
                    _bridge.DestroyTexture(id);
                    retired = true;
                }
                catch
                {
                    // Preserve the create failure and retain the reservation until bridge disposal.
                }
            }

            _textureDescs.Remove(id);
            _textureBindless.Remove(id);
            _textureUavBindless.Remove(id);
            if (retired)
            {
                _textureBudgetSizes.Remove(id);
                _budgets?.RecordRelease(MemoryDomain.GpuResident, estimatedBytes);
            }
            else
            {
                _textureBudgetSizes[id] = estimatedBytes;
            }

            throw;
        }
    }

    /// <summary>Destroys texture.</summary>
    public void DestroyTexture(RhiTextureHandle handle)
    {
        if (_textureBudgetSizes.TryGetValue(handle.Value, out long bytes))
        {
            _bridge.DestroyTexture(handle.Value);
            _textureDescs.Remove(handle.Value);
            _textureBindless.Remove(handle.Value);
            _textureUavBindless.Remove(handle.Value);
            _textureBudgetSizes.Remove(handle.Value);
            _budgets?.RecordRelease(MemoryDomain.GpuResident, bytes);
        }
    }

    /// <summary>Uploads tightly packed RGBA8 pixels to mip level 0 of a 2D texture.</summary>
    public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
    {
        _currentFrameUploadBytes += (ulong)rgbaPixels.Length;
        _bridge.WriteTexture2D(handle.Value, rgbaPixels, width, height);
    }

    /// <summary>Uploads a sub-rectangle of pixel data into mip level 0 of a two-dimensional texture.</summary>
    public void UploadTextureRegion2D(
        RhiTextureHandle handle,
        ReadOnlySpan<byte> rgbaPixels,
        uint x,
        uint y,
        uint width,
        uint height,
        uint sourceRowStrideBytes = 0)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        if (!_textureDescs.TryGetValue(handle.Value, out var texDesc))
        {
            throw new ArgumentException("Texture handle is not active.", nameof(handle));
        }

        if ((ulong)x + width > texDesc.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Upload region exceeds texture width.");
        }

        if ((ulong)y + height > texDesc.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Upload region exceeds texture height.");
        }

        if (IsBlockCompressedFormat(texDesc.Format))
        {
            throw new NotSupportedException("WebGPU does not support partial-region uploads for block-compressed textures.");
        }
        uint bpp = GetBytesPerPixel(texDesc.Format);
        uint dstRowBytes = width * bpp;
        uint srcStride = sourceRowStrideBytes == 0 ? dstRowBytes : sourceRowStrideBytes;
        if (srcStride < dstRowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRowStrideBytes), "Source row stride must be at least width * bytesPerPixel.");
        }

        ulong requiredBytes = ((ulong)(height - 1) * srcStride) + dstRowBytes;
        if ((ulong)rgbaPixels.Length < requiredBytes)
        {
            throw new ArgumentException("Source pixel span is smaller than required for the specified region and stride.", nameof(rgbaPixels));
        }

        _currentFrameUploadBytes += (ulong)dstRowBytes * height;
        int sliceLen = checked((int)requiredBytes);
        _bridge.WriteTextureRegion2D(handle.Value, rgbaPixels[..sliceLen], x, y, width, height, srcStride);
    }

    private static uint GetBytesPerPixel(RhiFormat format) => format switch
    {
        RhiFormat.R8_UNorm or RhiFormat.R8_UInt => 1u,
        RhiFormat.R16_UInt or RhiFormat.D16_UNorm => 2u,
        RhiFormat.R16G16B16A16_Float => 8u,
        RhiFormat.R32G32B32A32_Float => 16u,
        _ => 4u
    };

    private static bool IsBcFormat(RhiFormat format) =>
        format is RhiFormat.BC4_UNorm or RhiFormat.BC5_UNorm or RhiFormat.BC7_UNorm or RhiFormat.BC7_UNorm_Srgb;

    private static bool IsBlockCompressedFormat(RhiFormat format) =>
        IsBcFormat(format) || format is RhiFormat.ETC2_R8G8B8A8_UNorm or RhiFormat.ASTC_4x4_UNorm;

    /// <summary>Uploads tightly packed RGBA8 pixels to the specified mip level.</summary>
    public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        _currentFrameUploadBytes += (ulong)rgbaPixels.Length;
        _bridge.WriteTextureMip(handle.Value, rgbaPixels, width, height, mipLevel);
    }

    /// <summary>Creates graphics pipeline.</summary>
    public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc)
    {
        if (desc.SampleCount != 1)
        {
            throw new NotSupportedException("The WebGPU backend currently supports only single-sample graphics pipelines.");
        }

        ValidateColorAttachments(desc);
        uint id = _nextPipelineId++;
        _bridge.CreateGraphicsPipeline(id, desc);
        if (desc.ShaderLayout is not null)
        {
            _pipelineShaderLayouts.Add(id, desc.ShaderLayout);
        }
        return new RhiPipelineHandle(id);
    }

    internal static void ValidateColorAttachments(RhiGraphicsPipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.ColorTargetFormats.Length, WebGpuCommandList.MaxColorTargets, nameof(desc));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.TargetBlends?.Length ?? 0, WebGpuCommandList.MaxColorTargets, nameof(desc));
    }

    /// <summary>Creates compute pipeline.</summary>
    public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc)
    {
        uint id = _nextPipelineId++;
        _bridge.CreateComputePipeline(id, desc);
        if (desc.ShaderLayout is not null)
        {
            _pipelineShaderLayouts.Add(id, desc.ShaderLayout);
        }
        return new RhiPipelineHandle(id);
    }

    /// <summary>Destroys pipeline.</summary>
    public void DestroyPipeline(RhiPipelineHandle handle)
    {
        _bridge.DestroyPipeline(handle.Value);
        _pipelineShaderLayouts.Remove(handle.Value);
    }

    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) =>
        _bufferBindless.TryGetValue(handle.Value, out var idx) ? idx : BindlessDescriptorIndex.Invalid;

    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) =>
        _textureBindless.TryGetValue(handle.Value, out var idx) ? idx : BindlessDescriptorIndex.Invalid;

    /// <summary>Gets the bindless UAV index.</summary>
    public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) =>
        _textureUavBindless.TryGetValue(handle.Value, out var idx) ? idx : BindlessDescriptorIndex.Invalid;

    /// <summary>Resets per-frame upload and root-constant bookkeeping, advances the frame index, and notifies the configured bridge.</summary>
    public void BeginFrame()
    {
        LastFrameUploadBytes = _currentFrameUploadBytes;
        _currentFrameUploadBytes = 0;
        _frameIndex++;
        _rootConstantRingCursor = 0;
        _bridge.BeginFrame();
    }

    /// <summary>Acquires a command list for recording work on the requested queue.</summary>
    public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics)
    {
        var list = queueType == RhiQueueType.Compute ? _computeCmd : _graphicsCmd;
        list.Reset();
        return list;
    }

    /// <summary>Flushes staged buffer writes and forwards recorded commands to the configured bridge for processing.</summary>
    public void Submit(IRhiCommandList commandList)
    {
        FlushDirtyBuffers();

        if (_rootConstantRingCursor > 0)
        {
            _bridge.WriteBuffer(_rootConstantRingGpu.Value, _rootConstantRingCpu.AsSpan(0, _rootConstantRingCursor), 0);
        }

        if (commandList is WebGpuCommandList webGpuCmd)
        {
            _bridge.SubmitCommandStream(webGpuCmd.FinishAndGetBytes());
        }
    }

    private void FlushDirtyBuffers()
    {
        for (int i = 0; i < _dirtyBufferCount; i++)
        {
            uint id = _dirtyBufferIds[i];
            if (_bufferStaging.TryGetValue(id, out var staging) && staging.IsDirty)
            {
                int len = staging.DirtyMax - staging.DirtyMin;
                if (len > 0)
                {
                    _bridge.WriteBuffer(id, staging.Shadow.AsSpan(staging.DirtyMin, len), (ulong)staging.DirtyMin);
                }
                staging.IsDirty = false;
            }
        }
        _dirtyBufferCount = 0;
    }
    /// <summary>No-op: this backend does not require an explicit frame-end call.</summary>
    public void EndFrame() { }
    /// <summary>Reports that synchronous RGBA16F texture readback is not supported by this backend.</summary>
    public bool TryReadbackRgba16Float(RhiTextureHandle texture, Span<Half> destinationRgba, out uint width, out uint height)
    {
        if (_textureDescs.TryGetValue(texture.Value, out var desc))
        {
            width = desc.Width;
            height = desc.Height;
        }
        else
        {
            width = 0;
            height = 0;
        }

        return false;
    }
    /// <summary>No-op: this backend exposes no synchronous wait for WebGPU queue completion.</summary>
    public void WaitIdle() { }

    /// <summary>Creates or configures the swap chain for the window and its initial dimensions.</summary>
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height) => ResizeSwapChain(width, height);

    /// <summary>Resizes the swap-chain buffers to the new pixel dimensions.</summary>
    public void ResizeSwapChain(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        uint id = _backBuffer.Value;
        long bytes = EstimateTextureBytes(new RhiTextureDesc(width, height, BackBufferFormat, RhiTextureUsage.RenderTarget));
        long delta = bytes - _textureBudgetSizes[id];
        if (delta > 0)
        {
            _budgets?.RecordAllocation(MemoryDomain.GpuResident, delta);
        }

        bool resized = false;
        try
        {
            _bridge.ConfigureSurface(_canvasId, width, height);
            resized = true;
        }
        finally
        {
            if (!resized && delta > 0)
            {
                _budgets?.RecordRelease(MemoryDomain.GpuResident, delta);
            }
        }

        _width = width;
        _height = height;
        _textureDescs[id] = (width, height, BackBufferFormat);
        _textureBudgetSizes[id] = bytes;
        if (delta < 0)
        {
            _budgets?.RecordRelease(MemoryDomain.GpuResident, -delta);
        }
    }

    /// <summary>Gets the back buffer texture.</summary>
    public RhiTextureHandle GetBackBufferTexture() => _backBuffer;
    /// <summary>Forwards presentation to the configured bridge; this backend does not pass <paramref name="vsync"/> through.</summary>
    public void Present(bool vsync = true) => _bridge.SubmitAndPresent();

    /// <summary>Attempts to readback texture 2D.</summary>
    public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
    {
        width = _width;
        height = _height;
        return false;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _bridge.Dispose();
        _disposed = true;
        foreach (var allocation in _bufferBudgetSizes.Values)
        {
            _budgets?.RecordRelease(allocation.Domain, allocation.Bytes);
        }

        foreach (long bytes in _textureBudgetSizes.Values)
        {
            _budgets?.RecordRelease(MemoryDomain.GpuResident, bytes);
        }

        _bufferBudgetSizes.Clear();
        _textureBudgetSizes.Clear();
    }

    private static long EstimateTextureBytes(in RhiTextureDesc desc)
    {
        if (desc.Width == 0 || desc.Height == 0 || desc.MipLevels == 0 || desc.ArraySize == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "WebGPU textures require non-zero dimensions, mip count, and array size.");
        }

        if (desc.MipLevels > 1 + System.Numerics.BitOperations.Log2(Math.Max(desc.Width, desc.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "The texture mip count exceeds its dimensions.");
        }

        ulong bytes = 0;
        uint width = desc.Width;
        uint height = desc.Height;
        for (uint mip = 0; mip < desc.MipLevels; mip++)
        {
            checked
            {
                bytes += IsBcFormat(desc.Format)
                    ? ((width + 3UL) / 4) * ((height + 3UL) / 4) * (desc.Format == RhiFormat.BC4_UNorm ? 8UL : 16UL)
                    : (ulong)width * height * GetBytesPerPixel(desc.Format);
            }
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }

        return checked((long)(bytes * desc.ArraySize));
    }
}
