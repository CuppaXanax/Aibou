using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Memory;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_FEATURE_LEVEL;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CPU_PAGE_PROPERTY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DEPTH_WRITE_MASK;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FEATURE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILL_MODE;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INDIRECT_ARGUMENT_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_MEMORY_POOL;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_LAYOUT;
using static TerraFX.Interop.DirectX.DXGI_ADAPTER_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;

namespace Aibou.RHI.D3D12;

/// <summary>Direct3D 12 implementation of the rendering hardware interface and ray-tracing capability contracts.</summary>
/// <remarks>Buffer, texture and acceleration-structure tables grow on demand. Descriptor heaps remain bounded;
/// resource creation throws <see cref="InvalidOperationException"/> if the required descriptors are unavailable.</remarks>
public sealed unsafe partial class D3D12RHIDevice : IRHIDevice, IRHIRayTracingCapability, IRHIRayTracingRefitCapability
{
    internal const int ColorAttachmentLimit = 8;
    private const int FrameSlotCount = 3;
    private const int MaxPipelines = 4096;
    private const uint MaxBindlessDescriptors = 4096;
    internal const int SkinInfluenceParameter = 13;
    private const uint MaxRtvDescriptors = 256;
    private const uint MaxDsvDescriptors = 64;
    private const ulong UploadRingCapacityBytes = 16UL * 1024 * 1024; // 16 MiB persistent mapped upload ring
    private const int MaxDeferredReleases = 4096;
    private const D3D12_FEATURE FeatureArchitecture = (D3D12_FEATURE)1;
    private const D3D12_FEATURE FeatureArchitecture1 = (D3D12_FEATURE)16;

    private readonly MemoryBudgetTracker? _budgets;
    private readonly Dictionary<nint, (MemoryDomain Domain, long Bytes)> _gpuAllocations = [];
    private IDXGIFactory4* _factory;
    private bool _tearingSupported;
    private ID3D12Device* _device;
    private ID3D12Device2* _device2;
    private ID3D12Device5* _device5;
    private ID3D12CommandQueue* _graphicsQueue;
    private ID3D12CommandQueue* _computeQueue;
    private ID3D12CommandQueue* _copyQueue;

    private ID3D12Fence* _fence;
    private ID3D12Fence* _computeFence;
    private ID3D12Fence* _copyFence;
    private bool _computeSubmitted;
    private bool _copySubmitted;
    private HANDLE _fenceEvent;
    private ulong _fenceValue;
    private readonly ulong[] _frameFenceValues = new ulong[FrameSlotCount];

    private readonly ID3D12CommandAllocator*[] _graphicsAllocators = new ID3D12CommandAllocator*[FrameSlotCount];
    private readonly ID3D12CommandAllocator*[] _computeAllocators = new ID3D12CommandAllocator*[FrameSlotCount];
    private readonly ID3D12CommandAllocator*[] _copyAllocators = new ID3D12CommandAllocator*[FrameSlotCount];

    private D3D12CommandList _graphicsCmdList = null!;
    private D3D12CommandList _computeCmdList = null!;
    private D3D12CommandList _copyCmdList = null!;
    private readonly List<ReusableCommandList> _extraGraphicsLists = [];
    private readonly List<ReusableCommandList> _extraComputeLists = [];
    private readonly HashSet<uint> _computeShaderResourceBuffers = [];
    private int _graphicsListIndex;
    private int _computeListIndex;
    private bool _graphicsSubmitted;
    private bool _frameStartTimestampRecorded;

    private sealed unsafe class ReusableCommandList
    {
        internal readonly ID3D12CommandAllocator*[] Allocators = new ID3D12CommandAllocator*[FrameSlotCount];
        internal D3D12CommandList List = null!;
    }

    internal ID3D12RootSignature* RootSignature;
    internal ID3D12DescriptorHeap* ShaderVisibleSrvHeap;
    private ID3D12DescriptorHeap* _rtvHeap;
    private ID3D12DescriptorHeap* _dsvHeap;
    private uint _srvDescriptorSize;
    private uint _rtvDescriptorSize;
    private uint _dsvDescriptorSize;

    private readonly D3D12DescriptorSlots _bindlessSlots = new((int)MaxBindlessDescriptors, "bindless");
    private readonly D3D12DescriptorSlots _rtvSlots = new((int)MaxRtvDescriptors, "RTV");
    private readonly D3D12DescriptorSlots _dsvSlots = new((int)MaxDsvDescriptors, "DSV");

    internal ID3D12CommandSignature* DrawIndexedIndirectSignature;
    internal ID3D12CommandSignature* DrawIndirectSignature;
    internal ID3D12CommandSignature* DispatchIndirectSignature;

    private ID3D12QueryHeap* _timestampQueryHeap;
    private ID3D12Resource* _timestampReadbackBuffer;
    private ulong _gpuTimestampFrequency;
    private ulong _computeTimestampFrequency;
    private const int MaxProfileScopes = 128;
    private const int TimestampSlotsPerFrame = 2 + MaxProfileScopes * 2;
    private readonly List<ProfileScopeRecord>[] _submittedScopes = CreateSubmittedScopeLists();
    private readonly bool[] _frameHasGraphicsTimestamps = new bool[FrameSlotCount];
    private readonly bool[] _frameHasComputeTimestamps = new bool[FrameSlotCount];
    private readonly QueueClockCalibration[] _frameClockCalibrations = new QueueClockCalibration[FrameSlotCount];
    private readonly GpuPassTiming[] _lastGpuPassTimings = new GpuPassTiming[MaxProfileScopes];
    private int _lastGpuPassCount;
    private int _frameScopeCount;
    private ulong _currentFrameUploadBytes;

    internal readonly record struct ProfileScopeHandle(int ScopeIndex, string Name, RHIQueueType Queue);
    internal readonly record struct ProfileScopeRecord(int ScopeIndex, string Name, RHIQueueType Queue);
    private readonly record struct QueueClockCalibration(bool Valid, ulong GraphicsGpu, ulong GraphicsCpu, ulong ComputeGpu, ulong ComputeCpu);

    private static List<ProfileScopeRecord>[] CreateSubmittedScopeLists()
    {
        var lists = new List<ProfileScopeRecord>[FrameSlotCount];
        for (int i = 0; i < FrameSlotCount; i++)
        {
            lists[i] = new List<ProfileScopeRecord>(MaxProfileScopes);
        }
        return lists;
    }

    private IDXGISwapChain3* _swapChain;
    private RHIFormat _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
    private RHIDisplayOutputMode _requestedDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
    private RHIDisplayOutputMode _actualDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
    private nint _displayCapabilitiesWindowHandle;
    private RHIDisplayOutputCapabilities _displayOutputCapabilities = new(
        supportsSdrSrgb: true, supportsHdr10Pq: false, supportsScRgb: false);
    private long _swapChainAllocationBytes;
    private readonly RHITextureHandle[] _swapChainTextures = new RHITextureHandle[FrameSlotCount];
    private RHITextureHandle _offscreenBackBuffer;
    private uint _backBufferWidth;
    private uint _backBufferHeight;

