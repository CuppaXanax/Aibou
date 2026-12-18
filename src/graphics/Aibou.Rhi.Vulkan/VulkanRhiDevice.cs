using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Aibou.Core.Math;

namespace Aibou.Rhi.Vulkan;

/// <summary>Vulkan 1.3 implementation of the Aibou rendering hardware interface.</summary>
public sealed unsafe class VulkanRhiDevice : IRhiDevice
{
    private const int FrameSlotCount = 3;
    private const uint VkFormatR8G8B8A8Unorm = 37;
    private const uint VkFormatR8G8B8A8Srgb = 43;
    private const uint VkFormatB8G8R8A8Unorm = 44;
    private const uint VkFormatD32Sfloat = 126;
    private const uint VkFormatD24UnormS8Uint = 129;
    private const uint VkFormatD16Unorm = 124;
    private const ulong InfiniteTimeout = ulong.MaxValue;

    private readonly VulkanRhiOptions _options;
    private readonly VulkanNative _vk;
    private readonly VulkanNative.VkPhysicalDeviceMemoryProperties _memoryProperties;
    private readonly ConcurrentQueue<string> _validationMessages = new();
    private readonly Dictionary<uint, BufferResource> _buffers = [];
    private readonly Dictionary<uint, TextureResource> _textures = [];
    private readonly Dictionary<uint, PipelineResource> _pipelines = [];
    private readonly FrameSlot[] _frameSlots = new FrameSlot[FrameSlotCount];
    private readonly GCHandle _selfHandle;
    private readonly nint _queue;
    private readonly uint _queueFamilyIndex;
    private readonly ulong _rootSetLayout;
    private readonly ulong _bindlessSampledSetLayout;
    private readonly ulong _bindlessUavSetLayout;
    private readonly ulong _rootPipelineLayout;
    private readonly ulong _descriptorPool;
    private readonly ulong _rootDescriptorSet;
    private readonly BufferResource _rootConstantsResource;
    private readonly ulong _rootConstantsRingBytesPerFrame;
    private readonly ulong _minimumUniformBufferOffsetAlignment;
    private ulong _debugMessenger;
    private bool _debugUtilsEnabled;
    private uint _bindlessDescriptorCapacity;
    private RhiTextureHandle _offscreenTexture;
    private uint _nextBufferId = 1;
    private uint _nextTextureId = 1;
    private uint _nextPipelineId = 1;
    private ulong _frameIndex;
    private ulong _lastFrameUploadBytes;
    private int _currentFrameSlot = -1;
    private bool _frameActive;
    private bool _frameSubmitted;
    private bool _disposed;
    private int _validationErrorCount;

    /// <inheritdoc />
    public string BackendName => "Vulkan";

    /// <inheritdoc />
    public RhiDeviceCapabilities Capabilities { get; }

    /// <inheritdoc />
    public ulong CurrentFrameIndex => _frameIndex;

    /// <inheritdoc />
    public int FrameLatency => FrameSlotCount;

    /// <inheritdoc />
    public bool HasSwapChain => false;

    /// <inheritdoc />
    public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;

    /// <inheritdoc />
    public double LastGpuFrameTimeMs => 0;

    /// <inheritdoc />
    public double LastFrameFenceWaitMs => 0;

    /// <inheritdoc />
    public ulong LastFrameUploadBytes => _lastFrameUploadBytes;

    /// <inheritdoc />
    public int PendingDeferredReleases => 0;

    /// <summary>Gets the number of validation error-severity messages recorded by the debug messenger.</summary>
    public int ValidationErrorCount => Volatile.Read(ref _validationErrorCount);

    /// <summary>Gets the validation-layer messages emitted during this device's lifetime.</summary>
    public IReadOnlyCollection<string> ValidationMessages => _validationMessages.ToArray();

    /// <summary>Gets whether dynamic rendering was enabled on the logical device.</summary>
    public bool SupportsDynamicRendering { get; }

    /// <summary>Gets whether synchronization2 was enabled on the logical device.</summary>
    public bool SupportsSynchronization2 { get; }

    /// <summary>Gets whether descriptor indexing is supported by the selected physical device.</summary>
    public bool SupportsDescriptorIndexing { get; }

    /// <summary>Initializes a Vulkan 1.3 instance, selects a physical device, and creates a graphics device.</summary>
    /// <param name="options">Device configuration.</param>
    public VulkanRhiDevice(VulkanRhiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.InitialWidth == 0 || options.InitialHeight == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The initial offscreen target dimensions must be non-zero.");
        }

        if (options.RootConstantRingBytes < VulkanBindingAbi.RootConstantsSizeBytes * FrameSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The root constant ring must contain at least one 160-byte payload per frame slot.");
        }

        _options = options;
        _vk = new VulkanNative();
        _selfHandle = GCHandle.Alloc(this);

        try
        {
            CreateInstance();
            _vk.LoadInstanceFunctions();
            if (_debugUtilsEnabled && options.EnableValidation && !options.RequireValidation && ValidationErrorCount != 0)
            {
                _vk.DestroyInstance(_vk.Instance, null);
                _vk.Instance = 0;
                ClearValidationMessages();
                _debugUtilsEnabled = false;
                CreateInstance(disableValidation: true);
                _vk.LoadInstanceFunctions();
            }

            if (_debugUtilsEnabled && _vk.CreateDebugMessenger != null)
            {
                CreateDebugMessenger();
            }

            (nint physicalDevice, string adapterName, uint deviceType, uint queueFamilyIndex) =
                SelectPhysicalDevice(options.AdapterPreference);
            _vk.PhysicalDevice = physicalDevice;
            _queueFamilyIndex = queueFamilyIndex;
            VulkanNative.VkPhysicalDeviceMemoryProperties memoryProperties = default;
            _vk.GetPhysicalDeviceMemoryProperties(physicalDevice, &memoryProperties);
            _memoryProperties = memoryProperties;

            void* properties = NativeMemory.AllocZeroed(1024);
            try
            {
                _vk.GetPhysicalDeviceProperties(physicalDevice, properties);
                _minimumUniformBufferOffsetAlignment = System.Math.Max(1, *(ulong*)((byte*)properties + 616));
            }
            finally
            {
                NativeMemory.Free(properties);
            }

            _bindlessDescriptorCapacity = GetBindlessDescriptorCapacity(physicalDevice);
            VulkanNative.VkPhysicalDeviceVulkan11Features physicalFeatures11 = default;
            VulkanNative.VkPhysicalDeviceVulkan12Features physicalFeatures12 = default;
            VulkanNative.VkPhysicalDeviceVulkan13Features physicalFeatures13 = default;
            VulkanNative.VkPhysicalDeviceFeatures2 physicalFeatures = default;
            physicalFeatures11.sType = VulkanNative.StructurePhysicalDeviceVulkan11Features;
            physicalFeatures11.pNext = &physicalFeatures12;
            physicalFeatures12.sType = VulkanNative.StructurePhysicalDeviceVulkan12Features;
            physicalFeatures12.pNext = &physicalFeatures13;
            physicalFeatures13.sType = VulkanNative.StructurePhysicalDeviceVulkan13Features;
            physicalFeatures.sType = VulkanNative.StructurePhysicalDeviceFeatures2;
            physicalFeatures.pNext = &physicalFeatures11;
            _vk.GetPhysicalDeviceFeatures2(physicalDevice, &physicalFeatures);
            SupportsDynamicRendering = physicalFeatures13.dynamicRendering != 0;
            SupportsSynchronization2 = physicalFeatures13.synchronization2 != 0;
            SupportsDescriptorIndexing = SupportsBindlessFeatures(physicalFeatures12) && _bindlessDescriptorCapacity != 0;
            if (!SupportsDynamicRendering || !SupportsSynchronization2)
            {
                throw new NotSupportedException("The selected Vulkan 1.3 device must support dynamicRendering and synchronization2.");
            }

            CreateLogicalDevice(queueFamilyIndex, physicalFeatures11, physicalFeatures12);
            _vk.LoadDeviceFunctions();
            nint deviceQueue = 0;
            _vk.GetDeviceQueue(_vk.Device, queueFamilyIndex, 0, &deviceQueue);
            _queue = deviceQueue;
            InitializeFrameSlots();
            (_rootSetLayout, _bindlessSampledSetLayout, _bindlessUavSetLayout, _rootPipelineLayout, _descriptorPool) =
                CreateRootDescriptorState();

            ulong totalRingBytes = AlignUp((ulong)options.RootConstantRingBytes, _minimumUniformBufferOffsetAlignment) * FrameSlotCount;
            if (totalRingBytes > uint.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "The Vulkan dynamic uniform ring must fit 32-bit dynamic descriptor offsets.");
            }

