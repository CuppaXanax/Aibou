using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Aibou.Core.Math;
using Aibou.Core.Memory;

namespace Aibou.RHI.Vulkan;

/// <summary>Vulkan 1.3 implementation of the Aibou rendering hardware interface.</summary>
public sealed unsafe partial class VulkanRHIDevice : IRHIDevice
{
    private readonly VulkanNative.MeshDispatchLimits _meshLimits;
    private readonly VulkanNative.MeshDispatchLimits _taskLimits;
    internal const int ColorAttachmentLimit = 4;
    private const int FrameSlotCount = 3;
    private const int CrossQueueWaitSemaphoreCount = 2;
    private const uint QueueCountWithAsyncCompute = 2;
    private const int MaxCommandListsPerFrameSlot = 1024;
    private const int MaxFrameCommandBuffers = MaxCommandListsPerFrameSlot + 3;
    private const int MaxDescriptorSetsPerFrameSlot = 16384;
    private const uint PerFrameDescriptorPoolEntryCount = 7;
    private const int MaxGpuPassScopes = 128;
    private const ulong StagingRingBytesPerFrame = 16 * 1024 * 1024;
    private const uint VkFormatR8G8B8A8Unorm = 37;
    private const uint VkFormatR8G8B8A8Srgb = 43;
    private const uint VkFormatB8G8R8A8Unorm = 44;
    private const uint VkFormatA2B10G10R10Unorm = 64;
    private const uint VkFormatR16G16B16A16Sfloat = 97;
    private const uint VkFormatD32Sfloat = 126;
    private const uint VkFormatD24UnormS8Uint = 129;
    private const uint VkFormatD16Unorm = 124;
    private const ulong InfiniteTimeout = ulong.MaxValue;

    private readonly VulkanRHIOptions _options;
    private readonly VulkanSubmissionTrace? _trace;
    private readonly VulkanNative _vk;
    private readonly bool _wsiEnabled;
    private readonly VulkanNative.VkPhysicalDeviceMemoryProperties _memoryProperties;
    private readonly VulkanDeviceMemory _deviceMemory;
    private readonly ConcurrentQueue<string> _validationMessages = new();
    private readonly object _frameAllocationSync = new();
    private readonly object _bindlessSync = new();
    private readonly object _queueSubmitSync = new();
    private readonly Dictionary<uint, BufferResource> _buffers = [];
    private readonly Dictionary<uint, TextureResource> _textures = [];
    private readonly Dictionary<uint, TextureViewResource> _textureViews = [];
    private readonly Dictionary<uint, PipelineResource> _pipelines = [];
    private readonly FrameSlot[] _frameSlots = new FrameSlot[FrameSlotCount];
    private readonly Queue<uint> _freeBindlessIndices = new();
    private readonly List<PendingUpload> _uploadsBeforeFrame = [];
    private readonly GpuPassTiming[] _lastGpuPassTimings = new GpuPassTiming[MaxGpuPassScopes];
    private readonly ulong[] _staticSamplers = new ulong[VulkanBindingAbi.SamplerCount];
    private readonly GCHandle _selfHandle;
    private readonly nint _queue;
    private readonly nint _computeQueue;
    private readonly uint _queueFamilyIndex;
    private readonly ulong _rootSetLayout;
    private readonly ulong _bindlessSampledSetLayout;
    private readonly ulong _bindlessUavSetLayout;
    private readonly ulong _rootPipelineLayout;
    private readonly ulong _descriptorPool;
    private readonly ulong _bindlessSampledDescriptorSet;
    private readonly ulong _bindlessUavDescriptorSet;
    private readonly BufferResource _rootConstantsResource;
    private readonly ulong _rootConstantsRingBytesPerFrame;
    private readonly ulong _minimumUniformBufferOffsetAlignment;
    private readonly ulong _minimumStorageBufferOffsetAlignment;
    private readonly ulong _maximumUniformBufferRange;
    private readonly ulong _maximumStorageBufferRange;
    private readonly uint _maximumPushConstantsSize;
    private readonly bool _rayQueryEnabled;
    private readonly List<RHITextureHandle> _swapchainTextures = [];
    private readonly List<ulong> _renderFinishedSemaphores = [];
    private ulong _debugMessenger;
    private ulong _surface;
    private ulong _swapchain;
    private RHITextureHandle _acquiredBackBuffer;
    private uint _acquiredImageIndex;
    private uint _swapchainWidth;
    private uint _swapchainHeight;
    private uint _swapchainPreTransform;
    private bool _swapchainNeedsRecreate;
    private bool _swapchainNeedsBlit;
    private bool _swapchainSuspended;
    private bool _swapchainVsync = true;
    private bool _swapchainColorspaceEnabled;
    private RHIDisplayOutputMode _requestedDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
    private RHIDisplayOutputMode _actualDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
    private RHIDisplayOutputCapabilities _displayOutputCapabilities = new(
        supportsSdrSrgb: true, supportsHdr10Pq: false, supportsScRgb: false);
    private RHIFormat _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
    private bool _debugUtilsEnabled;
    private uint _bindlessDescriptorCapacity;
    private RHITextureHandle _offscreenTexture;
    private RHIBufferHandle _rgba16ReadbackStagingBuffer;
    private readonly VulkanReadbackLifetime _readback = new();
    private uint _nextBufferId = 1;
    private uint _nextTextureId = 1;
    private uint _nextTextureViewId = 1;
    private uint _nextPipelineId = 1;
    private ulong _frameIndex;
    private ulong _lastFrameUploadBytes;
    private double _timestampPeriodNanoseconds;
    private uint _timestampValidBits;
    private uint _nextBindlessIndex;
    private int _currentFrameSlot = -1;
    private int _lastSubmittedFrameSlot = -1;
    private int _pendingDeferredReleaseCount;
    private int _lastGpuPassCount;
    private bool _frameActive;
    private bool _disposed;
    private int _validationErrorCount;

    /// <inheritdoc />
    public string BackendName => "Vulkan";
    /// <inheritdoc />
    bool IRHIDevice.SupportsParallelCommandRecording => true;
    /// <inheritdoc />
    bool IRHIDevice.SupportsAsyncCompute => _computeQueue != 0;

    /// <inheritdoc />
    public RHIDeviceCapabilities Capabilities { get; }

    /// <inheritdoc />
    public ulong CurrentFrameIndex => _frameIndex;

    /// <inheritdoc />
    public int FrameLatency => FrameSlotCount;

    /// <inheritdoc />
    public bool HasSwapChain => _swapchain != 0;

    /// <inheritdoc />
    public RHIFormat BackBufferFormat => _backBufferFormat;
    /// <inheritdoc />
    public RHIDisplayOutputMode ActualDisplayOutputMode => _actualDisplayOutputMode;
    /// <inheritdoc />
    public RHIDisplayOutputCapabilities DisplayOutputCapabilities => _displayOutputCapabilities;

    /// <inheritdoc />
    public double LastGpuFrameTimeMs { get; private set; }

    /// <inheritdoc />
    public double LastFrameFenceWaitMs { get; private set; }

    /// <inheritdoc />
    public ulong LastFrameUploadBytes => _lastFrameUploadBytes;
    /// <summary>Gets the compute command lists submitted in the most recently begun frame.</summary>
    public int AsyncComputeSubmissionsLastFrame { get; private set; }

    /// <inheritdoc />
    public int PendingDeferredReleases => Volatile.Read(ref _pendingDeferredReleaseCount);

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
    /// <param name="budgets">Optional host memory budget tracker.</param>
    public VulkanRHIDevice(VulkanRHIOptions options, MemoryBudgetTracker? budgets = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfZero(options.MemoryBlockBytes);
        ArgumentOutOfRangeException.ThrowIfZero(options.MaxMemoryBlocks);
        if (options.InitialWidth == 0 || options.InitialHeight == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The initial offscreen target dimensions must be non-zero.");
        }

        if (options.RootConstantRingBytes < VulkanBindingAbi.RootConstantsSizeBytes * FrameSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The root constant ring must contain at least one 160-byte payload per frame slot.");
        }

        _options = options;
        if (options.AdditionalInstanceExtensions is null)
        {
            throw new ArgumentException("Additional instance extensions cannot be null.", nameof(options));
        }

        if (options.AdditionalInstanceExtensions.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Additional instance extension names must be non-empty.", nameof(options));
        }

        _wsiEnabled = OperatingSystem.IsWindows()
            || options.SurfaceFactory is not null
            || options.AdditionalInstanceExtensions.Contains("VK_KHR_surface", StringComparer.Ordinal);
        _vk = new VulkanNative();
        _selfHandle = GCHandle.Alloc(this);

        try
        {
            if (Environment.GetEnvironmentVariable(VulkanSubmissionTrace.DirectoryVariable) is { Length: > 0 } directory)
            {
                _trace = new VulkanSubmissionTrace(directory);
            }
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
            _trace?.Write(0, 0, _debugMessenger != 0 ? "validation-active" : "validation-unobserved");

            (nint physicalDevice, string adapterName, uint deviceType, uint queueFamilyIndex, uint timestampBits, bool hasAsyncComputeQueue) =
                SelectPhysicalDevice(options.AdapterPreference);
            _vk.PhysicalDevice = physicalDevice;
            _trace?.Write(0, 0, "adapter", detail: adapterName);
            _queueFamilyIndex = queueFamilyIndex;
            VulkanNative.VkPhysicalDeviceMemoryProperties memoryProperties = default;
            _vk.GetPhysicalDeviceMemoryProperties(physicalDevice, &memoryProperties);
            _memoryProperties = memoryProperties;

            VulkanNative.PhysicalDeviceProperties properties = default;
            _vk.GetPhysicalDeviceProperties(physicalDevice, &properties);
            _minimumUniformBufferOffsetAlignment = System.Math.Max(1, properties.MinUniformBufferOffsetAlignment);
            _minimumStorageBufferOffsetAlignment = System.Math.Max(1, properties.MinStorageBufferOffsetAlignment);
            _maximumUniformBufferRange = Math.Max(1, properties.MaxUniformBufferRange);
            _maximumStorageBufferRange = Math.Max(1, properties.MaxStorageBufferRange);
            _maximumPushConstantsSize = properties.MaxPushConstantsSize;
            _timestampPeriodNanoseconds = properties.TimestampPeriod;

            _bindlessDescriptorCapacity = GetBindlessDescriptorCapacity(physicalDevice);
            uint bindlessDescriptorCapacityWithRayDescriptors =
                GetBindlessDescriptorCapacity(physicalDevice, additionalUpdateAfterBindDescriptors: 16);
            bool hasBindlessCapacityForRayDescriptors = bindlessDescriptorCapacityWithRayDescriptors != 0;
            _timestampValidBits = timestampBits;
            bool hasAccelerationStructureExtension = HasDeviceExtension(physicalDevice, "VK_KHR_acceleration_structure");
            bool hasRayQueryExtension = HasDeviceExtension(physicalDevice, "VK_KHR_ray_query");
            bool hasDeferredHostOperationsExtension = HasDeviceExtension(physicalDevice, "VK_KHR_deferred_host_operations");
            VulkanNative.VkPhysicalDeviceVulkan11Features physicalFeatures11 = default;
            VulkanNative.VkPhysicalDeviceVulkan12Features physicalFeatures12 = default;
            VulkanNative.VkPhysicalDeviceVulkan13Features physicalFeatures13 = default;
            VulkanNative.VkPhysicalDeviceAccelerationStructureFeaturesKHR physicalAccelerationStructureFeatures = default;
            VulkanNative.VkPhysicalDeviceRayQueryFeaturesKHR physicalRayQueryFeatures = default;
            VulkanNative.VkPhysicalDeviceFeatures2 physicalFeatures = default;
            physicalFeatures11.sType = VulkanNative.StructurePhysicalDeviceVulkan11Features;
            physicalFeatures11.pNext = &physicalFeatures12;
            physicalFeatures12.sType = VulkanNative.StructurePhysicalDeviceVulkan12Features;
            physicalFeatures12.pNext = &physicalFeatures13;
            physicalFeatures13.sType = VulkanNative.StructurePhysicalDeviceVulkan13Features;
            physicalAccelerationStructureFeatures.sType = VulkanNative.StructurePhysicalDeviceAccelerationStructureFeaturesKHR;
            physicalRayQueryFeatures.sType = VulkanNative.StructurePhysicalDeviceRayQueryFeaturesKHR;
            if (hasAccelerationStructureExtension)
            {
                physicalFeatures13.pNext = &physicalAccelerationStructureFeatures;
                if (hasRayQueryExtension)
                {
                    physicalAccelerationStructureFeatures.pNext = &physicalRayQueryFeatures;
                }
            }
            bool meshExtension = HasDeviceExtension(physicalDevice, "VK_EXT_mesh_shader");
            VulkanNative.VkPhysicalDeviceMeshShaderFeaturesEXT meshFeatures = new()
            {
                sType = VulkanNative.MeshFeatures,
                pNext = physicalFeatures13.pNext
            };
            if (meshExtension)
            {
                physicalFeatures13.pNext = &meshFeatures;
            }
            physicalFeatures.sType = VulkanNative.StructurePhysicalDeviceFeatures2;
            physicalFeatures.pNext = &physicalFeatures11;
            _vk.GetPhysicalDeviceFeatures2(physicalDevice, &physicalFeatures);
            VulkanNative.VkPhysicalDeviceAccelerationStructurePropertiesKHR accelerationStructureProperties = default;
            VulkanNative.VkPhysicalDeviceProperties2 rayProperties = new()
            {
                sType = VulkanNative.StructurePhysicalDeviceProperties2
            };
            if (hasAccelerationStructureExtension)
            {
                accelerationStructureProperties.sType = VulkanNative.StructurePhysicalDeviceAccelerationStructurePropertiesKHR;
                rayProperties.pNext = &accelerationStructureProperties;
            }
            bool enableMesh = meshExtension && meshFeatures.meshShader != 0 && meshFeatures.taskShader != 0;
            VulkanNative.VkPhysicalDeviceMeshShaderPropertiesEXT meshProperties = new()
            {
                sType = VulkanNative.MeshProperties,
                pNext = rayProperties.pNext
            };
            if (enableMesh)
            {
                rayProperties.pNext = &meshProperties;
            }
            _vk.GetPhysicalDeviceProperties2(physicalDevice, &rayProperties);
            _meshLimits = meshProperties.mesh;
            _taskLimits = meshProperties.task;
            SupportsDynamicRendering = physicalFeatures13.dynamicRendering != 0;
            SupportsSynchronization2 = physicalFeatures13.synchronization2 != 0;
            SupportsDescriptorIndexing = SupportsBindlessFeatures(physicalFeatures12) && _bindlessDescriptorCapacity != 0;
            bool supportsBcTextures = physicalFeatures.features[22] != 0;
            if (!SupportsDynamicRendering || !SupportsSynchronization2)
            {
                throw new NotSupportedException("The selected Vulkan 1.3 device must support dynamicRendering and synchronization2.");
            }

            _rayQueryEnabled = CanEnableRayQuery(
                physicalFeatures12, physicalAccelerationStructureFeatures, physicalRayQueryFeatures,
                accelerationStructureProperties,
                hasAccelerationStructureExtension, hasRayQueryExtension, hasDeferredHostOperationsExtension,
                hasBindlessCapacityForRayDescriptors);
            if (_rayQueryEnabled)
            {
                _bindlessDescriptorCapacity = bindlessDescriptorCapacityWithRayDescriptors;
            }

            _deviceMemory = new VulkanDeviceMemory(_vk, _memoryProperties, options.MemoryBlockBytes,
                properties.NonCoherentAtomSize, Math.Min(options.MaxMemoryBlocks, properties.MaxMemoryAllocationCount),
                budgets, _rayQueryEnabled);
            CreateLogicalDevice(queueFamilyIndex, hasAsyncComputeQueue, physicalFeatures, physicalFeatures11, physicalFeatures12,
                physicalAccelerationStructureFeatures, physicalRayQueryFeatures, _rayQueryEnabled, enableMesh);
            _vk.LoadDeviceFunctions();
            nint deviceQueue = 0;
            _vk.GetDeviceQueue(_vk.Device, queueFamilyIndex, 0, &deviceQueue);
            _queue = deviceQueue;
            if (hasAsyncComputeQueue)
            {
                nint computeQueue = 0;
                _vk.GetDeviceQueue(_vk.Device, queueFamilyIndex, 1, &computeQueue);
                _computeQueue = computeQueue;
            }
            InitializeRayTracing();
            InitializeFrameSlots();
            CreateStaticSamplers();
            (_rootSetLayout, _bindlessSampledSetLayout, _bindlessUavSetLayout, _rootPipelineLayout, _descriptorPool,
                _bindlessSampledDescriptorSet, _bindlessUavDescriptorSet) =
                CreateRootDescriptorState();
            InitializeFrameDescriptorPools();

            ulong totalRingBytes = AlignUp((ulong)options.RootConstantRingBytes, _minimumUniformBufferOffsetAlignment) * FrameSlotCount;
            if (totalRingBytes > uint.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "The Vulkan dynamic uniform ring must fit 32-bit dynamic descriptor offsets.");
            }

            _rootConstantsRingBytesPerFrame = totalRingBytes / FrameSlotCount;
            RHIBufferHandle rootConstantsBuffer = CreateBuffer(new RHIBufferDesc(
                totalRingBytes,
                RHIBufferUsage.Constant | RHIBufferUsage.CopyDst,
                RHIHeapType.Upload,
                DebugName: "VulkanRootConstantsRing"));
            _rootConstantsResource = _buffers[rootConstantsBuffer.Value];
            InitializeStagingRings();
            Capabilities = new RHIDeviceCapabilities(
                adapterName,
                DedicatedVideoMemoryBytes: _memoryProperties.GetDeviceLocalHeapBytes(),
                IsSoftwareAdapter: deviceType == 4,
                ShaderModelMajor: 6,
                ShaderModelMinor: 6,
                BindlessTier: SupportsDescriptorIndexing && _bindlessDescriptorCapacity > 0 ? 2 : 0,
                MeshShaderTier: enableMesh && _vk.CmdDrawMeshTasks != null ? 1 : 0,
                RayTracingTier: _rayQueryEnabled ? 1 : 0,
                SupportsIndirectDraw: true,
                SupportsWaveOps: false)
            {
                ShaderTarget = RHIShaderTarget.Hlsl6_6,
                MaxColorAttachments = ColorAttachmentLimit,
                SupportsTextureCompressionBc = supportsBcTextures,
                MaxTextureSampleCount = GetMaxSceneSampleCount(),
                MemoryTopology = _memoryProperties.GetMemoryTopology()
            };
            _offscreenTexture = CreateTexture(new RHITextureDesc(
                options.InitialWidth,
                options.InitialHeight,
                BackBufferFormat,
                RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst,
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
    public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc)
    {
        ThrowIfDisposed();
        if (desc.SizeBytes == 0 || desc.SizeBytes > (ulong)nuint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "Vulkan buffers require a non-zero representable size.");
        }

        uint usage = VulkanNative.BufferTransferSrc | VulkanNative.BufferTransferDst;
        if ((desc.Usage & RHIBufferUsage.Vertex) != 0)
        {
            usage |= VulkanNative.BufferVertex;
        }

        if ((desc.Usage & RHIBufferUsage.Index) != 0)
        {
            usage |= VulkanNative.BufferIndex;
        }

        if ((desc.Usage & RHIBufferUsage.Constant) != 0)
        {
            usage |= VulkanNative.BufferUniform;
        }

        if ((desc.Usage & (RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess)) != 0)
        {
            usage |= VulkanNative.BufferStorage;
        }

        if ((desc.Usage & RHIBufferUsage.IndirectArgument) != 0)
        {
            usage |= VulkanNative.BufferIndirect;
        }

        if (_rayQueryEnabled &&
            (desc.Usage & (RHIBufferUsage.Vertex | RHIBufferUsage.Index | RHIBufferUsage.ShaderResource)) != 0)
        {
            usage |= VulkanNative.BufferShaderDeviceAddress |
                VulkanNative.BufferAccelerationStructureBuildInputReadOnly;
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
        VulkanMemoryAllocator.Allocation? allocation = null;
        try
        {
            VulkanMemoryKind kind = desc.HeapType == RHIHeapType.Default ? VulkanMemoryKind.Buffer : VulkanMemoryKind.MappedBuffer;
            allocation = _deviceMemory.AllocateResource(buffer, kind, out uint memoryFlags);
            VulkanNative.Check(_vk.BindBufferMemory(_vk.Device, buffer, allocation.Memory, allocation.Offset), "vkBindBufferMemory");

            uint id = _nextBufferId++;
            BufferResource resource = new(buffer, allocation, desc.SizeBytes, desc.Usage, desc.HeapType, memoryFlags);
            if (_rayQueryEnabled &&
                (desc.Usage & (RHIBufferUsage.Vertex | RHIBufferUsage.Index | RHIBufferUsage.ShaderResource)) != 0)
            {
                VulkanNative.VkBufferDeviceAddressInfo addressInfo = new()
                {
                    sType = VulkanNative.StructureBufferDeviceAddressInfo,
                    buffer = buffer
                };
                resource.DeviceAddress = _vk.GetBufferDeviceAddress(_vk.Device, &addressInfo);
            }

            _buffers.Add(id, resource);
            allocation = null;
            return new RHIBufferHandle(id);
        }
        catch
        {
            _vk.DestroyBuffer(_vk.Device, buffer, null);
            throw;
        }
        finally
        {
            allocation?.Dispose();
        }
    }

    /// <inheritdoc />
    public void DestroyBuffer(RHIBufferHandle handle)
    {
        if (_buffers.Remove(handle.Value, out BufferResource? resource))
        {
            _uploadsBeforeFrame.RemoveAll(upload => ReferenceEquals(upload.Buffer, resource));
            DeferRelease(() => ReleaseBuffer(resource));
        }
    }

    /// <inheritdoc />
    public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
    {
        BufferResource resource = GetBuffer(handle);
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(data);
        if (dstOffsetBytes > resource.Size || (ulong)bytes.Length > resource.Size - dstOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(dstOffsetBytes), "The upload range exceeds the buffer size.");
        }

        if (bytes.IsEmpty)
        {
            return;
        }

        if (resource.HeapType == RHIHeapType.Upload)
        {
            bytes.CopyTo(new Span<byte>((byte*)resource.Mapped + dstOffsetBytes, bytes.Length));
            FlushMappedMemory(resource);
        }
        else if (resource.HeapType == RHIHeapType.Default)
        {
            QueueBufferUpload(resource, dstOffsetBytes, bytes);
        }
        else
        {
            throw new InvalidOperationException("Readback buffers cannot be uploaded to.");
        }

        _lastFrameUploadBytes += (ulong)bytes.Length;
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API initializes native handles through output pointers.")]
    public RHITextureHandle CreateTexture(in RHITextureDesc desc)
    {
        if (desc.SampleCount is not (1 or 2 or 4 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "Texture sample count must be 1, 2, 4, or 8.");
        }
        if (desc.SampleCount > 1 &&
            (desc.MipLevels != 1 || desc.ArraySize != 1 || (desc.Usage & RHITextureUsage.UnorderedAccess) != 0 ||
             (desc.Usage & (RHITextureUsage.RenderTarget | RHITextureUsage.DepthStencil)) == 0))
        {
            throw new ArgumentException("Multisampled textures require one mip, one slice, attachment usage, and cannot have unordered-access usage.", nameof(desc));
        }

        ThrowIfDisposed();
        if (desc.Width == 0 || desc.Height == 0 || desc.ArraySize == 0 || desc.MipLevels == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "Vulkan textures require valid dimensions, array size, and mip count.");
        }

        uint maxMipLevels = 1;
        uint largestDimension = Math.Max(desc.Width, desc.Height);
        while (largestDimension > 1)
        {
            largestDimension >>= 1;
            maxMipLevels++;
        }

        if (desc.MipLevels > maxMipLevels)
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "The texture mip count exceeds its dimensions.");
        }