    private readonly D3D12ResourceTable<BufferEntry> _buffers = new(2048);
    private readonly D3D12ResourceTable<TextureEntry> _textures = new(1024);
    private readonly PipelineEntry[] _pipelines = new PipelineEntry[MaxPipelines];
    private readonly D3D12ResourceTable<AccelerationStructureEntry> _accelStructures = new(512);
    private readonly uint[] _freePipelineSlots = new uint[MaxPipelines];
    private int _freePipelineSlotCount;
    private uint _nextPipelineHandle = 1;

    private ulong _currentFrameIndex;
    private int _frameSlot;
    private bool _frameActive;
    private bool _disposed;

    // Persistent mapped upload staging ring + fence-retired deferred COM release queue
    private ID3D12Resource* _uploadRingResource;
    private byte* _uploadRingMappedPtr;
    private ulong _uploadRingOffset;
    private readonly ID3D12Resource*[] _shaderConstantUploadArenas = new ID3D12Resource*[FrameSlotCount];
    private readonly byte*[] _shaderConstantUploadMapped = new byte*[FrameSlotCount];
    private readonly ulong[] _shaderConstantUploadCapacities = new ulong[FrameSlotCount];
    private readonly ulong[] _shaderConstantUploadOffsets = new ulong[FrameSlotCount];
    private readonly DeferredReleaseEntry[] _deferredReleases = new DeferredReleaseEntry[MaxDeferredReleases];
    private int _deferredReleaseCount;

    /// <summary>Gets the backend name.</summary>
    public string BackendName => "Direct3D 12";
    /// <inheritdoc />
    bool IRHIDevice.SupportsAsyncCompute => !Capabilities.IsSoftwareAdapter;
    /// <inheritdoc />
    bool IRHIDevice.SupportsParallelCommandRecording => true;
    /// <summary>Gets the capabilities.</summary>
    public RHIDeviceCapabilities Capabilities { get; }
    /// <summary>Gets the current frame index.</summary>
    public ulong CurrentFrameIndex => _currentFrameIndex;
    /// <summary>Gets the frame latency.</summary>
    public int FrameLatency => FrameSlotCount;
    /// <summary>Gets the has swap chain.</summary>
    public bool HasSwapChain => _swapChain != null;
    /// <summary>Gets the back buffer format.</summary>
    public RHIFormat BackBufferFormat => _backBufferFormat;
    /// <inheritdoc />
    public RHIDisplayOutputMode ActualDisplayOutputMode => _actualDisplayOutputMode;
    /// <inheritdoc />
    public RHIDisplayOutputCapabilities DisplayOutputCapabilities => _displayOutputCapabilities;
    /// <summary>Gets or sets the last GPU frame time ms.</summary>
    public double LastGpuFrameTimeMs { get; private set; }
    /// <summary>Gets the compute command lists submitted in the most recently begun frame.</summary>
    public int AsyncComputeSubmissionsLastFrame { get; private set; }
    /// <summary>Gets or sets the last frame fence wait ms.</summary>
    public double LastFrameFenceWaitMs { get; private set; }
    /// <summary>Gets or sets the last frame upload bytes.</summary>
    public ulong LastFrameUploadBytes { get; private set; }
    /// <summary>Gets the last GPU pass timings.</summary>
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => _lastGpuPassTimings.AsSpan(0, _lastGpuPassCount);
    /// <inheritdoc />
    public bool SupportsTimestamps(RHIQueueType queueType) =>
        _timestampQueryHeap != null && _timestampReadbackBuffer != null && queueType switch
        {
            RHIQueueType.Graphics => _gpuTimestampFrequency > 0,
            RHIQueueType.Compute => _computeTimestampFrequency > 0,
            _ => false
        };
    /// <summary>Gets the pending deferred releases.</summary>
    public int PendingDeferredReleases => _deferredReleaseCount;

    internal void TrackComputeShaderResourceBuffer(RHIBufferHandle handle) =>
        _computeShaderResourceBuffers.Add(handle.Value);