            _rootConstantsRingBytesPerFrame = totalRingBytes / FrameSlotCount;
            RhiBufferHandle rootConstantsBuffer = CreateBuffer(new RhiBufferDesc(
                totalRingBytes,
                RhiBufferUsage.Constant | RhiBufferUsage.CopyDst,
                RhiHeapType.Upload,
                DebugName: "VulkanRootConstantsRing"));
            _rootConstantsResource = _buffers[rootConstantsBuffer.Value];
            _rootDescriptorSet = AllocateRootDescriptorSet();
            Capabilities = new RhiDeviceCapabilities(
                adapterName,
                DedicatedVideoMemoryBytes: 0,
                IsSoftwareAdapter: deviceType == 4,
                ShaderModelMajor: 6,
                ShaderModelMinor: 6,
                BindlessTier: 0,
                MeshShaderTier: 0,
                RayTracingTier: 0,
                SupportsIndirectDraw: false,
                SupportsWaveOps: false)
            {
                ShaderTarget = RhiShaderTarget.Hlsl6_6
            };
            _offscreenTexture = CreateTexture(new RhiTextureDesc(
                options.InitialWidth,
                options.InitialHeight,
                BackBufferFormat,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc,
                DebugName: "VulkanOffscreenBackBuffer"));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API initializes native handles through output pointers.")]
    public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
    {
        ThrowIfDisposed();
        if (desc.SizeBytes == 0 || desc.SizeBytes > (ulong)nuint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "Vulkan buffers require a non-zero representable size.");
        }

        uint usage = VulkanNative.BufferTransferSrc | VulkanNative.BufferTransferDst;
        if ((desc.Usage & RhiBufferUsage.Vertex) != 0)
        {
            usage |= VulkanNative.BufferVertex;
        }

        if ((desc.Usage & RhiBufferUsage.Index) != 0)
        {
            usage |= VulkanNative.BufferIndex;
        }

        if ((desc.Usage & RhiBufferUsage.Constant) != 0)
        {
            usage |= VulkanNative.BufferUniform;
        }

        if ((desc.Usage & (RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess)) != 0)
        {
            usage |= VulkanNative.BufferStorage;
        }

        if ((desc.Usage & RhiBufferUsage.IndirectArgument) != 0)
        {
            usage |= VulkanNative.BufferIndirect;
        }