        uint format = ToVkFormat(desc.Format);
        bool depthFormat = IsDepthFormat(desc.Format);
        uint usage = 0;
        if ((desc.Usage & RHITextureUsage.ShaderResource) != 0)
        {
            usage |= VulkanNative.ImageSampled;
        }

        if ((desc.Usage & RHITextureUsage.RenderTarget) != 0 && !depthFormat)
        {
            usage |= VulkanNative.ImageColorAttachment;
        }

        if ((desc.Usage & RHITextureUsage.DepthStencil) != 0 || ((desc.Usage & RHITextureUsage.RenderTarget) != 0 && depthFormat))
        {
            usage |= VulkanNative.ImageDepthStencilAttachment;
        }

        if ((desc.Usage & RHITextureUsage.UnorderedAccess) != 0)
        {
            usage |= VulkanNative.ImageStorage;
        }

        if ((desc.Usage & RHITextureUsage.CopySrc) != 0)
        {
            usage |= VulkanNative.ImageTransferSrc;
        }

        if ((desc.Usage & RHITextureUsage.CopyDst) != 0)
        {
            usage |= VulkanNative.ImageTransferDst;
        }
        if (usage == 0)
        {
            usage = VulkanNative.ImageSampled;
        }

        VulkanNative.VkImageFormatProperties formatProperties = default;
        int formatSupport = _vk.GetPhysicalDeviceImageFormatProperties(
            _vk.PhysicalDevice,
            format,
            VulkanNative.ImageType2D,
            VulkanNative.ImageTilingOptimal,
            usage,
            desc.ArraySize == 6 ? VulkanNative.ImageCreateCubeCompatible : 0,
            &formatProperties);
        if (formatSupport != VulkanNative.Success || (formatProperties.sampleCounts & desc.SampleCount) == 0)
        {
            throw new NotSupportedException($"The Vulkan device does not support {desc.SampleCount} samples for texture format {desc.Format} and usage {desc.Usage}.");
        }