    /// <summary>Initializes a new instance of <see cref="D3D12RHIDevice"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12GetDebugInterface populates debug via address-of (&).")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Dispose partially initialized native state on any construction failure.")]
    public D3D12RHIDevice(D3D12RHIOptions options, MemoryBudgetTracker? budgets = null)
    {
        _budgets = budgets;
        _backBufferWidth = options.InitialWidth;
        _backBufferHeight = options.InitialHeight;

        if (options.EnableDebugLayer)
        {
            ID3D12Debug* debug = null;
            Guid debugGuid = typeof(ID3D12Debug).GUID;
            if (DirectX.D3D12GetDebugInterface(&debugGuid, (void**)&debug) >= 0 && debug != null)
            {
                debug->EnableDebugLayer();
                debug->Release();
            }
        }

        Guid factoryGuid = typeof(IDXGIFactory4).GUID;
        uint factoryFlags = options.EnableDebugLayer ? DXGI.DXGI_CREATE_FACTORY_DEBUG : 0u;
        IDXGIFactory4* factory = null;
        int hr = DirectX.CreateDXGIFactory2(factoryFlags, &factoryGuid, (void**)&factory);
        if (hr < 0 && factoryFlags != 0)
        {
            hr = DirectX.CreateDXGIFactory2(0, &factoryGuid, (void**)&factory);
        }
        Marshal.ThrowExceptionForHR(hr);
        _factory = factory;

        Capabilities = InitializeDeviceAndCapabilities(options.AdapterPreference);
        InitializeQueuesAndSync();
        InitializeDescriptorHeapsAndRootSignature();
        InitializeCommandListsAndIndirectSignatures();
        try
        {
            InitializeTimestampQueries();
            InitializeUploadRing();

            if (options.WindowHandle != nint.Zero)
            {
                ConfigureSwapChain(options.WindowHandle, options.InitialWidth, options.InitialHeight);
            }
            else
            {
                CreateOffscreenBackBuffer(options.InitialWidth, options.InitialHeight);
            }
        }
        catch (Exception creationException)
        {
            try
            {
                Dispose(waitForGpu: false);
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException("D3D12 device construction and cleanup both failed.", creationException, cleanupException);
            }

            throw;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12 COM APIs populate local pointers via address-of (&).")]
    private RHIDeviceCapabilities InitializeDeviceAndCapabilities(RHIAdapterPreference adapterPreference)
    {
        bool preferSoftware = adapterPreference == RHIAdapterPreference.Software;
        IDXGIAdapter1* selectedAdapter = null;
        DXGI_ADAPTER_DESC1 selectedDesc = default;
        Guid deviceGuid = typeof(ID3D12Device).GUID;
        ID3D12Device* dev = null;

        if (!preferSoftware)
        {
            for (uint i = 0; ; i++)
            {
                IDXGIAdapter1* adapter = null;
                if (_factory->EnumAdapters1(i, &adapter) == DXGI.DXGI_ERROR_NOT_FOUND)
                {
                    break;
                }

                DXGI_ADAPTER_DESC1 desc;
                adapter->GetDesc1(&desc);
                if ((desc.Flags & (uint)DXGI_ADAPTER_FLAG_SOFTWARE) != 0)
                {
                    adapter->Release();
                    continue;
                }

                if (DirectX.D3D12CreateDevice((IUnknown*)adapter, D3D_FEATURE_LEVEL_12_0, &deviceGuid, (void**)&dev) >= 0)
                {
                    selectedAdapter = adapter;
                    selectedDesc = desc;
                    break;
                }
                adapter->Release();
            }
        }

        if (dev == null)
        {
            Guid adapterGuid = typeof(IDXGIAdapter1).GUID;
            IDXGIAdapter1* warp = null;
            Marshal.ThrowExceptionForHR(_factory->EnumWarpAdapter(&adapterGuid, (void**)&warp));
            warp->GetDesc1(&selectedDesc);
            Marshal.ThrowExceptionForHR(DirectX.D3D12CreateDevice((IUnknown*)warp, D3D_FEATURE_LEVEL_12_0, &deviceGuid, (void**)&dev));
            selectedAdapter = warp;
        }

        _device = dev;
        string adapterName = new string(&selectedDesc.Description.e0).TrimEnd('\0');
        ulong vram = (ulong)selectedDesc.DedicatedVideoMemory;
        bool isSoft = (selectedDesc.Flags & (uint)DXGI_ADAPTER_FLAG_SOFTWARE) != 0;
        if (selectedAdapter != null)
        {
            selectedAdapter->Release();
        }

        D3D12_FEATURE_DATA_SHADER_MODEL sm = new() { HighestShaderModel = D3D_SHADER_MODEL.D3D_SHADER_MODEL_6_6 };
        int smMajor = 6, smMinor = 0;
        if (_device->CheckFeatureSupport(D3D12_FEATURE_SHADER_MODEL, &sm, (uint)sizeof(D3D12_FEATURE_DATA_SHADER_MODEL)) >= 0)
        {
            smMajor = ((int)sm.HighestShaderModel >> 4) & 0xF;
            smMinor = (int)sm.HighestShaderModel & 0xF;
        }
        D3D12_FEATURE_DATA_D3D12_OPTIONS opt0 = default;
        _device->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS, &opt0, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS));

        D3D12_FEATURE_DATA_D3D12_OPTIONS5 opt5 = default;
        _device->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS5, &opt5, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS5));

        D3D12_FEATURE_DATA_D3D12_OPTIONS7 opt7 = default;
        _device->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS7, &opt7, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS7));

        D3D12_FEATURE_DATA_D3D12_OPTIONS1 opt1 = default;
        _device->CheckFeatureSupport(D3D12_FEATURE_D3D12_OPTIONS1, &opt1, (uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS1));

        Guid dev2Guid = typeof(ID3D12Device2).GUID;
        ID3D12Device2* dev2 = null;
        int meshShaderTier = (int)opt7.MeshShaderTier;
        if (_device->QueryInterface(&dev2Guid, (void**)&dev2) >= 0 && dev2 != null)
        {
            _device2 = dev2;
        }
        else
        {
            meshShaderTier = 0;
        }

        Guid dev5Guid = typeof(ID3D12Device5).GUID;
        ID3D12Device5* dev5 = null;
        int rayTracingTier = 0;
        if (opt5.RaytracingTier >= D3D12_RAYTRACING_TIER.D3D12_RAYTRACING_TIER_1_1
            && _device->QueryInterface(&dev5Guid, (void**)&dev5) >= 0
            && dev5 != null)
        {
            _device5 = dev5;
            rayTracingTier = (int)opt5.RaytracingTier;
        }

        return new RHIDeviceCapabilities(
            adapterName,
            vram,
            isSoft,
            smMajor,
            smMinor,
            (int)opt0.ResourceBindingTier,
            meshShaderTier,
            rayTracingTier,
            SupportsIndirectDraw: true,
            SupportsWaveOps: opt1.WaveOps != 0)
        {
            ShaderTarget = new RHIShaderTarget(RHIShaderLanguage.Hlsl, $"{smMajor}_{smMinor}"),
            MaxColorAttachments = ColorAttachmentLimit,
            MaxTextureSampleCount = GetMaxSceneSampleCount(),
            SupportsTextureCompressionBc = true,
            SupportsOutOfPassTextureClear = true,
            MemoryTopology = GetMemoryTopology(_device)
        };
    }

    private static RHIMemoryTopology GetMemoryTopology(ID3D12Device* device)
    {
        D3D12Architecture1 architecture1 = new() { NodeIndex = 0 };
        if (device->CheckFeatureSupport(FeatureArchitecture1, &architecture1, (uint)sizeof(D3D12Architecture1)) >= 0)
        {
            return architecture1.UMA != 0 ? RHIMemoryTopology.Unified : RHIMemoryTopology.Discrete;
        }

        D3D12Architecture architecture = new() { NodeIndex = 0 };
        if (device->CheckFeatureSupport(FeatureArchitecture, &architecture, (uint)sizeof(D3D12Architecture)) >= 0)
        {
            return architecture.UMA != 0 ? RHIMemoryTopology.Unified : RHIMemoryTopology.Discrete;
        }

        return RHIMemoryTopology.Unknown;
    }

    private struct D3D12Architecture
    {
        public uint NodeIndex;
        public int TileBasedRenderer;
        public int UMA;
        public int CacheCoherentUMA;
    }

    private struct D3D12Architecture1
    {
        public uint NodeIndex;
        public int TileBasedRenderer;
        public int UMA;
        public int CacheCoherentUMA;
        public int IsolatedMMU;
    }

    private void InitializeQueuesAndSync()
    {
        ID3D12CommandQueue* CreateQueue(D3D12_COMMAND_LIST_TYPE type)
        {
            Guid queueGuid = typeof(ID3D12CommandQueue).GUID;
            var desc = new D3D12_COMMAND_QUEUE_DESC { Type = type };
            ID3D12CommandQueue* q = null;
            Marshal.ThrowExceptionForHR(_device->CreateCommandQueue(&desc, &queueGuid, (void**)&q));
            return q;
        }

        _graphicsQueue = CreateQueue(D3D12_COMMAND_LIST_TYPE_DIRECT);
        _computeQueue = CreateQueue(D3D12_COMMAND_LIST_TYPE_COMPUTE);
        _copyQueue = CreateQueue(D3D12_COMMAND_LIST_TYPE_COPY);

        Guid fenceGuid = typeof(ID3D12Fence).GUID;
        ID3D12Fence* fence = null;
        Marshal.ThrowExceptionForHR(_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, &fenceGuid, (void**)&fence));
        _fence = fence;
        Marshal.ThrowExceptionForHR(_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, &fenceGuid, (void**)&fence));
        _computeFence = fence;
        Marshal.ThrowExceptionForHR(_device->CreateFence(0, D3D12_FENCE_FLAG_NONE, &fenceGuid, (void**)&fence));
        _copyFence = fence;
        _fenceEvent = Windows.CreateEventW(null, BOOL.FALSE, BOOL.FALSE, null);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12SerializeRootSignature populates errorBlob via address-of (&).")]
    private void InitializeDescriptorHeapsAndRootSignature()
    {
        Guid heapGuid = typeof(ID3D12DescriptorHeap).GUID;

        var srvDesc = new D3D12_DESCRIPTOR_HEAP_DESC
        {
            Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
            NumDescriptors = MaxBindlessDescriptors,
            Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE
        };
        ID3D12DescriptorHeap* srvHeap = null;
        Marshal.ThrowExceptionForHR(_device->CreateDescriptorHeap(&srvDesc, &heapGuid, (void**)&srvHeap));
        ShaderVisibleSrvHeap = srvHeap;
        _srvDescriptorSize = _device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);

        var rtvDesc = new D3D12_DESCRIPTOR_HEAP_DESC
        {
            Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
            NumDescriptors = MaxRtvDescriptors,
            Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE
        };
        ID3D12DescriptorHeap* rtvHeap = null;
        Marshal.ThrowExceptionForHR(_device->CreateDescriptorHeap(&rtvDesc, &heapGuid, (void**)&rtvHeap));
        _rtvHeap = rtvHeap;
        _rtvDescriptorSize = _device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_RTV);

        var dsvDesc = new D3D12_DESCRIPTOR_HEAP_DESC
        {
            Type = D3D12_DESCRIPTOR_HEAP_TYPE_DSV,
            NumDescriptors = MaxDsvDescriptors,
            Flags = D3D12_DESCRIPTOR_HEAP_FLAG_NONE
        };
        ID3D12DescriptorHeap* dsvHeap = null;
        Marshal.ThrowExceptionForHR(_device->CreateDescriptorHeap(&dsvDesc, &heapGuid, (void**)&dsvHeap));
        _dsvHeap = dsvHeap;
        _dsvDescriptorSize = _device->GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_DSV);

        // Bindless-ready root signature:
        // Slot 0: 32 x 32-bit root constants (b0, space0)
        // Slot 1: Root CBV (b1, space0) - Frame/Camera/Lights
        // Slot 2: Root SRV (t0, space0) - StructuredBuffer (Bones / Instances)
        // Slot 3: Root SRV (t1, space0) - Secondary StructuredBuffer (Prev Bones / Morphs)
        // Slot 4: Descriptor table (t0..t4095, space1) - Bindless SRV heap
        // Slot 5: Root UAV (u0, space0) - Primary RWStructuredBuffer (Visible instances / compute output)
        // Slot 6: Root UAV (u1, space0) - Secondary RWStructuredBuffer (Indirect draw args)
        // Slot 7: Descriptor table (u0..u4095, space2) - Bindless UAV texture heap (Hi-Z, compute outputs)
        // Slot 8: Root CBV (b2, space0) - Lighting & GI per-frame constants
        // The bindless SRV table also covers t0, space9 for TLAS descriptors.
        ReadOnlySpan<uint> bindlessSpaces = [1u, 4u, 5u, 6u, 7u, 8u, 9u];
        D3D12_DESCRIPTOR_RANGE* bindlessRanges = stackalloc D3D12_DESCRIPTOR_RANGE[bindlessSpaces.Length];
        for (int r = 0; r < bindlessSpaces.Length; r++)
        {
            bindlessRanges[r] = new D3D12_DESCRIPTOR_RANGE
            {
                RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV,
                NumDescriptors = MaxBindlessDescriptors,
                BaseShaderRegister = 0,
                RegisterSpace = bindlessSpaces[r],
                OffsetInDescriptorsFromTableStart = 0
            };
        }
        D3D12_DESCRIPTOR_RANGE bindlessUavRange = new()
        {
            RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_UAV,
            NumDescriptors = MaxBindlessDescriptors,
            BaseShaderRegister = 0,
            RegisterSpace = 2,
            OffsetInDescriptorsFromTableStart = 0
        };

        const int rootParameterCount = SkinInfluenceParameter + 1;
        D3D12_ROOT_PARAMETER* rootParams = stackalloc D3D12_ROOT_PARAMETER[rootParameterCount];
        rootParams[0] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, RegisterSpace = 0, Num32BitValues = SharedRootConstantWords }
        };
        rootParams[1] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_CBV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 1, RegisterSpace = 0 }
        };
        rootParams[2] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 }
        };
        rootParams[3] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 1, RegisterSpace = 0 }
        };
        rootParams[4] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = (uint)bindlessSpaces.Length, pDescriptorRanges = bindlessRanges }
        };
        rootParams[5] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_UAV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 }
        };
        rootParams[6] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_UAV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 1, RegisterSpace = 0 }
        };
        rootParams[7] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &bindlessUavRange }
        };
        rootParams[8] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_CBV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 2, RegisterSpace = 0 }
        };
        rootParams[9] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 2, RegisterSpace = 0 }
        };
        rootParams[10] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            // t3 carries smoothed normals in graphics and previous bones in the compute skin cache.
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 3, RegisterSpace = 0 }
        };
        D3D12_DESCRIPTOR_RANGE indexedRange = bindlessRanges[0];
        indexedRange.RegisterSpace = 3;
        rootParams[11] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_PIXEL,
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &indexedRange }
        };
        rootParams[12] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 4, RegisterSpace = 0 }
        };
        rootParams[SkinInfluenceParameter] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_SRV,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 5, RegisterSpace = 0 }
        };

        D3D12_STATIC_SAMPLER_DESC* samplers = stackalloc D3D12_STATIC_SAMPLER_DESC[6];
        samplers[0] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = 0,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };
        samplers[1] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc = D3D12_COMPARISON_FUNC_LESS_EQUAL,
            MaxLOD = float.MaxValue,
            ShaderRegister = 1,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };
        samplers[2] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_POINT,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = 2,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };
        samplers[3] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_POINT,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = 3,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };
        samplers[4] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = 4,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };
        samplers[5] = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER_MIN_MAG_MIP_POINT,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_MIRROR,
            ComparisonFunc = D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = 5,
            RegisterSpace = 0,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL
        };

        var rootDesc = new D3D12_ROOT_SIGNATURE_DESC
        {
            NumParameters = rootParameterCount,
            pParameters = rootParams,
            NumStaticSamplers = 6,
            pStaticSamplers = samplers,
            Flags = D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT
        };

        ID3DBlob* blob = null;
        ID3DBlob* errorBlob = null;
        int hr = DirectX.D3D12SerializeRootSignature(&rootDesc, D3D_ROOT_SIGNATURE_VERSION_1, &blob, &errorBlob);
        if (hr < 0)
        {
            string err = errorBlob != null ? Marshal.PtrToStringAnsi((nint)errorBlob->GetBufferPointer()) ?? "" : "";
            if (errorBlob != null)
            {
                errorBlob->Release();
            }

            throw new InvalidOperationException($"Failed to serialize D3D12 root signature: {err}");
        }

        Guid rsGuid = typeof(ID3D12RootSignature).GUID;
        ID3D12RootSignature* rs = null;
        hr = _device->CreateRootSignature(0, blob->GetBufferPointer(), blob->GetBufferSize(), &rsGuid, (void**)&rs);
        blob->Release();
        Marshal.ThrowExceptionForHR(hr);
        RootSignature = rs;
    }

    private void InitializeCommandListsAndIndirectSignatures()
    {
        Guid allocGuid = typeof(ID3D12CommandAllocator).GUID;
        Guid listGuid = typeof(ID3D12GraphicsCommandList).GUID;

        for (int i = 0; i < FrameLatency; i++)
        {
            ID3D12CommandAllocator* ga = null, ca = null, xa = null;
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, &allocGuid, (void**)&ga));
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_COMPUTE, &allocGuid, (void**)&ca));
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_COPY, &allocGuid, (void**)&xa));
            _graphicsAllocators[i] = ga;
            _computeAllocators[i] = ca;
            _copyAllocators[i] = xa;
        }

        ID3D12GraphicsCommandList* CreateClosedList(D3D12_COMMAND_LIST_TYPE type, ID3D12CommandAllocator* alloc)
        {
            Guid listGuidLocal = typeof(ID3D12GraphicsCommandList).GUID;
            ID3D12GraphicsCommandList* list = null;
            Marshal.ThrowExceptionForHR(_device->CreateCommandList(0, type, alloc, null, &listGuidLocal, (void**)&list));
            list->Close();
            return list;
        }

        _graphicsCmdList = new D3D12CommandList(this, RHIQueueType.Graphics, CreateClosedList(D3D12_COMMAND_LIST_TYPE_DIRECT, _graphicsAllocators[0]));
        _computeCmdList = new D3D12CommandList(this, RHIQueueType.Compute, CreateClosedList(D3D12_COMMAND_LIST_TYPE_COMPUTE, _computeAllocators[0]));
        _copyCmdList = new D3D12CommandList(this, RHIQueueType.Transfer, CreateClosedList(D3D12_COMMAND_LIST_TYPE_COPY, _copyAllocators[0]));

        Guid sigGuid = typeof(ID3D12CommandSignature).GUID;
        var drawArg = new D3D12_INDIRECT_ARGUMENT_DESC { Type = D3D12_INDIRECT_ARGUMENT_TYPE_DRAW_INDEXED };
        var drawSigDesc = new D3D12_COMMAND_SIGNATURE_DESC
        {
            ByteStride = (uint)sizeof(D3D12_DRAW_INDEXED_ARGUMENTS),
            NumArgumentDescs = 1,
            pArgumentDescs = &drawArg
        };
        ID3D12CommandSignature* drawSig = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommandSignature(&drawSigDesc, null, &sigGuid, (void**)&drawSig));
        DrawIndexedIndirectSignature = drawSig;

        var drawInstArg = new D3D12_INDIRECT_ARGUMENT_DESC { Type = D3D12_INDIRECT_ARGUMENT_TYPE_DRAW };
        var drawInstSigDesc = new D3D12_COMMAND_SIGNATURE_DESC
        {
            ByteStride = (uint)sizeof(D3D12_DRAW_ARGUMENTS),
            NumArgumentDescs = 1,
            pArgumentDescs = &drawInstArg
        };
        ID3D12CommandSignature* drawInstSig = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommandSignature(&drawInstSigDesc, null, &sigGuid, (void**)&drawInstSig));
        DrawIndirectSignature = drawInstSig;

        var dispatchArg = new D3D12_INDIRECT_ARGUMENT_DESC { Type = D3D12_INDIRECT_ARGUMENT_TYPE_DISPATCH };
        var dispatchSigDesc = new D3D12_COMMAND_SIGNATURE_DESC
        {
            ByteStride = (uint)sizeof(D3D12_DISPATCH_ARGUMENTS),
            NumArgumentDescs = 1,
            pArgumentDescs = &dispatchArg
        };
        ID3D12CommandSignature* dispSig = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommandSignature(&dispatchSigDesc, null, &sigGuid, (void**)&dispSig));
        DispatchIndirectSignature = dispSig;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "GetTimestampFrequency populates freq via address-of (&).")]
    private void InitializeTimestampQueries()
    {
        ulong graphicsFreq = 0;
        if (_graphicsQueue->GetTimestampFrequency(&graphicsFreq) >= 0 && graphicsFreq > 0)
        {
            _gpuTimestampFrequency = graphicsFreq;
        }

        ulong computeFreq = 0;
        if (_computeQueue != null && _computeQueue->GetTimestampFrequency(&computeFreq) >= 0 && computeFreq > 0)
        {
            _computeTimestampFrequency = computeFreq;
        }

        if (_gpuTimestampFrequency == 0 && _computeTimestampFrequency == 0)
        {
            return;
        }

        var qDesc = new D3D12_QUERY_HEAP_DESC
        {
            Type = D3D12_QUERY_HEAP_TYPE_TIMESTAMP,
            Count = TimestampSlotsPerFrame * (uint)FrameLatency
        };
        Guid qGuid = typeof(ID3D12QueryHeap).GUID;
        ID3D12QueryHeap* qh = null;
        if (_device->CreateQueryHeap(&qDesc, &qGuid, (void**)&qh) >= 0)
        {
            _timestampQueryHeap = qh;
            _timestampReadbackBuffer = CreateRawBufferResource((ulong)TimestampSlotsPerFrame * (ulong)FrameLatency * sizeof(ulong), D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_FLAG_NONE);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Release the committed upload resource for any Map failure before rethrowing.")]
    private void InitializeUploadRing()
    {
        ID3D12Resource* resource = CreateRawBufferResource(UploadRingCapacityBytes, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
        try
        {
            Marshal.ThrowExceptionForHR(resource->Map(0, &readRange, &mapped));
        }
        catch
        {
            ReleaseGpuResource((IUnknown*)resource);
            throw;
        }

        _uploadRingResource = resource;
        _uploadRingMappedPtr = (byte*)mapped;
        _uploadRingOffset = 0;
    }

    private bool TryReserveUploadRing(ulong byteCount, ulong alignment, out ulong offset)
    {
        ulong aligned = (_uploadRingOffset + (alignment - 1)) & ~(alignment - 1);
        if (aligned + byteCount <= UploadRingCapacityBytes)
        {
            offset = aligned;
            _uploadRingOffset = aligned + byteCount;
            return true;
        }
        if (byteCount <= UploadRingCapacityBytes)
        {
            WaitIdle();
            _uploadRingOffset = byteCount;
            offset = 0;
            return true;
        }
        offset = 0;
        return false;
    }





    /// <summary>Uploads the supplied unmanaged elements to a GPU buffer at a byte offset.</summary>
    public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
    {
        if (data.IsEmpty)
        {
            return;
        }

        ref var entry = ref _buffers[handle.Value];
        ulong byteCount = (ulong)data.Length * (ulong)sizeof(T);
        if (dstOffsetBytes > entry.SizeBytes || byteCount > entry.SizeBytes - dstOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(dstOffsetBytes), "Upload exceeds the destination buffer capacity.");
        }

        _currentFrameUploadBytes += byteCount;

        if (entry.HeapType == RHIHeapType.Upload)
        {
            fixed (T* src = data)
            {
                Buffer.MemoryCopy(src, (byte*)entry.MappedPtr + dstOffsetBytes, (long)(entry.SizeBytes - dstOffsetBytes), (long)byteCount);
            }
        }
        else
        {
            UploadBufferDataStaged(entry.Resource, data, dstOffsetBytes, byteCount);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UploadBufferDataStaged<T>(ID3D12Resource* dstRes, ReadOnlySpan<T> data, ulong dstOffsetBytes, ulong byteCount) where T : unmanaged
    {
        // Chunk large DEFAULT-heap uploads into 4 MB slices to avoid single-shot CopyBufferRegion TDRs on mobile/integrated GPUs.
        const ulong MaxChunkBytes = 4UL * 1024UL * 1024UL;
        fixed (T* srcBase = data)
        {
            byte* srcBytes = (byte*)srcBase;
            ulong copied = 0;
            while (copied < byteCount)
            {
                ulong chunk = System.Math.Min(MaxChunkBytes, byteCount - copied);
                if (TryReserveUploadRing(chunk, 16, out ulong ringOffset))
                {
                    Buffer.MemoryCopy(srcBytes + copied, _uploadRingMappedPtr + ringOffset, (long)chunk, (long)chunk);
                    ID3D12Resource* ringRes = _uploadRingResource;
                    ulong dstOff = dstOffsetBytes + copied;
                    ulong len = chunk;
                    ulong srcOff = ringOffset;
                    ExecuteImmediateUpload(cmd =>
                    {
                        cmd->CopyBufferRegion(dstRes, dstOff, ringRes, srcOff, len);
                    });
                }
                else
                {
                    ID3D12Resource* staging = CreateRawBufferResource(chunk, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
                    void* mapped = null;
                    bool mappedSuccessfully = false;
                    try
                    {
                        var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
                        Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
                        mappedSuccessfully = true;
                        Buffer.MemoryCopy(srcBytes + copied, mapped, (long)chunk, (long)chunk);
                        staging->Unmap(0, null);
                        mappedSuccessfully = false;

                        ulong dstOff = dstOffsetBytes + copied;
                        ulong len = chunk;
                        ExecuteImmediateUpload(cmd =>
                        {
                            cmd->CopyBufferRegion(dstRes, dstOff, staging, 0, len);
                        });
                    }
                    finally
                    {
                        if (mappedSuccessfully)
                        {
                            staging->Unmap(0, null);
                        }

                        ReleaseGpuResource((IUnknown*)staging);
                    }
                }

                copied += chunk;
            }
        }
    }

    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => _buffers[handle.Value].BindlessIndex;
    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => _textures[handle.Value].BindlessIndex;
    /// <summary>Gets the bindless UAV index.</summary>
    public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => _textures[handle.Value].BindlessUavIndex;




    /// <summary>Acquires a command list for recording work on the requested queue.</summary>



    /// <summary>Attempts to readback texture 2D.</summary>

    private unsafe delegate void ImmediateRecordCallback(ID3D12GraphicsCommandList* cmd);






    private static D3D12_DEPTH_STENCIL_DESC CreateDepthStencilDesc(RHIDepthMode depthMode, RHIStencilDesc stencil)
    {
        var faceOp = new D3D12_DEPTH_STENCILOP_DESC
        {
            StencilFailOp = ToD3D12StencilOp(stencil.FailOp),
            StencilDepthFailOp = ToD3D12StencilOp(stencil.DepthFailOp),
            StencilPassOp = ToD3D12StencilOp(stencil.PassOp),
            StencilFunc = ToD3D12CompareFunc(stencil.Compare)
        };

        return new D3D12_DEPTH_STENCIL_DESC
        {
            DepthEnable = depthMode != RHIDepthMode.Disabled ? BOOL.TRUE : BOOL.FALSE,
            DepthWriteMask = (depthMode == RHIDepthMode.ReadWriteLessEqual || depthMode == RHIDepthMode.WriteAlways)
                ? D3D12_DEPTH_WRITE_MASK_ALL
                : D3D12_DEPTH_WRITE_MASK_ZERO,
            DepthFunc = depthMode == RHIDepthMode.WriteAlways
                ? D3D12_COMPARISON_FUNC_ALWAYS
                : D3D12_COMPARISON_FUNC_LESS_EQUAL,
            StencilEnable = stencil.Enabled ? BOOL.TRUE : BOOL.FALSE,
            StencilReadMask = stencil.ReadMask,
            StencilWriteMask = stencil.WriteMask,
            FrontFace = faceOp,
            BackFace = faceOp
        };
    }

    private static D3D12_COMPARISON_FUNC ToD3D12CompareFunc(RHICompareFunc func) => func switch
    {
        RHICompareFunc.Never => D3D12_COMPARISON_FUNC_NEVER,
        RHICompareFunc.Less => D3D12_COMPARISON_FUNC_LESS,
        RHICompareFunc.Equal => D3D12_COMPARISON_FUNC_EQUAL,
        RHICompareFunc.LessEqual => D3D12_COMPARISON_FUNC_LESS_EQUAL,
        RHICompareFunc.Greater => D3D12_COMPARISON_FUNC_GREATER,
        RHICompareFunc.NotEqual => D3D12_COMPARISON_FUNC_NOT_EQUAL,
        RHICompareFunc.GreaterEqual => D3D12_COMPARISON_FUNC_GREATER_EQUAL,
        _ => D3D12_COMPARISON_FUNC_ALWAYS
    };

    private static D3D12_STENCIL_OP ToD3D12StencilOp(RHIStencilOp op) => op switch
    {
        RHIStencilOp.Zero => D3D12_STENCIL_OP.D3D12_STENCIL_OP_ZERO,
        RHIStencilOp.Replace => D3D12_STENCIL_OP.D3D12_STENCIL_OP_REPLACE,
        RHIStencilOp.IncrementClamp => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INCR_SAT,
        RHIStencilOp.DecrementClamp => D3D12_STENCIL_OP.D3D12_STENCIL_OP_DECR_SAT,
        RHIStencilOp.Invert => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INVERT,
        RHIStencilOp.IncrementWrap => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INCR,
        RHIStencilOp.DecrementWrap => D3D12_STENCIL_OP.D3D12_STENCIL_OP_DECR,
        _ => D3D12_STENCIL_OP.D3D12_STENCIL_OP_KEEP
    };

    private static D3D12_BLEND ToD3D12Blend(RHIBlendFactor factor) => factor switch
    {
        RHIBlendFactor.Zero => D3D12_BLEND.D3D12_BLEND_ZERO,
        RHIBlendFactor.One => D3D12_BLEND.D3D12_BLEND_ONE,
        RHIBlendFactor.SrcColor => D3D12_BLEND.D3D12_BLEND_SRC_COLOR,
        RHIBlendFactor.InvSrcColor => D3D12_BLEND.D3D12_BLEND_INV_SRC_COLOR,
        RHIBlendFactor.SrcAlpha => D3D12_BLEND.D3D12_BLEND_SRC_ALPHA,
        RHIBlendFactor.InvSrcAlpha => D3D12_BLEND.D3D12_BLEND_INV_SRC_ALPHA,
        RHIBlendFactor.DstColor => D3D12_BLEND.D3D12_BLEND_DEST_COLOR,
        RHIBlendFactor.InvDstColor => D3D12_BLEND.D3D12_BLEND_INV_DEST_COLOR,
        RHIBlendFactor.DstAlpha => D3D12_BLEND.D3D12_BLEND_DEST_ALPHA,
        RHIBlendFactor.InvDstAlpha => D3D12_BLEND.D3D12_BLEND_INV_DEST_ALPHA,
        RHIBlendFactor.BlendFactor => D3D12_BLEND.D3D12_BLEND_BLEND_FACTOR,
        RHIBlendFactor.InvBlendFactor => D3D12_BLEND.D3D12_BLEND_INV_BLEND_FACTOR,
        _ => D3D12_BLEND.D3D12_BLEND_ONE
    };

    private static D3D12_BLEND_OP ToD3D12BlendOp(RHIBlendOp op) => op switch
    {
        RHIBlendOp.Subtract => D3D12_BLEND_OP.D3D12_BLEND_OP_SUBTRACT,
        RHIBlendOp.RevSubtract => D3D12_BLEND_OP.D3D12_BLEND_OP_REV_SUBTRACT,
        RHIBlendOp.Min => D3D12_BLEND_OP.D3D12_BLEND_OP_MIN,
        RHIBlendOp.Max => D3D12_BLEND_OP.D3D12_BLEND_OP_MAX,
        _ => D3D12_BLEND_OP.D3D12_BLEND_OP_ADD
    };

    private static D3D12_RENDER_TARGET_BLEND_DESC ToD3D12RenderTargetBlend(in RHIBlendDesc b) => new()
    {
        BlendEnable = b.Enabled ? BOOL.TRUE : BOOL.FALSE,
        LogicOpEnable = BOOL.FALSE,
        SrcBlend = ToD3D12Blend(b.SrcColor),
        DestBlend = ToD3D12Blend(b.DstColor),
        BlendOp = ToD3D12BlendOp(b.ColorOp),
        SrcBlendAlpha = ToD3D12Blend(b.SrcAlpha),
        DestBlendAlpha = ToD3D12Blend(b.DstAlpha),
        BlendOpAlpha = ToD3D12BlendOp(b.AlphaOp),
        LogicOp = D3D12_LOGIC_OP.D3D12_LOGIC_OP_NOOP,
        RenderTargetWriteMask = (byte)b.WriteMask
    };

    private static D3D12_BLEND_DESC CreateBlendDesc(
        RHIBlendDesc[]? targetBlends,
        RHIBlendDesc? blendState,
        RHIBlendMode fallbackMode,
        bool colorWriteEnabled,
        int targetCount)
    {
        var desc = new D3D12_BLEND_DESC();
        if (targetBlends is { Length: > 0 })
        {
            bool independent = false;
            for (int i = 1; i < targetBlends.Length; i++)
            {
                if (targetBlends[i] != targetBlends[0])
                {
                    independent = true;
                    break;
                }
            }

            if (independent)
            {
                desc.IndependentBlendEnable = BOOL.TRUE;
                for (int i = 0; i < targetCount; i++)
                {
                    RHIBlendDesc tb = i < targetBlends.Length ? targetBlends[i] : targetBlends[^1];
                    desc.RenderTarget[i] = ToD3D12RenderTargetBlend(in tb);
                }
            }
            else
            {
                desc.RenderTarget[0] = ToD3D12RenderTargetBlend(in targetBlends[0]);
            }

            return desc;
        }

        RHIBlendDesc resolved = blendState ?? RHIBlendDesc.FromMode(fallbackMode, colorWriteEnabled);
        desc.RenderTarget[0] = ToD3D12RenderTargetBlend(in resolved);
        return desc;
    }

    internal static D3D12_RESOURCE_STATES ToD3D12State(RHIResourceState state) => state switch
    {
        RHIResourceState.VertexAndConstantBuffer => D3D12_RESOURCE_STATE_VERTEX_AND_CONSTANT_BUFFER,
        RHIResourceState.IndexBuffer => D3D12_RESOURCE_STATE_INDEX_BUFFER,
        RHIResourceState.RenderTarget => D3D12_RESOURCE_STATE_RENDER_TARGET,
        RHIResourceState.UnorderedAccess => D3D12_RESOURCE_STATE_UNORDERED_ACCESS,
        RHIResourceState.DepthWrite => D3D12_RESOURCE_STATE_DEPTH_WRITE,
        RHIResourceState.DepthRead => D3D12_RESOURCE_STATE_DEPTH_READ,
        RHIResourceState.ShaderResource => D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
        RHIResourceState.IndirectArgument => D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT,
        RHIResourceState.CopyDest => D3D12_RESOURCE_STATE_COPY_DEST,
        RHIResourceState.CopySource => D3D12_RESOURCE_STATE_COPY_SOURCE,
        RHIResourceState.ResolveSource => D3D12_RESOURCE_STATE_RESOLVE_SOURCE,
        RHIResourceState.ResolveDest => D3D12_RESOURCE_STATE_RESOLVE_DEST,
        RHIResourceState.Present => D3D12_RESOURCE_STATE_PRESENT,
        _ => D3D12_RESOURCE_STATE_COMMON
    };

    internal static DXGI_FORMAT ToDxgiFormat(RHIFormat fmt) => fmt switch
    {
        RHIFormat.R8G8B8A8_UNorm => DXGI_FORMAT_R8G8B8A8_UNORM,
        RHIFormat.R8G8B8A8_UNorm_Srgb => DXGI_FORMAT_R8G8B8A8_UNORM_SRGB,
        RHIFormat.R10G10B10A2_UNorm => DXGI_FORMAT_R10G10B10A2_UNORM,
        RHIFormat.B8G8R8A8_UNorm => DXGI_FORMAT_B8G8R8A8_UNORM,
        RHIFormat.R16G16B16A16_Float => DXGI_FORMAT_R16G16B16A16_FLOAT,
        RHIFormat.R16G16_Float => DXGI_FORMAT_R16G16_FLOAT,
        RHIFormat.R32G32B32A32_Float => DXGI_FORMAT_R32G32B32A32_FLOAT,
        RHIFormat.R32_Float => DXGI_FORMAT_R32_FLOAT,
        RHIFormat.D32_Float => DXGI_FORMAT_D32_FLOAT,
        RHIFormat.D24_UNorm_S8_UInt => DXGI_FORMAT_D24_UNORM_S8_UINT,
        RHIFormat.R16_UInt => DXGI_FORMAT_R16_UINT,
        RHIFormat.R32_UInt => DXGI_FORMAT_R32_UINT,
        RHIFormat.R8_UNorm => DXGI_FORMAT_R8_UNORM,
        RHIFormat.R8_UInt => DXGI_FORMAT_R8_UINT,
        RHIFormat.D16_UNorm => DXGI_FORMAT_D16_UNORM,
        RHIFormat.BC4_UNorm => DXGI_FORMAT_BC4_UNORM,
        RHIFormat.BC5_UNorm => DXGI_FORMAT_BC5_UNORM,
        RHIFormat.BC7_UNorm => DXGI_FORMAT_BC7_UNORM,
        RHIFormat.BC7_UNorm_Srgb => DXGI_FORMAT_BC7_UNORM_SRGB,
        _ => DXGI_FORMAT_UNKNOWN
    };

    internal static uint GetBytesPerPixel(RHIFormat fmt) => fmt switch
    {
        RHIFormat.R8_UNorm or RHIFormat.R8_UInt => 1u,
        RHIFormat.R16_UInt or RHIFormat.D16_UNorm => 2u,
        RHIFormat.R16G16B16A16_Float => 8u,
        RHIFormat.R32G32B32A32_Float => 16u,
        _ => 4u
    };

    /// <summary>Releases all resources used by this instance.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 is dynamically obtained via COM QueryInterface.")]
    public void Dispose()
    {
        Dispose(waitForGpu: true);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 is dynamically obtained via COM QueryInterface.")]
    private void Dispose(bool waitForGpu)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (waitForGpu)
        {
            WaitIdle();
        }

        for (uint i = 1; i < _accelStructures.HandleLimit; i++)
        {
            if (_accelStructures[i].Active)
            {
                DestroyAccelerationStructure(new RHIAccelerationStructureHandle(i));
            }
        }

        for (uint i = 1; i < _buffers.HandleLimit; i++)
        {
            if (_buffers[i].Active)
            {
                DestroyBuffer(new RHIBufferHandle(i));
            }
        }

        for (uint i = 1; i < _textures.HandleLimit; i++)
        {
            if (_textures[i].Active)
            {
                DestroyTexture(new RHITextureHandle(i));
            }
        }

        for (int i = 0; i < MaxPipelines; i++)
        {
            if (_pipelines[i].Active)
            {
                DestroyPipeline(new RHIPipelineHandle((uint)i));
            }
        }

        FlushDeferredReleases(ulong.MaxValue);

        if (_uploadRingResource != null)
        {
            _uploadRingResource->Unmap(0, null);
            ReleaseGpuResource((IUnknown*)_uploadRingResource);
            _uploadRingResource = null;
        }
        for (int i = 0; i < _shaderConstantUploadArenas.Length; i++)
        {
            if (_shaderConstantUploadArenas[i] != null)
            {
                _shaderConstantUploadArenas[i]->Unmap(0, null);
                ReleaseGpuResource((IUnknown*)_shaderConstantUploadArenas[i]);
                _shaderConstantUploadArenas[i] = null;
                _shaderConstantUploadMapped[i] = null;
            }
        }

        if (_timestampReadbackBuffer != null)
        {
            ReleaseGpuResource((IUnknown*)_timestampReadbackBuffer);
        }

        if (_timestampQueryHeap != null)
        {
            _timestampQueryHeap->Release();
        }

        if (DrawIndexedIndirectSignature != null)
        {
            DrawIndexedIndirectSignature->Release();
        }

        if (DrawIndirectSignature != null)
        {
            DrawIndirectSignature->Release();
        }

        if (DispatchIndirectSignature != null)
        {
            DispatchIndirectSignature->Release();
        }

        if (_graphicsCmdList != null)
        {
            _graphicsCmdList.ReleaseNative();
        }

        if (_computeCmdList != null)
        {
            _computeCmdList.ReleaseNative();
        }

        if (_copyCmdList != null)
        {
            _copyCmdList.ReleaseNative();
        }
        ReleaseReusableLists(_extraGraphicsLists);
        ReleaseReusableLists(_extraComputeLists);

        for (int i = 0; i < FrameLatency; i++)
        {
            if (_graphicsAllocators[i] != null)
            {
                _graphicsAllocators[i]->Release();
            }

            if (_computeAllocators[i] != null)
            {
                _computeAllocators[i]->Release();
            }

            if (_copyAllocators[i] != null)
            {
                _copyAllocators[i]->Release();
            }
        }

        if (_swapChain != null)
        {
            _swapChain->Release();
            ReleaseSwapChainAllocation();
        }

        if (ShaderVisibleSrvHeap != null)
        {
            ShaderVisibleSrvHeap->Release();
        }

        if (_rtvHeap != null)
        {
            _rtvHeap->Release();
        }

        if (_dsvHeap != null)
        {
            _dsvHeap->Release();
        }

        if (RootSignature != null)
        {
            RootSignature->Release();
        }

        if (_copyFence != null)
        {
            _copyFence->Release();
        }
        if (_computeFence != null)
        {
            _computeFence->Release();
        }
        if (_fence != null)
        {
            _fence->Release();
        }

        if (_fenceEvent != HANDLE.NULL)
        {
            Windows.CloseHandle(_fenceEvent);
        }

        if (_graphicsQueue != null)
        {
            _graphicsQueue->Release();
        }

        if (_computeQueue != null)
        {
            _computeQueue->Release();
        }

        if (_copyQueue != null)
        {
            _copyQueue->Release();
        }

        if (_device5 != null)
        {
            _device5->Release();
        }

        if (_device2 != null)
        {
            _device2->Release();
        }

        if (_device != null)
        {
            _device->Release();
        }

        if (_factory != null)
        {
            _factory->Release();
        }
    }

    private static void ReleaseReusableLists(List<ReusableCommandList> lists)
    {
        foreach (ReusableCommandList entry in lists)
        {
            entry.List?.ReleaseNative();
            for (int slot = 0; slot < entry.Allocators.Length; slot++)
            {
                if (entry.Allocators[slot] != null)
                {
                    entry.Allocators[slot]->Release();
                }
            }
        }
        lists.Clear();
    }
}