        VulkanNative.VkBufferCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureBufferCreateInfo,
            size = desc.SizeBytes,
            usage = usage,
            sharingMode = VulkanNative.SharingExclusive
        };
        ulong buffer = 0;
        VulkanNative.Check(_vk.CreateBuffer(_vk.Device, &createInfo, null, &buffer), "vkCreateBuffer");
        VulkanNative.VkMemoryRequirements requirements = default;
        _vk.GetBufferMemoryRequirements(_vk.Device, buffer, &requirements);
        int memoryIndex = VulkanNative.FindMemoryType(
            requirements.memoryTypeBits,
            VulkanNative.MemoryHostVisible | VulkanNative.MemoryHostCoherent,
            VulkanNative.MemoryHostCoherent |
                (desc.HeapType == RhiHeapType.Readback ? VulkanNative.MemoryHostCached : 0),
            _memoryProperties);
        VulkanNative.VkMemoryAllocateInfo allocateInfo = new()
        {
            sType = VulkanNative.StructureMemoryAllocateInfo,
            allocationSize = requirements.size,
            memoryTypeIndex = (uint)memoryIndex
        };
        ulong memory = 0;
        try
        {
            VulkanNative.Check(_vk.AllocateMemory(_vk.Device, &allocateInfo, null, &memory), "vkAllocateMemory(buffer)");
            VulkanNative.Check(_vk.BindBufferMemory(_vk.Device, buffer, memory, 0), "vkBindBufferMemory");
            void* mapped = null;
            VulkanNative.Check(_vk.MapMemory(_vk.Device, memory, 0, requirements.size, 0, &mapped), "vkMapMemory(buffer)");
            uint id = _nextBufferId++;
            _buffers.Add(id, new BufferResource(buffer, memory, mapped, desc.SizeBytes, desc.Usage));
            return new RhiBufferHandle(id);
        }
        catch
        {
            if (memory != 0)
            {
                _vk.FreeMemory(_vk.Device, memory, null);
            }

            _vk.DestroyBuffer(_vk.Device, buffer, null);
            throw;
        }
    }

    /// <inheritdoc />
    public void DestroyBuffer(RhiBufferHandle handle)
    {
        if (_buffers.Remove(handle.Value, out BufferResource? resource))
        {
            WaitIdle();
            _vk.UnmapMemory(_vk.Device, resource.Memory);
            _vk.DestroyBuffer(_vk.Device, resource.Buffer, null);
            _vk.FreeMemory(_vk.Device, resource.Memory, null);
        }
    }

    /// <inheritdoc />
    public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
    {
        BufferResource resource = GetBuffer(handle);
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(data);
        if (dstOffsetBytes > resource.Size || (ulong)bytes.Length > resource.Size - dstOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(dstOffsetBytes), "The upload range exceeds the buffer size.");
        }

        bytes.CopyTo(new Span<byte>((byte*)resource.Mapped + dstOffsetBytes, bytes.Length));
        _lastFrameUploadBytes += (ulong)bytes.Length;
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API initializes native handles through output pointers.")]
    public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
    {
        ThrowIfDisposed();
        if (desc.Width == 0 || desc.Height == 0 || desc.ArraySize != 1 || desc.MipLevels != 1)
        {
            throw new NotSupportedException("Wave 1 Vulkan textures are non-empty, single-layer, single-mip 2D images.");
        }

        uint format = ToVkFormat(desc.Format);
        uint usage = 0;
        if ((desc.Usage & RhiTextureUsage.ShaderResource) != 0)
        {
            usage |= VulkanNative.ImageSampled;
        }

        if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
        {
            usage |= VulkanNative.ImageColorAttachment;
        }

        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            usage |= VulkanNative.ImageDepthStencilAttachment;
        }

        if ((desc.Usage & RhiTextureUsage.UnorderedAccess) != 0)
        {
            usage |= VulkanNative.ImageStorage;
        }

        if ((desc.Usage & RhiTextureUsage.CopySrc) != 0)
        {
            usage |= VulkanNative.ImageTransferSrc;
        }

        if ((desc.Usage & RhiTextureUsage.CopyDst) != 0)
        {
            usage |= VulkanNative.ImageTransferDst;
        }
        if (usage == 0)
        {
            usage = VulkanNative.ImageSampled;
        }

        VulkanNative.VkImageCreateInfo imageInfo = new()
        {
            sType = VulkanNative.StructureImageCreateInfo,
            imageType = VulkanNative.ImageType2D,
            format = format,
            extentWidth = desc.Width,
            extentHeight = desc.Height,
            extentDepth = 1,
            mipLevels = 1,
            arrayLayers = 1,
            samples = VulkanNative.SampleCount1,
            tiling = VulkanNative.ImageTilingOptimal,
            usage = usage,
            sharingMode = VulkanNative.SharingExclusive,
            initialLayout = VulkanNative.ImageLayoutUndefined
        };
        ulong image = 0;
        VulkanNative.Check(_vk.CreateImage(_vk.Device, &imageInfo, null, &image), "vkCreateImage");
        ulong memory = 0;
        ulong view = 0;
        try
        {
            VulkanNative.VkMemoryRequirements requirements = default;
            _vk.GetImageMemoryRequirements(_vk.Device, image, &requirements);
            int memoryIndex = VulkanNative.FindMemoryType(requirements.memoryTypeBits, VulkanNative.MemoryDeviceLocal, 0, _memoryProperties);
            VulkanNative.VkMemoryAllocateInfo allocateInfo = new()
            {
                sType = VulkanNative.StructureMemoryAllocateInfo,
                allocationSize = requirements.size,
                memoryTypeIndex = (uint)memoryIndex
            };
            VulkanNative.Check(_vk.AllocateMemory(_vk.Device, &allocateInfo, null, &memory), "vkAllocateMemory(image)");
            VulkanNative.Check(_vk.BindImageMemory(_vk.Device, image, memory, 0), "vkBindImageMemory");
            VulkanNative.VkImageViewCreateInfo viewInfo = new()
            {
                sType = VulkanNative.StructureImageViewCreateInfo,
                image = image,
                viewType = VulkanNative.ImageViewType2D,
                format = format,
                componentR = VulkanNative.ComponentSwizzleIdentity,
                componentG = VulkanNative.ComponentSwizzleIdentity,
                componentB = VulkanNative.ComponentSwizzleIdentity,
                componentA = VulkanNative.ComponentSwizzleIdentity,
                subresourceRange = new VulkanNative.VkImageSubresourceRange
                {
                    aspectMask = desc.Format is RhiFormat.D32_Float or RhiFormat.D24_UNorm_S8_UInt or RhiFormat.D16_UNorm
                        ? VulkanNative.ImageAspectDepth
                        : VulkanNative.ImageAspectColor,
                    levelCount = 1,
                    layerCount = 1
                }
            };
            VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &view), "vkCreateImageView");
            uint id = _nextTextureId++;
            _textures.Add(id, new TextureResource(image, memory, view, desc.Width, desc.Height, desc.Format, usage));
            return new RhiTextureHandle(id);
        }
        catch
        {
            if (view != 0)
            {
                _vk.DestroyImageView(_vk.Device, view, null);
            }

            if (memory != 0)
            {
                _vk.FreeMemory(_vk.Device, memory, null);
            }

            _vk.DestroyImage(_vk.Device, image, null);
            throw;
        }
    }

    /// <inheritdoc />
    public void DestroyTexture(RhiTextureHandle handle)
    {
        if (_textures.Remove(handle.Value, out TextureResource? resource))
        {
            WaitIdle();
            _vk.DestroyImageView(_vk.Device, resource.View, null);
            _vk.DestroyImage(_vk.Device, resource.Image, null);
            _vk.FreeMemory(_vk.Device, resource.Memory, null);
            if (_offscreenTexture == handle)
            {
                _offscreenTexture = RhiTextureHandle.Invalid;
            }
        }
    }

    /// <inheritdoc />
    public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
    {
        _ = GetTexture(handle);
        _ = rgbaPixels;
        _ = width;
        _ = height;
        throw new NotSupportedException("Texture staging uploads are deferred to Wave 2; Wave 1 supports offscreen rendering and readback.");
    }

    /// <inheritdoc />
    public void UploadTextureRegion2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0)
    {
        _ = GetTexture(handle);
        _ = rgbaPixels;
        _ = x;
        _ = y;
        _ = width;
        _ = height;
        _ = sourceRowStrideBytes;
        throw new NotSupportedException("Texture region uploads are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        _ = GetTexture(handle);
        _ = rgbaPixels;
        _ = width;
        _ = height;
        _ = mipLevel;
        throw new NotSupportedException("Texture mip uploads are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ThrowIfDisposed();
        if (desc.ColorTargetFormats.Length != 1)
        {
            throw new NotSupportedException("Wave 1 Vulkan graphics pipelines support one color attachment.");
        }

        if (desc.DepthMode != RhiDepthMode.Disabled)
        {
            throw new NotSupportedException("Wave 1 Vulkan graphics pipelines do not support depth testing or writes.");
        }

        if (desc.Stencil.Enabled)
        {
            throw new NotSupportedException("Wave 1 Vulkan graphics pipelines do not support stencil testing or writes.");
        }

        if (desc.BlendMode != RhiBlendMode.Opaque ||
            (desc.BlendState is { } blendState && blendState != RhiBlendDesc.Opaque) ||
            (desc.TargetBlends is { } targetBlends && targetBlends.Any(blend => blend != RhiBlendDesc.Opaque)))
        {
            throw new NotSupportedException("Wave 1 Vulkan graphics pipelines support opaque blending only.");
        }

        if (desc.Topology is not (RhiPrimitiveTopology.TriangleList or RhiPrimitiveTopology.LineList))
        {
            throw new NotSupportedException($"Wave 1 Vulkan graphics pipelines do not support topology {desc.Topology}.");
        }

        ulong vertexModule = CreateShaderModule(desc.VertexShaderBytecode.Span);
        ulong fragmentModule = 0;
        ulong pipeline = 0;
        try
        {
            fragmentModule = CreateShaderModule(desc.PixelShaderBytecode.Span);
            pipeline = CreateNativeGraphicsPipeline(desc, vertexModule, fragmentModule);
            uint id = _nextPipelineId++;
            _pipelines.Add(id, new PipelineResource(pipeline));
            return new RhiPipelineHandle(id);
        }
        catch
        {
            if (pipeline != 0)
            {
                _vk.DestroyPipeline(_vk.Device, pipeline, null);
            }

            throw;
        }
        finally
        {
            if (fragmentModule != 0)
            {
                _vk.DestroyShaderModule(_vk.Device, fragmentModule, null);
            }

            _vk.DestroyShaderModule(_vk.Device, vertexModule, null);
        }
    }

    /// <inheritdoc />
    public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc)
    {
        _ = desc;
        throw new NotSupportedException("Compute pipeline creation is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc)
    {
        _ = desc;
        throw new NotSupportedException("Mesh shader pipeline creation is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void DestroyPipeline(RhiPipelineHandle handle)
    {
        if (_pipelines.Remove(handle.Value, out PipelineResource? resource))
        {
            WaitIdle();
            _vk.DestroyPipeline(_vk.Device, resource.Pipeline, null);
        }
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle)
    {
        _ = GetBuffer(handle);
        throw new NotSupportedException("Bindless descriptor writes are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle)
    {
        _ = GetTexture(handle);
        throw new NotSupportedException("Bindless descriptor writes are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle)
    {
        _ = GetTexture(handle);
        throw new NotSupportedException("Bindless UAV descriptors are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void BeginFrame()
    {
        ThrowIfDisposed();
        if (_frameActive)
        {
            throw new InvalidOperationException("The previous Vulkan frame has not been ended.");
        }

        _frameIndex++;
        _currentFrameSlot = (int)((_frameIndex - 1) % FrameSlotCount);
        FrameSlot slot = _frameSlots[_currentFrameSlot];
        ulong fence = slot.Fence;
        VulkanNative.Check(_vk.WaitForFences(_vk.Device, 1, &fence, 1, InfiniteTimeout), "vkWaitForFences(frame)");
        VulkanNative.Check(_vk.ResetCommandPool(_vk.Device, slot.CommandPool, 0), "vkResetCommandPool");
        VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
        VulkanNative.Check(_vk.BeginCommandBuffer(slot.CommandBuffer, &beginInfo), "vkBeginCommandBuffer");
        _frameActive = true;
        _frameSubmitted = false;
        _lastFrameUploadBytes = 0;
        slot.RootCursor = (ulong)_currentFrameSlot * _rootConstantsRingBytesPerFrame;
        slot.RootEnd = slot.RootCursor + _rootConstantsRingBytesPerFrame;
    }

    /// <inheritdoc />
    public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics)
    {
        if (!_frameActive)
        {
            throw new InvalidOperationException("BeginFrame must be called before acquiring a command list.");
        }

        if (queueType != RhiQueueType.Graphics)
        {
            throw new NotSupportedException("Wave 1 exposes a graphics queue only.");
        }

        return new VulkanCommandList(this, _frameSlots[_currentFrameSlot].CommandBuffer, queueType);
    }

    /// <inheritdoc />
    public void Submit(IRhiCommandList commandList)
    {
        ArgumentNullException.ThrowIfNull(commandList);
        if (commandList is not VulkanCommandList list || !ReferenceEquals(list.Owner, this))
        {
            throw new ArgumentException("The command list was not created by this Vulkan device.", nameof(commandList));
        }

        if (!_frameActive || _frameSubmitted)
        {
            throw new InvalidOperationException("The Vulkan frame has no recordable command list.");
        }

        list.EndRenderingIfActive();
        FrameSlot slot = _frameSlots[_currentFrameSlot];
        VulkanNative.Check(_vk.EndCommandBuffer(slot.CommandBuffer), "vkEndCommandBuffer");
        ulong fence = slot.Fence;
        VulkanNative.Check(_vk.ResetFences(_vk.Device, 1, &fence), "vkResetFences");
        VulkanNative.VkCommandBufferSubmitInfo commandInfo = new()
        {
            sType = VulkanNative.StructureCommandBufferSubmitInfo,
            commandBuffer = slot.CommandBuffer
        };
        VulkanNative.VkSubmitInfo2 submitInfo = new()
        {
            sType = VulkanNative.StructureSubmitInfo2,
            commandBufferInfoCount = 1,
            pCommandBufferInfos = &commandInfo
        };
        VulkanNative.Check(_vk.QueueSubmit2(_queue, 1, &submitInfo, slot.Fence), "vkQueueSubmit2");
        _frameSubmitted = true;
    }

    /// <inheritdoc />
    public void EndFrame()
    {
        if (!_frameActive)
        {
            return;
        }

        if (!_frameSubmitted)
        {
            throw new InvalidOperationException("Submit the Vulkan command list before ending the frame.");
        }

        _frameActive = false;
    }

    /// <inheritdoc />
    public void WaitIdle()
    {
        if (_vk.Device != 0)
        {
            VulkanNative.Check(_vk.DeviceWaitIdle(_vk.Device), "vkDeviceWaitIdle");
        }
    }

    /// <inheritdoc />
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height)
    {
        _ = windowHandle;
        _ = width;
        _ = height;
        throw new NotSupportedException("Vulkan window-system integration and presentation are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void ResizeSwapChain(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The offscreen target dimensions must be non-zero.");
        }

        WaitIdle();
        if (_offscreenTexture.IsValid)
        {
            DestroyTexture(_offscreenTexture);
        }

        _offscreenTexture = CreateTexture(new RhiTextureDesc(
            width,
            height,
            BackBufferFormat,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc,
            DebugName: "VulkanOffscreenBackBuffer"));
    }

    /// <inheritdoc />
    public RhiTextureHandle GetBackBufferTexture() => _offscreenTexture;

    /// <inheritdoc />
    public void Present(bool vsync = true)
    {
        _ = vsync;
        throw new NotSupportedException("Vulkan presentation is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
    {
        TextureResource source = GetTexture(texture);
        width = source.Width;
        height = source.Height;
        ulong byteCount = checked((ulong)width * height * 4);
        if ((ulong)destinationRgba.Length < byteCount)
        {
            return false;
        }

        if (_frameActive)
        {
            throw new InvalidOperationException("Submit and end the active frame before reading back a texture.");
        }

        WaitIdle();
        RhiBufferHandle stagingHandle = CreateBuffer(new RhiBufferDesc(byteCount, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        try
        {
            BufferResource staging = GetBuffer(stagingHandle);
            VulkanNative.VkCommandPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureCommandPoolCreateInfo,
                flags = VulkanNative.CommandPoolResetCommandBuffer,
                queueFamilyIndex = _queueFamilyIndex
            };
            ulong pool = 0;
            VulkanNative.Check(_vk.CreateCommandPool(_vk.Device, &poolInfo, null, &pool), "vkCreateCommandPool(readback)");
            try
            {
                VulkanNative.VkCommandBufferAllocateInfo allocationInfo = new()
                {
                    sType = VulkanNative.StructureCommandBufferAllocateInfo,
                    commandPool = pool,
                    level = VulkanNative.CommandBufferLevelPrimary,
                    commandBufferCount = 1
                };
                nint commandBuffer = 0;
                VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocationInfo, &commandBuffer), "vkAllocateCommandBuffers(readback)");
                VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
                VulkanNative.Check(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "vkBeginCommandBuffer(readback)");
                RecordImageBarrier(commandBuffer, source, VulkanNative.ImageLayoutTransferSrc);
                VulkanNative.VkBufferImageCopy copy = new()
                {
                    aspectMask = VulkanNative.ImageAspectColor,
                    layerCount = 1,
                    imageExtentWidth = source.Width,
                    imageExtentHeight = source.Height,
                    imageExtentDepth = 1
                };
                _vk.CmdCopyImageToBuffer(commandBuffer, source.Image, VulkanNative.ImageLayoutTransferSrc, staging.Buffer, 1, &copy);
                VulkanNative.VkMemoryBarrier2 readbackBarrier = new()
                {
                    sType = VulkanNative.StructureMemoryBarrier2,
                    srcStageMask = VulkanNative.PipelineStage2Transfer,
                    srcAccessMask = VulkanNative.Access2TransferWrite,
                    dstStageMask = VulkanNative.PipelineStage2Host,
                    dstAccessMask = VulkanNative.Access2HostRead
                };
                VulkanNative.VkDependencyInfo readbackDependency = new()
                {
                    sType = VulkanNative.StructureDependencyInfo,
                    memoryBarrierCount = 1,
                    pMemoryBarriers = &readbackBarrier
                };
                _vk.CmdPipelineBarrier2(commandBuffer, &readbackDependency);
                VulkanNative.Check(_vk.EndCommandBuffer(commandBuffer), "vkEndCommandBuffer(readback)");
                VulkanNative.VkCommandBufferSubmitInfo commandInfo = new()
                {
                    sType = VulkanNative.StructureCommandBufferSubmitInfo,
                    commandBuffer = commandBuffer
                };
                VulkanNative.VkSubmitInfo2 submitInfo = new()
                {
                    sType = VulkanNative.StructureSubmitInfo2,
                    commandBufferInfoCount = 1,
                    pCommandBufferInfos = &commandInfo
                };
                VulkanNative.Check(_vk.QueueSubmit2(_queue, 1, &submitInfo, 0), "vkQueueSubmit2(readback)");
                VulkanNative.Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle(readback)");
                new ReadOnlySpan<byte>(staging.Mapped, checked((int)byteCount)).CopyTo(destinationRgba);
                return true;
            }
            finally
            {
                _vk.DestroyCommandPool(_vk.Device, pool, null);
            }
        }
        finally
        {
            DestroyBuffer(stagingHandle);
        }
    }

    /// <inheritdoc />
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_vk.Device != 0)
        {
            if (_vk.DeviceWaitIdle != null)
            {
                _vk.DeviceWaitIdle(_vk.Device);
            }

            if (_vk.DestroyPipeline != null)
            {
                foreach (PipelineResource pipeline in _pipelines.Values)
                {
                    _vk.DestroyPipeline(_vk.Device, pipeline.Pipeline, null);
                }
            }

            foreach (TextureResource texture in _textures.Values)
            {
                if (_vk.DestroyImageView != null)
                {
                    _vk.DestroyImageView(_vk.Device, texture.View, null);
                }

                if (_vk.DestroyImage != null)
                {
                    _vk.DestroyImage(_vk.Device, texture.Image, null);
                }

                if (_vk.FreeMemory != null)
                {
                    _vk.FreeMemory(_vk.Device, texture.Memory, null);
                }
            }

            foreach (BufferResource buffer in _buffers.Values)
            {
                if (_vk.UnmapMemory != null)
                {
                    _vk.UnmapMemory(_vk.Device, buffer.Memory);
                }

                if (_vk.DestroyBuffer != null)
                {
                    _vk.DestroyBuffer(_vk.Device, buffer.Buffer, null);
                }

                if (_vk.FreeMemory != null)
                {
                    _vk.FreeMemory(_vk.Device, buffer.Memory, null);
                }
            }

            if (_descriptorPool != 0 && _vk.DestroyDescriptorPool != null)
            {
                _vk.DestroyDescriptorPool(_vk.Device, _descriptorPool, null);
            }

            if (_rootPipelineLayout != 0 && _vk.DestroyPipelineLayout != null)
            {
                _vk.DestroyPipelineLayout(_vk.Device, _rootPipelineLayout, null);
            }

            if (_rootSetLayout != 0 && _vk.DestroyDescriptorSetLayout != null)
            {
                _vk.DestroyDescriptorSetLayout(_vk.Device, _rootSetLayout, null);
            }

            if (_bindlessSampledSetLayout != 0 && _vk.DestroyDescriptorSetLayout != null)
            {
                _vk.DestroyDescriptorSetLayout(_vk.Device, _bindlessSampledSetLayout, null);
            }

            if (_bindlessUavSetLayout != 0 && _vk.DestroyDescriptorSetLayout != null)
            {
                _vk.DestroyDescriptorSetLayout(_vk.Device, _bindlessUavSetLayout, null);
            }

            foreach (FrameSlot slot in _frameSlots)
            {
                if (slot.Fence != 0 && _vk.DestroyFence != null)
                {
                    _vk.DestroyFence(_vk.Device, slot.Fence, null);
                }

                if (slot.CommandPool != 0 && _vk.DestroyCommandPool != null)
                {
                    _vk.DestroyCommandPool(_vk.Device, slot.CommandPool, null);
                }
            }

            if (_vk.DestroyDevice != null)
            {
                _vk.DestroyDevice(_vk.Device, null);
            }

            _vk.Device = 0;
        }

        if (_debugMessenger != 0 && _vk.Instance != 0 && _vk.DestroyDebugMessenger != null)
        {
            _vk.DestroyDebugMessenger(_vk.Instance, _debugMessenger, null);
            _debugMessenger = 0;
        }

        if (_vk.Instance != 0)
        {
            if (_vk.DestroyInstance != null)
            {
                _vk.DestroyInstance(_vk.Instance, null);
            }

            _vk.Instance = 0;
        }

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        _vk.Dispose();
    }

    internal VulkanNative Native => _vk;
    internal nint Queue => _queue;
    internal uint QueueFamilyIndex => _queueFamilyIndex;
    internal int CurrentFrameSlot => _currentFrameSlot;
    internal ulong RootPipelineLayout => _rootPipelineLayout;
    internal VulkanNative.VkPhysicalDeviceMemoryProperties MemoryProperties => _memoryProperties;

    internal BufferResource GetBuffer(RhiBufferHandle handle)
    {
        ThrowIfDisposed();
        return _buffers.TryGetValue(handle.Value, out BufferResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan buffer handle {handle.Value}.", nameof(handle));
    }

    internal TextureResource GetTexture(RhiTextureHandle handle)
    {
        ThrowIfDisposed();
        return _textures.TryGetValue(handle.Value, out TextureResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan texture handle {handle.Value}.", nameof(handle));
    }

    internal PipelineResource GetPipeline(RhiPipelineHandle handle)
    {
        ThrowIfDisposed();
        return _pipelines.TryGetValue(handle.Value, out PipelineResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan pipeline handle {handle.Value}.", nameof(handle));
    }

    internal FrameSlot GetCurrentFrameSlot()
    {
        if (!_frameActive || _currentFrameSlot < 0)
        {
            throw new InvalidOperationException("No Vulkan frame is active.");
        }

        return _frameSlots[_currentFrameSlot];
    }

    private ulong AllocateRootDescriptorSet()
    {
        ulong layout = _rootSetLayout;
        ulong set = 0;
        VulkanNative.VkDescriptorSetAllocateInfo allocateInfo = new()
        {
            sType = VulkanNative.StructureDescriptorSetAllocateInfo,
            descriptorPool = _descriptorPool,
            descriptorSetCount = 1,
            pSetLayouts = &layout
        };
        VulkanNative.Check(_vk.AllocateDescriptorSets(_vk.Device, &allocateInfo, &set), "vkAllocateDescriptorSets");
        VulkanNative.VkDescriptorBufferInfo bufferInfo = new()
        {
            buffer = _rootConstantsResource.Buffer,
            range = VulkanBindingAbi.RootConstantsSizeBytes
        };
        VulkanNative.VkWriteDescriptorSet write = new()
        {
            sType = VulkanNative.StructureWriteDescriptorSet,
            dstSet = set,
            dstBinding = VulkanBindingAbi.RootConstantsBinding,
            descriptorCount = 1,
            descriptorType = VulkanNative.DescriptorUniformBufferDynamic,
            pBufferInfo = &bufferInfo
        };
        _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
        return set;
    }

    internal uint AllocateRootConstants(ReadOnlySpan<uint> values)
    {
        if (values.Length > VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint))
        {
            throw new ArgumentOutOfRangeException(nameof(values), "Root constants are limited to 40 DWORDs (160 bytes).");
        }

        FrameSlot slot = GetCurrentFrameSlot();
        ulong offset = VulkanBindingAbi.AlignDynamicOffset(slot.RootCursor, _minimumUniformBufferOffsetAlignment);
        ulong frameEnd = slot.RootEnd;
        if (offset + VulkanBindingAbi.RootConstantsSizeBytes > frameEnd)
        {
            throw new InvalidOperationException("The per-frame Vulkan dynamic uniform-buffer ring is exhausted.");
        }

        Span<byte> destination = new((byte*)_rootConstantsResource.Mapped + offset, VulkanBindingAbi.RootConstantsSizeBytes);
        destination.Clear();
        MemoryMarshal.AsBytes(values).CopyTo(destination);
        slot.RootCursor = offset + (ulong)VulkanBindingAbi.RootConstantsSizeBytes;
        return checked((uint)offset);
    }

    internal void RecordImageBarrier(nint commandBuffer, TextureResource texture, uint newLayout)
    {
        uint oldLayout = texture.Layout;
        if (oldLayout == newLayout)
        {
            if (newLayout != VulkanNative.ImageLayoutColorAttachment)
            {
                return;
            }
        }

        ulong sourceStage = oldLayout == VulkanNative.ImageLayoutColorAttachment
            ? VulkanNative.PipelineStage2ColorOutput
            : oldLayout == VulkanNative.ImageLayoutTransferSrc
                ? VulkanNative.PipelineStage2Transfer
                : VulkanNative.PipelineStage2AllCommands;
        ulong sourceAccess = oldLayout == VulkanNative.ImageLayoutColorAttachment
            ? VulkanNative.Access2ColorAttachmentWrite
            : oldLayout == VulkanNative.ImageLayoutTransferSrc
                ? VulkanNative.Access2TransferRead
                : 0;
        ulong destinationStage = newLayout == VulkanNative.ImageLayoutColorAttachment
            ? VulkanNative.PipelineStage2ColorOutput
            : VulkanNative.PipelineStage2Transfer;
        ulong destinationAccess = newLayout == VulkanNative.ImageLayoutColorAttachment
            ? VulkanNative.Access2ColorAttachmentWrite | VulkanNative.Access2ColorAttachmentRead
            : VulkanNative.Access2TransferRead;
        VulkanNative.VkImageMemoryBarrier2 imageBarrier = new()
        {
            sType = VulkanNative.StructureImageMemoryBarrier2,
            srcStageMask = sourceStage,
            srcAccessMask = sourceAccess,
            dstStageMask = destinationStage,
            dstAccessMask = destinationAccess,
            oldLayout = oldLayout,
            newLayout = newLayout,
            srcQueueFamilyIndex = uint.MaxValue,
            dstQueueFamilyIndex = uint.MaxValue,
            image = texture.Image,
            subresourceRange = new VulkanNative.VkImageSubresourceRange
            {
                aspectMask = VulkanNative.ImageAspectColor,
                levelCount = 1,
                layerCount = 1
            }
        };
        VulkanNative.VkDependencyInfo dependency = new()
        {
            sType = VulkanNative.StructureDependencyInfo,
            imageMemoryBarrierCount = 1,
            pImageMemoryBarriers = &imageBarrier
        };
        _vk.CmdPipelineBarrier2(commandBuffer, &dependency);
        texture.Layout = newLayout;
    }

    internal void RecordBindRootSet(nint commandBuffer, uint dynamicOffset)
    {
        ulong layout = _rootPipelineLayout;
        ulong descriptorSet = _rootDescriptorSet;
        _vk.CmdBindDescriptorSets(commandBuffer, VulkanNative.PipelineBindPointGraphics, layout, 0, 1, &descriptorSet, 1, &dynamicOffset);
    }

    private void CreateInstance(bool disableValidation = false)
    {
        bool validationLayerAvailable = HasInstanceLayer("VK_LAYER_KHRONOS_validation");
        if (_options.EnableValidation && !disableValidation && _options.RequireValidation && !validationLayerAvailable)
        {
            throw new NotSupportedException("VK_LAYER_KHRONOS_validation was required but is not installed.");
        }

        bool validationEnabled = _options.EnableValidation && !disableValidation && validationLayerAvailable;
        bool debugUtilsAvailable = HasInstanceExtension("VK_EXT_debug_utils");
        if (validationEnabled && _options.RequireValidation && !debugUtilsAvailable)
        {
            throw new NotSupportedException("VK_EXT_debug_utils was required but is not installed.");
        }

        byte* appName = Utf8("Aibou");
        byte* engineName = Utf8("Aibou RHI");
        byte* validationName = Utf8("VK_LAYER_KHRONOS_validation");
        byte* debugExtensionName = Utf8("VK_EXT_debug_utils");
        byte** layers = stackalloc byte*[1];
        byte** extensions = stackalloc byte*[1];
        uint layerCount = validationEnabled ? 1u : 0u;
        uint extensionCount = validationEnabled && debugUtilsAvailable ? 1u : 0u;
        layers[0] = validationName;
        extensions[0] = debugExtensionName;
        VulkanNative.VkApplicationInfo appInfo = new()
        {
            sType = VulkanNative.StructureApplicationInfo,
            pApplicationName = appName,
            applicationVersion = 1,
            pEngineName = engineName,
            engineVersion = 1,
            apiVersion = VulkanNative.ApiVersion13
        };
        VulkanNative.VkDebugUtilsMessengerCreateInfo debugInfo = CreateDebugInfo();
        VulkanNative.VkInstanceCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureInstanceCreateInfo,
            pNext = extensionCount != 0 ? &debugInfo : null,
            pApplicationInfo = &appInfo,
            enabledLayerCount = layerCount,
            ppEnabledLayerNames = layers,
            enabledExtensionCount = extensionCount,
            ppEnabledExtensionNames = extensions
        };
        nint instance = 0;
        try
        {
            int result = _vk.CreateInstance(&createInfo, null, &instance);
            if (result is -6 or -7 && !_options.RequireValidation && validationEnabled)
            {
                ClearValidationMessages();
                createInfo.pNext = null;
                createInfo.enabledLayerCount = 0;
                createInfo.enabledExtensionCount = 0;
                createInfo.ppEnabledLayerNames = null;
                createInfo.ppEnabledExtensionNames = null;
                result = _vk.CreateInstance(&createInfo, null, &instance);
                validationEnabled = false;
                extensionCount = 0;
            }

            VulkanNative.Check(result, "vkCreateInstance");
            _vk.Instance = instance;
            _debugUtilsEnabled = validationEnabled && extensionCount != 0;
        }
        finally
        {
            NativeMemory.Free(appName);
            NativeMemory.Free(engineName);
            NativeMemory.Free(validationName);
            NativeMemory.Free(debugExtensionName);
        }
    }

    private void ClearValidationMessages()
    {
        _validationMessages.Clear();
        Interlocked.Exchange(ref _validationErrorCount, 0);
    }

    private void CreateDebugMessenger()
    {
        VulkanNative.VkDebugUtilsMessengerCreateInfo createInfo = CreateDebugInfo();
        ulong messenger = 0;
        VulkanNative.Check(_vk.CreateDebugMessenger(_vk.Instance, &createInfo, null, &messenger), "vkCreateDebugUtilsMessengerEXT");
        _debugMessenger = messenger;
    }

    private VulkanNative.VkDebugUtilsMessengerCreateInfo CreateDebugInfo() => new()
    {
        sType = VulkanNative.StructureDebugMessengerCreateInfo,
        messageSeverity = 0x100 | 0x1000,
        messageType = 1 | 2 | 4,
        pfnUserCallback = &OnDebugMessage,
        pUserData = (void*)GCHandle.ToIntPtr(_selfHandle)
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031", Justification = "Exceptions must never cross the unmanaged Vulkan callback boundary.")]
    private static uint OnDebugMessage(
        uint severity,
        uint messageType,
        VulkanNative.VkDebugUtilsMessengerCallbackData* callbackData,
        void* userData)
    {
        _ = messageType;
        try
        {
            VulkanRhiDevice? device = GCHandle.FromIntPtr((nint)userData).Target as VulkanRhiDevice;
            string message = callbackData->pMessage == null ? "Vulkan validation message" : Marshal.PtrToStringUTF8((nint)callbackData->pMessage) ?? "Vulkan validation message";
            device?._validationMessages.Enqueue(message);
            if ((severity & 0x1000) != 0 && device is not null)
            {
                Interlocked.Increment(ref device._validationErrorCount);
            }
        }
        catch (Exception)
        {
            // Contain managed failures at the unmanaged callback boundary.
        }

        return 0;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API populates the device count through a pointer.")]
    private (nint Device, string Name, uint Type, uint QueueFamily) SelectPhysicalDevice(RhiAdapterPreference preference)
    {
        uint count = 0;
        VulkanNative.Check(_vk.EnumeratePhysicalDevices(_vk.Instance, &count, null), "vkEnumeratePhysicalDevices(count)");
        if (count == 0)
        {
            throw new NotSupportedException("No Vulkan physical device was found.");
        }

        nint* devices = (nint*)NativeMemory.Alloc((nuint)count, (nuint)sizeof(nint));
        try
        {
            VulkanNative.Check(_vk.EnumeratePhysicalDevices(_vk.Instance, &count, devices), "vkEnumeratePhysicalDevices");
            nint selected = 0;
            string selectedName = string.Empty;
            uint selectedType = 0;
            uint selectedQueue = 0;
            int selectedScore = int.MinValue;
            VulkanNative.VkQueueFamilyProperties* families = stackalloc VulkanNative.VkQueueFamilyProperties[64];
            for (uint index = 0; index < count; index++)
            {
                byte* properties = (byte*)NativeMemory.AllocZeroed(1024);
                try
                {
                    _vk.GetPhysicalDeviceProperties(devices[index], properties);
                    uint apiVersion = *(uint*)properties;
                    uint major = apiVersion >> 22;
                    uint minor = (apiVersion >> 12) & 0x3ff;
                    if (major < 1 || major == 1 && minor < 3)
                    {
                        continue;
                    }

                    uint type = *(uint*)(properties + 16);
                    string name = Marshal.PtrToStringUTF8((nint)(properties + 20))?.TrimEnd('\0') ?? "Vulkan device";
                    uint familyCount = 0;
                    _vk.GetPhysicalDeviceQueueFamilyProperties(devices[index], &familyCount, null);
                    if (familyCount == 0)
                    {
                        continue;
                    }

                    uint storedCount = Math.Min(familyCount, 64);
                    _vk.GetPhysicalDeviceQueueFamilyProperties(devices[index], &storedCount, families);
                    uint graphicsFamily = uint.MaxValue;
                    for (uint family = 0; family < storedCount; family++)
                    {
                        if (families[family].queueCount > 0 && (families[family].queueFlags & VulkanNative.QueueGraphics) != 0)
                        {
                            graphicsFamily = family;
                            if ((families[family].queueFlags & VulkanNative.QueueCompute) != 0)
                            {
                                break;
                            }
                        }
                    }

                    if (graphicsFamily == uint.MaxValue)
                    {
                        continue;
                    }

                    int score = type switch { 2 => 300, 1 => 200, 3 => 100, _ => 0 };
                    if (preference == RhiAdapterPreference.Software)
                    {
                        score = type == 4 ? 400 : type == 2 ? 300 : type == 1 ? 200 : 100;
                    }

                    if (score > selectedScore)
                    {
                        selected = devices[index];
                        selectedName = name;
                        selectedType = type;
                        selectedQueue = graphicsFamily;
                        selectedScore = score;
                    }
                }
                finally
                {
                    NativeMemory.Free(properties);
                }
            }

            if (selected == 0)
            {
                throw new NotSupportedException("No Vulkan 1.3 physical device with a graphics queue was found.");
            }

            return (selected, selectedName, selectedType, selectedQueue);
        }
        finally
        {
            NativeMemory.Free(devices);
        }
    }

    private uint GetBindlessDescriptorCapacity(nint physicalDevice)
    {
        VulkanNative.VkPhysicalDeviceDescriptorIndexingProperties indexing = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceDescriptorIndexingProperties
        };
        VulkanNative.VkPhysicalDeviceProperties2 properties = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceProperties2,
            pNext = &indexing
        };
        _vk.GetPhysicalDeviceProperties2(physicalDevice, &properties);

        uint capacity = VulkanBindingAbi.MaxBindlessDescriptors;
        capacity = Math.Min(capacity, indexing.maxPerStageDescriptorUpdateAfterBindSampledImages / 2);
        capacity = Math.Min(capacity, indexing.maxPerStageDescriptorUpdateAfterBindStorageBuffers);
        capacity = Math.Min(capacity, indexing.maxPerStageDescriptorUpdateAfterBindStorageImages);
        capacity = Math.Min(capacity, indexing.maxDescriptorSetUpdateAfterBindSampledImages / 2);
        capacity = Math.Min(capacity, indexing.maxDescriptorSetUpdateAfterBindStorageBuffers);
        capacity = Math.Min(capacity, indexing.maxDescriptorSetUpdateAfterBindStorageImages);
        capacity = Math.Min(capacity, indexing.maxPerStageUpdateAfterBindResources / 4);
        capacity = Math.Min(capacity, indexing.maxUpdateAfterBindDescriptorsInAllPools / 4);
        return capacity;
    }

    private static bool SupportsBindlessFeatures(VulkanNative.VkPhysicalDeviceVulkan12Features features) =>
        features.descriptorIndexing != 0 &&
        features.runtimeDescriptorArray != 0 &&
        features.descriptorBindingPartiallyBound != 0 &&
        features.shaderSampledImageArrayNonUniformIndexing != 0 &&
        features.shaderStorageBufferArrayNonUniformIndexing != 0 &&
        features.descriptorBindingSampledImageUpdateAfterBind != 0 &&
        features.descriptorBindingStorageBufferUpdateAfterBind != 0 &&
        features.descriptorBindingStorageImageUpdateAfterBind != 0;

    private void CreateLogicalDevice(
        uint queueFamilyIndex,
        VulkanNative.VkPhysicalDeviceVulkan11Features supported11,
        VulkanNative.VkPhysicalDeviceVulkan12Features supported12)
    {
        float priority = 1;
        VulkanNative.VkDeviceQueueCreateInfo queueInfo = new()
        {
            sType = VulkanNative.StructureDeviceQueueCreateInfo,
            queueFamilyIndex = queueFamilyIndex,
            queueCount = 1,
            pQueuePriorities = &priority
        };
        VulkanNative.VkPhysicalDeviceVulkan11Features features11 = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceVulkan11Features,
            shaderDrawParameters = supported11.shaderDrawParameters
        };
        VulkanNative.VkPhysicalDeviceVulkan12Features features12 = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceVulkan12Features,
            descriptorIndexing = supported12.descriptorIndexing,
            runtimeDescriptorArray = supported12.runtimeDescriptorArray,
            descriptorBindingPartiallyBound = supported12.descriptorBindingPartiallyBound,
            shaderSampledImageArrayNonUniformIndexing = supported12.shaderSampledImageArrayNonUniformIndexing,
            shaderStorageBufferArrayNonUniformIndexing = supported12.shaderStorageBufferArrayNonUniformIndexing,
            shaderStorageImageArrayNonUniformIndexing = supported12.shaderStorageImageArrayNonUniformIndexing,
            descriptorBindingSampledImageUpdateAfterBind = supported12.descriptorBindingSampledImageUpdateAfterBind,
            descriptorBindingStorageBufferUpdateAfterBind = supported12.descriptorBindingStorageBufferUpdateAfterBind,
            descriptorBindingStorageImageUpdateAfterBind = supported12.descriptorBindingStorageImageUpdateAfterBind,
            scalarBlockLayout = supported12.scalarBlockLayout
        };
        VulkanNative.VkPhysicalDeviceVulkan13Features features13 = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceVulkan13Features,
            synchronization2 = 1,
            dynamicRendering = 1
        };
        features11.pNext = &features12;
        features12.pNext = &features13;
        VulkanNative.VkDeviceCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureDeviceCreateInfo,
            pNext = &features11,
            queueCreateInfoCount = 1,
            pQueueCreateInfos = &queueInfo
        };
        nint device = 0;
        VulkanNative.Check(_vk.CreateDevice(_vk.PhysicalDevice, &createInfo, null, &device), "vkCreateDevice");
        _vk.Device = device;
    }

    private void InitializeFrameSlots()
    {
        for (int index = 0; index < _frameSlots.Length; index++)
        {
            VulkanNative.VkCommandPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureCommandPoolCreateInfo,
                flags = VulkanNative.CommandPoolResetCommandBuffer,
                queueFamilyIndex = _queueFamilyIndex
            };
            ulong commandPool = 0;
            VulkanNative.Check(_vk.CreateCommandPool(_vk.Device, &poolInfo, null, &commandPool), "vkCreateCommandPool(frame)");
            VulkanNative.VkCommandBufferAllocateInfo allocationInfo = new()
            {
                sType = VulkanNative.StructureCommandBufferAllocateInfo,
                commandPool = commandPool,
                level = VulkanNative.CommandBufferLevelPrimary,
                commandBufferCount = 1
            };
            nint commandBuffer = 0;
            VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocationInfo, &commandBuffer), "vkAllocateCommandBuffers(frame)");
            VulkanNative.VkFenceCreateInfo fenceInfo = new()
            {
                sType = VulkanNative.StructureFenceCreateInfo,
                flags = 1
            };
            ulong fence = 0;
            VulkanNative.Check(_vk.CreateFence(_vk.Device, &fenceInfo, null, &fence), "vkCreateFence(frame)");
            _frameSlots[index] = new FrameSlot(commandPool, commandBuffer, fence);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1508",
        Justification = "Vulkan initializes descriptor-set layout and pool handles through output pointers.")]
    private (ulong RootLayout, ulong SampledLayout, ulong UavLayout, ulong PipelineLayout, ulong DescriptorPool) CreateRootDescriptorState()
    {
        VulkanNative.VkDescriptorSetLayoutBinding rootBinding = new()
        {
            binding = VulkanBindingAbi.RootConstantsBinding,
            descriptorType = VulkanNative.DescriptorUniformBufferDynamic,
            descriptorCount = 1,
            stageFlags = 0x7fffffff
        };
        VulkanNative.VkDescriptorSetLayoutCreateInfo setInfo = new()
        {
            sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
            bindingCount = 1,
            pBindings = &rootBinding
        };
        ulong setLayout = 0;
        VulkanNative.Check(_vk.CreateDescriptorSetLayout(_vk.Device, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        ulong sampledLayout = 0;
        ulong uavLayout = 0;
        ulong pipelineLayout = 0;
        ulong descriptorPool = 0;
        try
        {
            if (SupportsDescriptorIndexing && _bindlessDescriptorCapacity > 0)
            {
                VulkanNative.VkDescriptorSetLayoutBinding* sampledBindings = stackalloc VulkanNative.VkDescriptorSetLayoutBinding[3];
                sampledBindings[0] = new VulkanNative.VkDescriptorSetLayoutBinding
                {
                    binding = VulkanBindingAbi.BindlessFloatTextureBinding,
                    descriptorType = VulkanNative.DescriptorSampledImage,
                    descriptorCount = _bindlessDescriptorCapacity,
                    stageFlags = 0x7fffffff
                };
                sampledBindings[1] = new VulkanNative.VkDescriptorSetLayoutBinding
                {
                    binding = VulkanBindingAbi.BindlessUintTextureBinding,
                    descriptorType = VulkanNative.DescriptorSampledImage,
                    descriptorCount = _bindlessDescriptorCapacity,
                    stageFlags = 0x7fffffff
                };
                sampledBindings[2] = new VulkanNative.VkDescriptorSetLayoutBinding
                {
                    binding = VulkanBindingAbi.BindlessStructuredBufferBinding,
                    descriptorType = VulkanNative.DescriptorStorageBuffer,
                    descriptorCount = _bindlessDescriptorCapacity,
                    stageFlags = 0x7fffffff
                };
                uint* sampledFlags = stackalloc uint[3]
                {
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind,
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind,
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind
                };
                VulkanNative.VkDescriptorSetLayoutBindingFlagsCreateInfo sampledFlagInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutBindingFlagsCreateInfo,
                    bindingCount = 3,
                    pBindingFlags = sampledFlags
                };
                VulkanNative.VkDescriptorSetLayoutCreateInfo sampledInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
                    pNext = &sampledFlagInfo,
                    flags = VulkanNative.DescriptorSetLayoutUpdateAfterBindPool,
                    bindingCount = 3,
                    pBindings = sampledBindings
                };
                VulkanNative.Check(_vk.CreateDescriptorSetLayout(_vk.Device, &sampledInfo, null, &sampledLayout), "vkCreateDescriptorSetLayout(bindless-read)");

                VulkanNative.VkDescriptorSetLayoutBinding uavBinding = new()
                {
                    binding = VulkanBindingAbi.BindlessUavBinding,
                    descriptorType = VulkanNative.DescriptorStorageImage,
                    descriptorCount = _bindlessDescriptorCapacity,
                    stageFlags = 0x7fffffff
                };
                uint uavFlags = VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind;
                VulkanNative.VkDescriptorSetLayoutBindingFlagsCreateInfo uavFlagInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutBindingFlagsCreateInfo,
                    bindingCount = 1,
                    pBindingFlags = &uavFlags
                };
                VulkanNative.VkDescriptorSetLayoutCreateInfo uavInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
                    pNext = &uavFlagInfo,
                    flags = VulkanNative.DescriptorSetLayoutUpdateAfterBindPool,
                    bindingCount = 1,
                    pBindings = &uavBinding
                };
                VulkanNative.Check(_vk.CreateDescriptorSetLayout(_vk.Device, &uavInfo, null, &uavLayout), "vkCreateDescriptorSetLayout(bindless-uav)");
            }
            else
            {
                VulkanNative.VkDescriptorSetLayoutCreateInfo emptyInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo
                };
                VulkanNative.Check(_vk.CreateDescriptorSetLayout(_vk.Device, &emptyInfo, null, &sampledLayout), "vkCreateDescriptorSetLayout(empty-read)");
                VulkanNative.Check(_vk.CreateDescriptorSetLayout(_vk.Device, &emptyInfo, null, &uavLayout), "vkCreateDescriptorSetLayout(empty-uav)");
            }

            ulong* layouts = stackalloc ulong[3] { setLayout, sampledLayout, uavLayout };
            VulkanNative.VkPipelineLayoutCreateInfo pipelineInfo = new()
            {
                sType = VulkanNative.StructurePipelineLayoutCreateInfo,
                setLayoutCount = 3,
                pSetLayouts = layouts
            };
            VulkanNative.Check(_vk.CreatePipelineLayout(_vk.Device, &pipelineInfo, null, &pipelineLayout), "vkCreatePipelineLayout");

            VulkanNative.VkDescriptorPoolSize poolSize = new()
            {
                type = VulkanNative.DescriptorUniformBufferDynamic,
                descriptorCount = 1
            };
            VulkanNative.VkDescriptorPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureDescriptorPoolCreateInfo,
                maxSets = 1,
                poolSizeCount = 1,
                pPoolSizes = &poolSize
            };
            VulkanNative.Check(_vk.CreateDescriptorPool(_vk.Device, &poolInfo, null, &descriptorPool), "vkCreateDescriptorPool");
            return (setLayout, sampledLayout, uavLayout, pipelineLayout, descriptorPool);
        }
        catch
        {
            if (descriptorPool != 0)
            {
                _vk.DestroyDescriptorPool(_vk.Device, descriptorPool, null);
            }

            if (pipelineLayout != 0)
            {
                _vk.DestroyPipelineLayout(_vk.Device, pipelineLayout, null);
            }

            if (uavLayout != 0)
            {
                _vk.DestroyDescriptorSetLayout(_vk.Device, uavLayout, null);
            }

            if (sampledLayout != 0)
            {
                _vk.DestroyDescriptorSetLayout(_vk.Device, sampledLayout, null);
            }

            _vk.DestroyDescriptorSetLayout(_vk.Device, setLayout, null);
            throw;
        }
    }

    private ulong CreateShaderModule(ReadOnlySpan<byte> code)
    {
        if (code.Length < sizeof(uint) || (code.Length & 3) != 0 || MemoryMarshal.Read<uint>(code) != 0x07230203)
        {
            throw new ArgumentException("Shader bytecode must be a SPIR-V module with a valid magic word.", nameof(code));
        }

        fixed (byte* bytes = code)
        {
            VulkanNative.VkShaderModuleCreateInfo createInfo = new()
            {
                sType = VulkanNative.StructureShaderModuleCreateInfo,
                codeSize = (nuint)code.Length,
                pCode = (uint*)bytes
            };
            ulong module = 0;
            VulkanNative.Check(_vk.CreateShaderModule(_vk.Device, &createInfo, null, &module), "vkCreateShaderModule");
            return module;
        }
    }

    private ulong CreateNativeGraphicsPipeline(RhiGraphicsPipelineDesc desc, ulong vertexModule, ulong fragmentModule)
    {
        byte* vertexEntry = Utf8(desc.VertexEntryPoint);
        byte* pixelEntry = Utf8(desc.PixelEntryPoint);
        VulkanNative.VkPipelineShaderStageCreateInfo* stages = stackalloc VulkanNative.VkPipelineShaderStageCreateInfo[2];
        stages[0] = new VulkanNative.VkPipelineShaderStageCreateInfo
        {
            sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
            stage = 1,
            module = vertexModule,
            pName = vertexEntry
        };
        stages[1] = new VulkanNative.VkPipelineShaderStageCreateInfo
        {
            sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
            stage = 0x10,
            module = fragmentModule,
            pName = pixelEntry
        };

        VulkanNative.VkVertexInputAttributeDescription* attributes = stackalloc VulkanNative.VkVertexInputAttributeDescription[Math.Max(1, desc.VertexLayout.Length)];
        for (int index = 0; index < desc.VertexLayout.Length; index++)
        {
            RhiVertexElement element = desc.VertexLayout[index];
            attributes[index] = new VulkanNative.VkVertexInputAttributeDescription
            {
                location = element.Location >= 0 ? (uint)element.Location : (uint)index,
                binding = 0,
                format = ToVkVertexFormat(element.Format),
                offset = element.OffsetBytes
            };
        }

        VulkanNative.VkVertexInputBindingDescription binding = new()
        {
            binding = 0,
            stride = desc.VertexStrideBytes,
            inputRate = 0
        };
        VulkanNative.VkPipelineVertexInputStateCreateInfo vertexInput = new()
        {
            sType = VulkanNative.StructurePipelineVertexInputStateCreateInfo,
            vertexBindingDescriptionCount = desc.VertexStrideBytes == 0 ? 0u : 1u,
            pVertexBindingDescriptions = &binding,
            vertexAttributeDescriptionCount = (uint)desc.VertexLayout.Length,
            pVertexAttributeDescriptions = attributes
        };
        VulkanNative.VkPipelineInputAssemblyStateCreateInfo assembly = new()
        {
            sType = VulkanNative.StructurePipelineInputAssemblyStateCreateInfo,
            topology = desc.Topology == RhiPrimitiveTopology.LineList ? 1u : VulkanNative.PrimitiveTopologyTriangleList
        };
        VulkanNative.VkPipelineViewportStateCreateInfo viewport = new()
        {
            sType = VulkanNative.StructurePipelineViewportStateCreateInfo,
            viewportCount = 1,
            scissorCount = 1
        };
        VulkanNative.VkPipelineRasterizationStateCreateInfo rasterization = new()
        {
            sType = VulkanNative.StructurePipelineRasterizationStateCreateInfo,
            polygonMode = VulkanNative.PolygonModeFill,
            cullMode = desc.CullMode switch { RhiCullMode.Front => 1u, RhiCullMode.Back => 2u, _ => 0u },
            frontFace = VulkanNative.FrontFaceCounterClockwise,
            lineWidth = 1
        };
        VulkanNative.VkPipelineMultisampleStateCreateInfo multisample = new()
        {
            sType = VulkanNative.StructurePipelineMultisampleStateCreateInfo,
            rasterizationSamples = VulkanNative.SampleCount1
        };
        VulkanNative.VkPipelineColorBlendAttachmentState colorAttachment = new()
        {
            colorWriteMask = desc.ColorWriteEnabled ? VulkanNative.ColorComponentAll : 0
        };
        VulkanNative.VkPipelineColorBlendStateCreateInfo colorBlend = new()
        {
            sType = VulkanNative.StructurePipelineColorBlendStateCreateInfo,
            attachmentCount = 1,
            pAttachments = &colorAttachment
        };
        uint* dynamicStates = stackalloc uint[2] { VulkanNative.DynamicViewport, VulkanNative.DynamicScissor };
        VulkanNative.VkPipelineDynamicStateCreateInfo dynamicState = new()
        {
            sType = VulkanNative.StructurePipelineDynamicStateCreateInfo,
            dynamicStateCount = 2,
            pDynamicStates = dynamicStates
        };
        uint colorFormat = ToVkFormat(desc.ColorTargetFormats[0]);
        VulkanNative.VkPipelineRenderingCreateInfo rendering = new()
        {
            sType = 1000044002,
            colorAttachmentCount = 1,
            pColorAttachmentFormats = &colorFormat
        };
        VulkanNative.VkGraphicsPipelineCreateInfo pipelineInfo = new()
        {
            sType = VulkanNative.StructureGraphicsPipelineCreateInfo,
            pNext = &rendering,
            stageCount = 2,
            pStages = stages,
            pVertexInputState = &vertexInput,
            pInputAssemblyState = &assembly,
            pViewportState = &viewport,
            pRasterizationState = &rasterization,
            pMultisampleState = &multisample,
            pColorBlendState = &colorBlend,
            pDynamicState = &dynamicState,
            layout = _rootPipelineLayout,
            renderPass = 0,
            basePipelineIndex = -1
        };
        ulong pipeline = 0;
        VulkanNative.Check(_vk.CreateGraphicsPipelines(_vk.Device, 0, 1, &pipelineInfo, null, &pipeline), "vkCreateGraphicsPipelines");
        return pipeline;
    }

    private bool HasInstanceLayer(string layerName)
    {
        uint count = 0;
        VulkanNative.Check(_vk.EnumerateInstanceLayerProperties(&count, null), "vkEnumerateInstanceLayerProperties(count)");
        VulkanNative.VkLayerProperties* properties = stackalloc VulkanNative.VkLayerProperties[(int)Math.Max(1, count)];
        VulkanNative.Check(_vk.EnumerateInstanceLayerProperties(&count, properties), "vkEnumerateInstanceLayerProperties");
        for (uint index = 0; index < count; index++)
        {
            byte* name = properties[index].layerName;
            if (string.Equals(Marshal.PtrToStringUTF8((nint)name), layerName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasInstanceExtension(string extensionName)
    {
        uint count = 0;
        VulkanNative.Check(_vk.EnumerateInstanceExtensionProperties(null, &count, null), "vkEnumerateInstanceExtensionProperties(count)");
        VulkanNative.VkExtensionProperties* properties = stackalloc VulkanNative.VkExtensionProperties[(int)Math.Max(1, count)];
        VulkanNative.Check(_vk.EnumerateInstanceExtensionProperties(null, &count, properties), "vkEnumerateInstanceExtensionProperties");
        for (uint index = 0; index < count; index++)
        {
            byte* name = properties[index].extensionName;
            if (string.Equals(Marshal.PtrToStringUTF8((nint)name), extensionName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static VulkanNative.VkCommandBufferBeginInfo CommandBufferBeginInfo => new()
    {
        sType = VulkanNative.StructureCommandBufferBeginInfo,
        flags = VulkanNative.CommandBufferOneTimeSubmit
    };

    private static uint ToVkFormat(RhiFormat format) => format switch
    {
        RhiFormat.R8G8B8A8_UNorm => VkFormatR8G8B8A8Unorm,
        RhiFormat.R8G8B8A8_UNorm_Srgb => VkFormatR8G8B8A8Srgb,
        RhiFormat.B8G8R8A8_UNorm => VkFormatB8G8R8A8Unorm,
        RhiFormat.D32_Float => VkFormatD32Sfloat,
        RhiFormat.D24_UNorm_S8_UInt => VkFormatD24UnormS8Uint,
        RhiFormat.D16_UNorm => VkFormatD16Unorm,
        _ => throw new NotSupportedException($"Vulkan Wave 1 does not support RHI format {format} for textures.")
    };

    private static uint ToVkVertexFormat(RhiVertexFormat format) => format switch
    {
        RhiVertexFormat.Float2 => 103,
        RhiVertexFormat.Float3 => 106,
        RhiVertexFormat.Float4 => 109,
        RhiVertexFormat.UInt4 => 107,
        RhiVertexFormat.UNorm8x4 => VkFormatR8G8B8A8Unorm,
        RhiVertexFormat.UNorm16x2 => 77,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static ulong AlignUp(ulong value, ulong alignment)
    {
        ulong remainder = value % alignment;
        return remainder == 0 ? value : checked(value + alignment - remainder);
    }

    private static byte* Utf8(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value + '\0');
        byte* result = (byte*)NativeMemory.Alloc((nuint)bytes.Length);
        bytes.AsSpan().CopyTo(new Span<byte>(result, bytes.Length));
        return result;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    internal sealed class BufferResource(ulong buffer, ulong memory, void* mapped, ulong size, RhiBufferUsage usage)
    {
        internal ulong Buffer { get; } = buffer;
        internal ulong Memory { get; } = memory;
        internal void* Mapped { get; } = mapped;
        internal ulong Size { get; } = size;
        internal RhiBufferUsage Usage { get; } = usage;
    }

    internal sealed class TextureResource(ulong image, ulong memory, ulong view, uint width, uint height, RhiFormat format, uint usage)
    {
        internal ulong Image { get; } = image;
        internal ulong Memory { get; } = memory;
        internal ulong View { get; } = view;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal RhiFormat Format { get; } = format;
        internal uint Usage { get; } = usage;
        internal uint Layout { get; set; }
    }

    internal sealed class PipelineResource(ulong pipeline)
    {
        internal ulong Pipeline { get; } = pipeline;
    }

    internal sealed class FrameSlot(ulong commandPool, nint commandBuffer, ulong fence)
    {
        internal ulong CommandPool { get; } = commandPool;
        internal nint CommandBuffer { get; } = commandBuffer;
        internal ulong Fence { get; } = fence;
        internal ulong RootCursor { get; set; }
        internal ulong RootEnd { get; set; }
    }
}