        bool cube = desc.ArraySize == 6;
        VulkanNative.VkImageCreateInfo imageInfo = new()
        {
            sType = VulkanNative.StructureImageCreateInfo,
            flags = cube ? VulkanNative.ImageCreateCubeCompatible : 0,
            imageType = VulkanNative.ImageType2D,
            format = format,
            extentWidth = desc.Width,
            extentHeight = desc.Height,
            extentDepth = 1,
            mipLevels = desc.MipLevels,
            arrayLayers = desc.ArraySize,
            samples = desc.SampleCount,
            tiling = VulkanNative.ImageTilingOptimal,
            usage = usage,
            sharingMode = VulkanNative.SharingExclusive,
            initialLayout = VulkanNative.ImageLayoutUndefined
        };
        ulong image = 0;
        VulkanNative.Check(_vk.CreateImage(_vk.Device, &imageInfo, null, &image), "vkCreateImage");
        _trace?.Write(_frameIndex, _currentFrameSlot, "texture-create", signal: image, detail: desc.DebugName);
        VulkanMemoryAllocator.Allocation? allocation = null;
        ulong view = 0;
        ulong attachmentView = 0;
        try
        {
            allocation = _deviceMemory.AllocateResource(image, VulkanMemoryKind.Image, out _);
            VulkanNative.Check(_vk.BindImageMemory(_vk.Device, image, allocation.Memory, allocation.Offset), "vkBindImageMemory");
            VulkanNative.VkImageViewCreateInfo viewInfo = new()
            {
                sType = VulkanNative.StructureImageViewCreateInfo,
                image = image,
                viewType = cube
                    ? VulkanNative.ImageViewTypeCube
                    : desc.ArraySize > 1 ? VulkanNative.ImageViewType2DArray : VulkanNative.ImageViewType2D,
                format = format,
                componentR = VulkanNative.ComponentSwizzleIdentity,
                componentG = VulkanNative.ComponentSwizzleIdentity,
                componentB = VulkanNative.ComponentSwizzleIdentity,
                componentA = VulkanNative.ComponentSwizzleIdentity,
                subresourceRange = new VulkanNative.VkImageSubresourceRange
                {
                    aspectMask = GetSampledImageAspectMask(desc.Format),
                    levelCount = desc.MipLevels,
                    layerCount = desc.ArraySize
                }
            };
            VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &view), "vkCreateImageView");
            viewInfo.viewType = VulkanNative.ImageViewType2D;
            viewInfo.subresourceRange.aspectMask = GetImageAspectMask(desc.Format);
            viewInfo.subresourceRange.levelCount = 1;
            viewInfo.subresourceRange.layerCount = 1;
            VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &attachmentView), "vkCreateImageView(attachment)");
            uint id = _nextTextureId++;
            _textures.Add(id, new TextureResource(image, allocation, view, attachmentView, desc.Width, desc.Height, desc.Format, usage, desc.MipLevels, desc.ArraySize, desc.SampleCount));
            allocation = null;
            return new RHITextureHandle(id);
        }
        catch
        {
            if (view != 0)
            {
                _vk.DestroyImageView(_vk.Device, view, null);
            }

            if (attachmentView != 0)
            {
                _vk.DestroyImageView(_vk.Device, attachmentView, null);
            }

            _vk.DestroyImage(_vk.Device, image, null);
            throw;
        }
        finally
        {
            allocation?.Dispose();
        }
    }

    /// <summary>Creates a sampled view of one mip and a contiguous range of array slices.</summary>
    /// <param name="texture">The source texture.</param>
    /// <param name="mipLevel">The mip level exposed by the view.</param>
    /// <param name="firstArraySlice">The first array slice exposed by the view.</param>
    /// <param name="arraySize">The number of contiguous slices exposed by the view.</param>
    /// <returns>A Vulkan-specific view handle that can be resolved to a bindless descriptor index.</returns>
    public VulkanTextureViewHandle CreateTextureView(
        RHITextureHandle texture,
        uint mipLevel = 0,
        uint firstArraySlice = 0,
        uint arraySize = 1)
    {
        TextureResource source = GetTexture(texture);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, source.MipLevels);
        if (arraySize == 0 || firstArraySlice >= source.ArraySize || arraySize > source.ArraySize - firstArraySlice)
        {
            throw new ArgumentOutOfRangeException(nameof(arraySize), "The view's array-slice range must be non-empty and contained by the source texture.");
        }

        VulkanNative.VkImageViewCreateInfo viewInfo = new()
        {
            sType = VulkanNative.StructureImageViewCreateInfo,
            image = source.Image,
            viewType = arraySize == 1 ? VulkanNative.ImageViewType2D : VulkanNative.ImageViewType2DArray,
            format = ToVkFormat(source.Format),
            componentR = VulkanNative.ComponentSwizzleIdentity,
            componentG = VulkanNative.ComponentSwizzleIdentity,
            componentB = VulkanNative.ComponentSwizzleIdentity,
            componentA = VulkanNative.ComponentSwizzleIdentity,
            subresourceRange = new VulkanNative.VkImageSubresourceRange
            {
                aspectMask = GetSampledImageAspectMask(source.Format),
                baseMipLevel = mipLevel,
                levelCount = 1,
                baseArrayLayer = firstArraySlice,
                layerCount = arraySize
            }
        };
        ulong view = 0;
        VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &view), "vkCreateImageView(texture-view)");
        uint id = _nextTextureViewId++;
        TextureViewResource resource = new(
            id,
            source,
            view,
            Math.Max(1, source.Width >> (int)mipLevel),
            Math.Max(1, source.Height >> (int)mipLevel),
            source.Format);
        _textureViews.Add(id, resource);
        source.Views.Add(resource);
        return new VulkanTextureViewHandle(id);
    }

    /// <summary>Destroys a texture view after the frame slot using it has completed.</summary>
    /// <param name="handle">The view to destroy.</param>
    public void DestroyTextureView(VulkanTextureViewHandle handle)
    {
        if (_textureViews.Remove(handle.Value, out TextureViewResource? resource))
        {
            resource.Parent.Views.Remove(resource);
            DeferRelease(() => ReleaseTextureView(resource));
        }
    }

    /// <inheritdoc />
    public void DestroyTexture(RHITextureHandle handle)
    {
        if (_textures.Remove(handle.Value, out TextureResource? resource))
        {
            foreach (TextureViewResource view in resource.Views)
            {
                _textureViews.Remove(view.Id);
            }

            _uploadsBeforeFrame.RemoveAll(upload => ReferenceEquals(upload.Texture, resource));
            DeferRelease(() => ReleaseTexture(resource));
            if (_offscreenTexture == handle)
            {
                _offscreenTexture = RHITextureHandle.Invalid;
            }
        }
    }

    /// <inheritdoc />
    public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
    {
        TextureResource texture = GetTexture(handle);
        if (width != texture.Width || height != texture.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The upload dimensions must match mip level zero.");
        }

        UploadTextureMip(handle, rgbaPixels, width, height, 0);
    }

    /// <inheritdoc />
    public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0)
    {
        TextureResource texture = GetTexture(handle);
        ValidateTextureUploadFormat(texture.Format);
        if (width == 0 || height == 0 || x > texture.Width || y > texture.Height
            || width > texture.Width - x || height > texture.Height - y)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The texture upload region is outside the image.");
        }

        uint bytesPerPixel = GetBytesPerPixel(texture.Format);
        uint rowBytes = checked(width * bytesPerPixel);
        uint stride = sourceRowStrideBytes == 0 ? rowBytes : sourceRowStrideBytes;
        if (stride < rowBytes || (ulong)rgbaPixels.Length < (ulong)stride * (height - 1) + rowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRowStrideBytes), "The source data is smaller than the requested upload region.");
        }

        byte[] packed = new byte[checked((int)((ulong)rowBytes * height))];
        for (uint row = 0; row < height; row++)
        {
            rgbaPixels.Slice(checked((int)((ulong)row * stride)), checked((int)rowBytes))
                .CopyTo(packed.AsSpan(checked((int)((ulong)row * rowBytes)), checked((int)rowBytes)));
        }

        QueueTextureUpload(texture, packed, x, y, width, height, 0);
    }

    /// <inheritdoc />
    public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        TextureResource texture = GetTexture(handle);
        ValidateTextureUploadFormat(texture.Format);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, texture.MipLevels);

        uint mipWidth = Math.Max(1, texture.Width >> (int)mipLevel);
        uint mipHeight = Math.Max(1, texture.Height >> (int)mipLevel);
        uint bytesPerPixel = GetBytesPerPixel(texture.Format);
        ulong expectedBytes = checked((ulong)mipWidth * mipHeight * bytesPerPixel);
        if (width != mipWidth || height != mipHeight || (ulong)rgbaPixels.Length != expectedBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(rgbaPixels), "The mip upload data size and dimensions must match the selected level.");
        }

        QueueTextureUpload(texture, rgbaPixels.ToArray(), 0, 0, width, height, mipLevel);
    }

    /// <inheritdoc />
    public void FlushTextureUploads()
    {
        if (_frameActive)
        {
            SubmitPendingUploads(_frameSlots[_currentFrameSlot]);
        }
    }

    /// <inheritdoc />
    public void UploadCompressedTextureMip(
        RHITextureHandle handle,
        ReadOnlySpan<byte> blocks,
        uint width,
        uint height,
        uint mipLevel)
    {
        TextureResource texture = GetTexture(handle);
        if (!Capabilities.SupportsTextureCompressionBc)
        {
            throw new NotSupportedException("The selected Vulkan device does not support BC texture compression.");
        }

        if (texture.Format is not (RHIFormat.BC4_UNorm or RHIFormat.BC5_UNorm or RHIFormat.BC7_UNorm or RHIFormat.BC7_UNorm_Srgb))
        {
            throw new ArgumentException("Compressed upload requires a BC4, BC5, or BC7 texture.", nameof(handle));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, texture.MipLevels);
        uint mipWidth = Math.Max(1, texture.Width >> (int)mipLevel);
        uint mipHeight = Math.Max(1, texture.Height >> (int)mipLevel);
        uint blockBytes = texture.Format == RHIFormat.BC4_UNorm ? 8u : 16u;
        ulong expectedLength = (ulong)((width + 3) / 4) * ((height + 3) / 4) * blockBytes;
        if (width != mipWidth || height != mipHeight || (ulong)blocks.Length != expectedLength)
        {
            throw new ArgumentException("Compressed mip dimensions and block byte count must match the texture mip.", nameof(blocks));
        }

        QueueTextureUpload(texture, blocks.ToArray(), 0, 0, width, height, mipLevel);
    }

    /// <inheritdoc />
    public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => CreateRasterPipeline(desc, null);

    private RHIPipelineHandle CreateRasterPipeline(RHIGraphicsPipelineDesc desc, RHIMeshPipelineDesc? mesh)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.ColorTargetFormats.Length, ColorAttachmentLimit, nameof(desc));

        if (desc.TargetBlends is { } targetBlends && targetBlends.Length != desc.ColorTargetFormats.Length)
        {
            throw new ArgumentException("TargetBlends must contain one entry per color target.", nameof(desc));
        }
        ValidatePipelineSampleCount(desc);

        ShaderPipelineLayoutResource? shaderLayout = null;
        if (desc.ShaderLayout is not null)
        {
            List<VulkanSpirvReflection.SpirvModuleReflection> modules = [
                VulkanSpirvReflection.Inspect(desc.VertexShaderBytecode.Span, mesh is null ? 1u : VulkanNative.MeshStage)
            ];
            if (mesh is not null && !mesh.AmplificationShaderBytecode.IsEmpty)
            {
                modules.Add(VulkanSpirvReflection.Inspect(mesh.AmplificationShaderBytecode.Span, VulkanNative.TaskStage));
            }
            if (!desc.PixelShaderBytecode.IsEmpty)
            {
                modules.Add(VulkanSpirvReflection.Inspect(desc.PixelShaderBytecode.Span, 0x00000010));
            }
            shaderLayout = CreateShaderPipelineLayout(desc.ShaderLayout, modules.ToArray());
        }
        ulong vertexModule = 0;
        ulong taskModule = 0;
        ulong fragmentModule = 0;
        ulong pipeline = 0;
        try
        {
            vertexModule = CreateShaderModule(desc.VertexShaderBytecode.Span);
            if (mesh is not null && !mesh.AmplificationShaderBytecode.IsEmpty)
            {
                taskModule = CreateShaderModule(mesh.AmplificationShaderBytecode.Span);
            }
            if (!desc.PixelShaderBytecode.IsEmpty)
            {
                fragmentModule = CreateShaderModule(desc.PixelShaderBytecode.Span);
            }

            pipeline = CreateNativeGraphicsPipeline(desc, vertexModule, fragmentModule, shaderLayout?.PipelineLayout ?? _rootPipelineLayout,
                mesh, taskModule);
            uint id = _nextPipelineId++;
            _pipelines.Add(id, new PipelineResource(pipeline, RHIPipelineKind.Graphics, shaderLayout, desc.SampleCount,
                mesh is null ? null : taskModule == 0 ? _meshLimits : _taskLimits));
            shaderLayout = null;
            return new RHIPipelineHandle(id);
        }
        catch
        {
            if (pipeline != 0)
            {
                _vk.DestroyPipeline(_vk.Device, pipeline, null);
            }

            if (shaderLayout is not null)
            {
                DestroyShaderPipelineLayout(shaderLayout);
            }

            throw;
        }
        finally
        {
            if (taskModule != 0)
            {
                _vk.DestroyShaderModule(_vk.Device, taskModule, null);
            }
            if (fragmentModule != 0)
            {
                _vk.DestroyShaderModule(_vk.Device, fragmentModule, null);
            }

            if (vertexModule != 0)
            {
                _vk.DestroyShaderModule(_vk.Device, vertexModule, null);
            }
        }
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API initializes the pipeline handle through an output pointer.")]
    public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ThrowIfDisposed();
        ShaderPipelineLayoutResource? shaderLayout = desc.ShaderLayout is null
            ? null
            : CreateShaderPipelineLayout(
                desc.ShaderLayout,
                [VulkanSpirvReflection.Inspect(desc.ComputeShaderBytecode.Span, 0x00000020)]);
        ulong module = 0;
        byte* entryPoint = Utf8(desc.EntryPoint);
        ulong pipeline = 0;
        try
        {
            module = CreateShaderModule(desc.ComputeShaderBytecode.Span);
            VulkanNative.VkComputePipelineCreateInfo createInfo = new()
            {
                sType = VulkanNative.StructureComputePipelineCreateInfo,
                stage = new VulkanNative.VkPipelineShaderStageCreateInfo
                {
                    sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
                    stage = 0x20,
                    module = module,
                    pName = entryPoint
                },
                layout = shaderLayout?.PipelineLayout ?? _rootPipelineLayout,
                basePipelineIndex = -1
            };
            VulkanNative.Check(_vk.CreateComputePipelines(_vk.Device, 0, 1, &createInfo, null, &pipeline), "vkCreateComputePipelines");
            uint id = _nextPipelineId++;
            _pipelines.Add(id, new PipelineResource(pipeline, RHIPipelineKind.Compute, shaderLayout));
            shaderLayout = null;
            return new RHIPipelineHandle(id);
        }
        catch
        {
            if (pipeline != 0)
            {
                _vk.DestroyPipeline(_vk.Device, pipeline, null);
            }

            if (shaderLayout is not null)
            {
                DestroyShaderPipelineLayout(shaderLayout);
            }

            throw;
        }
        finally
        {
            NativeMemory.Free(entryPoint);
            if (module != 0)
            {
                _vk.DestroyShaderModule(_vk.Device, module, null);
            }
        }
    }

    /// <inheritdoc />
    public RHIPipelineHandle CreateMeshPipeline(RHIMeshPipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ThrowIfDisposed();
        if (Capabilities.MeshShaderTier < 1)
        {
            throw new NotSupportedException("Vulkan mesh pipelines require VK_EXT_mesh_shader with mesh and task shaders.");
        }
        return CreateRasterPipeline(new RHIGraphicsPipelineDesc
        {
            ShaderLayout = desc.ShaderLayout,
            VertexShaderBytecode = desc.MeshShaderBytecode,
            VertexEntryPoint = desc.MeshEntryPoint,
            VertexLayout = [],
            PixelShaderBytecode = desc.PixelShaderBytecode,
            PixelEntryPoint = desc.PixelEntryPoint,
            ColorTargetFormats = desc.ColorTargetFormats,
            DepthTargetFormat = desc.DepthTargetFormat,
            CullMode = desc.CullMode,
            BlendMode = desc.BlendMode,
            BlendState = desc.BlendState,
            TargetBlends = desc.TargetBlends,
            DepthMode = desc.DepthMode,
            Stencil = desc.Stencil,
            ColorWriteEnabled = desc.ColorWriteEnabled,
            DebugName = desc.DebugName
        }, desc);
    }

    /// <inheritdoc />
    public void DestroyPipeline(RHIPipelineHandle handle)
    {
        if (_pipelines.Remove(handle.Value, out PipelineResource? resource))
        {
            DeferRelease(() =>
            {
                _vk.DestroyPipeline(_vk.Device, resource.Pipeline, null);
                if (resource.ShaderLayout is not null)
                {
                    DestroyShaderPipelineLayout(resource.ShaderLayout);
                }
            });
        }
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle)
    {
        return GetOrAssignBufferBindlessIndex(GetBuffer(handle));
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle)
    {
        return GetOrAssignTextureBindlessIndex(GetTexture(handle));
    }

    /// <summary>Gets or allocates the bindless sampled-image descriptor for a texture view.</summary>
    /// <param name="handle">The view to resolve.</param>
    /// <returns>The ABI v1 bindless descriptor index.</returns>
    public BindlessDescriptorIndex GetBindlessIndex(VulkanTextureViewHandle handle)
    {
        lock (_bindlessSync)
        {
            TextureViewResource view = GetTextureView(handle);
            EnsureBindlessAvailable();
            if ((view.Parent.Usage & VulkanNative.ImageSampled) == 0)
            {
                throw new InvalidOperationException("The source texture was not created for shader-resource access.");
            }

            if (view.BindlessIndex == uint.MaxValue)
            {
                view.BindlessIndex = AllocateBindlessIndex();
                uint binding = IsUnsignedFormat(view.Format)
                    ? VulkanBindingAbi.BindlessUintTextureBinding
                    : VulkanBindingAbi.BindlessFloatTextureBinding;
                VulkanNative.VkDescriptorImageInfo imageInfo = new()
                {
                    imageView = view.View,
                    imageLayout = VulkanNative.ImageLayoutShaderReadOnly
                };
                VulkanNative.VkWriteDescriptorSet write = new()
                {
                    sType = VulkanNative.StructureWriteDescriptorSet,
                    dstSet = _bindlessSampledDescriptorSet,
                    dstBinding = binding,
                    dstArrayElement = view.BindlessIndex,
                    descriptorCount = 1,
                    descriptorType = VulkanNative.DescriptorSampledImage,
                    pImageInfo = &imageInfo
                };
                _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
            }

            return new BindlessDescriptorIndex(view.BindlessIndex);
        }
    }

    /// <inheritdoc />
    public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle)
    {
        return GetOrAssignTextureBindlessIndex(GetTexture(handle), unorderedAccess: true);
    }

    /// <inheritdoc />
    public void BeginFrame()
    {
        ThrowIfDisposed();
        if (_readback.Pending)
        {
            throw new InvalidOperationException("Wait for device idle after a failed Vulkan readback before starting a frame.");
        }
        if (_frameActive)
        {
            throw new InvalidOperationException("The previous Vulkan frame has not been ended.");
        }

        AsyncComputeSubmissionsLastFrame = 0;
        _currentFrameSlot = (int)(_frameIndex % FrameSlotCount);
        FrameSlot slot = _frameSlots[_currentFrameSlot];
        ulong fence = slot.Fence;
        long waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
        ulong nextFrame = _frameIndex + 1;
        _trace?.Write(nextFrame, _currentFrameSlot, "frame-wait", fence: fence);
        ulong timeout = _trace is null ? InfiniteTimeout :
            Capabilities.IsSoftwareAdapter ? VulkanSubmissionTrace.SoftwareFrameWaitNanoseconds :
            VulkanSubmissionTrace.FrameWaitNanoseconds;
        int waitResult = _vk.WaitForFences(_vk.Device, 1, &fence, 1, timeout);
        _trace?.FinishFrameWait(nextFrame, _currentFrameSlot, fence, waitResult);
        VulkanNative.Check(waitResult, "vkWaitForFences(frame)");
        _frameIndex = nextFrame;
        LastFrameFenceWaitMs = System.Diagnostics.Stopwatch.GetElapsedTime(waitStart).TotalMilliseconds;

        slot.ImageAcquired = false;
        slot.AcquireWaitSubmitted = false;
        if (_swapchainNeedsRecreate && _surface != 0)
        {
            RecreateSwapChain(_swapchainWidth, _swapchainHeight);
        }

        _acquiredBackBuffer = RHITextureHandle.Invalid;
        if (HasSwapChain && !_swapchainSuspended)
        {
            int acquireResult = AcquireSwapchainImage(slot, out uint imageIndex);
            if (acquireResult == -1000001004)
            {
                _swapchainNeedsRecreate = true;
                RecreateSwapChain(_swapchainWidth, _swapchainHeight);
                if (HasSwapChain && !_swapchainSuspended)
                {
                    acquireResult = AcquireSwapchainImage(slot, out imageIndex);
                }
            }

            if (acquireResult is VulkanNative.Success or 1000001003)
            {
                slot.ImageAcquired = true;
                _acquiredImageIndex = imageIndex;
                if (!_swapchainNeedsBlit)
                {
                    _acquiredBackBuffer = _swapchainTextures[(int)imageIndex];
                }

                if (acquireResult == 1000001003 && IsSurfaceConfigurationChanged())
                {
                    _swapchainNeedsRecreate = true;
                }
            }
            else if (acquireResult == -1000001004)
            {
                _swapchainNeedsRecreate = true;
            }
            else
            {
                VulkanNative.Check(acquireResult, "vkAcquireNextImageKHR");
            }
        }

        if (slot.TimestampSubmitted)
        {
            ReadCompletedGpuTime(slot);
            slot.TimestampSubmitted = false;
        }

        if (_lastSubmittedFrameSlot == _currentFrameSlot)
        {
            _lastSubmittedFrameSlot = -1;
        }

        DrainDeferredReleases(slot);
        VulkanNative.Check(_vk.ResetCommandPool(_vk.Device, slot.CommandPool, 0), "vkResetCommandPool");
        foreach (FrameCommandWorker worker in slot.CommandWorkers)
        {
            VulkanNative.Check(_vk.ResetCommandPool(_vk.Device, worker.CommandPool, 0), "vkResetCommandPool(worker)");
        }
        VulkanNative.Check(_vk.ResetDescriptorPool(_vk.Device, slot.DescriptorPool, 0), "vkResetDescriptorPool(frame)");
        slot.DescriptorSetsAllocated = 0;
        slot.CommandBuffersIssued = 0;
        slot.RootCursor = (ulong)_currentFrameSlot * _rootConstantsRingBytesPerFrame;
        slot.RootEnd = slot.RootCursor + _rootConstantsRingBytesPerFrame;
        slot.StagingCursor = 0;
        slot.StagingOverflow = null;
        slot.Uploads.Clear();
        slot.NextProfileQueryIndex = 0;
        slot.NextCommandListOrder = 0;
        slot.NextCommandListToSubmit = 0;
        slot.GraphicsToComputeSemaphoreIndex = 0;
        slot.ComputeToGraphicsSemaphoreIndex = 0;
        slot.PendingComputeWaitSemaphore = 0;
        slot.PendingGraphicsWaitSemaphore = 0;
        slot.NeedsComputeWaitOnGraphicsReset = false;
        slot.ComputeSubmittedSinceSync = false;
        slot.AbandonedCommandListOrders.Clear();
        slot.ProfileQueries.Clear();
        _frameActive = true;
        _lastFrameUploadBytes = 0;
        foreach (PendingUpload upload in _uploadsBeforeFrame)
        {
            _lastFrameUploadBytes += (ulong)upload.Data.Length;
            StageUpload(slot, upload);
        }

        if (slot.QueryPool != 0)
        {
            nint timestampCommandBuffer = AllocateFrameCommandBuffer(slot);
            VulkanNative.VkCommandBufferBeginInfo timestampBeginInfo = CommandBufferBeginInfo;
            VulkanNative.Check(_vk.BeginCommandBuffer(timestampCommandBuffer, &timestampBeginInfo), "vkBeginCommandBuffer(timestamp-start)");
            _vk.CmdResetQueryPool(timestampCommandBuffer, slot.QueryPool, 0, (uint)(2 + MaxGpuPassScopes * 2));
            _vk.CmdWriteTimestamp2(timestampCommandBuffer, VulkanNative.PipelineStage2AllCommands, slot.QueryPool, 0);
            VulkanNative.Check(_vk.EndCommandBuffer(timestampCommandBuffer), "vkEndCommandBuffer(timestamp-start)");
            SubmitCommandBuffer(timestampCommandBuffer, "vkQueueSubmit2(timestamp-start)");
            slot.NeedsComputeWaitOnGraphicsReset = _computeQueue != 0;
        }

        _uploadsBeforeFrame.Clear();
    }

    /// <inheritdoc />
    public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics)
    {
        if (!_frameActive)
        {
            throw new InvalidOperationException("BeginFrame must be called before acquiring a command list.");
        }

        if (queueType is not (RHIQueueType.Graphics or RHIQueueType.Compute))
        {
            throw new NotSupportedException("The selected Vulkan queue supports graphics and compute work only.");
        }

        FrameSlot slot = _frameSlots[_currentFrameSlot];
        if (slot.NextCommandListOrder >= MaxCommandListsPerFrameSlot)
        {
            throw new InvalidOperationException("The per-frame Vulkan command-list limit has been reached.");
        }

        SubmitPendingUploads(slot);
        int order = slot.NextCommandListOrder;
        FrameCommandWorker worker = GetFrameCommandWorker(slot, order);
        nint commandBuffer = worker.CommandBuffer;
        VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
        VulkanNative.Check(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "vkBeginCommandBuffer(frame)");
        slot.NextCommandListOrder++;

        if (slot.ShaderScratch.Count == order)
        {
            slot.ShaderScratch.Add(new ShaderBindingScratch());
        }
        if (worker.CommandList is null || worker.CommandList.IsDisposed)
        {
            worker.CommandList = new VulkanCommandList(
                this, commandBuffer, queueType, _currentFrameSlot, _frameIndex, slot.ShaderScratch[order], order);
        }
        else
        {
            worker.CommandList.ResetForAcquire(queueType, _currentFrameSlot, _frameIndex, order);
        }
        return worker.CommandList;
    }

    /// <inheritdoc />
    public void Submit(IRHICommandList commandList)
    {
        ArgumentNullException.ThrowIfNull(commandList);
        if (commandList is not VulkanCommandList list || !ReferenceEquals(list.Owner, this))
        {
            throw new ArgumentException("The command list was not created by this Vulkan device.", nameof(commandList));
        }

        if (!_frameActive || !list.IsOpen || list.FrameIndex != _frameIndex || list.FrameSlot != _currentFrameSlot)
        {
            throw new InvalidOperationException("The Vulkan frame is not active, the command list is stale, or it is already closed.");
        }

        FrameSlot slot = _frameSlots[_currentFrameSlot];
        if (list.SubmissionOrder != slot.NextCommandListToSubmit)
        {
            throw new InvalidOperationException("Vulkan command lists must be submitted in acquisition order.");
        }

        if (list.QueueType == RHIQueueType.Compute && slot.NeedsComputeWaitOnGraphicsReset)
        {
            if (slot.PendingComputeWaitSemaphore == 0)
            {
                ((IRHIDevice)this).SynchronizeQueues(RHIQueueType.Graphics, RHIQueueType.Compute);
            }
            slot.NeedsComputeWaitOnGraphicsReset = false;
        }

        list.EndRenderingIfActive();
        list.CloseForSubmit();
        VulkanNative.VkCommandBufferSubmitInfo commandInfo = new()
        {
            sType = VulkanNative.StructureCommandBufferSubmitInfo,
            commandBuffer = list.CommandBuffer
        };
        VulkanNative.VkSemaphoreSubmitInfo acquireWait = new()
        {
            sType = VulkanNative.StructureSemaphoreSubmitInfo,
            semaphore = slot.AcquireSemaphore,
            stageMask = _swapchainNeedsBlit
                ? VulkanNative.PipelineStage2Transfer
                : VulkanNative.PipelineStage2ColorOutput
        };
        VulkanNative.VkSemaphoreSubmitInfo* waitInfos = stackalloc VulkanNative.VkSemaphoreSubmitInfo[CrossQueueWaitSemaphoreCount];
        uint waitCount = 0;
        ulong queueWaitSemaphore = list.QueueType == RHIQueueType.Compute
            ? slot.PendingComputeWaitSemaphore
            : slot.PendingGraphicsWaitSemaphore;
        if (slot.ImageAcquired && !slot.AcquireWaitSubmitted)
        {
            waitInfos[waitCount++] = acquireWait;
        }
        if (queueWaitSemaphore != 0)
        {
            waitInfos[waitCount++] = new VulkanNative.VkSemaphoreSubmitInfo
            {
                sType = VulkanNative.StructureSemaphoreSubmitInfo,
                semaphore = queueWaitSemaphore,
                stageMask = VulkanNative.PipelineStage2AllCommands
            };
        }
        VulkanNative.VkSubmitInfo2 submitInfo = new()
        {
            sType = VulkanNative.StructureSubmitInfo2,
            waitSemaphoreInfoCount = waitCount,
            pWaitSemaphoreInfos = waitCount == 0 ? null : waitInfos,
            commandBufferInfoCount = 1,
            pCommandBufferInfos = &commandInfo
        };
        nint queue = list.QueueType == RHIQueueType.Compute ? _computeQueue : _queue;
        if (_trace is not null)
        {
            for (int i = 0; i < list.SubmittedProfileQueries.Count; i++)
            {
                _trace.Write(_frameIndex, _currentFrameSlot, "recorded-scope", queue,
                    detail: list.SubmittedProfileQueries[i].Name);
            }
        }
        QueueSubmit(queue, &submitInfo, 0, "vkQueueSubmit2");
        slot.AcquireWaitSubmitted |= slot.ImageAcquired;
        if (list.QueueType == RHIQueueType.Compute)
        {
            AsyncComputeSubmissionsLastFrame++;
            slot.ComputeSubmittedSinceSync = true;
            slot.PendingComputeWaitSemaphore = 0;
        }
        else
        {
            slot.PendingGraphicsWaitSemaphore = 0;
        }
        list.MarkSubmitted();
        slot.NextCommandListToSubmit++;
        AdvancePastAbandonedCommandLists(slot);
        slot.ProfileQueries.AddRange(list.SubmittedProfileQueries);
    }

    void IRHIDevice.SynchronizeQueues(RHIQueueType producer, RHIQueueType consumer)
    {
        if (producer == consumer)
        {
            return;
        }
        if (!((producer == RHIQueueType.Graphics && consumer == RHIQueueType.Compute) ||
              (producer == RHIQueueType.Compute && consumer == RHIQueueType.Graphics)) ||
            !((IRHIDevice)this).SupportsAsyncCompute)
        {
            throw new NotSupportedException("Vulkan async compute requires a second compute-capable queue from the graphics queue family.");
        }
        if (!_frameActive)
        {
            throw new InvalidOperationException("BeginFrame must be called before synchronizing Vulkan queues.");
        }

        FrameSlot slot = _frameSlots[_currentFrameSlot];
        bool computeToGraphics = producer == RHIQueueType.Compute;
        if (consumer == RHIQueueType.Compute ? slot.PendingComputeWaitSemaphore != 0 : slot.PendingGraphicsWaitSemaphore != 0)
        {
            throw new InvalidOperationException("The previous Vulkan queue dependency has not yet been consumed.");
        }

        ulong semaphore = GetCrossQueueSemaphore(slot, computeToGraphics);
        VulkanNative.VkSemaphoreSubmitInfo signalInfo = new()
        {
            sType = VulkanNative.StructureSemaphoreSubmitInfo,
            semaphore = semaphore,
            stageMask = VulkanNative.PipelineStage2AllCommands
        };
        VulkanNative.VkSubmitInfo2 signalSubmit = new()
        {
            sType = VulkanNative.StructureSubmitInfo2,
            signalSemaphoreInfoCount = 1,
            pSignalSemaphoreInfos = &signalInfo
        };
        nint producerQueue = producer == RHIQueueType.Compute ? _computeQueue : _queue;
        QueueSubmit(producerQueue, &signalSubmit, 0, "vkQueueSubmit2(queue-sync)");

        if (consumer == RHIQueueType.Compute)
        {
            slot.PendingComputeWaitSemaphore = semaphore;
            slot.NeedsComputeWaitOnGraphicsReset = false;
        }
        else
        {
            slot.PendingGraphicsWaitSemaphore = semaphore;
            slot.ComputeSubmittedSinceSync = false;
        }
    }

    /// <inheritdoc />
    public void EndFrame()
    {
        if (!_frameActive)
        {
            return;
        }

        FrameSlot slot = _frameSlots[_currentFrameSlot];
        if (slot.NextCommandListToSubmit != slot.NextCommandListOrder)
        {
            throw new InvalidOperationException("Submit every acquired Vulkan command list before ending the frame.");
        }

        if (slot.ComputeSubmittedSinceSync && slot.PendingGraphicsWaitSemaphore == 0)
        {
            ((IRHIDevice)this).SynchronizeQueues(RHIQueueType.Compute, RHIQueueType.Graphics);
        }

        SubmitPendingUploads(slot);
        foreach (var page in slot.StagingPages)
        {
            DestroyBuffer(page);
        }
        slot.StagingPages.Clear();
        nint finalCommandBuffer = AllocateFrameCommandBuffer(slot);
        VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
        VulkanNative.Check(_vk.BeginCommandBuffer(finalCommandBuffer, &beginInfo), "vkBeginCommandBuffer(frame-final)");
        if (slot.QueryPool != 0)
        {
            _vk.CmdWriteTimestamp2(finalCommandBuffer, VulkanNative.PipelineStage2AllCommands, slot.QueryPool, 1);
        }

        if (slot.ImageAcquired)
        {
            if (_swapchainNeedsBlit)
            {
                RecordSwapchainBlit(finalCommandBuffer);
            }
            else
            {
                RecordImageBarrier(finalCommandBuffer, GetTexture(_acquiredBackBuffer), VulkanNative.ImageLayoutPresent);
            }
        }

        VulkanNative.Check(_vk.EndCommandBuffer(finalCommandBuffer), "vkEndCommandBuffer(frame-final)");
        ulong fence = slot.Fence;
        VulkanNative.Check(_vk.ResetFences(_vk.Device, 1, &fence), "vkResetFences(frame)");
        VulkanNative.VkCommandBufferSubmitInfo commandInfo = new()
        {
            sType = VulkanNative.StructureCommandBufferSubmitInfo,
            commandBuffer = finalCommandBuffer
        };
        VulkanNative.VkSemaphoreSubmitInfo acquireWait = new()
        {
            sType = VulkanNative.StructureSemaphoreSubmitInfo,
            semaphore = slot.AcquireSemaphore,
            stageMask = _swapchainNeedsBlit
                ? VulkanNative.PipelineStage2Transfer
                : VulkanNative.PipelineStage2ColorOutput
        };
        ulong renderFinishedSemaphore = slot.ImageAcquired
            ? _renderFinishedSemaphores[(int)_acquiredImageIndex]
            : 0;
        VulkanNative.VkSemaphoreSubmitInfo renderFinishedSignal = new()
        {
            sType = VulkanNative.StructureSemaphoreSubmitInfo,
            semaphore = renderFinishedSemaphore,
            stageMask = VulkanNative.PipelineStage2AllCommands
        };
        VulkanNative.VkSemaphoreSubmitInfo* finalWaitInfos = stackalloc VulkanNative.VkSemaphoreSubmitInfo[CrossQueueWaitSemaphoreCount];
        uint finalWaitCount = 0;
        if (slot.ImageAcquired && !slot.AcquireWaitSubmitted)
        {
            finalWaitInfos[finalWaitCount++] = acquireWait;
        }
        if (slot.PendingGraphicsWaitSemaphore != 0)
        {
            finalWaitInfos[finalWaitCount++] = new VulkanNative.VkSemaphoreSubmitInfo
            {
                sType = VulkanNative.StructureSemaphoreSubmitInfo,
                semaphore = slot.PendingGraphicsWaitSemaphore,
                stageMask = VulkanNative.PipelineStage2AllCommands
            };
        }
        VulkanNative.VkSubmitInfo2 submitInfo = new()
        {
            sType = VulkanNative.StructureSubmitInfo2,
            waitSemaphoreInfoCount = finalWaitCount,
            pWaitSemaphoreInfos = finalWaitCount == 0 ? null : finalWaitInfos,
            commandBufferInfoCount = 1,
            pCommandBufferInfos = &commandInfo,
            signalSemaphoreInfoCount = slot.ImageAcquired ? 1u : 0u,
            pSignalSemaphoreInfos = slot.ImageAcquired ? &renderFinishedSignal : null
        };
        QueueSubmit(_queue, &submitInfo, slot.Fence, "vkQueueSubmit2(frame-final)");
        slot.PendingGraphicsWaitSemaphore = 0;
        slot.ComputeSubmittedSinceSync = false;
        slot.AcquireWaitSubmitted |= slot.ImageAcquired;
        slot.TimestampSubmitted = slot.QueryPool != 0;
        _lastSubmittedFrameSlot = _currentFrameSlot;
        _frameActive = false;
    }

    private void RecordSwapchainBlit(nint commandBuffer)
    {
        TextureResource source = GetTexture(_offscreenTexture);
        TextureResource destination = GetTexture(_swapchainTextures[(int)_acquiredImageIndex]);
        RecordImageBarrier(commandBuffer, source, VulkanNative.ImageLayoutTransferSrc);
        RecordImageBarrier(commandBuffer, destination, VulkanNative.ImageLayoutTransferDst);

        VulkanNative.VkImageBlit blit = new()
        {
            srcSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanNative.ImageAspectColor,
                layerCount = 1
            },
            dstSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanNative.ImageAspectColor,
                layerCount = 1
            }
        };
        blit.srcOffsets[3] = checked((int)source.Width);
        blit.srcOffsets[4] = checked((int)source.Height);
        blit.srcOffsets[5] = 1;
        blit.dstOffsets[3] = checked((int)destination.Width);
        blit.dstOffsets[4] = checked((int)destination.Height);
        blit.dstOffsets[5] = 1;
        _vk.CmdBlitImage(
            commandBuffer,
            source.Image,
            VulkanNative.ImageLayoutTransferSrc,
            destination.Image,
            VulkanNative.ImageLayoutTransferDst,
            1,
            &blit,
            VulkanNative.FilterNearest);
        RecordImageBarrier(commandBuffer, source, GetDefaultTextureLayout(source));
        RecordImageBarrier(commandBuffer, destination, VulkanNative.ImageLayoutPresent);
    }

    /// <inheritdoc />
    public void WaitIdle()
    {
        if (_vk.Device != 0)
        {
            _trace?.Write(_frameIndex, _currentFrameSlot, "device-idle-wait");
            VulkanNative.Check(_vk.DeviceWaitIdle(_vk.Device), "vkDeviceWaitIdle");
            _readback.Retire();
            _trace?.Write(_frameIndex, _currentFrameSlot, "device-idle-complete");
            foreach (FrameSlot slot in _frameSlots)
            {
                DrainDeferredReleases(slot);
                if (slot.TimestampSubmitted)
                {
                    ReadCompletedGpuTime(slot);
                    slot.TimestampSubmitted = false;
                }
            }

            _lastSubmittedFrameSlot = -1;
        }
    }

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "Vulkan writes surface support through an output pointer that the analyzer cannot infer.")]
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height)
    {
        ThrowIfDisposed();
        ValidateSwapchainExtent(width, height);
        if (!_wsiEnabled)
        {
            if (windowHandle == 0)
            {
                ResizeSwapChain(width, height);
                return;
            }

            throw new NotSupportedException("Vulkan WSI was not enabled. Supply its instance extensions and a SurfaceFactory.");
        }

        WaitIdle();
        DestroySwapChainResources();
        if (_surface != 0)
        {
            _vk.DestroySurface(_vk.Instance, _surface, null);
            _surface = 0;
        }

        if (_options.SurfaceFactory is not null)
        {
            _surface = unchecked((ulong)_options.SurfaceFactory(_vk.Instance));
        }
        else if (OperatingSystem.IsWindows() && windowHandle != 0)
        {
            if (_vk.CreateWin32Surface == null)
            {
                throw new NotSupportedException("VK_KHR_win32_surface is unavailable from the Vulkan loader.");
            }

            VulkanNative.VkWin32SurfaceCreateInfo surfaceInfo = new()
            {
                sType = VulkanNative.StructureWin32SurfaceCreateInfo,
                hinstance = GetModuleHandleW(null),
                hwnd = windowHandle
            };
            ulong surface = 0;
            VulkanNative.Check(
                _vk.CreateWin32Surface(_vk.Instance, &surfaceInfo, null, &surface),
                "vkCreateWin32SurfaceKHR");
            _surface = surface;
        }
        else if (windowHandle == 0)
        {
            ResizeSwapChain(width, height);
            return;
        }
        else
        {
            throw new NotSupportedException("A SurfaceFactory is required to create a Vulkan surface on this platform.");
        }

        if (_surface == 0)
        {
            throw new InvalidOperationException("The Vulkan surface factory returned a null surface.");
        }

        if (_vk.GetPhysicalDeviceSurfaceSupport == null || _vk.GetPhysicalDeviceSurfaceCapabilities == null
            || _vk.GetPhysicalDeviceSurfaceFormats == null || _vk.GetPhysicalDeviceSurfacePresentModes == null
            || _vk.DestroySurface == null)
        {
            throw new NotSupportedException("The Vulkan loader does not expose the required VK_KHR_surface entry points.");
        }

        uint presentationSupported = uint.MaxValue;
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfaceSupport(_vk.PhysicalDevice, _queueFamilyIndex, _surface, &presentationSupported),
            "vkGetPhysicalDeviceSurfaceSupportKHR");
        if (presentationSupported == 0)
        {
            throw new NotSupportedException("The selected Vulkan graphics queue cannot present to this surface.");
        }

        _swapchainWidth = width;
        _swapchainHeight = height;
        RecreateSwapChain(width, height);
    }

    /// <inheritdoc />
    public RHIDisplayOutputMode ConfigureSwapChain(
        nint windowHandle,
        uint width,
        uint height,
        RHIDisplayOutputMode requestedOutputMode)
    {
        if ((byte)requestedOutputMode > (byte)RHIDisplayOutputMode.ScRgb)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedOutputMode));
        }
        _requestedDisplayOutputMode = requestedOutputMode;
        ConfigureSwapChain(windowHandle, width, height);
        return _actualDisplayOutputMode;
    }

    /// <inheritdoc />
    public void ResizeSwapChain(uint width, uint height)
    {
        ValidateSwapchainExtent(width, height);
        if (_surface != 0)
        {
            _swapchainWidth = width;
            _swapchainHeight = height;
            _swapchainNeedsRecreate = true;
            RecreateSwapChain(width, height);
            return;
        }

        WaitIdle();
        ResizeOffscreenTarget(width, height);
    }

    private void ResizeOffscreenTarget(uint width, uint height)
    {
        if (_offscreenTexture.IsValid)
        {
            DestroyTexture(_offscreenTexture);
        }

        _offscreenTexture = CreateTexture(new RHITextureDesc(
            width,
            height,
            BackBufferFormat,
            RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst,
            DebugName: "VulkanOffscreenBackBuffer"));
    }

    /// <inheritdoc />
    public RHITextureHandle GetBackBufferTexture() => HasSwapChain && _acquiredBackBuffer.IsValid
        ? _acquiredBackBuffer
        : _offscreenTexture;

    /// <inheritdoc />
    public void Present(bool vsync = true)
    {
        bool vsyncChanged = vsync != _swapchainVsync;
        _swapchainVsync = vsync;
        if (_lastSubmittedFrameSlot < 0)
        {
            if (vsyncChanged && _surface != 0)
            {
                _swapchainNeedsRecreate = true;
            }

            return;
        }

        FrameSlot slot = _frameSlots[_lastSubmittedFrameSlot];
        if (!HasSwapChain || _swapchainSuspended || !slot.ImageAcquired)
        {
            if (vsyncChanged)
            {
                _swapchainNeedsRecreate = true;
            }

            return;
        }

        ulong swapchain = _swapchain;
        ulong waitSemaphore = _renderFinishedSemaphores[(int)_acquiredImageIndex];
        uint imageIndex = _acquiredImageIndex;
        VulkanNative.VkPresentInfo presentInfo = new()
        {
            sType = VulkanNative.StructurePresentInfo,
            waitSemaphoreCount = 1,
            pWaitSemaphores = &waitSemaphore,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &imageIndex
        };
        int result;
        lock (_queueSubmitSync)
        {
            result = _vk.QueuePresent(_queue, &presentInfo);
        }
        slot.ImageAcquired = false;
        slot.AcquireWaitSubmitted = false;
        _acquiredBackBuffer = RHITextureHandle.Invalid;
        if (result is not (VulkanNative.Success or 1000001003 or -1000001004))
        {
            VulkanNative.Check(result, "vkQueuePresentKHR");
        }

        if (result == -1000001004 || vsyncChanged)
        {
            _swapchainNeedsRecreate = true;
        }
        else if (result == 1000001003 && IsSurfaceConfigurationChanged())
        {
            _swapchainNeedsRecreate = true;
        }
    }

    /// <inheritdoc />
    public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
    {
        TextureResource source = GetTexture(texture);
        width = source.Width;
        height = source.Height;
        if (source.SampleCount != 1 || (source.Usage & VulkanNative.ImageTransferSrc) == 0 ||
            IsDepthFormat(source.Format) || source.Format is RHIFormat.BC4_UNorm or RHIFormat.BC5_UNorm or
                RHIFormat.BC7_UNorm or RHIFormat.BC7_UNorm_Srgb)
        {
            return false;
        }

        ulong byteCount = checked((ulong)width * height * GetBytesPerPixel(source.Format));
        if ((ulong)destinationRgba.Length < byteCount)
        {
            return false;
        }

        if (_frameActive)
        {
            throw new InvalidOperationException("Submit and end the active frame before reading back a texture.");
        }

        WaitIdle();
        RHIBufferHandle stagingHandle = CreateBuffer(new RHIBufferDesc(byteCount, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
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
                // The render graph retains the pre-readback state for pooled attachments.
                uint restoreLayout = source.Layout == VulkanNative.ImageLayoutUndefined
                    ? GetDefaultTextureLayout(source)
                    : source.Layout;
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
                RecordImageBarrier(commandBuffer, source, restoreLayout);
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
                // TODO: Correlate preceding graphics/compute submissions with this readback.
                // Packaged M3Stock replay hit a Windows 0x141 timeout on Windows ARM64;
                // the failing submit is not necessarily the source of the hang.
                SubmitReadback(&submitInfo, "vkQueueSubmit2(readback)");
                _trace?.Write(_frameIndex, _currentFrameSlot, "texture-readback-complete", _queue);
                InvalidateMappedMemory(staging);
                new ReadOnlySpan<byte>(staging.Mapped, checked((int)byteCount)).CopyTo(destinationRgba);
                return true;
            }
            finally
            {
                ReleaseReadbackPool(pool);
            }
        }
        finally
        {
            DestroyBuffer(stagingHandle);
        }
    }

    /// <summary>Reads an RGBA16F texture into tightly packed, non-clamped half-float channels.</summary>
    public bool TryReadbackRgba16Float(RHITextureHandle texture, Span<Half> destinationRgba, out uint width, out uint height)
    {
        TextureResource source = GetTexture(texture);
        width = source.Width;
        height = source.Height;
        if (source.Format != RHIFormat.R16G16B16A16_Float || source.SampleCount != 1 ||
            (source.Usage & VulkanNative.ImageTransferSrc) == 0)
        {
            return false;
        }

        ulong pixelCount = (ulong)width * height;
        if (pixelCount > (ulong)destinationRgba.Length / 4)
        {
            return false;
        }

        ulong requiredElements = pixelCount * 4;
        ulong byteCount = requiredElements * (ulong)sizeof(Half);
        if (byteCount > int.MaxValue)
        {
            return false;
        }

        if (_frameActive)
        {
            throw new InvalidOperationException("Submit and end the active frame before reading back a texture.");
        }

        WaitIdle();
        if (_rgba16ReadbackStagingBuffer.IsValid &&
            GetBuffer(_rgba16ReadbackStagingBuffer).Size < byteCount)
        {
            DestroyBuffer(_rgba16ReadbackStagingBuffer);
            _rgba16ReadbackStagingBuffer = RHIBufferHandle.Invalid;
        }

        if (!_rgba16ReadbackStagingBuffer.IsValid)
        {
            _rgba16ReadbackStagingBuffer = CreateBuffer(new RHIBufferDesc(
                byteCount,
                RHIBufferUsage.CopyDst,
                RHIHeapType.Readback,
                DebugName: "VulkanRgba16ReadbackStaging"));
        }

        BufferResource staging = GetBuffer(_rgba16ReadbackStagingBuffer);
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
            uint originalLayout = source.Layout;
            uint restoreLayout = originalLayout == VulkanNative.ImageLayoutUndefined
                ? GetDefaultTextureLayout(source)
                : originalLayout;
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
            RecordImageBarrier(commandBuffer, source, restoreLayout);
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
            // TODO: Include initial HDR capture in the 0x141 investigation. A separate
            // packaged replay failed here before the dynamic-emission probe ran.
            SubmitReadback(&submitInfo, "vkQueueSubmit2(hdr-readback)");
            _trace?.Write(_frameIndex, _currentFrameSlot, "hdr-readback-complete", _queue);
            InvalidateMappedMemory(staging);
            new ReadOnlySpan<byte>(staging.Mapped, checked((int)byteCount))
                .CopyTo(MemoryMarshal.AsBytes(destinationRgba));
            return true;
        }
        finally
        {
            ReleaseReadbackPool(pool);
        }
    }

    /// <summary>Attempts to synchronously copy a buffer range into caller-owned storage.</summary>
    /// <param name="buffer">The buffer created by this Vulkan device.</param>
    /// <param name="destination">The destination memory, which must fit the requested range.</param>
    /// <param name="sourceOffsetBytes">The first source byte to read back.</param>
    /// <returns><see langword="true"/> when the destination is large enough and the range was copied.</returns>
    public bool TryReadbackBuffer(RHIBufferHandle buffer, Span<byte> destination, ulong sourceOffsetBytes = 0)
    {
        BufferResource source = GetBuffer(buffer);
        ulong byteCount = (ulong)destination.Length;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceOffsetBytes, source.Size);

        if (byteCount > source.Size - sourceOffsetBytes)
        {
            return false;
        }

        if (_frameActive)
        {
            throw new InvalidOperationException("Submit and end the active frame before reading back a buffer.");
        }

        WaitIdle();
        if (source.Mapped != null)
        {
            InvalidateMappedMemory(source);
            new ReadOnlySpan<byte>((byte*)source.Mapped + sourceOffsetBytes, destination.Length).CopyTo(destination);
            return true;
        }

        if (byteCount == 0)
        {
            return true;
        }

        RHIBufferHandle stagingHandle = CreateBuffer(new RHIBufferDesc(byteCount, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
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
            VulkanNative.Check(_vk.CreateCommandPool(_vk.Device, &poolInfo, null, &pool), "vkCreateCommandPool(buffer-readback)");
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
                VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocationInfo, &commandBuffer), "vkAllocateCommandBuffers(buffer-readback)");
                VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
                VulkanNative.Check(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "vkBeginCommandBuffer(buffer-readback)");
                VulkanNative.VkBufferCopy copy = new()
                {
                    srcOffset = sourceOffsetBytes,
                    size = byteCount
                };
                RecordBufferTransition(
                    commandBuffer,
                    source,
                    VulkanNative.PipelineStage2AllCommands,
                    VulkanNative.Access2MemoryWrite,
                    VulkanNative.PipelineStage2Transfer,
                    VulkanNative.Access2TransferRead);
                _vk.CmdCopyBuffer(commandBuffer, source.Buffer, staging.Buffer, 1, &copy);
                RecordBufferTransition(
                    commandBuffer,
                    staging,
                    VulkanNative.PipelineStage2Transfer,
                    VulkanNative.Access2TransferWrite,
                    VulkanNative.PipelineStage2Host,
                    VulkanNative.Access2HostRead);
                VulkanNative.Check(_vk.EndCommandBuffer(commandBuffer), "vkEndCommandBuffer(buffer-readback)");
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
                SubmitReadback(&submitInfo, "vkQueueSubmit2(buffer-readback)");
                InvalidateMappedMemory(staging);
                new ReadOnlySpan<byte>(staging.Mapped, destination.Length).CopyTo(destination);
                return true;
            }
            finally
            {
                ReleaseReadbackPool(pool);
            }
        }
        finally
        {
            DestroyBuffer(stagingHandle);
        }
    }

    private void SubmitReadback(VulkanNative.VkSubmitInfo2* submitInfo, string operation)
    {
        _readback.Begin();
        QueueSubmit(_queue, submitInfo, 0, operation);
        lock (_queueSubmitSync)
        {
            VulkanNative.Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle(readback)");
        }
        _readback.Retire();
    }

    private void ReleaseReadbackPool(ulong pool)
    {
        if (_readback.Pending)
        {
            _readback.TryDefer(() => _vk.DestroyCommandPool(_vk.Device, pool, null));
            return;
        }
        _vk.DestroyCommandPool(_vk.Device, pool, null);
    }

    /// <summary>Copies bytes from a completed mapped readback buffer without waiting for the GPU.</summary>
    public bool TryCopyReadbackBuffer(RHIBufferHandle handle, Span<byte> destination, ulong sourceOffsetBytes = 0)
    {
        if (!handle.IsValid || !_buffers.ContainsKey(handle.Value))
        {
            return false;
        }

        BufferResource source = GetBuffer(handle);
        ulong byteCount = (ulong)destination.Length;
        if (source.HeapType != RHIHeapType.Readback || source.Mapped == null ||
            sourceOffsetBytes > source.Size || byteCount > source.Size - sourceOffsetBytes)
        {
            return false;
        }

        InvalidateMappedMemory(source);
        new ReadOnlySpan<byte>((byte*)source.Mapped + sourceOffsetBytes, destination.Length).CopyTo(destination);
        return true;
    }

    /// <inheritdoc />
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => _lastGpuPassTimings.AsSpan(0, _lastGpuPassCount);

    /// <inheritdoc />
    public bool SupportsTimestamps(RHIQueueType queueType)
    {
        if (_timestampValidBits == 0 || !(_timestampPeriodNanoseconds > 0) || _frameSlots[0] is null || _frameSlots[0].QueryPool == 0)
        {
            return false;
        }

        return queueType switch
        {
            RHIQueueType.Graphics => true,
            RHIQueueType.Compute => _computeQueue != 0,
            _ => false
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_vk.Device != 0 && _vk.DeviceWaitIdle != null)
        {
            int result = _vk.DeviceWaitIdle(_vk.Device);
            if (_readback.Pending && result != VulkanNative.ErrorDeviceLost)
            {
                VulkanNative.Check(result, "vkDeviceWaitIdle(readback shutdown)");
            }
            _readback.Retire();
        }

        _disposed = true;
        if (_vk.Device != 0)
        {
            DisposeRayTracing();
            _uploadsBeforeFrame.Clear();
            if (_descriptorPool != 0 && _vk.DestroyDescriptorPool != null)
            {
                _vk.DestroyDescriptorPool(_vk.Device, _descriptorPool, null);
            }

            foreach (FrameSlot? slot in _frameSlots)
            {
                if (slot?.DescriptorPool is > 0 && _vk.DestroyDescriptorPool != null)
                {
                    _vk.DestroyDescriptorPool(_vk.Device, slot.DescriptorPool, null);
                    slot.DescriptorPool = 0;
                }
            }

            foreach (FrameSlot? slot in _frameSlots)
            {
                if (slot is not null)
                {
                    DrainDeferredReleases(slot);
                }
            }

            DestroySwapChainResources();
            if (_vk.DestroyPipeline != null)
            {
                foreach (PipelineResource pipeline in _pipelines.Values)
                {
                    _vk.DestroyPipeline(_vk.Device, pipeline.Pipeline, null);
                    if (pipeline.ShaderLayout is not null)
                    {
                        DestroyShaderPipelineLayout(pipeline.ShaderLayout);
                    }
                }
            }

            foreach (TextureResource texture in _textures.Values)
            {
                ReleaseTexture(texture);
            }

            foreach (BufferResource buffer in _buffers.Values)
            {
                ReleaseBuffer(buffer);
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

            foreach (ulong sampler in _staticSamplers)
            {
                if (sampler != 0 && _vk.DestroySampler != null)
                {
                    _vk.DestroySampler(_vk.Device, sampler, null);
                }
            }

            foreach (FrameSlot? slot in _frameSlots)
            {
                if (slot is null)
                {
                    continue;
                }

                if (slot.QueryPool != 0 && _vk.DestroyQueryPool != null)
                {
                    _vk.DestroyQueryPool(_vk.Device, slot.QueryPool, null);
                }

                if (slot.AcquireSemaphore != 0 && _vk.DestroySemaphore != null)
                {
                    _vk.DestroySemaphore(_vk.Device, slot.AcquireSemaphore, null);
                }

                if (slot.Fence != 0 && _vk.DestroyFence != null)
                {
                    _vk.DestroyFence(_vk.Device, slot.Fence, null);
                }

                if (slot.CommandPool != 0 && _vk.DestroyCommandPool != null)
                {
                    _vk.DestroyCommandPool(_vk.Device, slot.CommandPool, null);
                }
                foreach (FrameCommandWorker worker in slot.CommandWorkers)
                {
                    _vk.DestroyCommandPool(_vk.Device, worker.CommandPool, null);
                }
                if (_vk.DestroySemaphore != null)
                {
                    foreach (ulong semaphore in slot.GraphicsToComputeSemaphores)
                    {
                        _vk.DestroySemaphore(_vk.Device, semaphore, null);
                    }
                    foreach (ulong semaphore in slot.ComputeToGraphicsSemaphores)
                    {
                        _vk.DestroySemaphore(_vk.Device, semaphore, null);
                    }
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
            if (_surface != 0 && _vk.DestroySurface != null)
            {
                _vk.DestroySurface(_vk.Instance, _surface, null);
                _surface = 0;
            }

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
        _trace?.Dispose();
    }

    internal VulkanNative Native => _vk;
    internal nint Queue => _queue;
    internal uint QueueFamilyIndex => _queueFamilyIndex;
    internal int CurrentFrameSlot => _currentFrameSlot;
    internal ulong RootPipelineLayout => _rootPipelineLayout;
    internal VulkanNative.VkPhysicalDeviceMemoryProperties MemoryProperties => _memoryProperties;

    internal BufferResource GetBuffer(RHIBufferHandle handle)
    {
        ThrowIfDisposed();
        return _buffers.TryGetValue(handle.Value, out BufferResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan buffer handle {handle.Value}.", nameof(handle));
    }

    internal TextureResource GetTexture(RHITextureHandle handle)
    {
        ThrowIfDisposed();
        return _textures.TryGetValue(handle.Value, out TextureResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan texture handle {handle.Value}.", nameof(handle));
    }

    private TextureViewResource GetTextureView(VulkanTextureViewHandle handle)
    {
        ThrowIfDisposed();
        return _textureViews.TryGetValue(handle.Value, out TextureViewResource? resource)
            ? resource
            : throw new ArgumentException($"Unknown or destroyed Vulkan texture view handle {handle.Value}.", nameof(handle));
    }

    internal PipelineResource GetPipeline(RHIPipelineHandle handle)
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

    internal BufferResource RootConstantsResource => _rootConstantsResource;

    internal void AbandonCommandList(VulkanCommandList list)
    {
        if (_frameActive && list.FrameIndex == _frameIndex && list.FrameSlot == _currentFrameSlot)
        {
            FrameSlot slot = _frameSlots[_currentFrameSlot];
            slot.AbandonedCommandListOrders.Add(list.SubmissionOrder);
            AdvancePastAbandonedCommandLists(slot);
        }
    }

    private static void AdvancePastAbandonedCommandLists(FrameSlot slot)
    {
        while (slot.AbandonedCommandListOrders.Remove(slot.NextCommandListToSubmit))
        {
            slot.NextCommandListToSubmit++;
        }
    }

    private static void ValidateSwapchainExtent(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Swapchain dimensions must be non-zero.");
        }
    }

    private int AcquireSwapchainImage(FrameSlot slot, out uint imageIndex)
    {
        if (_vk.AcquireNextImage == null || slot.AcquireSemaphore == 0)
        {
            throw new NotSupportedException("The Vulkan device does not expose swapchain image acquisition.");
        }

        uint acquiredIndex = 0;
        int result = _vk.AcquireNextImage(_vk.Device, _swapchain, InfiniteTimeout, slot.AcquireSemaphore, 0, &acquiredIndex);
        imageIndex = acquiredIndex;
        return result;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "Vulkan writes output values through native pointers, which the analyzer cannot infer.")]
    private void RecreateSwapChain(uint requestedWidth, uint requestedHeight)
    {
        ValidateSwapchainExtent(requestedWidth, requestedHeight);
        if (_surface == 0)
        {
            return;
        }

        if (_vk.CreateSwapchain == null || _vk.GetSwapchainImages == null || _vk.DestroySwapchain == null
            || _vk.CreateSemaphore == null || _vk.DestroySemaphore == null || _vk.QueuePresent == null
            || _vk.CreateImageView == null || _vk.DestroyImageView == null
            || _vk.GetPhysicalDeviceSurfaceCapabilities == null)
        {
            throw new NotSupportedException("The Vulkan device does not expose the required VK_KHR_swapchain entry points.");
        }

        VulkanNative.VkSurfaceCapabilities capabilities = default;
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfaceCapabilities(_vk.PhysicalDevice, _surface, &capabilities),
            "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");

        uint formatCount = 0;
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfaceFormats(_vk.PhysicalDevice, _surface, &formatCount, null),
            "vkGetPhysicalDeviceSurfaceFormatsKHR(count)");
        if (formatCount == 0)
        {
            throw new NotSupportedException("The Vulkan surface reports no compatible swapchain formats.");
        }

        VulkanNative.VkSurfaceFormat* formats = stackalloc VulkanNative.VkSurfaceFormat[(int)formatCount];
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfaceFormats(_vk.PhysicalDevice, _surface, &formatCount, formats),
            "vkGetPhysicalDeviceSurfaceFormatsKHR");
        VulkanNative.VkSurfaceFormat selectedFormat = default;
        RHIDisplayOutputMode selectedMode = RHIDisplayOutputMode.SdrSrgb;
        bool supportsSdr = TryFindSurfaceFormat(formats, formatCount, VkFormatR8G8B8A8Unorm,
                VulkanNative.ColorSpaceSrgbNonlinear, out selectedFormat) ||
            TryFindSurfaceFormat(formats, formatCount, VkFormatB8G8R8A8Unorm,
                VulkanNative.ColorSpaceSrgbNonlinear, out selectedFormat) ||
            TryFindSurfaceFormat(formats, formatCount, VkFormatR8G8B8A8Srgb,
                VulkanNative.ColorSpaceSrgbNonlinear, out selectedFormat);
        if (formatCount == 1 && formats[0].format == 0 &&
            formats[0].colorSpace == VulkanNative.ColorSpaceSrgbNonlinear)
        {
            selectedFormat = new VulkanNative.VkSurfaceFormat
            {
                format = VkFormatR8G8B8A8Unorm,
                colorSpace = VulkanNative.ColorSpaceSrgbNonlinear
            };
            supportsSdr = true;
        }
        bool supportsHdr10 = _swapchainColorspaceEnabled &&
            (capabilities.supportedUsageFlags & VulkanNative.ImageColorAttachment) != 0 &&
            TryFindSurfaceFormat(formats, formatCount, VkFormatA2B10G10R10Unorm,
                VulkanNative.ColorSpaceHdr10St2084, out _);
        bool supportsScRgb = _swapchainColorspaceEnabled &&
            (capabilities.supportedUsageFlags & VulkanNative.ImageColorAttachment) != 0 &&
            TryFindSurfaceFormat(formats, formatCount, VkFormatR16G16B16A16Sfloat,
                VulkanNative.ColorSpaceExtendedSrgbLinear, out _);
        _displayOutputCapabilities = new RHIDisplayOutputCapabilities(supportsSdr, supportsHdr10, supportsScRgb);

        const int modePreferenceCount = 3;
        Span<RHIDisplayOutputMode> modePreference = stackalloc RHIDisplayOutputMode[modePreferenceCount];
        if (_requestedDisplayOutputMode == RHIDisplayOutputMode.Hdr10Pq)
        {
            modePreference[0] = RHIDisplayOutputMode.Hdr10Pq;
            modePreference[1] = RHIDisplayOutputMode.ScRgb;
            modePreference[2] = RHIDisplayOutputMode.SdrSrgb;
        }
        else if (_requestedDisplayOutputMode == RHIDisplayOutputMode.ScRgb)
        {
            modePreference[0] = RHIDisplayOutputMode.ScRgb;
            modePreference[1] = RHIDisplayOutputMode.Hdr10Pq;
            modePreference[2] = RHIDisplayOutputMode.SdrSrgb;
        }
        else
        {
            modePreference[0] = RHIDisplayOutputMode.SdrSrgb;
            modePreference[1] = RHIDisplayOutputMode.ScRgb;
            modePreference[2] = RHIDisplayOutputMode.Hdr10Pq;
        }

        bool foundOutput = false;
        for (int index = 0; index < modePreference.Length; index++)
        {
            RHIDisplayOutputMode candidate = modePreference[index];
            bool supported = candidate switch
            {
                RHIDisplayOutputMode.SdrSrgb => supportsSdr,
                RHIDisplayOutputMode.Hdr10Pq => supportsHdr10,
                RHIDisplayOutputMode.ScRgb => supportsScRgb,
                _ => false
            };
            if (!supported)
            {
                continue;
            }

            bool found = candidate switch
            {
                RHIDisplayOutputMode.Hdr10Pq => TryFindSurfaceFormat(formats, formatCount,
                    VkFormatA2B10G10R10Unorm, VulkanNative.ColorSpaceHdr10St2084, out selectedFormat),
                RHIDisplayOutputMode.ScRgb => TryFindSurfaceFormat(formats, formatCount,
                    VkFormatR16G16B16A16Sfloat, VulkanNative.ColorSpaceExtendedSrgbLinear, out selectedFormat),
                _ => TryFindSdrSurfaceFormat(formats, formatCount, out selectedFormat)
            };
            if (found)
            {
                selectedMode = candidate;
                foundOutput = true;
                break;
            }
        }
        if (!foundOutput)
        {
            throw new NotSupportedException("The Vulkan surface exposes no supported SDR, HDR10, or scRGB format.");
        }

        bool needsBlit = selectedMode == RHIDisplayOutputMode.SdrSrgb &&
            selectedFormat.format != VkFormatR8G8B8A8Unorm;
        if (needsBlit && _vk.CmdBlitImage == null)
        {
            throw new NotSupportedException("The Vulkan device does not expose vkCmdBlitImage required by the selected swapchain format.");
        }

        uint imageUsage = needsBlit ? VulkanNative.ImageTransferDst : VulkanNative.ImageColorAttachment;
        if (!needsBlit && (capabilities.supportedUsageFlags & VulkanNative.ImageTransferDst) != 0)
        {
            imageUsage |= VulkanNative.ImageTransferDst;
        }

        if ((capabilities.supportedUsageFlags & imageUsage) != imageUsage)
        {
            throw new NotSupportedException(needsBlit
                ? "The Vulkan surface does not support transfer-destination swapchain images."
                : "The Vulkan surface does not support color-attachment swapchain images.");
        }

        uint presentModeCount = 0;
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfacePresentModes(_vk.PhysicalDevice, _surface, &presentModeCount, null),
            "vkGetPhysicalDeviceSurfacePresentModesKHR(count)");
        uint* presentModes = stackalloc uint[(int)Math.Max(1, presentModeCount)];
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfacePresentModes(_vk.PhysicalDevice, _surface, &presentModeCount, presentModes),
            "vkGetPhysicalDeviceSurfacePresentModesKHR");
        uint presentMode = 2;
        if (!_swapchainVsync)
        {
            bool mailbox = false;
            bool immediate = false;
            for (uint index = 0; index < presentModeCount; index++)
            {
                mailbox |= presentModes[index] == 1;
                immediate |= presentModes[index] == 0;
            }

            presentMode = mailbox ? 1u : immediate ? 0u : 2u;
        }

        VulkanNative.VkExtent2D extent = capabilities.currentExtent.width != uint.MaxValue
            ? capabilities.currentExtent
            : new VulkanNative.VkExtent2D
            {
                width = Math.Clamp(requestedWidth, capabilities.minImageExtent.width, capabilities.maxImageExtent.width),
                height = Math.Clamp(requestedHeight, capabilities.minImageExtent.height, capabilities.maxImageExtent.height)
            };
        if (extent.width == 0 || extent.height == 0)
        {
            _swapchainSuspended = true;
            _swapchainNeedsRecreate = true;
            _acquiredBackBuffer = RHITextureHandle.Invalid;
            return;
        }

        WaitIdle();
        uint imageCount = capabilities.minImageCount + 1;
        if (capabilities.maxImageCount > 0)
        {
            imageCount = Math.Min(imageCount, capabilities.maxImageCount);
        }

        uint compositeAlpha = (capabilities.supportedCompositeAlpha & 1) != 0 ? 1u
            : (capabilities.supportedCompositeAlpha & 2) != 0 ? 2u
            : (capabilities.supportedCompositeAlpha & 4) != 0 ? 4u
            : (capabilities.supportedCompositeAlpha & 8) != 0 ? 8u
            : throw new NotSupportedException("The Vulkan surface reports no supported composite-alpha mode.");
        VulkanNative.VkSwapchainCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureSwapchainCreateInfo,
            surface = _surface,
            minImageCount = imageCount,
            imageFormat = selectedFormat.format,
            imageColorSpace = selectedFormat.colorSpace,
            imageExtent = extent,
            imageArrayLayers = 1,
            imageUsage = imageUsage,
            imageSharingMode = VulkanNative.SharingExclusive,
            preTransform = capabilities.currentTransform,
            compositeAlpha = compositeAlpha,
            presentMode = presentMode,
            clipped = 1,
            oldSwapchain = _swapchain
        };
        ulong newSwapchain = 0;
        VulkanNative.Check(_vk.CreateSwapchain(_vk.Device, &createInfo, null, &newSwapchain), "vkCreateSwapchainKHR");
        List<RHITextureHandle> newTextures = [];
        List<ulong> newRenderFinishedSemaphores = [];
        try
        {
            uint swapchainImageCount = 0;
            VulkanNative.Check(_vk.GetSwapchainImages(_vk.Device, newSwapchain, &swapchainImageCount, null), "vkGetSwapchainImagesKHR(count)");
            if (swapchainImageCount == 0)
            {
                throw new InvalidOperationException("The Vulkan swapchain contains no images.");
            }

            for (uint index = 0; index < swapchainImageCount; index++)
            {
                VulkanNative.VkSemaphoreCreateInfo semaphoreInfo = new()
                {
                    sType = VulkanNative.StructureSemaphoreCreateInfo
                };
                ulong semaphore = 0;
                VulkanNative.Check(
                    _vk.CreateSemaphore(_vk.Device, &semaphoreInfo, null, &semaphore),
                    "vkCreateSemaphore(render-finished)");
                newRenderFinishedSemaphores.Add(semaphore);
            }

            ulong* images = stackalloc ulong[(int)swapchainImageCount];
            VulkanNative.Check(_vk.GetSwapchainImages(_vk.Device, newSwapchain, &swapchainImageCount, images), "vkGetSwapchainImagesKHR");
            for (uint index = 0; index < swapchainImageCount; index++)
            {
                VulkanNative.VkImageViewCreateInfo viewInfo = new()
                {
                    sType = VulkanNative.StructureImageViewCreateInfo,
                    image = images[index],
                    viewType = VulkanNative.ImageViewType2D,
                    format = selectedFormat.format,
                    componentR = VulkanNative.ComponentSwizzleIdentity,
                    componentG = VulkanNative.ComponentSwizzleIdentity,
                    componentB = VulkanNative.ComponentSwizzleIdentity,
                    componentA = VulkanNative.ComponentSwizzleIdentity,
                    subresourceRange = new VulkanNative.VkImageSubresourceRange
                    {
                        aspectMask = VulkanNative.ImageAspectColor,
                        levelCount = 1,
                        layerCount = 1
                    }
                };
                ulong view = 0;
                ulong attachmentView = 0;
                VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &view), "vkCreateImageView(swapchain)");
                try
                {
                    VulkanNative.Check(_vk.CreateImageView(_vk.Device, &viewInfo, null, &attachmentView), "vkCreateImageView(swapchain-attachment)");
                    uint id = _nextTextureId++;
                    _textures.Add(id, new TextureResource(
                        images[index],
                        null,
                        view,
                        attachmentView,
                        extent.width,
                        extent.height,
                        ToRHIFormat(selectedFormat.format),
                        imageUsage,
                        1,
                        1));
                    newTextures.Add(new RHITextureHandle(id));
                }
                catch
                {
                    if (attachmentView != 0)
                    {
                        _vk.DestroyImageView(_vk.Device, attachmentView, null);
                    }

                    if (view != 0)
                    {
                        _vk.DestroyImageView(_vk.Device, view, null);
                    }

                    throw;
                }
            }
        }
        catch
        {
            foreach (RHITextureHandle texture in newTextures)
            {
                if (_textures.Remove(texture.Value, out TextureResource? resource))
                {
                    ReleaseTexture(resource);
                }
            }

            foreach (ulong semaphore in newRenderFinishedSemaphores)
            {
                _vk.DestroySemaphore(_vk.Device, semaphore, null);
            }

            _vk.DestroySwapchain(_vk.Device, newSwapchain, null);
            throw;
        }

        foreach (RHITextureHandle texture in _swapchainTextures)
        {
            if (_textures.Remove(texture.Value, out TextureResource? resource))
            {
                ReleaseTexture(resource);
            }
        }

        if (_swapchain != 0)
        {
            _vk.DestroySwapchain(_vk.Device, _swapchain, null);
        }

        DestroyRenderFinishedSemaphores();
        _swapchain = newSwapchain;
        _swapchainTextures.Clear();
        _swapchainTextures.AddRange(newTextures);
        _renderFinishedSemaphores.AddRange(newRenderFinishedSemaphores);

        _swapchainWidth = extent.width;
        _swapchainHeight = extent.height;
        _swapchainPreTransform = capabilities.currentTransform;
        _swapchainNeedsBlit = needsBlit;
        _actualDisplayOutputMode = selectedMode;
        _backBufferFormat = needsBlit ? RHIFormat.R8G8B8A8_UNorm : ToRHIFormat(selectedFormat.format);
        _swapchainSuspended = false;
        _swapchainNeedsRecreate = false;
        _acquiredBackBuffer = RHITextureHandle.Invalid;
        if (needsBlit)
        {
            TextureResource backBuffer = GetTexture(_offscreenTexture);
            if (backBuffer.Width != extent.width || backBuffer.Height != extent.height)
            {
                ResizeOffscreenTarget(extent.width, extent.height);
            }
        }

        EnsureFrameSemaphores();
    }

    private static bool TryFindSurfaceFormat(
        VulkanNative.VkSurfaceFormat* formats,
        uint count,
        uint format,
        uint colorSpace,
        out VulkanNative.VkSurfaceFormat selected)
    {
        for (uint index = 0; index < count; index++)
        {
            if (formats[index].format == format && formats[index].colorSpace == colorSpace)
            {
                selected = formats[index];
                return true;
            }
        }
        selected = default;
        return false;
    }

    private static bool TryFindSdrSurfaceFormat(
        VulkanNative.VkSurfaceFormat* formats,
        uint count,
        out VulkanNative.VkSurfaceFormat selected)
    {
        if (count == 1 && formats[0].format == 0 &&
            formats[0].colorSpace == VulkanNative.ColorSpaceSrgbNonlinear)
        {
            selected = new VulkanNative.VkSurfaceFormat
            {
                format = VkFormatR8G8B8A8Unorm,
                colorSpace = VulkanNative.ColorSpaceSrgbNonlinear
            };
            return true;
        }
        return TryFindSurfaceFormat(formats, count, VkFormatR8G8B8A8Unorm,
                   VulkanNative.ColorSpaceSrgbNonlinear, out selected) ||
            TryFindSurfaceFormat(formats, count, VkFormatB8G8R8A8Unorm,
                VulkanNative.ColorSpaceSrgbNonlinear, out selected) ||
            TryFindSurfaceFormat(formats, count, VkFormatR8G8B8A8Srgb,
                VulkanNative.ColorSpaceSrgbNonlinear, out selected);
    }

    private void EnsureFrameSemaphores()
    {
        if (!HasSwapChain)
        {
            return;
        }

        if (_vk.CreateSemaphore == null)
        {
            throw new NotSupportedException("The Vulkan device does not support semaphores required by VK_KHR_swapchain.");
        }

        foreach (FrameSlot slot in _frameSlots)
        {
            if (slot.AcquireSemaphore == 0)
            {
                VulkanNative.VkSemaphoreCreateInfo semaphoreInfo = new()
                {
                    sType = VulkanNative.StructureSemaphoreCreateInfo
                };
                ulong acquireSemaphore = 0;
                VulkanNative.Check(_vk.CreateSemaphore(_vk.Device, &semaphoreInfo, null, &acquireSemaphore), "vkCreateSemaphore(acquire)");
                slot.AcquireSemaphore = acquireSemaphore;
            }
        }
    }

    private void DestroyRenderFinishedSemaphores()
    {
        if (_vk.DestroySemaphore != null)
        {
            foreach (ulong semaphore in _renderFinishedSemaphores)
            {
                _vk.DestroySemaphore(_vk.Device, semaphore, null);
            }
        }

        _renderFinishedSemaphores.Clear();
    }

    private bool IsSurfaceConfigurationChanged()
    {
        if (_surface == 0 || _vk.GetPhysicalDeviceSurfaceCapabilities == null)
        {
            return false;
        }

        VulkanNative.VkSurfaceCapabilities capabilities = default;
        VulkanNative.Check(
            _vk.GetPhysicalDeviceSurfaceCapabilities(_vk.PhysicalDevice, _surface, &capabilities),
            "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        uint width = capabilities.currentExtent.width != uint.MaxValue
            ? capabilities.currentExtent.width
            : Math.Clamp(_swapchainWidth, capabilities.minImageExtent.width, capabilities.maxImageExtent.width);
        uint height = capabilities.currentExtent.height != uint.MaxValue
            ? capabilities.currentExtent.height
            : Math.Clamp(_swapchainHeight, capabilities.minImageExtent.height, capabilities.maxImageExtent.height);
        return width != _swapchainWidth || height != _swapchainHeight || capabilities.currentTransform != _swapchainPreTransform;
    }

    private void DestroySwapChainResources()
    {
        foreach (RHITextureHandle texture in _swapchainTextures)
        {
            if (_textures.Remove(texture.Value, out TextureResource? resource))
            {
                ReleaseTexture(resource);
            }
        }

        _swapchainTextures.Clear();
        DestroyRenderFinishedSemaphores();
        if (_swapchain != 0)
        {
            _vk.DestroySwapchain(_vk.Device, _swapchain, null);
            _swapchain = 0;
        }

        _acquiredBackBuffer = RHITextureHandle.Invalid;
        foreach (FrameSlot slot in _frameSlots)
        {
            slot.ImageAcquired = false;
            slot.AcquireWaitSubmitted = false;
        }
        _swapchainNeedsBlit = false;
        _swapchainSuspended = false;
        _swapchainNeedsRecreate = false;
    }

    private static RHIFormat ToRHIFormat(uint format) => format switch
    {
        VkFormatR8G8B8A8Unorm => RHIFormat.R8G8B8A8_UNorm,
        VkFormatB8G8R8A8Unorm => RHIFormat.B8G8R8A8_UNorm,
        VkFormatR8G8B8A8Srgb => RHIFormat.R8G8B8A8_UNorm_Srgb,
        VkFormatA2B10G10R10Unorm => RHIFormat.R10G10B10A2_UNorm,
        VkFormatR16G16B16A16Sfloat => RHIFormat.R16G16B16A16_Float,
        _ => throw new NotSupportedException($"Vulkan swapchain format {format} is not supported.")
    };

    internal static uint GetImageAspectMaskForCommand(RHIFormat format) => GetImageAspectMask(format);

    internal static uint GetDefaultTextureLayout(TextureResource texture)
    {
        if ((texture.Usage & VulkanNative.ImageSampled) != 0)
        {
            return VulkanNative.ImageLayoutShaderReadOnly;
        }

        if ((texture.Usage & VulkanNative.ImageDepthStencilAttachment) != 0)
        {
            return VulkanNative.ImageLayoutDepthStencilAttachment;
        }

        if ((texture.Usage & VulkanNative.ImageColorAttachment) != 0)
        {
            return VulkanNative.ImageLayoutColorAttachment;
        }

        return VulkanNative.ImageLayoutGeneral;
    }

    internal void RecordBufferTransition(
        nint commandBuffer,
        BufferResource buffer,
        ulong sourceStage,
        ulong sourceAccess,
        ulong destinationStage,
        ulong destinationAccess)
    {
        VulkanNative.VkBufferMemoryBarrier2 barrier = new()
        {
            sType = VulkanNative.StructureBufferMemoryBarrier2,
            srcStageMask = sourceStage,
            srcAccessMask = sourceAccess,
            dstStageMask = destinationStage,
            dstAccessMask = destinationAccess,
            srcQueueFamilyIndex = uint.MaxValue,
            dstQueueFamilyIndex = uint.MaxValue,
            buffer = buffer.Buffer,
            size = buffer.Size
        };
        VulkanNative.VkDependencyInfo dependency = new()
        {
            sType = VulkanNative.StructureDependencyInfo,
            bufferMemoryBarrierCount = 1,
            pBufferMemoryBarriers = &barrier
        };
        _vk.CmdPipelineBarrier2(commandBuffer, &dependency);
    }

    internal uint AllocateRootConstants(ReadOnlySpan<uint> values)
    {
        if (values.Length > VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint))
        {
            throw new ArgumentOutOfRangeException(nameof(values), "Root constants are limited to 40 DWORDs (160 bytes).");
        }

        lock (_frameAllocationSync)
        {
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
            FlushMappedMemory(_rootConstantsResource);
            slot.RootCursor = offset + (ulong)VulkanBindingAbi.RootConstantsSizeBytes;
            return checked((uint)offset);
        }
    }

    internal void RecordImageBarrier(nint commandBuffer, TextureResource texture, uint newLayout)
    {
        if (texture.UploadPending && _frameActive)
        {
            // Uploads run in their own earlier submission, so their layout changes must precede this command buffer's.
            SubmitPendingUploads(_frameSlots[_currentFrameSlot]);
        }

        uint oldLayout = texture.Layout;
        // Dynamic rendering's STORE followed by LOAD needs a memory dependency even
        // when successive passes (e.g. geometry and outlines) keep the same layout.
        if (oldLayout == newLayout && newLayout is not
            (VulkanNative.ImageLayoutColorAttachment or VulkanNative.ImageLayoutDepthStencilAttachment))
        {
            return;
        }

        (ulong sourceStage, ulong sourceAccess) = GetImageState(oldLayout, texture.Format);
        (ulong destinationStage, ulong destinationAccess) = GetImageState(newLayout, texture.Format);
        if (oldLayout == VulkanNative.ImageLayoutPresent)
        {
            sourceStage = VulkanNative.PipelineStage2ColorOutput;
        }

        if (newLayout == VulkanNative.ImageLayoutPresent)
        {
            destinationStage = VulkanNative.PipelineStage2BottomOfPipe;
        }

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
                aspectMask = GetImageAspectMask(texture.Format),
                levelCount = texture.MipLevels,
                layerCount = texture.ArraySize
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

    internal void RecordBindRootSet(nint commandBuffer, uint dynamicOffset, ulong descriptorSet, uint pipelineBindPoint)
    {
        ulong layout = _rootPipelineLayout;
        ulong* descriptorSets = stackalloc ulong[3] { descriptorSet, _bindlessSampledDescriptorSet, _bindlessUavDescriptorSet };
        _vk.CmdBindDescriptorSets(commandBuffer, pipelineBindPoint, layout, 0, 3, descriptorSets, 1, &dynamicOffset);
    }

    internal ProfileQuery BeginProfileScope(nint commandBuffer, RHIQueueType queue, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        FrameSlot slot = GetCurrentFrameSlot();
        if (slot.QueryPool == 0 || !SupportsTimestamps(queue))
        {
            return new ProfileQuery(name, uint.MaxValue, queue);
        }

        int queryIndex = Interlocked.Increment(ref slot.NextProfileQueryIndex) - 1;
        if (queryIndex >= MaxGpuPassScopes)
        {
            return new ProfileQuery(name, uint.MaxValue, queue);
        }

        uint startQuery = 2 + (uint)(queryIndex * 2);
        _vk.CmdWriteTimestamp2(commandBuffer, VulkanNative.PipelineStage2AllCommands, slot.QueryPool, startQuery);
        return new ProfileQuery(name, startQuery, queue);
    }

    internal void EndProfileScope(nint commandBuffer, ProfileQuery query)
    {
        if (query.StartQuery != uint.MaxValue)
        {
            FrameSlot slot = GetCurrentFrameSlot();
            _vk.CmdWriteTimestamp2(commandBuffer, VulkanNative.PipelineStage2AllCommands, slot.QueryPool, query.StartQuery + 1);
        }
    }

    internal BindlessDescriptorIndex GetOrAssignBufferBindlessIndex(BufferResource buffer)
    {
        lock (_bindlessSync)
        {
            return GetOrAssignBufferBindlessIndexLocked(buffer);
        }
    }

    private BindlessDescriptorIndex GetOrAssignBufferBindlessIndexLocked(BufferResource buffer)
    {
        EnsureBindlessAvailable();
        if (buffer.BindlessIndex == uint.MaxValue)
        {
            uint index = AllocateBindlessIndex();
            buffer.BindlessIndex = index;
            VulkanNative.VkDescriptorBufferInfo bufferInfo = new() { buffer = buffer.Buffer, range = buffer.Size };
            VulkanNative.VkWriteDescriptorSet write = new()
            {
                sType = VulkanNative.StructureWriteDescriptorSet,
                dstSet = _bindlessSampledDescriptorSet,
                dstBinding = VulkanBindingAbi.BindlessStructuredBufferBinding,
                dstArrayElement = index,
                descriptorCount = 1,
                descriptorType = VulkanNative.DescriptorStorageBuffer,
                pBufferInfo = &bufferInfo
            };
            _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
        }

        return new BindlessDescriptorIndex(buffer.BindlessIndex);
    }

    internal BindlessDescriptorIndex GetOrAssignTextureBindlessIndex(TextureResource texture, bool unorderedAccess = false)
    {
        lock (_bindlessSync)
        {
            return GetOrAssignTextureBindlessIndexLocked(texture, unorderedAccess);
        }
    }

    private BindlessDescriptorIndex GetOrAssignTextureBindlessIndexLocked(TextureResource texture, bool unorderedAccess)
    {
        EnsureBindlessAvailable();
        if (unorderedAccess)
        {
            if ((texture.Usage & VulkanNative.ImageStorage) == 0)
            {
                throw new InvalidOperationException("The texture was not created for unordered access.");
            }

            if (texture.BindlessUavIndex == uint.MaxValue)
            {
                uint index = AllocateBindlessIndex();
                texture.BindlessUavIndex = index;
                VulkanNative.VkDescriptorImageInfo imageInfo = new()
                {
                    imageView = texture.View,
                    imageLayout = VulkanNative.ImageLayoutGeneral
                };
                VulkanNative.VkWriteDescriptorSet write = new()
                {
                    sType = VulkanNative.StructureWriteDescriptorSet,
                    dstSet = _bindlessUavDescriptorSet,
                    dstBinding = VulkanBindingAbi.BindlessUavBinding,
                    dstArrayElement = index,
                    descriptorCount = 1,
                    descriptorType = VulkanNative.DescriptorStorageImage,
                    pImageInfo = &imageInfo
                };
                _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
            }

            return new BindlessDescriptorIndex(texture.BindlessUavIndex);
        }

        if ((texture.Usage & VulkanNative.ImageSampled) == 0)
        {
            throw new InvalidOperationException("The texture was not created for shader-resource access.");
        }

        if (texture.BindlessIndex == uint.MaxValue)
        {
            uint index = AllocateBindlessIndex();
            texture.BindlessIndex = index;
            uint binding = IsUnsignedFormat(texture.Format)
                ? VulkanBindingAbi.BindlessUintTextureBinding
                : VulkanBindingAbi.BindlessFloatTextureBinding;
            VulkanNative.VkDescriptorImageInfo imageInfo = new()
            {
                imageView = texture.View,
                imageLayout = VulkanNative.ImageLayoutShaderReadOnly
            };
            VulkanNative.VkWriteDescriptorSet write = new()
            {
                sType = VulkanNative.StructureWriteDescriptorSet,
                dstSet = _bindlessSampledDescriptorSet,
                dstBinding = binding,
                dstArrayElement = index,
                descriptorCount = 1,
                descriptorType = VulkanNative.DescriptorSampledImage,
                pImageInfo = &imageInfo
            };
            _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
        }

        return new BindlessDescriptorIndex(texture.BindlessIndex);
    }

    private uint AllocateBindlessIndex()
    {
        if (_freeBindlessIndices.TryDequeue(out uint index))
        {
            return index;
        }

        if (_nextBindlessIndex >= _bindlessDescriptorCapacity)
        {
            throw new InvalidOperationException("The Vulkan bindless descriptor table is full.");
        }

        return _nextBindlessIndex++;
    }

    private void EnsureBindlessAvailable()
    {
        if (!SupportsDescriptorIndexing || _bindlessDescriptorCapacity == 0)
        {
            throw new NotSupportedException("The selected Vulkan device does not support ABI v1 bindless descriptor indexing.");
        }
    }

    private void QueueBufferUpload(BufferResource target, ulong destinationOffset, ReadOnlySpan<byte> bytes)
    {
        if (_frameActive)
        {
            StageUpload(_frameSlots[_currentFrameSlot], new PendingUpload(target, null, bytes.ToArray(), destinationOffset, 0, 0, 0, 0, 0));
        }
        else
        {
            _uploadsBeforeFrame.Add(new PendingUpload(target, null, bytes.ToArray(), destinationOffset, 0, 0, 0, 0, 0));
        }
    }

    private void QueueTextureUpload(TextureResource target, byte[] bytes, uint x, uint y, uint width, uint height, uint mipLevel)
    {
        PendingUpload upload = new(null, target, bytes, 0, x, y, width, height, mipLevel);
        if (_frameActive)
        {
            StageUpload(_frameSlots[_currentFrameSlot], upload);
        }
        else
        {
            _uploadsBeforeFrame.Add(upload);
        }
    }

    private void StageUpload(FrameSlot slot, PendingUpload upload)
    {
        BufferResource staging = slot.StagingOverflow ?? slot.StagingBuffer
            ?? throw new InvalidOperationException("The Vulkan frame staging ring is not initialized.");
        ulong offset = AlignUp(slot.StagingCursor, 16);
        ulong length = (ulong)upload.Data.Length;
        if (length > staging.Size || offset > staging.Size - length)
        {
            // Keep earlier copy sources alive. The frame fence retires overflow pages,
            // so a large first-use upload doesn't permanently grow every frame slot.
            var page = CreateBuffer(new RHIBufferDesc(
                Math.Max(StagingRingBytesPerFrame, length), RHIBufferUsage.CopySrc,
                RHIHeapType.Upload, DebugName: "VulkanFrameUploadOverflow"));
            staging = slot.StagingOverflow = GetBuffer(page);
            slot.StagingPages.Add(page);
            offset = 0;
        }

        upload.Data.AsSpan().CopyTo(new Span<byte>((byte*)staging.Mapped + offset, upload.Data.Length));
        FlushMappedMemory(staging);
        upload.StagingSource = staging.Buffer;
        upload.StagingOffset = offset;
        if (upload.Texture is { } texture)
        {
            texture.UploadPending = true;
        }
        slot.StagingCursor = offset + length;
        slot.Uploads.Add(upload);
    }

    private void SubmitCommandBuffer(nint commandBuffer, string operation)
    {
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
        QueueSubmit(_queue, &submitInfo, 0, operation);
    }

    private void FlushMappedMemory(BufferResource resource)
    {
        if (resource.Mapped == null || (resource.MemoryFlags & VulkanNative.MemoryHostCoherent) != 0)
        {
            return;
        }

        VulkanNative.VkMappedMemoryRange range = new()
        {
            sType = VulkanNative.StructureMappedMemoryRange,
            memory = resource.Allocation.Memory,
            offset = resource.Allocation.Offset,
            size = resource.Allocation.Size
        };
        VulkanNative.Check(_vk.FlushMappedMemoryRanges(_vk.Device, 1, &range), "vkFlushMappedMemoryRanges");
    }

    private void InvalidateMappedMemory(BufferResource resource)
    {
        if (resource.Mapped == null || (resource.MemoryFlags & VulkanNative.MemoryHostCoherent) != 0)
        {
            return;
        }

        VulkanNative.VkMappedMemoryRange range = new()
        {
            sType = VulkanNative.StructureMappedMemoryRange,
            memory = resource.Allocation.Memory,
            offset = resource.Allocation.Offset,
            size = resource.Allocation.Size
        };
        VulkanNative.Check(_vk.InvalidateMappedMemoryRanges(_vk.Device, 1, &range), "vkInvalidateMappedMemoryRanges");
    }

    private void SubmitPendingUploads(FrameSlot slot)
    {
        if (slot.Uploads.Count == 0)
        {
            return;
        }

        nint commandBuffer = AllocateFrameCommandBuffer(slot);
        VulkanNative.VkCommandBufferBeginInfo beginInfo = CommandBufferBeginInfo;
        VulkanNative.Check(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "vkBeginCommandBuffer(upload)");
        VulkanNative.VkMemoryBarrier2 preCopyBarrier = new()
        {
            sType = VulkanNative.StructureMemoryBarrier2,
            srcStageMask = VulkanNative.PipelineStage2AllCommands,
            srcAccessMask = VulkanNative.Access2MemoryRead | VulkanNative.Access2MemoryWrite,
            dstStageMask = VulkanNative.PipelineStage2Transfer,
            dstAccessMask = VulkanNative.Access2TransferWrite
        };
        VulkanNative.VkDependencyInfo preCopyDependency = new()
        {
            sType = VulkanNative.StructureDependencyInfo,
            memoryBarrierCount = 1,
            pMemoryBarriers = &preCopyBarrier
        };
        _vk.CmdPipelineBarrier2(commandBuffer, &preCopyDependency);
        bool hasPreviousBufferCopy = false;
        foreach (PendingUpload upload in slot.Uploads)
        {
            if (upload.Buffer is { } buffer)
            {
                if (hasPreviousBufferCopy)
                {
                    VulkanNative.VkMemoryBarrier2 copyOrderingBarrier = new()
                    {
                        sType = VulkanNative.StructureMemoryBarrier2,
                        srcStageMask = VulkanNative.PipelineStage2Transfer,
                        srcAccessMask = VulkanNative.Access2TransferWrite,
                        dstStageMask = VulkanNative.PipelineStage2Transfer,
                        dstAccessMask = VulkanNative.Access2TransferWrite
                    };
                    VulkanNative.VkDependencyInfo copyOrderingDependency = new()
                    {
                        sType = VulkanNative.StructureDependencyInfo,
                        memoryBarrierCount = 1,
                        pMemoryBarriers = &copyOrderingBarrier
                    };
                    _vk.CmdPipelineBarrier2(commandBuffer, &copyOrderingDependency);
                }

                VulkanNative.VkBufferCopy copy = new()
                {
                    srcOffset = upload.StagingOffset,
                    dstOffset = upload.DestinationOffset,
                    size = (ulong)upload.Data.Length
                };
                _vk.CmdCopyBuffer(commandBuffer, upload.StagingSource, buffer.Buffer, 1, &copy);
                RecordBufferBarrier(commandBuffer, buffer, VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferWrite);
                hasPreviousBufferCopy = true;
            }
            else if (upload.Texture is { } texture)
            {
                texture.UploadPending = false;
                RecordImageBarrier(commandBuffer, texture, VulkanNative.ImageLayoutTransferDst);
                VulkanNative.VkBufferImageCopy copy = new()
                {
                    bufferOffset = upload.StagingOffset,
                    aspectMask = GetImageAspectMask(texture.Format),
                    mipLevel = upload.MipLevel,
                    layerCount = 1,
                    imageOffsetX = checked((int)upload.X),
                    imageOffsetY = checked((int)upload.Y),
                    imageExtentWidth = upload.Width,
                    imageExtentHeight = upload.Height,
                    imageExtentDepth = 1
                };
                _vk.CmdCopyBufferToImage(
                    commandBuffer,
                    upload.StagingSource,
                    texture.Image,
                    VulkanNative.ImageLayoutTransferDst,
                    1,
                    &copy);
                uint finalLayout = (texture.Usage & VulkanNative.ImageSampled) != 0
                    ? VulkanNative.ImageLayoutShaderReadOnly
                    : (texture.Usage & VulkanNative.ImageDepthStencilAttachment) != 0
                        ? VulkanNative.ImageLayoutDepthStencilAttachment
                        : (texture.Usage & VulkanNative.ImageColorAttachment) != 0
                            ? VulkanNative.ImageLayoutColorAttachment
                            : VulkanNative.ImageLayoutGeneral;
                RecordImageBarrier(commandBuffer, texture, finalLayout);
            }
        }

        VulkanNative.Check(_vk.EndCommandBuffer(commandBuffer), "vkEndCommandBuffer(upload)");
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
        QueueSubmit(_queue, &submitInfo, 0, "vkQueueSubmit2(upload)");
        slot.Uploads.Clear();
    }

    private void QueueSubmit(nint queue, VulkanNative.VkSubmitInfo2* submitInfo, ulong fence, string operation)
    {
        lock (_queueSubmitSync)
        {
            if (_trace is not null)
            {
                ulong wait = submitInfo->waitSemaphoreInfoCount == 0 ? 0 : submitInfo->pWaitSemaphoreInfos[0].semaphore;
                ulong signal = submitInfo->signalSemaphoreInfoCount == 0 ? 0 : submitInfo->pSignalSemaphoreInfos[0].semaphore;
                _trace.Write(_frameIndex, _currentFrameSlot, operation, queue, fence, wait, signal);
                if (submitInfo->waitSemaphoreInfoCount > 1)
                {
                    _trace.Write(_frameIndex, _currentFrameSlot, "additional-wait", queue,
                        wait: submitInfo->pWaitSemaphoreInfos[1].semaphore);
                }
            }
            int result = _vk.QueueSubmit2(queue, 1, submitInfo, fence);
            _trace?.Write(_frameIndex, _currentFrameSlot, "submit-return", queue, fence, result: result);
            VulkanNative.Check(result, operation);
        }
    }

    private nint AllocateFrameCommandBuffer(FrameSlot slot)
    {
        if (slot.CommandBuffersIssued >= MaxFrameCommandBuffers)
        {
            throw new InvalidOperationException("The per-frame Vulkan command-buffer pool is exhausted.");
        }

        if (slot.CommandBuffersIssued == slot.CommandBuffers.Count)
        {
            VulkanNative.VkCommandBufferAllocateInfo allocationInfo = new()
            {
                sType = VulkanNative.StructureCommandBufferAllocateInfo,
                commandPool = slot.CommandPool,
                level = VulkanNative.CommandBufferLevelPrimary,
                commandBufferCount = 1
            };
            nint commandBuffer = 0;
            VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocationInfo, &commandBuffer), "vkAllocateCommandBuffers(frame)");
            slot.CommandBuffers.Add(commandBuffer);
        }

        return slot.CommandBuffers[slot.CommandBuffersIssued++];
    }

    private FrameCommandWorker GetFrameCommandWorker(FrameSlot slot, int order)
    {
        while (slot.CommandWorkers.Count <= order)
        {
            VulkanNative.VkCommandPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureCommandPoolCreateInfo,
                flags = VulkanNative.CommandPoolResetCommandBuffer,
                queueFamilyIndex = _queueFamilyIndex
            };
            ulong pool = 0;
            VulkanNative.Check(_vk.CreateCommandPool(_vk.Device, &poolInfo, null, &pool), "vkCreateCommandPool(worker)");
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
                VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocationInfo, &commandBuffer), "vkAllocateCommandBuffers(worker)");
                slot.CommandWorkers.Add(new FrameCommandWorker(pool, commandBuffer));
            }
            catch
            {
                _vk.DestroyCommandPool(_vk.Device, pool, null);
                throw;
            }
        }
        return slot.CommandWorkers[order];
    }

    private ulong GetCrossQueueSemaphore(FrameSlot slot, bool computeToGraphics)
    {
        List<ulong> semaphores = computeToGraphics
            ? slot.ComputeToGraphicsSemaphores
            : slot.GraphicsToComputeSemaphores;
        int index = computeToGraphics
            ? slot.ComputeToGraphicsSemaphoreIndex
            : slot.GraphicsToComputeSemaphoreIndex;
        if (index == semaphores.Count)
        {
            VulkanNative.VkSemaphoreCreateInfo createInfo = new()
            {
                sType = VulkanNative.StructureSemaphoreCreateInfo
            };
            ulong semaphore = 0;
            VulkanNative.Check(_vk.CreateSemaphore(_vk.Device, &createInfo, null, &semaphore), "vkCreateSemaphore(queue-sync)");
            semaphores.Add(semaphore);
        }
        if (computeToGraphics)
        {
            slot.ComputeToGraphicsSemaphoreIndex = index + 1;
        }
        else
        {
            slot.GraphicsToComputeSemaphoreIndex = index + 1;
        }
        return semaphores[index];
    }

    private void RecordBufferBarrier(nint commandBuffer, BufferResource buffer, ulong sourceStage, ulong sourceAccess)
    {
        VulkanNative.VkBufferMemoryBarrier2 barrier = new()
        {
            sType = VulkanNative.StructureBufferMemoryBarrier2,
            srcStageMask = sourceStage,
            srcAccessMask = sourceAccess,
            dstStageMask = VulkanNative.PipelineStage2AllCommands,
            dstAccessMask = VulkanNative.Access2MemoryRead | VulkanNative.Access2MemoryWrite,
            srcQueueFamilyIndex = uint.MaxValue,
            dstQueueFamilyIndex = uint.MaxValue,
            buffer = buffer.Buffer,
            size = buffer.Size
        };
        VulkanNative.VkDependencyInfo dependency = new()
        {
            sType = VulkanNative.StructureDependencyInfo,
            bufferMemoryBarrierCount = 1,
            pBufferMemoryBarriers = &barrier
        };
        _vk.CmdPipelineBarrier2(commandBuffer, &dependency);
    }

    private void DeferRelease(Action release)
    {
        if (_readback.TryDefer(release))
        {
            return;
        }
        int slotIndex = _frameActive ? _currentFrameSlot : _lastSubmittedFrameSlot;
        if (slotIndex < 0 || _vk.Device == 0)
        {
            release();
            return;
        }

        _frameSlots[slotIndex].DeferredReleases.Add(release);
        Interlocked.Increment(ref _pendingDeferredReleaseCount);
    }

    private void DrainDeferredReleases(FrameSlot slot)
    {
        foreach (Action release in slot.DeferredReleases)
        {
            release();
            Interlocked.Decrement(ref _pendingDeferredReleaseCount);
        }

        slot.DeferredReleases.Clear();
    }

    private void ReleaseBuffer(BufferResource resource)
    {
        if (resource.BindlessIndex != uint.MaxValue)
        {
            _freeBindlessIndices.Enqueue(resource.BindlessIndex);
        }

        _vk.DestroyBuffer(_vk.Device, resource.Buffer, null);
        resource.Allocation.Dispose();
    }

    private void ReleaseTexture(TextureResource resource)
    {
        foreach (TextureViewResource view in resource.Views)
        {
            ReleaseTextureView(view);
        }

        resource.Views.Clear();
        if (resource.BindlessIndex != uint.MaxValue)
        {
            _freeBindlessIndices.Enqueue(resource.BindlessIndex);
        }

        if (resource.BindlessUavIndex != uint.MaxValue)
        {
            _freeBindlessIndices.Enqueue(resource.BindlessUavIndex);
        }

        _vk.DestroyImageView(_vk.Device, resource.View, null);
        _vk.DestroyImageView(_vk.Device, resource.AttachmentView, null);
        if (resource.Allocation is { } allocation)
        {
            _vk.DestroyImage(_vk.Device, resource.Image, null);
            allocation.Dispose();
        }
    }

    private void ReleaseTextureView(TextureViewResource resource)
    {
        if (resource.BindlessIndex != uint.MaxValue)
        {
            _freeBindlessIndices.Enqueue(resource.BindlessIndex);
        }

        _vk.DestroyImageView(_vk.Device, resource.View, null);
    }

    private void InitializeStagingRings()
    {
        foreach (FrameSlot slot in _frameSlots)
        {
            RHIBufferHandle handle = CreateBuffer(new RHIBufferDesc(
                StagingRingBytesPerFrame,
                RHIBufferUsage.CopySrc,
                RHIHeapType.Upload,
                DebugName: "VulkanFrameUploadRing"));
            slot.StagingBuffer = GetBuffer(handle);
        }
    }

    private void ReadCompletedGpuTime(FrameSlot slot)
    {
        LastGpuFrameTimeMs = 0;
        _lastGpuPassCount = 0;
        if (slot.QueryPool == 0 || _timestampValidBits == 0 || !(_timestampPeriodNanoseconds > 0))
        {
            return;
        }

        ulong* timestamps = stackalloc ulong[2];
        int result = _vk.GetQueryPoolResults(
            _vk.Device,
            slot.QueryPool,
            0,
            2,
            2 * sizeof(ulong),
            timestamps,
            sizeof(ulong),
            VulkanNative.QueryResult64);
        if (result != VulkanNative.Success)
        {
            return;
        }

        ulong validMask = _timestampValidBits >= 64 ? ulong.MaxValue : (1UL << (int)_timestampValidBits) - 1;
        ulong halfRange = validMask >> 1;
        ulong elapsedTicks = (timestamps[1] - timestamps[0]) & validMask;
        if (elapsedTicks <= halfRange)
        {
            LastGpuFrameTimeMs = elapsedTicks * _timestampPeriodNanoseconds / 1_000_000.0;
        }
        if (slot.ProfileQueries.Count == 0)
        {
            return;
        }

        ulong* passTimestamps = stackalloc ulong[2];
        foreach (ProfileQuery query in slot.ProfileQueries)
        {
            if (_lastGpuPassCount >= _lastGpuPassTimings.Length)
            {
                break;
            }
            result = _vk.GetQueryPoolResults(
                _vk.Device,
                slot.QueryPool,
                query.StartQuery,
                2,
                2 * sizeof(ulong),
                passTimestamps,
                sizeof(ulong),
                VulkanNative.QueryResult64);
            if (result != VulkanNative.Success)
            {
                continue;
            }

            ulong durationTicks = (passTimestamps[1] - passTimestamps[0]) & validMask;
            if (durationTicks > halfRange)
            {
                continue;
            }

            ulong startTicks = (passTimestamps[0] - timestamps[0]) & validMask;
            if (startTicks > halfRange)
            {
                startTicks = 0;
            }

            _lastGpuPassTimings[_lastGpuPassCount++] = new GpuPassTiming(
                query.Name,
                query.Queue,
                startTicks * _timestampPeriodNanoseconds / 1_000_000.0,
                durationTicks * _timestampPeriodNanoseconds / 1_000_000.0);
        }
    }

    private static (ulong Stage, ulong Access) GetImageState(uint layout, RHIFormat format) => layout switch
    {
        VulkanNative.ImageLayoutColorAttachment => (VulkanNative.PipelineStage2ColorOutput, VulkanNative.Access2ColorAttachmentRead | VulkanNative.Access2ColorAttachmentWrite),
        VulkanNative.ImageLayoutDepthStencilAttachment => (VulkanNative.PipelineStage2EarlyFragmentTests | VulkanNative.PipelineStage2LateFragmentTests, VulkanNative.Access2DepthStencilAttachmentRead | VulkanNative.Access2DepthStencilAttachmentWrite),
        VulkanNative.ImageLayoutDepthStencilReadOnly => (VulkanNative.PipelineStage2EarlyFragmentTests | VulkanNative.PipelineStage2LateFragmentTests | VulkanNative.PipelineStage2FragmentShader, VulkanNative.Access2DepthStencilAttachmentRead | VulkanNative.Access2ShaderRead),
        VulkanNative.ImageLayoutShaderReadOnly => (VulkanNative.PipelineStage2VertexShader | VulkanNative.PipelineStage2FragmentShader | VulkanNative.PipelineStage2ComputeShader, VulkanNative.Access2ShaderRead),
        VulkanNative.ImageLayoutTransferSrc => (VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferRead),
        VulkanNative.ImageLayoutTransferDst => (VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferWrite),
        VulkanNative.ImageLayoutPresent => (VulkanNative.PipelineStage2ColorOutput, 0),
        VulkanNative.ImageLayoutGeneral => (VulkanNative.PipelineStage2AllCommands, VulkanNative.Access2ShaderRead | VulkanNative.Access2ShaderWrite),
        _ => (VulkanNative.PipelineStage2AllCommands, 0)
    };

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

        string[] requestedExtensions = GetRequestedInstanceExtensions(validationEnabled && debugUtilsAvailable);
        foreach (string extension in requestedExtensions)
        {
            if (!HasInstanceExtension(extension))
            {
                throw new NotSupportedException($"The required Vulkan instance extension '{extension}' is not installed.");
            }
        }

        byte* appName = Utf8("Aibou");
        byte* engineName = Utf8("Aibou RHI");
        byte* validationName = Utf8("VK_LAYER_KHRONOS_validation");
        byte** layers = stackalloc byte*[1];
        byte** extensions = stackalloc byte*[Math.Max(1, requestedExtensions.Length)];
        uint layerCount = validationEnabled ? 1u : 0u;
        uint extensionCount = (uint)requestedExtensions.Length;
        layers[0] = validationName;
        for (int index = 0; index < requestedExtensions.Length; index++)
        {
            extensions[index] = Utf8(requestedExtensions[index]);
        }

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
                string[] extensionsWithoutDebugUtils = GetRequestedInstanceExtensions(includeDebugUtils: false);
                for (int index = 0; index < requestedExtensions.Length; index++)
                {
                    NativeMemory.Free(extensions[index]);
                }

                requestedExtensions = extensionsWithoutDebugUtils;
                extensionCount = (uint)requestedExtensions.Length;
                for (int index = 0; index < requestedExtensions.Length; index++)
                {
                    extensions[index] = Utf8(requestedExtensions[index]);
                }

                createInfo.enabledExtensionCount = extensionCount;
                createInfo.ppEnabledLayerNames = null;
                createInfo.ppEnabledExtensionNames = extensions;
                result = _vk.CreateInstance(&createInfo, null, &instance);
                validationEnabled = false;
            }

            VulkanNative.Check(result, "vkCreateInstance");
            _vk.Instance = instance;
            _debugUtilsEnabled = validationEnabled && debugUtilsAvailable;
        }
        finally
        {
            NativeMemory.Free(appName);
            NativeMemory.Free(engineName);
            NativeMemory.Free(validationName);
            for (int index = 0; index < requestedExtensions.Length; index++)
            {
                NativeMemory.Free(extensions[index]);
            }
        }
    }

    private string[] GetRequestedInstanceExtensions(bool includeDebugUtils)
    {
        List<string> extensions = [];
        extensions.AddRange(_options.AdditionalInstanceExtensions);
        if (_wsiEnabled)
        {
            extensions.Add("VK_KHR_surface");
            if (OperatingSystem.IsWindows())
            {
                extensions.Add("VK_KHR_win32_surface");
            }
            if (HasInstanceExtension("VK_EXT_swapchain_colorspace"))
            {
                extensions.Add("VK_EXT_swapchain_colorspace");
                _swapchainColorspaceEnabled = true;
            }
        }

        if (includeDebugUtils)
        {
            extensions.Add("VK_EXT_debug_utils");
        }

        return extensions.Distinct(StringComparer.Ordinal).ToArray();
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
            VulkanRHIDevice? device = GCHandle.FromIntPtr((nint)userData).Target as VulkanRHIDevice;
            string message = callbackData->pMessage == null ? "Vulkan validation message" : Marshal.PtrToStringUTF8((nint)callbackData->pMessage) ?? "Vulkan validation message";
            device?._validationMessages.Enqueue(message);
            if ((severity & 0x1000) != 0 && device is not null)
            {
                Interlocked.Increment(ref device._validationErrorCount);
            }
            device?._trace?.WriteValidation(device._frameIndex, device._currentFrameSlot, severity, message);
        }
        catch (Exception)
        {
            // Contain managed failures at the unmanaged callback boundary.
        }

        return 0;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "Vulkan populates the queue family count through a pointer.")]
    internal static (uint Index, uint TimestampBits) FindGraphicsQueue(nint device,
        delegate* unmanaged<nint, uint*, VulkanNative.VkQueueFamilyProperties*, void> enumerate)
    {
        var queue = FindGraphicsQueueDetails(device, enumerate);
        return (queue.Index, queue.TimestampBits);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "Vulkan populates the queue family count through a pointer.")]
    internal static (uint Index, uint TimestampBits, bool HasAsyncComputeQueue) FindGraphicsQueueDetails(nint device,
        delegate* unmanaged<nint, uint*, VulkanNative.VkQueueFamilyProperties*, void> enumerate)
    {
        uint familyCount = 0;
        enumerate(device, &familyCount, null);
        if (familyCount == 0)
        {
            return (uint.MaxValue, 0, false);
        }

        var families = new VulkanNative.VkQueueFamilyProperties[familyCount];
        fixed (VulkanNative.VkQueueFamilyProperties* data = families)
        {
            enumerate(device, &familyCount, data);
        }
        (uint Index, uint TimestampBits, bool HasAsyncComputeQueue) graphicsFamily = (uint.MaxValue, 0, false);
        for (uint family = 0; family < familyCount; family++)
        {
            if (families[family].queueCount > 0 && (families[family].queueFlags & VulkanNative.QueueGraphics) != 0)
            {
                bool hasAsyncComputeQueue = families[family].queueCount > 1 &&
                    (families[family].queueFlags & VulkanNative.QueueCompute) != 0;
                if (graphicsFamily.Index == uint.MaxValue || hasAsyncComputeQueue)
                {
                    graphicsFamily = (family, families[family].timestampValidBits, hasAsyncComputeQueue);
                }
                if (hasAsyncComputeQueue)
                {
                    return graphicsFamily;
                }
            }
        }
        return graphicsFamily;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "The Vulkan API populates the device count through a pointer.")]
    private (nint Device, string Name, uint Type, uint QueueFamily, uint TimestampBits, bool HasAsyncComputeQueue) SelectPhysicalDevice(RHIAdapterPreference preference)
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
            (uint Index, uint TimestampBits, bool HasAsyncComputeQueue) selectedQueue = default;
            int selectedScore = int.MinValue;
            for (uint index = 0; index < count; index++)
            {
                var properties = (VulkanNative.PhysicalDeviceProperties*)NativeMemory.AllocZeroed((nuint)sizeof(VulkanNative.PhysicalDeviceProperties));
                try
                {
                    _vk.GetPhysicalDeviceProperties(devices[index], properties);
                    uint apiVersion = properties->ApiVersion;
                    uint major = apiVersion >> 22;
                    uint minor = (apiVersion >> 12) & 0x3ff;
                    if (major < 1 || major == 1 && minor < 3)
                    {
                        continue;
                    }

                    if (_wsiEnabled && !HasDeviceExtension(devices[index], "VK_KHR_swapchain"))
                    {
                        continue;
                    }

                    uint type = properties->DeviceType;
                    string name = Marshal.PtrToStringUTF8((nint)properties->DeviceName)?.TrimEnd('\0') ?? "Vulkan device";
                    var graphicsFamily = FindGraphicsQueueDetails(devices[index], _vk.GetPhysicalDeviceQueueFamilyProperties);
                    if (graphicsFamily.Index == uint.MaxValue)
                    {
                        continue;
                    }

                    int score = type switch { 2 => 300, 1 => 200, 3 => 100, _ => 0 };
                    if (preference == RHIAdapterPreference.Software)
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
                throw new NotSupportedException(_wsiEnabled
                    ? "No Vulkan 1.3 physical device with a graphics queue and VK_KHR_swapchain support was found."
                    : "No Vulkan 1.3 physical device with a graphics queue was found.");
            }

            return (selected, selectedName, selectedType, selectedQueue.Index, selectedQueue.TimestampBits, selectedQueue.HasAsyncComputeQueue);
        }
        finally
        {
            NativeMemory.Free(devices);
        }
    }

    private uint GetBindlessDescriptorCapacity(nint physicalDevice, uint additionalUpdateAfterBindDescriptors = 0)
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
        uint perStageUpdateAfterBindResources = indexing.maxPerStageUpdateAfterBindResources > additionalUpdateAfterBindDescriptors
            ? indexing.maxPerStageUpdateAfterBindResources - additionalUpdateAfterBindDescriptors
            : 0;
        uint allPoolUpdateAfterBindResources = indexing.maxUpdateAfterBindDescriptorsInAllPools > additionalUpdateAfterBindDescriptors
            ? indexing.maxUpdateAfterBindDescriptorsInAllPools - additionalUpdateAfterBindDescriptors
            : 0;
        capacity = Math.Min(capacity, perStageUpdateAfterBindResources / 4);
        capacity = Math.Min(capacity, allPoolUpdateAfterBindResources / 4);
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
        bool enableAsyncComputeQueue,
        VulkanNative.VkPhysicalDeviceFeatures2 supportedCoreFeatures,
        VulkanNative.VkPhysicalDeviceVulkan11Features supported11,
        VulkanNative.VkPhysicalDeviceVulkan12Features supported12,
        VulkanNative.VkPhysicalDeviceAccelerationStructureFeaturesKHR supportedAccelerationStructure,
        VulkanNative.VkPhysicalDeviceRayQueryFeaturesKHR supportedRayQuery,
        bool enableRayQuery, bool enableMesh)
    {
        float* priorities = stackalloc float[(int)QueueCountWithAsyncCompute] { 1f, 1f };
        VulkanNative.VkDeviceQueueCreateInfo queueInfo = new()
        {
            sType = VulkanNative.StructureDeviceQueueCreateInfo,
            queueFamilyIndex = queueFamilyIndex,
            queueCount = enableAsyncComputeQueue ? QueueCountWithAsyncCompute : 1u,
            pQueuePriorities = priorities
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
            scalarBlockLayout = supported12.scalarBlockLayout,
            bufferDeviceAddress = enableRayQuery ? supported12.bufferDeviceAddress : 0
        };
        VulkanNative.VkPhysicalDeviceAccelerationStructureFeaturesKHR accelerationStructureFeatures = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceAccelerationStructureFeaturesKHR,
            accelerationStructure = enableRayQuery ? supportedAccelerationStructure.accelerationStructure : 0,
            descriptorBindingAccelerationStructureUpdateAfterBind = enableRayQuery
                ? supportedAccelerationStructure.descriptorBindingAccelerationStructureUpdateAfterBind
                : 0
        };
        VulkanNative.VkPhysicalDeviceRayQueryFeaturesKHR rayQueryFeatures = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceRayQueryFeaturesKHR,
            rayQuery = enableRayQuery ? supportedRayQuery.rayQuery : 0
        };
        VulkanNative.VkPhysicalDeviceVulkan13Features features13 = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceVulkan13Features,
            // Vulkan 1.3 requires these; the shader compiler emits demote for discard and trims interface vectors.
            shaderDemoteToHelperInvocation = 1,
            synchronization2 = 1,
            dynamicRendering = 1,
            maintenance4 = 1
        };
        features11.pNext = &features12;
        features12.pNext = &features13;
        features13.pNext = enableRayQuery ? &accelerationStructureFeatures : null;
        VulkanNative.VkPhysicalDeviceMeshShaderFeaturesEXT meshFeatures = new()
        {
            sType = VulkanNative.MeshFeatures, pNext = features13.pNext, meshShader = 1, taskShader = 1
        };
        if (enableMesh)
        {
            features13.pNext = &meshFeatures;
        }
        accelerationStructureFeatures.pNext = enableRayQuery ? &rayQueryFeatures : null;
        VulkanNative.VkPhysicalDeviceFeatures2 coreFeatures = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceFeatures2,
            pNext = &features11
        };
        coreFeatures.features[3] = supportedCoreFeatures.features[3];
        coreFeatures.features[9] = supportedCoreFeatures.features[9];
        coreFeatures.features[10] = supportedCoreFeatures.features[10];
        coreFeatures.features[22] = supportedCoreFeatures.features[22];
        coreFeatures.features[26] = supportedCoreFeatures.features[26];
        coreFeatures.features[31] = supportedCoreFeatures.features[31];
        coreFeatures.features[32] = supportedCoreFeatures.features[32];
        VulkanNative.VkDeviceCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureDeviceCreateInfo,
            pNext = &coreFeatures,
            queueCreateInfoCount = 1,
            pQueueCreateInfos = &queueInfo
        };
        byte* swapchainExtensionName = _wsiEnabled ? Utf8("VK_KHR_swapchain") : null;
        byte* accelerationStructureExtensionName = enableRayQuery ? Utf8("VK_KHR_acceleration_structure") : null;
        byte* rayQueryExtensionName = enableRayQuery ? Utf8("VK_KHR_ray_query") : null;
        byte* deferredHostOperationsExtensionName = enableRayQuery ? Utf8("VK_KHR_deferred_host_operations") : null;
        byte* meshExtensionName = enableMesh ? Utf8("VK_EXT_mesh_shader") : null;
        const int maxDeviceExtensions = 5;
        byte** deviceExtensions = stackalloc byte*[maxDeviceExtensions];
        uint extensionCount = 0;
        if (_wsiEnabled)
        {
            deviceExtensions[extensionCount++] = swapchainExtensionName;
        }

        if (enableRayQuery)
        {
            deviceExtensions[extensionCount++] = accelerationStructureExtensionName;
            deviceExtensions[extensionCount++] = rayQueryExtensionName;
            deviceExtensions[extensionCount++] = deferredHostOperationsExtensionName;
        }

        if (enableMesh)
        {
            deviceExtensions[extensionCount++] = meshExtensionName;
        }
        createInfo.enabledExtensionCount = extensionCount;
        createInfo.ppEnabledExtensionNames = extensionCount == 0 ? null : deviceExtensions;

        nint device = 0;
        try
        {
            VulkanNative.Check(_vk.CreateDevice(_vk.PhysicalDevice, &createInfo, null, &device), "vkCreateDevice");
            _vk.Device = device;
        }
        finally
        {
            NativeMemory.Free(swapchainExtensionName);
            NativeMemory.Free(accelerationStructureExtensionName);
            NativeMemory.Free(rayQueryExtensionName);
            NativeMemory.Free(deferredHostOperationsExtensionName);
            NativeMemory.Free(meshExtensionName);
        }
    }

    private bool HasDeviceExtension(nint physicalDevice, string extensionName)
    {
        uint count = 0;
        VulkanNative.Check(
            _vk.EnumerateDeviceExtensionProperties(physicalDevice, null, &count, null),
            "vkEnumerateDeviceExtensionProperties(count)");
        VulkanNative.VkExtensionProperties* properties = stackalloc VulkanNative.VkExtensionProperties[(int)Math.Max(1, count)];
        VulkanNative.Check(
            _vk.EnumerateDeviceExtensionProperties(physicalDevice, null, &count, properties),
            "vkEnumerateDeviceExtensionProperties");
        for (uint index = 0; index < count; index++)
        {
            if (string.Equals(Marshal.PtrToStringUTF8((nint)properties[index].extensionName), extensionName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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
            ulong queryPool = 0;
            if (_timestampValidBits != 0 && _timestampPeriodNanoseconds > 0)
            {
                VulkanNative.VkQueryPoolCreateInfo queryInfo = new()
                {
                    sType = VulkanNative.StructureQueryPoolCreateInfo,
                    queryType = VulkanNative.QueryTypeTimestamp,
                    queryCount = (uint)(2 + MaxGpuPassScopes * 2)
                };
                VulkanNative.Check(_vk.CreateQueryPool(_vk.Device, &queryInfo, null, &queryPool), "vkCreateQueryPool(frame)");
            }

            _frameSlots[index] = new FrameSlot(commandPool, commandBuffer, fence, queryPool);
        }
    }

    private void CreateStaticSamplers()
    {
        for (uint index = 0; index < _staticSamplers.Length; index++)
        {
            bool linear = index is 0 or 1 or 4;
            uint addressMode = index switch
            {
                0 or 3 => VulkanNative.SamplerAddressModeRepeat,
                4 or 5 => VulkanNative.SamplerAddressModeMirroredRepeat,
                _ => VulkanNative.SamplerAddressModeClampToEdge
            };
            VulkanNative.VkSamplerCreateInfo samplerInfo = new()
            {
                sType = VulkanNative.StructureSamplerCreateInfo,
                magFilter = linear ? VulkanNative.FilterLinear : VulkanNative.FilterNearest,
                minFilter = linear ? VulkanNative.FilterLinear : VulkanNative.FilterNearest,
                mipmapMode = linear ? VulkanNative.SamplerMipmapModeLinear : VulkanNative.SamplerMipmapModeNearest,
                addressModeU = addressMode,
                addressModeV = addressMode,
                addressModeW = addressMode,
                compareOp = index == 1 ? 3u : VulkanNative.CompareOpNever,
                maxAnisotropy = 1,
                maxLod = float.MaxValue,
                borderColor = 0
            };
            ulong sampler = 0;
            VulkanNative.Check(_vk.CreateSampler(_vk.Device, &samplerInfo, null, &sampler), "vkCreateSampler(static)");
            _staticSamplers[index] = sampler;
        }
    }

    private void InitializeFrameDescriptorPools()
    {
        VulkanNative.VkDescriptorPoolSize* sizes = stackalloc VulkanNative.VkDescriptorPoolSize[checked((int)PerFrameDescriptorPoolEntryCount)];
        sizes[0] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorUniformBufferDynamic, descriptorCount = 2 * MaxDescriptorSetsPerFrameSlot };
        sizes[1] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorUniformBuffer, descriptorCount = 3 * MaxDescriptorSetsPerFrameSlot };
        sizes[2] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorStorageBuffer, descriptorCount = (VulkanBindingAbi.ShaderResourceCount + VulkanBindingAbi.UnorderedAccessCount + 1) * MaxDescriptorSetsPerFrameSlot };
        sizes[3] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorSampler, descriptorCount = (VulkanBindingAbi.SamplerCount + 1) * MaxDescriptorSetsPerFrameSlot };
        sizes[4] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorSampledImage, descriptorCount = MaxDescriptorSetsPerFrameSlot };
        sizes[5] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorStorageImage, descriptorCount = MaxDescriptorSetsPerFrameSlot };
        sizes[6] = new VulkanNative.VkDescriptorPoolSize { type = VulkanNative.DescriptorStorageBufferDynamic, descriptorCount = MaxDescriptorSetsPerFrameSlot };
        foreach (FrameSlot slot in _frameSlots)
        {
            VulkanNative.VkDescriptorPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureDescriptorPoolCreateInfo,
                maxSets = MaxDescriptorSetsPerFrameSlot,
                poolSizeCount = PerFrameDescriptorPoolEntryCount,
                pPoolSizes = sizes
            };
            ulong descriptorPool = 0;
            VulkanNative.Check(_vk.CreateDescriptorPool(_vk.Device, &poolInfo, null, &descriptorPool), "vkCreateDescriptorPool(frame)");
            slot.DescriptorPool = descriptorPool;
        }
    }

    internal ulong AllocateCommandDescriptorSet(BufferResource?[] buffers, ulong[] offsets)
    {
        FrameSlot slot = GetCurrentFrameSlot();
        if (buffers.Length != VulkanBindingAbi.ExplicitBufferCount || offsets.Length != buffers.Length)
        {
            throw new ArgumentException($"Vulkan set 0 requires {VulkanBindingAbi.ExplicitBufferCount} buffers and matching offsets.", nameof(buffers));
        }

        ulong set = AllocateFrameDescriptorSet(slot, _rootSetLayout, "vkAllocateDescriptorSets(frame)");

        for (int bindingIndex = 0; bindingIndex < buffers.Length; bindingIndex++)
        {
            BufferResource? buffer = buffers[bindingIndex];
            if (buffer is null)
            {
                continue;
            }

            ulong offset = offsets[bindingIndex];
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offset, buffer.Size);
            uint descriptorType = bindingIndex switch
            {
                0 => VulkanNative.DescriptorUniformBufferDynamic,
                1 or 2 => VulkanNative.DescriptorUniformBuffer,
                _ => VulkanNative.DescriptorStorageBuffer
            };
            if (bindingIndex <= 2 && offset % _minimumUniformBufferOffsetAlignment != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(offsets), "Uniform buffer offsets must satisfy the Vulkan device alignment.");
            }

            uint binding = bindingIndex switch
            {
                < VulkanBindingAbi.ConstantBufferCount => (uint)bindingIndex,
                < VulkanBindingAbi.UnorderedAccessStart => VulkanBindingAbi.ShaderResourceBindingBase + (uint)(bindingIndex - VulkanBindingAbi.ConstantBufferCount),
                _ => VulkanBindingAbi.UnorderedAccessBindingBase + (uint)(bindingIndex - VulkanBindingAbi.UnorderedAccessStart)
            };
            ulong range = bindingIndex == 0 && ReferenceEquals(buffer, _rootConstantsResource)
                ? VulkanBindingAbi.RootConstantsSizeBytes
                : descriptorType is VulkanNative.DescriptorUniformBuffer or VulkanNative.DescriptorUniformBufferDynamic
                    ? Math.Min(buffer.Size - offset, 65536UL)
                    : buffer.Size - offset;
            VulkanNative.VkDescriptorBufferInfo bufferInfo = new()
            {
                buffer = buffer.Buffer,
                offset = offset,
                range = range
            };
            VulkanNative.VkWriteDescriptorSet write = new()
            {
                sType = VulkanNative.StructureWriteDescriptorSet,
                dstSet = set,
                dstBinding = binding,
                descriptorCount = 1,
                descriptorType = descriptorType,
                pBufferInfo = &bufferInfo
            };
            _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
        }

        return set;
    }

    internal ulong AllocateFrameDescriptorSet(FrameSlot slot, ulong layout, string operation)
    {
        lock (_frameAllocationSync)
        {
            if (slot.DescriptorSetsAllocated >= MaxDescriptorSetsPerFrameSlot)
            {
                throw new InvalidOperationException("The per-frame Vulkan descriptor-set pool is exhausted.");
            }

            ulong set = 0;
            VulkanNative.VkDescriptorSetAllocateInfo allocateInfo = new()
            {
                sType = VulkanNative.StructureDescriptorSetAllocateInfo,
                descriptorPool = slot.DescriptorPool,
                descriptorSetCount = 1,
                pSetLayouts = &layout
            };
            VulkanNative.Check(_vk.AllocateDescriptorSets(_vk.Device, &allocateInfo, &set), operation);
            slot.DescriptorSetsAllocated++;
            return set;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1508",
        Justification = "Vulkan initializes descriptor-set layout and pool handles through output pointers.")]
    private (ulong RootLayout, ulong SampledLayout, ulong UavLayout, ulong PipelineLayout, ulong DescriptorPool, ulong SampledSet, ulong UavSet) CreateRootDescriptorState()
    {
        int rootBindingCount = VulkanBindingAbi.ExplicitBufferCount + _staticSamplers.Length;
        VulkanNative.VkDescriptorSetLayoutBinding* rootBindings = stackalloc VulkanNative.VkDescriptorSetLayoutBinding[rootBindingCount];
        ulong* immutableSamplers = stackalloc ulong[_staticSamplers.Length];
        for (int index = 0; index < _staticSamplers.Length; index++)
        {
            immutableSamplers[index] = _staticSamplers[index];
        }

        for (uint index = 0; index < VulkanBindingAbi.ConstantBufferCount; index++)
        {
            rootBindings[index] = new VulkanNative.VkDescriptorSetLayoutBinding
            {
                binding = index,
                descriptorType = index == 0 ? VulkanNative.DescriptorUniformBufferDynamic : VulkanNative.DescriptorUniformBuffer,
                descriptorCount = 1,
                stageFlags = 0x7fffffff
            };
        }

        for (uint index = 0; index < VulkanBindingAbi.ShaderResourceCount; index++)
        {
            rootBindings[VulkanBindingAbi.ConstantBufferCount + index] = new VulkanNative.VkDescriptorSetLayoutBinding
            {
                binding = VulkanBindingAbi.ShaderResourceBindingBase + index,
                descriptorType = VulkanNative.DescriptorStorageBuffer,
                descriptorCount = 1,
                stageFlags = 0x7fffffff
            };
        }

        for (uint index = 0; index < VulkanBindingAbi.UnorderedAccessCount; index++)
        {
            rootBindings[VulkanBindingAbi.UnorderedAccessStart + index] = new VulkanNative.VkDescriptorSetLayoutBinding
            {
                binding = VulkanBindingAbi.UnorderedAccessBindingBase + index,
                descriptorType = VulkanNative.DescriptorStorageBuffer,
                descriptorCount = 1,
                stageFlags = 0x7fffffff
            };
        }

        for (uint index = 0; index < _staticSamplers.Length; index++)
        {
            rootBindings[VulkanBindingAbi.ExplicitBufferCount + index] = new VulkanNative.VkDescriptorSetLayoutBinding
            {
                binding = VulkanBindingAbi.SamplerBindingBase + index,
                descriptorType = VulkanNative.DescriptorSampler,
                descriptorCount = 1,
                stageFlags = 0x7fffffff,
                pImmutableSamplers = immutableSamplers + index
            };
        }

        VulkanNative.VkDescriptorSetLayoutCreateInfo setInfo = new()
        {
            sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
            bindingCount = (uint)rootBindingCount,
            pBindings = rootBindings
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
                uint sampledBindingCount = _rayQueryEnabled ? 4u : 3u;
                VulkanNative.VkDescriptorSetLayoutBinding* sampledBindings =
                    stackalloc VulkanNative.VkDescriptorSetLayoutBinding[checked((int)sampledBindingCount)];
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
                if (_rayQueryEnabled)
                {
                    sampledBindings[3] = new VulkanNative.VkDescriptorSetLayoutBinding
                    {
                        binding = VulkanBindingAbi.BindlessAccelerationStructureBinding,
                        descriptorType = VulkanNative.DescriptorAccelerationStructureKHR,
                        descriptorCount = VulkanBindingAbi.RayTracingDescriptorCount,
                        stageFlags = 0x7fffffff
                    };
                }

                const int maxSampledBindings = 4;
                uint* sampledFlags = stackalloc uint[maxSampledBindings]
                {
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind,
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind,
                    VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind,
                    _rayQueryEnabled
                        ? VulkanNative.DescriptorBindingPartiallyBound | VulkanNative.DescriptorBindingUpdateAfterBind
                        : 0
                };
                VulkanNative.VkDescriptorSetLayoutBindingFlagsCreateInfo sampledFlagInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutBindingFlagsCreateInfo,
                    bindingCount = sampledBindingCount,
                    pBindingFlags = sampledFlags
                };
                VulkanNative.VkDescriptorSetLayoutCreateInfo sampledInfo = new()
                {
                    sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
                    pNext = &sampledFlagInfo,
                    flags = VulkanNative.DescriptorSetLayoutUpdateAfterBindPool,
                    bindingCount = sampledBindingCount,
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

            const int maxPoolTypes = 4;
            VulkanNative.VkDescriptorPoolSize* poolSizes = stackalloc VulkanNative.VkDescriptorPoolSize[maxPoolTypes];
            uint poolSizeCount = 0;
            if (SupportsDescriptorIndexing && _bindlessDescriptorCapacity > 0)
            {
                poolSizes[0] = new VulkanNative.VkDescriptorPoolSize
                {
                    type = VulkanNative.DescriptorSampledImage,
                    descriptorCount = checked(2 * _bindlessDescriptorCapacity)
                };
                poolSizes[1] = new VulkanNative.VkDescriptorPoolSize
                {
                    type = VulkanNative.DescriptorStorageBuffer,
                    descriptorCount = _bindlessDescriptorCapacity
                };
                poolSizes[2] = new VulkanNative.VkDescriptorPoolSize
                {
                    type = VulkanNative.DescriptorStorageImage,
                    descriptorCount = _bindlessDescriptorCapacity
                };
                poolSizeCount = 3;
                if (_rayQueryEnabled)
                {
                    poolSizes[poolSizeCount++] = new VulkanNative.VkDescriptorPoolSize
                    {
                        type = VulkanNative.DescriptorAccelerationStructureKHR,
                        descriptorCount = VulkanBindingAbi.RayTracingDescriptorCount
                    };
                }
            }

            VulkanNative.VkDescriptorPoolCreateInfo poolInfo = new()
            {
                sType = VulkanNative.StructureDescriptorPoolCreateInfo,
                flags = SupportsDescriptorIndexing ? VulkanNative.DescriptorSetLayoutUpdateAfterBindPool : 0,
                maxSets = 2,
                poolSizeCount = poolSizeCount,
                pPoolSizes = poolSizeCount == 0 ? null : poolSizes
            };
            VulkanNative.Check(_vk.CreateDescriptorPool(_vk.Device, &poolInfo, null, &descriptorPool), "vkCreateDescriptorPool");
            ulong* bindlessLayouts = stackalloc ulong[2] { sampledLayout, uavLayout };
            VulkanNative.VkDescriptorSetAllocateInfo bindlessAllocateInfo = new()
            {
                sType = VulkanNative.StructureDescriptorSetAllocateInfo,
                descriptorPool = descriptorPool,
                descriptorSetCount = 2,
                pSetLayouts = bindlessLayouts
            };
            ulong* bindlessSets = stackalloc ulong[2];
            VulkanNative.Check(_vk.AllocateDescriptorSets(_vk.Device, &bindlessAllocateInfo, bindlessSets), "vkAllocateDescriptorSets(bindless)");
            return (setLayout, sampledLayout, uavLayout, pipelineLayout, descriptorPool, bindlessSets[0], bindlessSets[1]);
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

    private ulong CreateNativeGraphicsPipeline(RHIGraphicsPipelineDesc desc, ulong vertexModule, ulong fragmentModule,
        ulong pipelineLayout, RHIMeshPipelineDesc? mesh, ulong taskModule)
    {
        if (desc.Topology is not (RHIPrimitiveTopology.TriangleList or RHIPrimitiveTopology.LineList))
        {
            throw new NotSupportedException($"Vulkan does not support primitive topology {desc.Topology}.");
        }

        const int maxRasterStages = 3;
        VulkanNative.VkPipelineShaderStageCreateInfo* stages = stackalloc VulkanNative.VkPipelineShaderStageCreateInfo[maxRasterStages];
        stages[0] = new VulkanNative.VkPipelineShaderStageCreateInfo
        {
            sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
            stage = mesh is null ? 1u : VulkanNative.MeshStage,
            module = vertexModule,
            pName = null
        };
        if (fragmentModule != 0)
        {
            stages[1] = new VulkanNative.VkPipelineShaderStageCreateInfo
            {
                sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
                stage = 0x10,
                module = fragmentModule,
                pName = null
            };
        }

        uint stageCount = fragmentModule == 0 ? 1u : 2u;
        if (taskModule != 0)
        {
            stages[stageCount++] = new VulkanNative.VkPipelineShaderStageCreateInfo
            {
                sType = VulkanNative.StructurePipelineShaderStageCreateInfo,
                stage = VulkanNative.TaskStage, module = taskModule
            };
        }
        VulkanNative.VkVertexInputAttributeDescription* attributes = stackalloc VulkanNative.VkVertexInputAttributeDescription[Math.Max(1, desc.VertexLayout.Length)];
        for (int index = 0; index < desc.VertexLayout.Length; index++)
        {
            RHIVertexElement element = desc.VertexLayout[index];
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
            topology = desc.Topology == RHIPrimitiveTopology.LineList ? 1u : VulkanNative.PrimitiveTopologyTriangleList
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
            cullMode = desc.CullMode switch { RHICullMode.Front => 1u, RHICullMode.Back => 2u, _ => 0u },
            frontFace = VulkanNative.FrontFaceCounterClockwise,
            lineWidth = 1
        };
        VulkanNative.VkPipelineMultisampleStateCreateInfo multisample = new()
        {
            sType = VulkanNative.StructurePipelineMultisampleStateCreateInfo,
            rasterizationSamples = desc.SampleCount
        };
        VulkanNative.VkPipelineColorBlendAttachmentState* colorAttachments =
            stackalloc VulkanNative.VkPipelineColorBlendAttachmentState[Math.Max(1, desc.ColorTargetFormats.Length)];
        for (int index = 0; index < desc.ColorTargetFormats.Length; index++)
        {
            RHIBlendDesc blend = desc.TargetBlends is { } targetBlends
                ? targetBlends[index]
                : desc.BlendState ?? RHIBlendDesc.FromMode(desc.BlendMode);
            uint writeMask = desc.ColorWriteEnabled ? ToVkColorWriteMask(blend.WriteMask) : 0;
            colorAttachments[index] = new VulkanNative.VkPipelineColorBlendAttachmentState
            {
                blendEnable = blend.Enabled ? 1u : 0u,
                srcColorBlendFactor = ToVkBlendFactor(blend.SrcColor),
                dstColorBlendFactor = ToVkBlendFactor(blend.DstColor),
                colorBlendOp = ToVkBlendOp(blend.ColorOp),
                srcAlphaBlendFactor = ToVkBlendFactor(blend.SrcAlpha),
                dstAlphaBlendFactor = ToVkBlendFactor(blend.DstAlpha),
                alphaBlendOp = ToVkBlendOp(blend.AlphaOp),
                colorWriteMask = writeMask
            };
        }

        VulkanNative.VkPipelineColorBlendStateCreateInfo colorBlend = new()
        {
            sType = VulkanNative.StructurePipelineColorBlendStateCreateInfo,
            attachmentCount = (uint)desc.ColorTargetFormats.Length,
            pAttachments = desc.ColorTargetFormats.Length == 0 ? null : colorAttachments
        };
        uint* dynamicStates = stackalloc uint[4]
        {
            VulkanNative.DynamicViewport,
            VulkanNative.DynamicScissor,
            VulkanNative.DynamicStencilReference,
            VulkanNative.DynamicBlendConstants
        };
        VulkanNative.VkPipelineDynamicStateCreateInfo dynamicState = new()
        {
            sType = VulkanNative.StructurePipelineDynamicStateCreateInfo,
            dynamicStateCount = 4,
            pDynamicStates = dynamicStates
        };
        VulkanNative.VkPipelineDepthStencilStateCreateInfo depthStencil = CreateDepthStencilState(desc);
        uint* colorFormats = stackalloc uint[Math.Max(1, desc.ColorTargetFormats.Length)];
        for (int index = 0; index < desc.ColorTargetFormats.Length; index++)
        {
            colorFormats[index] = ToVkFormat(desc.ColorTargetFormats[index]);
        }

        VulkanNative.VkPipelineRenderingCreateInfo rendering = new()
        {
            sType = 1000044002,
            colorAttachmentCount = (uint)desc.ColorTargetFormats.Length,
            pColorAttachmentFormats = desc.ColorTargetFormats.Length == 0 ? null : colorFormats,
            depthAttachmentFormat = desc.DepthTargetFormat == RHIFormat.Unknown ? 0 : ToVkFormat(desc.DepthTargetFormat),
            stencilAttachmentFormat = desc.DepthTargetFormat == RHIFormat.D24_UNorm_S8_UInt
                ? ToVkFormat(desc.DepthTargetFormat)
                : 0
        };
        VulkanNative.VkGraphicsPipelineCreateInfo pipelineInfo = new()
        {
            sType = VulkanNative.StructureGraphicsPipelineCreateInfo,
            pNext = &rendering,
            stageCount = stageCount,
            pStages = stages,
            pVertexInputState = mesh is null ? &vertexInput : null,
            pInputAssemblyState = mesh is null ? &assembly : null,
            pViewportState = &viewport,
            pRasterizationState = &rasterization,
            pMultisampleState = &multisample,
            pDepthStencilState = &depthStencil,
            pColorBlendState = &colorBlend,
            pDynamicState = &dynamicState,
            layout = pipelineLayout,
            renderPass = 0,
            basePipelineIndex = -1
        };
        ulong pipeline = 0;
        try
        {
            stages[0].pName = Utf8(desc.VertexEntryPoint);
            if (fragmentModule != 0)
            {
                stages[1].pName = Utf8(desc.PixelEntryPoint);
            }
            if (taskModule != 0)
            {
                stages[stageCount - 1].pName = Utf8(mesh!.AmplificationEntryPoint);
            }
            VulkanNative.Check(_vk.CreateGraphicsPipelines(_vk.Device, 0, 1, &pipelineInfo, null, &pipeline), "vkCreateGraphicsPipelines");
        }
        finally
        {
            for (int i = 0; i < stageCount; i++)
            {
                NativeMemory.Free(stages[i].pName);
            }
        }
        return pipeline;
    }

    private static VulkanNative.VkPipelineDepthStencilStateCreateInfo CreateDepthStencilState(RHIGraphicsPipelineDesc desc)
    {
        bool depthTest = desc.DepthMode is RHIDepthMode.ReadWriteLessEqual or RHIDepthMode.ReadOnlyLessEqual or RHIDepthMode.WriteAlways;
        bool depthWrite = desc.DepthMode is RHIDepthMode.ReadWriteLessEqual or RHIDepthMode.WriteAlways;
        uint depthCompare = desc.DepthMode switch
        {
            RHIDepthMode.ReadWriteLessEqual or RHIDepthMode.ReadOnlyLessEqual => 3,
            RHIDepthMode.WriteAlways => 7,
            _ => 7
        };
        VulkanNative.VkStencilOpState stencil = new()
        {
            failOp = ToVkStencilOp(desc.Stencil.FailOp),
            passOp = ToVkStencilOp(desc.Stencil.PassOp),
            depthFailOp = ToVkStencilOp(desc.Stencil.DepthFailOp),
            compareOp = ToVkCompareOp(desc.Stencil.Compare),
            compareMask = desc.Stencil.ReadMask,
            writeMask = desc.Stencil.WriteMask,
            reference = 0
        };
        return new VulkanNative.VkPipelineDepthStencilStateCreateInfo
        {
            sType = VulkanNative.StructurePipelineDepthStencilStateCreateInfo,
            depthTestEnable = depthTest ? 1u : 0u,
            depthWriteEnable = depthWrite ? 1u : 0u,
            depthCompareOp = depthCompare,
            stencilTestEnable = desc.Stencil.Enabled ? 1u : 0u,
            front = stencil,
            back = stencil,
            minDepthBounds = 0,
            maxDepthBounds = 1
        };
    }

    private static uint ToVkCompareOp(RHICompareFunc compare) => compare switch
    {
        RHICompareFunc.Never => 0,
        RHICompareFunc.Less => 1,
        RHICompareFunc.Equal => 2,
        RHICompareFunc.LessEqual => 3,
        RHICompareFunc.Greater => 4,
        RHICompareFunc.NotEqual => 5,
        RHICompareFunc.GreaterEqual => 6,
        RHICompareFunc.Always => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(compare))
    };

    private static uint ToVkStencilOp(RHIStencilOp operation) => operation switch
    {
        RHIStencilOp.Keep => 0,
        RHIStencilOp.Zero => 1,
        RHIStencilOp.Replace => 2,
        RHIStencilOp.IncrementClamp => 3,
        RHIStencilOp.DecrementClamp => 4,
        RHIStencilOp.Invert => 5,
        RHIStencilOp.IncrementWrap => 6,
        RHIStencilOp.DecrementWrap => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static uint ToVkBlendFactor(RHIBlendFactor factor) => factor switch
    {
        RHIBlendFactor.Zero => 0,
        RHIBlendFactor.One => 1,
        RHIBlendFactor.SrcColor => 2,
        RHIBlendFactor.InvSrcColor => 3,
        RHIBlendFactor.DstColor => 4,
        RHIBlendFactor.InvDstColor => 5,
        RHIBlendFactor.SrcAlpha => 6,
        RHIBlendFactor.InvSrcAlpha => 7,
        RHIBlendFactor.DstAlpha => 8,
        RHIBlendFactor.InvDstAlpha => 9,
        RHIBlendFactor.BlendFactor => 10,
        RHIBlendFactor.InvBlendFactor => 11,
        _ => throw new ArgumentOutOfRangeException(nameof(factor))
    };

    private static uint ToVkBlendOp(RHIBlendOp operation) => operation switch
    {
        RHIBlendOp.Add => 0,
        RHIBlendOp.Subtract => 1,
        RHIBlendOp.RevSubtract => 2,
        RHIBlendOp.Min => 3,
        RHIBlendOp.Max => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static uint ToVkColorWriteMask(RHIColorWriteMask mask)
    {
        uint result = 0;
        if ((mask & RHIColorWriteMask.Red) != 0)
        {
            result |= 1;
        }

        if ((mask & RHIColorWriteMask.Green) != 0)
        {
            result |= 2;
        }

        if ((mask & RHIColorWriteMask.Blue) != 0)
        {
            result |= 4;
        }

        if ((mask & RHIColorWriteMask.Alpha) != 0)
        {
            result |= 8;
        }

        return result;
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

    private uint QueryImageSampleCounts(RHIFormat format, uint usage)
    {
        VulkanNative.VkImageFormatProperties properties = default;
        int result = _vk.GetPhysicalDeviceImageFormatProperties(
            _vk.PhysicalDevice,
            ToVkFormat(format),
            VulkanNative.ImageType2D,
            VulkanNative.ImageTilingOptimal,
            usage,
            0,
            &properties);
        return result == VulkanNative.Success ? properties.sampleCounts : VulkanNative.SampleCount1;
    }

    private uint GetMaxSceneSampleCount()
    {
        uint supported = QueryImageSampleCounts(
            RHIFormat.R16G16B16A16_Float,
            VulkanNative.ImageColorAttachment | VulkanNative.ImageTransferSrc);
        supported &= QueryImageSampleCounts(
            RHIFormat.R16G16_Float,
            VulkanNative.ImageColorAttachment);
        supported &= QueryImageSampleCounts(
            RHIFormat.D24_UNorm_S8_UInt,
            VulkanNative.ImageDepthStencilAttachment);
        if ((supported & VulkanNative.SampleCount8) != 0)
        {
            return 8;
        }
        if ((supported & VulkanNative.SampleCount4) != 0)
        {
            return 4;
        }
        if ((supported & VulkanNative.SampleCount2) != 0)
        {
            return 2;
        }
        return 1;
    }

    private void ValidatePipelineSampleCount(RHIGraphicsPipelineDesc desc)
    {
        if (desc.SampleCount is not (1 or 2 or 4 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(desc), "Pipeline sample count must be 1, 2, 4, or 8.");
        }

        foreach (RHIFormat format in desc.ColorTargetFormats)
        {
            uint mask = QueryImageSampleCounts(format, VulkanNative.ImageColorAttachment);
            if ((mask & desc.SampleCount) == 0)
            {
                throw new NotSupportedException($"The Vulkan device does not support {desc.SampleCount} samples for color format {format}.");
            }
        }

        if (desc.DepthMode != RHIDepthMode.Disabled || desc.Stencil.Enabled)
        {
            uint mask = QueryImageSampleCounts(desc.DepthTargetFormat, VulkanNative.ImageDepthStencilAttachment);
            if ((mask & desc.SampleCount) == 0)
            {
                throw new NotSupportedException($"The Vulkan device does not support {desc.SampleCount} samples for depth format {desc.DepthTargetFormat}.");
            }
        }
    }

    private static uint ToVkFormat(RHIFormat format) => format switch
    {
        RHIFormat.R8G8B8A8_UNorm => VkFormatR8G8B8A8Unorm,
        RHIFormat.R8G8B8A8_UNorm_Srgb => VkFormatR8G8B8A8Srgb,
        RHIFormat.B8G8R8A8_UNorm => VkFormatB8G8R8A8Unorm,
        RHIFormat.R10G10B10A2_UNorm => VkFormatA2B10G10R10Unorm,
        RHIFormat.R16G16B16A16_Float => 97,
        RHIFormat.R16G16_Float => 83,
        RHIFormat.R32G32B32A32_Float => 109,
        RHIFormat.R32_Float => 100,
        RHIFormat.R16_UInt => 74,
        RHIFormat.R32_UInt => 98,
        RHIFormat.R8_UNorm => 9,
        RHIFormat.R8_UInt => 13,
        RHIFormat.D32_Float => VkFormatD32Sfloat,
        RHIFormat.D24_UNorm_S8_UInt => VkFormatD24UnormS8Uint,
        RHIFormat.D16_UNorm => VkFormatD16Unorm,
        RHIFormat.BC4_UNorm => 139,
        RHIFormat.BC5_UNorm => 141,
        RHIFormat.BC7_UNorm => 145,
        RHIFormat.BC7_UNorm_Srgb => 146,
        _ => throw new NotSupportedException($"Vulkan does not support RHI format {format} for textures.")
    };

    private static bool IsDepthFormat(RHIFormat format) =>
        format is RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt or RHIFormat.D16_UNorm;

    private static bool IsUnsignedFormat(RHIFormat format) =>
        format is RHIFormat.R8_UInt or RHIFormat.R16_UInt or RHIFormat.R32_UInt;

    private static uint GetImageAspectMask(RHIFormat format) => format switch
    {
        RHIFormat.D24_UNorm_S8_UInt => VulkanNative.ImageAspectDepth | VulkanNative.ImageAspectStencil,
        RHIFormat.D32_Float or RHIFormat.D16_UNorm => VulkanNative.ImageAspectDepth,
        _ => VulkanNative.ImageAspectColor
    };

    private static uint GetSampledImageAspectMask(RHIFormat format) =>
        format == RHIFormat.D24_UNorm_S8_UInt ? VulkanNative.ImageAspectDepth : GetImageAspectMask(format);

    private static uint GetBytesPerPixel(RHIFormat format) => format switch
    {
        RHIFormat.R8_UNorm or RHIFormat.R8_UInt => 1,
        RHIFormat.R16_UInt or RHIFormat.D16_UNorm => 2,
        RHIFormat.R8G8B8A8_UNorm or RHIFormat.R8G8B8A8_UNorm_Srgb or RHIFormat.B8G8R8A8_UNorm or RHIFormat.R10G10B10A2_UNorm or
            RHIFormat.R16G16_Float or RHIFormat.R32_Float or RHIFormat.R32_UInt or RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt => 4,
        RHIFormat.R16G16B16A16_Float => 8,
        RHIFormat.R32G32B32A32_Float => 16,
        _ => throw new NotSupportedException($"Texture uploads do not support format {format}.")
    };

    private static void ValidateTextureUploadFormat(RHIFormat format)
    {
        if (IsDepthFormat(format))
        {
            throw new NotSupportedException("Depth/stencil texture uploads are not supported.");
        }

        _ = GetBytesPerPixel(format);
    }

    private static uint ToVkVertexFormat(RHIVertexFormat format) => format switch
    {
        RHIVertexFormat.Float2 => 103,
        RHIVertexFormat.Float3 => 106,
        RHIVertexFormat.Float4 => 109,
        RHIVertexFormat.UInt4 => 107,
        RHIVertexFormat.UNorm8x4 => VkFormatR8G8B8A8Unorm,
        RHIVertexFormat.UNorm16x2 => 77,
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? moduleName);

    internal sealed class BufferResource(
        ulong buffer,
        VulkanMemoryAllocator.Allocation allocation,
        ulong size,
        RHIBufferUsage usage,
        RHIHeapType heapType,
        uint memoryFlags)
    {
        internal ulong Buffer { get; } = buffer;
        internal VulkanMemoryAllocator.Allocation Allocation { get; } = allocation;
        internal void* Mapped => (void*)Allocation.Mapped;
        internal ulong Size { get; } = size;
        internal RHIBufferUsage Usage { get; } = usage;
        internal RHIHeapType HeapType { get; } = heapType;
        internal uint MemoryFlags { get; } = memoryFlags;
        internal ulong DeviceAddress { get; set; }
        internal uint BindlessIndex { get; set; } = uint.MaxValue;
    }

    internal sealed class TextureResource(
        ulong image,
        VulkanMemoryAllocator.Allocation? allocation,
        ulong view,
        ulong attachmentView,
        uint width,
        uint height,
        RHIFormat format,
        uint usage,
        uint mipLevels,
        uint arraySize,
        uint sampleCount = 1)
    {
        internal ulong Image { get; } = image;
        internal VulkanMemoryAllocator.Allocation? Allocation { get; } = allocation;
        internal ulong View { get; } = view;
        internal ulong AttachmentView { get; } = attachmentView;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal RHIFormat Format { get; } = format;
        internal uint Usage { get; } = usage;
        internal uint MipLevels { get; } = mipLevels;
        internal uint ArraySize { get; } = arraySize;
        internal uint SampleCount { get; } = sampleCount;
        internal uint Layout { get; set; }
        internal bool UploadPending { get; set; }
        internal uint BindlessIndex { get; set; } = uint.MaxValue;
        internal uint BindlessUavIndex { get; set; } = uint.MaxValue;
        internal List<TextureViewResource> Views { get; } = [];
    }

    internal sealed class TextureViewResource(
        uint id,
        TextureResource parent,
        ulong view,
        uint width,
        uint height,
        RHIFormat format)
    {
        internal uint Id { get; } = id;
        internal TextureResource Parent { get; } = parent;
        internal ulong View { get; } = view;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal RHIFormat Format { get; } = format;
        internal uint BindlessIndex { get; set; } = uint.MaxValue;
    }

    internal sealed class PipelineResource(
        ulong pipeline,
        RHIPipelineKind kind,
        ShaderPipelineLayoutResource? shaderLayout = null,
        uint sampleCount = 1,
        VulkanNative.MeshDispatchLimits? meshLimits = null)
    {
        internal ulong Pipeline { get; } = pipeline;
        internal VulkanNative.MeshDispatchLimits? MeshLimits { get; } = meshLimits;
        internal RHIPipelineKind Kind { get; } = kind;
        internal ShaderPipelineLayoutResource? ShaderLayout { get; } = shaderLayout;
        internal uint SampleCount { get; } = sampleCount;
    }

    internal sealed class ShaderBindingScratch
    {
        internal ShaderBindingValue[] Values { get; set; } = [];
        internal uint[] Offsets { get; set; } = [];
    }

    internal sealed class FrameSlot(ulong commandPool, nint commandBuffer, ulong fence, ulong queryPool)
    {
        internal ulong CommandPool { get; } = commandPool;
        internal List<nint> CommandBuffers { get; } = [commandBuffer];
        internal List<FrameCommandWorker> CommandWorkers { get; } = [];
        internal List<ShaderBindingScratch> ShaderScratch { get; } = [];
        internal ulong Fence { get; } = fence;
        internal ulong QueryPool { get; } = queryPool;
        internal ulong AcquireSemaphore { get; set; }
        internal bool AcquireWaitSubmitted { get; set; }
        internal bool ImageAcquired { get; set; }
        internal ulong DescriptorPool { get; set; }
        internal int DescriptorSetsAllocated { get; set; }
        internal int CommandBuffersIssued { get; set; }
        internal BufferResource? StagingBuffer { get; set; }
        internal BufferResource? StagingOverflow { get; set; }
        internal List<RHIBufferHandle> StagingPages { get; } = [];
        internal ulong StagingCursor { get; set; }
        internal List<PendingUpload> Uploads { get; } = [];
        internal List<Action> DeferredReleases { get; } = [];
        internal List<ProfileQuery> ProfileQueries { get; } = [];
        internal HashSet<int> AbandonedCommandListOrders { get; } = [];
        internal bool TimestampSubmitted { get; set; }
        internal int NextProfileQueryIndex;
        internal int NextCommandListOrder { get; set; }
        internal int NextCommandListToSubmit { get; set; }
        internal List<ulong> GraphicsToComputeSemaphores { get; } = [];
        internal List<ulong> ComputeToGraphicsSemaphores { get; } = [];
        internal int GraphicsToComputeSemaphoreIndex { get; set; }
        internal int ComputeToGraphicsSemaphoreIndex { get; set; }
        internal ulong PendingComputeWaitSemaphore { get; set; }
        internal ulong PendingGraphicsWaitSemaphore { get; set; }
        internal bool NeedsComputeWaitOnGraphicsReset { get; set; }
        internal bool ComputeSubmittedSinceSync { get; set; }
        internal ulong RootCursor { get; set; }
        internal ulong RootEnd { get; set; }
    }

    internal sealed class FrameCommandWorker(ulong commandPool, nint commandBuffer)
    {
        internal ulong CommandPool { get; } = commandPool;
        internal nint CommandBuffer { get; } = commandBuffer;
        internal VulkanCommandList? CommandList { get; set; }
    }

    internal readonly record struct ProfileQuery(string Name, uint StartQuery, RHIQueueType Queue);

    internal sealed class PendingUpload(
        BufferResource? buffer,
        TextureResource? texture,
        byte[] data,
        ulong destinationOffset,
        uint x,
        uint y,
        uint width,
        uint height,
        uint mipLevel)
    {
        internal BufferResource? Buffer { get; } = buffer;
        internal TextureResource? Texture { get; } = texture;
        internal byte[] Data { get; } = data;
        internal ulong DestinationOffset { get; } = destinationOffset;
        internal uint X { get; } = x;
        internal uint Y { get; } = y;
        internal uint Width { get; } = width;
        internal uint Height { get; } = height;
        internal uint MipLevel { get; } = mipLevel;
        internal ulong StagingSource { get; set; }
        internal ulong StagingOffset { get; set; }
    }
}
