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

namespace Aibou.Rhi.D3D12;

/// <summary>Represents d 3D 12r hi device.</summary>
public sealed unsafe class D3D12RhiDevice : IRhiDevice, IRhiRayTracingCapability
{
    private const int MaxBuffers = 2048;
    private const int MaxTextures = 1024;
    private const int MaxPipelines = 4096;
    private const int MaxAccelStructures = 512;
    private const uint MaxBindlessDescriptors = 4096;
    private const uint MaxRtvDescriptors = 256;
    private const uint MaxDsvDescriptors = 64;
    private const ulong UploadRingCapacityBytes = 16UL * 1024 * 1024; // 16 MiB persistent mapped upload ring
    private const int MaxDeferredReleases = 4096;

    private readonly MemoryBudgetTracker? _budgets;
    private IDXGIFactory4* _factory;
    private bool _tearingSupported;
    private ID3D12Device* _device;
    private ID3D12Device2* _device2;
    private ID3D12Device5* _device5;
    private ID3D12CommandQueue* _graphicsQueue;
    private ID3D12CommandQueue* _computeQueue;
    private ID3D12CommandQueue* _copyQueue;

    private ID3D12Fence* _fence;
    private HANDLE _fenceEvent;
    private ulong _fenceValue;
    private readonly ulong[] _frameFenceValues = new ulong[3];

    private readonly ID3D12CommandAllocator*[] _graphicsAllocators = new ID3D12CommandAllocator*[3];
    private readonly ID3D12CommandAllocator*[] _computeAllocators = new ID3D12CommandAllocator*[3];
    private readonly ID3D12CommandAllocator*[] _copyAllocators = new ID3D12CommandAllocator*[3];

    private D3D12CommandList _graphicsCmdList = null!;
    private D3D12CommandList _computeCmdList = null!;
    private D3D12CommandList _copyCmdList = null!;

    internal ID3D12RootSignature* RootSignature;
    internal ID3D12DescriptorHeap* ShaderVisibleSrvHeap;
    private ID3D12DescriptorHeap* _rtvHeap;
    private ID3D12DescriptorHeap* _dsvHeap;
    private uint _srvDescriptorSize;
    private uint _rtvDescriptorSize;
    private uint _dsvDescriptorSize;

    private uint _nextBindlessIndex;
    private int _nextRtvIndex;
    private int _nextDsvIndex;

    internal ID3D12CommandSignature* DrawIndexedIndirectSignature;
    internal ID3D12CommandSignature* DrawIndirectSignature;
    internal ID3D12CommandSignature* DispatchIndirectSignature;

    private ID3D12QueryHeap* _timestampQueryHeap;
    private ID3D12Resource* _timestampReadbackBuffer;
    private ulong _gpuTimestampFrequency;
    private const int MaxProfileScopes = 32;
    private const int TimestampSlotsPerFrame = 2 + MaxProfileScopes * 2;
    private readonly string?[] _scopeNames = new string?[3 * MaxProfileScopes];
    private readonly int[] _scopeCounts = new int[3];
    private readonly int[] _scopeStack = new int[MaxProfileScopes];
    private readonly GpuPassTiming[] _lastGpuPassTimings = new GpuPassTiming[MaxProfileScopes];
    private int _lastGpuPassCount;
    private int _scopeDepth;
    private int _ignoredScopeDepth;
    private ulong _currentFrameUploadBytes;

    private IDXGISwapChain3* _swapChain;
    private readonly RhiTextureHandle[] _swapChainTextures = new RhiTextureHandle[3];
    private RhiTextureHandle _offscreenBackBuffer;
    private uint _backBufferWidth;
    private uint _backBufferHeight;

    private readonly BufferEntry[] _buffers = new BufferEntry[MaxBuffers];
    private readonly TextureEntry[] _textures = new TextureEntry[MaxTextures];
    private readonly PipelineEntry[] _pipelines = new PipelineEntry[MaxPipelines];
    private readonly AccelerationStructureEntry[] _accelStructures = new AccelerationStructureEntry[MaxAccelStructures];
    private readonly uint[] _freePipelineSlots = new uint[MaxPipelines];
    private int _freePipelineSlotCount;
    private readonly uint[] _freeAccelSlots = new uint[MaxAccelStructures];
    private int _freeAccelSlotCount;
    private readonly uint[] _freeBindlessSlots = new uint[MaxBindlessDescriptors];
    private int _freeBindlessSlotCount;
    private uint _nextBufferHandle = 1;
    private uint _nextTextureHandle = 1;
    private uint _nextPipelineHandle = 1;
    private uint _nextAccelHandle = 1;

    private ulong _currentFrameIndex;
    private int _frameSlot;
    private bool _frameActive;
    private bool _disposed;

    // Persistent mapped upload staging ring + fence-retired deferred COM release queue
    private ID3D12Resource* _uploadRingResource;
    private byte* _uploadRingMappedPtr;
    private ulong _uploadRingOffset;
    private readonly DeferredReleaseEntry[] _deferredReleases = new DeferredReleaseEntry[MaxDeferredReleases];
    private int _deferredReleaseCount;

    /// <summary>Gets the backend name.</summary>
    public string BackendName => "Direct3D 12";
    /// <summary>Gets the capabilities.</summary>
    public RhiDeviceCapabilities Capabilities { get; }
    /// <summary>Gets the current frame index.</summary>
    public ulong CurrentFrameIndex => _currentFrameIndex;
    /// <summary>Gets the frame latency.</summary>
    public int FrameLatency => 3;
    /// <summary>Gets the has swap chain.</summary>
    public bool HasSwapChain => _swapChain != null;
    /// <summary>Gets the back buffer format.</summary>
    public RhiFormat BackBufferFormat => RhiFormat.R8G8B8A8_UNorm;
    /// <summary>Gets or sets the last GPU frame time ms.</summary>
    public double LastGpuFrameTimeMs { get; private set; }
    /// <summary>Gets or sets the last frame fence wait ms.</summary>
    public double LastFrameFenceWaitMs { get; private set; }
    /// <summary>Gets or sets the last frame upload bytes.</summary>
    public ulong LastFrameUploadBytes { get; private set; }
    /// <summary>Gets the last GPU pass timings.</summary>
    public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => _lastGpuPassTimings.AsSpan(0, _lastGpuPassCount);
    /// <summary>Gets the pending deferred releases.</summary>
    public int PendingDeferredReleases => _deferredReleaseCount;

    /// <summary>Initializes a new instance of <see cref="D3D12RhiDevice"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12GetDebugInterface populates debug via address-of (&).")]
    public D3D12RhiDevice(D3D12RhiOptions options, MemoryBudgetTracker? budgets = null)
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12 COM APIs populate local pointers via address-of (&).")]
    private RhiDeviceCapabilities InitializeDeviceAndCapabilities(RhiAdapterPreference adapterPreference)
    {
        bool preferSoftware = adapterPreference == RhiAdapterPreference.Software;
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
                    break;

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
        if (selectedAdapter != null) selectedAdapter->Release();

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

        return new RhiDeviceCapabilities(
            adapterName,
            vram,
            isSoft,
            smMajor,
            smMinor,
            (int)opt0.ResourceBindingTier,
            meshShaderTier,
            rayTracingTier,
            SupportsIndirectDraw: true,
            SupportsWaveOps: opt1.WaveOps != 0);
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
        D3D12_DESCRIPTOR_RANGE* bindlessRanges = stackalloc D3D12_DESCRIPTOR_RANGE[5];
        uint* bindlessSpaces = stackalloc uint[5] { 1u, 4u, 5u, 6u, 7u };
        for (int r = 0; r < 5; r++)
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

        D3D12_ROOT_PARAMETER* rootParams = stackalloc D3D12_ROOT_PARAMETER[13];
        rootParams[0] = new D3D12_ROOT_PARAMETER
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,
            ShaderVisibility = D3D12_SHADER_VISIBILITY_ALL,
            Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, RegisterSpace = 0, Num32BitValues = 40 }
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
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 5, pDescriptorRanges = bindlessRanges }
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
            ShaderVisibility = D3D12_SHADER_VISIBILITY_VERTEX,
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
            NumParameters = 13,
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
            if (errorBlob != null) errorBlob->Release();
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

        _graphicsCmdList = new D3D12CommandList(this, RhiQueueType.Graphics, CreateClosedList(D3D12_COMMAND_LIST_TYPE_DIRECT, _graphicsAllocators[0]));
        _computeCmdList = new D3D12CommandList(this, RhiQueueType.Compute, CreateClosedList(D3D12_COMMAND_LIST_TYPE_COMPUTE, _computeAllocators[0]));
        _copyCmdList = new D3D12CommandList(this, RhiQueueType.Transfer, CreateClosedList(D3D12_COMMAND_LIST_TYPE_COPY, _copyAllocators[0]));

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
        ulong freq = 0;
        if (_graphicsQueue->GetTimestampFrequency(&freq) < 0 || freq == 0) return;
        _gpuTimestampFrequency = freq;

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
            _timestampReadbackBuffer = CreateRawBufferResource((ulong)(TimestampSlotsPerFrame * FrameLatency * sizeof(ulong)), D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_FLAG_NONE);
        }
    }

    private void InitializeUploadRing()
    {
        _uploadRingResource = CreateRawBufferResource(UploadRingCapacityBytes, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
        Marshal.ThrowExceptionForHR(_uploadRingResource->Map(0, &readRange, &mapped));
        _uploadRingMappedPtr = (byte*)mapped;
        _uploadRingOffset = 0;
        _budgets?.RecordAllocation(MemoryDomain.GpuUpload, (long)UploadRingCapacityBytes);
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

    private void EnqueueDeferredRelease(IUnknown* comPtr, uint pipelineSlotToFree = 0)
    {
        if (comPtr == null) return;
        if (_deferredReleaseCount >= MaxDeferredReleases)
        {
            WaitIdle();
            FlushDeferredReleases(ulong.MaxValue);
        }
        _deferredReleases[_deferredReleaseCount++] = new DeferredReleaseEntry
        {
            ComObjectPtr = (nint)comPtr,
            RetireFenceValue = _fenceValue + 1,
            PipelineSlotToFree = pipelineSlotToFree
        };
    }

    private void FlushDeferredReleases(ulong completedFenceValue)
    {
        int write = 0;
        for (int i = 0; i < _deferredReleaseCount; i++)
        {
            ref var entry = ref _deferredReleases[i];
            if (entry.RetireFenceValue <= completedFenceValue)
            {
                ((IUnknown*)entry.ComObjectPtr)->Release();
                if (entry.PipelineSlotToFree != 0 && _freePipelineSlotCount < MaxPipelines)
                {
                    _freePipelineSlots[_freePipelineSlotCount++] = entry.PipelineSlotToFree;
                }
            }
            else
            {
                _deferredReleases[write++] = entry;
            }
        }
        _deferredReleaseCount = write;
    }

    private uint AllocatePipelineSlot()
    {
        if (_freePipelineSlotCount > 0)
        {
            return _freePipelineSlots[--_freePipelineSlotCount];
        }

        if (_nextPipelineHandle < MaxPipelines)
        {
            return _nextPipelineHandle++;
        }

        FlushDeferredReleases(_fence->GetCompletedValue());
        if (_freePipelineSlotCount > 0)
        {
            return _freePipelineSlots[--_freePipelineSlotCount];
        }

        if (_deferredReleaseCount > 0)
        {
            WaitIdle();
            FlushDeferredReleases(ulong.MaxValue);
            if (_freePipelineSlotCount > 0)
            {
                return _freePipelineSlots[--_freePipelineSlotCount];
            }
        }

        throw new InvalidOperationException("D3D12 pipeline table exhausted.");
    }

    private void CreateOffscreenBackBuffer(uint width, uint height)
    {
        if (_offscreenBackBuffer.IsValid) DestroyTexture(_offscreenBackBuffer);
        _offscreenBackBuffer = CreateTexture(new RhiTextureDesc(
            width, height,
            RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc,
            DebugName: "OffscreenBackBuffer"));
    }

    /// <summary>Performs the configure swap chain operation.</summary>
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height)
    {
        WaitIdle();
        _backBufferWidth = width;
        _backBufferHeight = height;

        if (windowHandle == nint.Zero)
        {
            CreateOffscreenBackBuffer(width, height);
            return;
        }

        if (_swapChain != null)
        {
            for (int i = 0; i < FrameLatency; i++)
            {
                if (_swapChainTextures[i].IsValid) DestroyTexture(_swapChainTextures[i]);
                _swapChainTextures[i] = RhiTextureHandle.Invalid;
            }
            _swapChain->Release();
            _swapChain = null;
        }

        _tearingSupported = QueryTearingSupport();
        uint swapChainFlags = _tearingSupported ? (uint)DXGI_SWAP_CHAIN_FLAG.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;

        var scDesc = new DXGI_SWAP_CHAIN_DESC1
        {
            Width = width,
            Height = height,
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            BufferUsage = DXGI.DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = (uint)FrameLatency,
            SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD,
            Flags = swapChainFlags
        };

        IDXGISwapChain1* sc1 = null;
        Marshal.ThrowExceptionForHR(_factory->CreateSwapChainForHwnd(
            (IUnknown*)_graphicsQueue,
            (HWND)windowHandle,
            &scDesc, null, null, &sc1));

        Guid sc3Guid = typeof(IDXGISwapChain3).GUID;
        IDXGISwapChain3* sc3 = null;
        Marshal.ThrowExceptionForHR(sc1->QueryInterface(&sc3Guid, (void**)&sc3));
        sc1->Release();
        _swapChain = sc3;

        Guid resGuid = typeof(ID3D12Resource).GUID;
        for (uint i = 0; i < FrameLatency; i++)
        {
            ID3D12Resource* bb = null;
            Marshal.ThrowExceptionForHR(_swapChain->GetBuffer(i, &resGuid, (void**)&bb));
            int rtvIdx = _nextRtvIndex++;
            var rtvHandle = GetRtvCpuHandle(rtvIdx);
            _device->CreateRenderTargetView(bb, null, rtvHandle);

            uint id = _nextTextureHandle++;
            _textures[id] = new TextureEntry
            {
                Resource = bb,
                Width = width,
                Height = height,
                Format = RhiFormat.R8G8B8A8_UNorm,
                Usage = RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc,
                RtvIndex = rtvIdx,
                DsvIndex = -1,
                BindlessIndex = BindlessDescriptorIndex.Invalid,
                IsSwapChainBackBuffer = true,
                Active = true
            };
            _swapChainTextures[i] = new RhiTextureHandle(id);
        }
    }

    /// <summary>Performs the resize swap chain operation.</summary>
    public void ResizeSwapChain(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (width == _backBufferWidth && height == _backBufferHeight) return;

        WaitIdle();
        FlushDeferredReleases(ulong.MaxValue);
        _backBufferWidth = width;
        _backBufferHeight = height;

        if (_swapChain == null)
        {
            CreateOffscreenBackBuffer(width, height);
            return;
        }

        // Release all swapchain backbuffer COM refs before ResizeBuffers
        for (int i = 0; i < FrameLatency; i++)
        {
            var h = _swapChainTextures[i];
            if (h.IsValid)
            {
                ref var tex = ref _textures[h.Value];
                if (tex.Resource != null)
                {
                    tex.Resource->Release();
                    tex.Resource = null;
                }
                tex.Active = false;
            }
        }

        uint resizeFlags = _tearingSupported ? (uint)DXGI_SWAP_CHAIN_FLAG.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;
        Marshal.ThrowExceptionForHR(_swapChain->ResizeBuffers((uint)FrameLatency, width, height, DXGI_FORMAT_R8G8B8A8_UNORM, resizeFlags));

        Guid resGuid = typeof(ID3D12Resource).GUID;
        for (uint i = 0; i < FrameLatency; i++)
        {
            ID3D12Resource* bb = null;
            Marshal.ThrowExceptionForHR(_swapChain->GetBuffer(i, &resGuid, (void**)&bb));
            var h = _swapChainTextures[i];
            int rtvIdx = h.IsValid ? _textures[h.Value].RtvIndex : _nextRtvIndex++;
            _device->CreateRenderTargetView(bb, null, GetRtvCpuHandle(rtvIdx));

            uint id = h.IsValid ? h.Value : _nextTextureHandle++;
            _textures[id] = new TextureEntry
            {
                Resource = bb,
                Width = width,
                Height = height,
                Format = RhiFormat.R8G8B8A8_UNorm,
                Usage = RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc,
                RtvIndex = rtvIdx,
                DsvIndex = -1,
                BindlessIndex = BindlessDescriptorIndex.Invalid,
                IsSwapChainBackBuffer = true,
                Active = true
            };
            _swapChainTextures[i] = new RhiTextureHandle(id);
        }
    }

    /// <summary>Gets the back buffer texture.</summary>
    public RhiTextureHandle GetBackBufferTexture()
    {
        if (_swapChain != null)
        {
            uint idx = _swapChain->GetCurrentBackBufferIndex();
            return _swapChainTextures[idx];
        }
        return _offscreenBackBuffer;
    }

    /// <summary>Performs the present operation.</summary>
    public void Present(bool vsync = true)
    {
        if (_swapChain != null)
        {
            uint flags = !vsync && _tearingSupported ? DXGI.DXGI_PRESENT_ALLOW_TEARING : 0u;
            _swapChain->Present(vsync ? 1u : 0u, flags);
        }
    }

    private bool QueryTearingSupport()
    {
        if (_factory == null) return false;
        Guid factory5Guid = typeof(IDXGIFactory5).GUID;
        void* rawFactory5 = null;
        if (_factory->QueryInterface(&factory5Guid, &rawFactory5).FAILED)
            return false;
        IDXGIFactory5* factory5 = (IDXGIFactory5*)rawFactory5;
        try
        {
            int allowTearing;
            if (factory5->CheckFeatureSupport(DXGI_FEATURE.DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allowTearing, sizeof(int)).FAILED)
                return false;
            return allowTearing != 0;
        }
        finally
        {
            factory5->Release();
        }
    }

    private ID3D12Resource* CreateRawBufferResource(ulong sizeBytes, D3D12_HEAP_TYPE heapType, D3D12_RESOURCE_STATES initialState, D3D12_RESOURCE_FLAGS flags)
    {
        var heapProps = new D3D12_HEAP_PROPERTIES
        {
            Type = heapType,
            CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
            MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN
        };
        var resDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = D3D12_RESOURCE_DIMENSION_BUFFER,
            Width = System.Math.Max(256UL, sizeBytes),
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = DXGI_FORMAT_UNKNOWN,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            Flags = flags
        };
        Guid resGuid = typeof(ID3D12Resource).GUID;
        ID3D12Resource* res = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommittedResource(&heapProps, D3D12_HEAP_FLAG_NONE, &resDesc, initialState, null, &resGuid, (void**)&res));
        return res;
    }

    /// <summary>Creates buffer.</summary>
    public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
    {
        uint id = _nextBufferHandle++;
        if (id >= MaxBuffers) throw new InvalidOperationException("D3D12 buffer table exhausted.");

        ulong alignedSize = (desc.Usage & RhiBufferUsage.Constant) != 0
            ? (desc.SizeBytes + 255UL) & ~255UL
            : System.Math.Max(16UL, desc.SizeBytes);

        D3D12_HEAP_TYPE heapType = desc.HeapType switch
        {
            RhiHeapType.Upload => D3D12_HEAP_TYPE_UPLOAD,
            RhiHeapType.Readback => D3D12_HEAP_TYPE_READBACK,
            _ => D3D12_HEAP_TYPE_DEFAULT
        };

        D3D12_RESOURCE_STATES initialState = heapType switch
        {
            D3D12_HEAP_TYPE_UPLOAD => D3D12_RESOURCE_STATE_GENERIC_READ,
            D3D12_HEAP_TYPE_READBACK => D3D12_RESOURCE_STATE_COPY_DEST,
            _ => D3D12_RESOURCE_STATE_COMMON
        };

        D3D12_RESOURCE_FLAGS flags = (desc.Usage & RhiBufferUsage.UnorderedAccess) != 0
            ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS
            : D3D12_RESOURCE_FLAG_NONE;

        ID3D12Resource* res = CreateRawBufferResource(alignedSize, heapType, initialState, flags);
        ulong gpuVa = res->GetGPUVirtualAddress();
        void* mappedPtr = null;
        if (desc.HeapType == RhiHeapType.Upload)
        {
            var emptyRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(res->Map(0, &emptyRange, &mappedPtr));
        }

        BindlessDescriptorIndex bindless = BindlessDescriptorIndex.Invalid;

        if ((desc.Usage & RhiBufferUsage.ShaderResource) != 0 && desc.StructureStrideBytes > 0)
        {
            uint slot = _nextBindlessIndex++;
            var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
            {
                Format = DXGI_FORMAT_UNKNOWN,
                ViewDimension = D3D12_SRV_DIMENSION_BUFFER,
                Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                Buffer = new D3D12_BUFFER_SRV
                {
                    FirstElement = 0,
                    NumElements = (uint)(desc.SizeBytes / desc.StructureStrideBytes),
                    StructureByteStride = desc.StructureStrideBytes
                }
            };
            _device->CreateShaderResourceView(res, &srvDesc, GetSrvCpuHandle(slot));
            bindless = new BindlessDescriptorIndex(slot);
        }

        _buffers[id] = new BufferEntry
        {
            Resource = res,
            MappedPtr = mappedPtr,
            GpuVirtualAddress = gpuVa,
            SizeBytes = alignedSize,
            HeapType = desc.HeapType,
            Usage = desc.Usage,
            BindlessIndex = bindless,
            Active = true
        };

        _budgets?.RecordAllocation(
            desc.HeapType == RhiHeapType.Upload ? MemoryDomain.GpuUpload : MemoryDomain.GpuResident,
            (long)alignedSize);

        return new RhiBufferHandle(id);
    }

    /// <summary>Destroys buffer.</summary>
    public void DestroyBuffer(RhiBufferHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxBuffers) return;
        ref var entry = ref _buffers[handle.Value];
        if (!entry.Active) return;
        if (entry.Resource != null)
        {
            if (entry.MappedPtr != null)
            {
                entry.Resource->Unmap(0, null);
                entry.MappedPtr = null;
            }
            EnqueueDeferredRelease((IUnknown*)entry.Resource);
            entry.Resource = null;
        }
        entry.GpuVirtualAddress = 0;
        _budgets?.RecordRelease(
            entry.HeapType == RhiHeapType.Upload ? MemoryDomain.GpuUpload : MemoryDomain.GpuResident,
            (long)entry.SizeBytes);
        entry.Active = false;
    }

    /// <summary>Performs the upload buffer data operation.</summary>
    public void UploadBufferData<T>(RhiBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
    {
        if (data.IsEmpty) return;
        ref var entry = ref _buffers[handle.Value];
        ulong byteCount = (ulong)data.Length * (ulong)sizeof(T);
        _currentFrameUploadBytes += byteCount;

        if (entry.HeapType == RhiHeapType.Upload)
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
                    var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
                    Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
                    Buffer.MemoryCopy(srcBytes + copied, mapped, (long)chunk, (long)chunk);
                    staging->Unmap(0, null);

                    ulong dstOff = dstOffsetBytes + copied;
                    ulong len = chunk;
                    ExecuteImmediateUpload(cmd =>
                    {
                        cmd->CopyBufferRegion(dstRes, dstOff, staging, 0, len);
                    });
                    staging->Release();
                }

                copied += chunk;
            }
        }
    }

    /// <summary>Creates texture.</summary>
    public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
    {
        uint id = _nextTextureHandle++;
        if (id >= MaxTextures) throw new InvalidOperationException("D3D12 texture table exhausted.");

        DXGI_FORMAT dxgiFormat = ToDxgiFormat(desc.Format);
        bool depthWithSrv = (desc.Format == RhiFormat.D32_Float || desc.Format == RhiFormat.D16_UNorm) &&
                            (desc.Usage & RhiTextureUsage.DepthStencil) != 0 &&
                            (desc.Usage & RhiTextureUsage.ShaderResource) != 0;
        DXGI_FORMAT resourceFormat = depthWithSrv
            ? (desc.Format == RhiFormat.D16_UNorm ? DXGI_FORMAT_R16_TYPELESS : DXGI_FORMAT_R32_TYPELESS)
            : dxgiFormat;
        D3D12_RESOURCE_FLAGS flags = D3D12_RESOURCE_FLAG_NONE;
        if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0) flags |= D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0) flags |= D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;
        if ((desc.Usage & RhiTextureUsage.UnorderedAccess) != 0) flags |= D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;

        D3D12_RESOURCE_STATES initialState = (desc.Usage & RhiTextureUsage.DepthStencil) != 0
            ? D3D12_RESOURCE_STATE_DEPTH_WRITE
            : (desc.Usage & RhiTextureUsage.RenderTarget) != 0
                ? D3D12_RESOURCE_STATE_RENDER_TARGET
                : D3D12_RESOURCE_STATE_COMMON;

        var heapProps = new D3D12_HEAP_PROPERTIES { Type = D3D12_HEAP_TYPE_DEFAULT };
        var resDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            Width = desc.Width,
            Height = desc.Height,
            DepthOrArraySize = (ushort)desc.ArraySize,
            MipLevels = (ushort)desc.MipLevels,
            Format = resourceFormat,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN,
            Flags = flags
        };

        D3D12_CLEAR_VALUE clearVal = default;
        D3D12_CLEAR_VALUE* pClear = null;
        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            clearVal.Format = dxgiFormat;
            clearVal.DepthStencil = new D3D12_DEPTH_STENCIL_VALUE { Depth = 1.0f, Stencil = 0 };
            pClear = &clearVal;
        }
        else if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
        {
            clearVal.Format = dxgiFormat;
            clearVal.Color[0] = 0f; clearVal.Color[1] = 0f; clearVal.Color[2] = 0f; clearVal.Color[3] = 1f;
            pClear = &clearVal;
        }

        Guid resGuid = typeof(ID3D12Resource).GUID;
        ID3D12Resource* res = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommittedResource(&heapProps, D3D12_HEAP_FLAG_NONE, &resDesc, initialState, pClear, &resGuid, (void**)&res));

        int rtvIdx = -1;
        if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
        {
            rtvIdx = _nextRtvIndex++;
            _device->CreateRenderTargetView(res, null, GetRtvCpuHandle(rtvIdx));
        }

        int dsvIdx = -1;
        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            dsvIdx = _nextDsvIndex++;
            var dsvDesc = new D3D12_DEPTH_STENCIL_VIEW_DESC
            {
                Format = dxgiFormat,
                ViewDimension = D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D
            };
            _device->CreateDepthStencilView(res, &dsvDesc, GetDsvCpuHandle(dsvIdx));
        }

        BindlessDescriptorIndex bindless = BindlessDescriptorIndex.Invalid;
        if ((desc.Usage & RhiTextureUsage.ShaderResource) != 0 && ((desc.Usage & RhiTextureUsage.DepthStencil) == 0 || depthWithSrv))
        {
            uint slot = _nextBindlessIndex++;
            var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
            {
                Format = depthWithSrv
                    ? (desc.Format == RhiFormat.D16_UNorm ? DXGI_FORMAT_R16_UNORM : DXGI_FORMAT_R32_FLOAT)
                    : dxgiFormat,
                ViewDimension = D3D12_SRV_DIMENSION_TEXTURE2D,
                Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                Texture2D = new D3D12_TEX2D_SRV { MipLevels = desc.MipLevels }
            };
            _device->CreateShaderResourceView(res, &srvDesc, GetSrvCpuHandle(slot));
            bindless = new BindlessDescriptorIndex(slot);
        }

        BindlessDescriptorIndex bindlessUav = BindlessDescriptorIndex.Invalid;
        if ((desc.Usage & RhiTextureUsage.UnorderedAccess) != 0)
        {
            uint slot = _nextBindlessIndex++;
            var uavDesc = new D3D12_UNORDERED_ACCESS_VIEW_DESC
            {
                Format = dxgiFormat,
                ViewDimension = D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D
            };
            _device->CreateUnorderedAccessView(res, null, &uavDesc, GetSrvCpuHandle(slot));
            bindlessUav = new BindlessDescriptorIndex(slot);
        }

        _textures[id] = new TextureEntry
        {
            Resource = res,
            Width = desc.Width,
            Height = desc.Height,
            Format = desc.Format,
            Usage = desc.Usage,
            RtvIndex = rtvIdx,
            DsvIndex = dsvIdx,
            BindlessIndex = bindless,
            BindlessUavIndex = bindlessUav,
            CurrentState = initialState,
            Active = true
        };

        _budgets?.RecordAllocation(MemoryDomain.GpuResident, (long)desc.Width * desc.Height * 4);
        return new RhiTextureHandle(id);
    }

    /// <summary>Destroys texture.</summary>
    public void DestroyTexture(RhiTextureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxTextures) return;
        ref var entry = ref _textures[handle.Value];
        if (!entry.Active) return;
        if (entry.Resource != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.Resource);
            entry.Resource = null;
        }
        _budgets?.RecordRelease(MemoryDomain.GpuResident, (long)entry.Width * entry.Height * 4);
        entry.Active = false;
    }

    /// <summary>Performs the upload texture 2D operation.</summary>
    public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
        => UploadTextureMip(handle, rgbaPixels, width, height, 0);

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

        if (!handle.IsValid || handle.Value >= MaxTextures)
        {
            throw new ArgumentOutOfRangeException(nameof(handle), "Invalid texture handle.");
        }

        ref var entry = ref _textures[handle.Value];
        if (!entry.Active || entry.Resource == null)
        {
            throw new ArgumentException("Texture handle is not active.", nameof(handle));
        }

        if ((ulong)x + width > entry.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Upload region exceeds texture width.");
        }

        if ((ulong)y + height > entry.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Upload region exceeds texture height.");
        }

        uint bytesPerPixel = GetBytesPerPixel(entry.Format);
        uint dstRowBytes = width * bytesPerPixel;
        uint srcStride = sourceRowStrideBytes == 0 ? dstRowBytes : sourceRowStrideBytes;
        if (srcStride < dstRowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRowStrideBytes), "Source row stride must be at least width * bytesPerPixel.");
        }

        ulong requiredSourceBytes = ((ulong)(height - 1) * srcStride) + dstRowBytes;
        if ((ulong)rgbaPixels.Length < requiredSourceBytes)
        {
            throw new ArgumentException("Source pixel span is smaller than required for the specified region and stride.", nameof(rgbaPixels));
        }

        _currentFrameUploadBytes += (ulong)dstRowBytes * height;
        uint rowPitch = (dstRowBytes + 255u) & ~255u;
        ulong uploadSize = (ulong)rowPitch * height;

        ID3D12Resource* staging = CreateRawBufferResource(uploadSize, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
        Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
        fixed (byte* src = rgbaPixels)
        {
            for (uint row = 0; row < height; row++)
            {
                Buffer.MemoryCopy(
                    src + ((nuint)row * srcStride),
                    (byte*)mapped + ((nuint)row * rowPitch),
                    rowPitch,
                    dstRowBytes);
            }
        }
        staging->Unmap(0, null);

        ID3D12Resource* texRes = entry.Resource;
        DXGI_FORMAT texFmt = ToDxgiFormat(entry.Format);
        D3D12_RESOURCE_STATES stateBefore = entry.CurrentState;
        const D3D12_RESOURCE_STATES srvState = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;

        ExecuteImmediateUpload(cmd =>
        {
            if (stateBefore != D3D12_RESOURCE_STATE_COPY_DEST)
            {
                var toCopy = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = texRes,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = stateBefore,
                        StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                    }
                };
                cmd->ResourceBarrier(1, &toCopy);
            }

            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = texRes,
                Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                SubresourceIndex = 0
            };
            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = staging,
                Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                {
                    Offset = 0,
                    Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                    {
                        Format = texFmt,
                        Width = width,
                        Height = height,
                        Depth = 1,
                        RowPitch = rowPitch
                    }
                }
            };
            cmd->CopyTextureRegion(&dstLoc, x, y, 0, &srcLoc, null);

            var toSrv = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = texRes,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = D3D12_RESOURCE_STATE_COPY_DEST,
                    StateAfter = srvState
                }
            };
            cmd->ResourceBarrier(1, &toSrv);
        });

        entry.CurrentState = srvState;
        staging->Release();
    }

    /// <summary>Performs the upload texture mip operation.</summary>
    public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        _currentFrameUploadBytes += (ulong)rgbaPixels.Length;
        ref var entry = ref _textures[handle.Value];
        uint bytesPerPixel = GetBytesPerPixel(entry.Format);
        uint srcRowBytes = width * bytesPerPixel;
        uint rowPitch = (srcRowBytes + 255u) & ~255u;
        ulong uploadSize = (ulong)rowPitch * height;

        ID3D12Resource* staging = CreateRawBufferResource(uploadSize, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
        Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
        fixed (byte* src = rgbaPixels)
        {
            for (uint y = 0; y < height; y++)
            {
                Buffer.MemoryCopy(src + y * srcRowBytes, (byte*)mapped + y * rowPitch, rowPitch, srcRowBytes);
            }
        }
        staging->Unmap(0, null);

        ID3D12Resource* texRes = entry.Resource;
        DXGI_FORMAT texFmt = ToDxgiFormat(entry.Format);
        D3D12_RESOURCE_STATES stateBefore = entry.CurrentState;
        const D3D12_RESOURCE_STATES srvState = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        ExecuteImmediateUpload(cmd =>
        {
            var toCopy = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = texRes,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = stateBefore,
                    StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                }
            };
            cmd->ResourceBarrier(1, &toCopy);

            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = texRes,
                Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                SubresourceIndex = mipLevel
            };
            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = staging,
                Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                {
                    Offset = 0,
                    Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                    {
                        Format = texFmt,
                        Width = width,
                        Height = height,
                        Depth = 1,
                        RowPitch = rowPitch
                    }
                }
            };
            cmd->CopyTextureRegion(&dstLoc, 0, 0, 0, &srcLoc, null);

            var toSrv = toCopy;
            toSrv.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
            toSrv.Transition.StateAfter = srvState;
            cmd->ResourceBarrier(1, &toSrv);
        });

        entry.CurrentState = srvState;
        staging->Release();
    }

    /// <summary>Creates graphics pipeline.</summary>
    public RhiPipelineHandle CreateGraphicsPipeline(RhiGraphicsPipelineDesc desc)
    {
        uint id = AllocatePipelineSlot();

        int elemCount = desc.VertexLayout.Length;
        D3D12_INPUT_ELEMENT_DESC* inputElems = stackalloc D3D12_INPUT_ELEMENT_DESC[System.Math.Max(1, elemCount)];
        nint* semanticPtrs = stackalloc nint[System.Math.Max(1, elemCount)];
        try
        {
            for (int i = 0; i < elemCount; i++)
            {
                semanticPtrs[i] = Marshal.StringToHGlobalAnsi(desc.VertexLayout[i].SemanticName);
                inputElems[i] = new D3D12_INPUT_ELEMENT_DESC
                {
                    SemanticName = (sbyte*)semanticPtrs[i],
                    SemanticIndex = desc.VertexLayout[i].SemanticIndex,
                    Format = desc.VertexLayout[i].Format switch
                    {
                        RhiVertexFormat.Float2 => DXGI_FORMAT_R32G32_FLOAT,
                        RhiVertexFormat.Float3 => DXGI_FORMAT_R32G32B32_FLOAT,
                        RhiVertexFormat.Float4 => DXGI_FORMAT_R32G32B32A32_FLOAT,
                        RhiVertexFormat.UInt4 => DXGI_FORMAT_R32G32B32A32_UINT,
                        RhiVertexFormat.UNorm8x4 => DXGI_FORMAT_R8G8B8A8_UNORM,
                        RhiVertexFormat.UNorm16x2 => DXGI_FORMAT_R16G16_UNORM,
                        _ => DXGI_FORMAT_R32G32B32_FLOAT
                    },
                    InputSlot = 0,
                    AlignedByteOffset = desc.VertexLayout[i].OffsetBytes,
                    InputSlotClass = D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA
                };
            }

            fixed (byte* vsPtr = desc.VertexShaderBytecode.Span)
            fixed (byte* psPtr = desc.PixelShaderBytecode.Span)
            {
                var psoDesc = new D3D12_GRAPHICS_PIPELINE_STATE_DESC
                {
                    pRootSignature = RootSignature,
                    VS = new D3D12_SHADER_BYTECODE { pShaderBytecode = vsPtr, BytecodeLength = (nuint)desc.VertexShaderBytecode.Length },
                    PS = new D3D12_SHADER_BYTECODE { pShaderBytecode = psPtr, BytecodeLength = (nuint)desc.PixelShaderBytecode.Length },
                    InputLayout = new D3D12_INPUT_LAYOUT_DESC
                    {
                        pInputElementDescs = elemCount > 0 ? inputElems : null,
                        NumElements = (uint)elemCount
                    },
                    RasterizerState = new D3D12_RASTERIZER_DESC
                    {
                        FillMode = D3D12_FILL_MODE_SOLID,
                        CullMode = desc.CullMode switch
                        {
                            RhiCullMode.None => D3D12_CULL_MODE_NONE,
                            RhiCullMode.Front => D3D12_CULL_MODE_FRONT,
                            _ => D3D12_CULL_MODE_BACK
                        },
                        FrontCounterClockwise = BOOL.TRUE,
                        DepthClipEnable = BOOL.TRUE
                    },
                    BlendState = CreateBlendDesc(desc.TargetBlends, desc.BlendState, desc.BlendMode, desc.ColorWriteEnabled, desc.ColorTargetFormats.Length),
                    DepthStencilState = CreateDepthStencilDesc(desc.DepthMode, desc.Stencil),
                    SampleMask = uint.MaxValue,
                    PrimitiveTopologyType = desc.Topology == RhiPrimitiveTopology.LineList
                        ? D3D12_PRIMITIVE_TOPOLOGY_TYPE_LINE
                        : D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE,
                    NumRenderTargets = (uint)desc.ColorTargetFormats.Length,
                    DSVFormat = (desc.DepthMode != RhiDepthMode.Disabled || desc.Stencil.Enabled)
                        ? ToDxgiFormat(desc.DepthTargetFormat)
                        : DXGI_FORMAT_UNKNOWN,
                    SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 }
                };

                for (int i = 0; i < desc.ColorTargetFormats.Length && i < 8; i++)
                {
                    psoDesc.RTVFormats[i] = ToDxgiFormat(desc.ColorTargetFormats[i]);
                }

                Guid psoGuid = typeof(ID3D12PipelineState).GUID;
                ID3D12PipelineState* pso = null;
                Marshal.ThrowExceptionForHR(_device->CreateGraphicsPipelineState(&psoDesc, &psoGuid, (void**)&pso));

                _pipelines[id] = new PipelineEntry
                {
                    Pso = pso,
                    Kind = RhiPipelineKind.Graphics,
                    Topology = desc.Topology == RhiPrimitiveTopology.LineList
                        ? D3D_PRIMITIVE_TOPOLOGY_LINELIST
                        : D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST,
                    Active = true
                };
            }
        }
        finally
        {
            for (int i = 0; i < elemCount; i++)
            {
                if (semanticPtrs[i] != nint.Zero) Marshal.FreeHGlobal(semanticPtrs[i]);
            }
        }

        return new RhiPipelineHandle(id);
    }

    /// <summary>Creates compute pipeline.</summary>
    public RhiPipelineHandle CreateComputePipeline(RhiComputePipelineDesc desc)
    {
        uint id = AllocatePipelineSlot();
        fixed (byte* csPtr = desc.ComputeShaderBytecode.Span)
        {
            var psoDesc = new D3D12_COMPUTE_PIPELINE_STATE_DESC
            {
                pRootSignature = RootSignature,
                CS = new D3D12_SHADER_BYTECODE { pShaderBytecode = csPtr, BytecodeLength = (nuint)desc.ComputeShaderBytecode.Length }
            };
            Guid psoGuid = typeof(ID3D12PipelineState).GUID;
            ID3D12PipelineState* pso = null;
            Marshal.ThrowExceptionForHR(_device->CreateComputePipelineState(&psoDesc, &psoGuid, (void**)&pso));
            _pipelines[id] = new PipelineEntry { Pso = pso, Kind = RhiPipelineKind.Compute, Active = true };
        }
        return new RhiPipelineHandle(id);
    }

    /// <summary>Creates mesh pipeline.</summary>
    public RhiPipelineHandle CreateMeshPipeline(RhiMeshPipelineDesc desc)
    {
        if (_device2 == null || Capabilities.MeshShaderTier < 1)
        {
            throw new NotSupportedException("D3D12 adapter does not support mesh shader pipelines (MeshShaderTier < 1).");
        }

        uint id = AllocatePipelineSlot();
        byte* streamBuf = stackalloc byte[1024];
        new Span<byte>(streamBuf, 1024).Clear();

        fixed (byte* asPtr = desc.AmplificationShaderBytecode.Span)
        fixed (byte* msPtr = desc.MeshShaderBytecode.Span)
        fixed (byte* psPtr = desc.PixelShaderBytecode.Span)
        {
            var writer = new MeshPsoStreamWriter(streamBuf, 1024);
            nint rootSigPtr = (nint)RootSignature;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_ROOT_SIGNATURE, in rootSigPtr, sizeof(nint));

            if (!desc.AmplificationShaderBytecode.IsEmpty)
            {
                var asCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = asPtr, BytecodeLength = (nuint)desc.AmplificationShaderBytecode.Length };
                writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_AS, in asCode, sizeof(nint));
            }

            var msCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = msPtr, BytecodeLength = (nuint)desc.MeshShaderBytecode.Length };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_MS, in msCode, sizeof(nint));

            if (!desc.PixelShaderBytecode.IsEmpty)
            {
                var psCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = psPtr, BytecodeLength = (nuint)desc.PixelShaderBytecode.Length };
                writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_PS, in psCode, sizeof(nint));
            }

            var blend = CreateBlendDesc(desc.TargetBlends, desc.BlendState, desc.BlendMode, desc.ColorWriteEnabled, desc.ColorTargetFormats.Length);
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_BLEND, in blend, 4);

            uint sampleMask = uint.MaxValue;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_SAMPLE_MASK, in sampleMask, 4);

            var raster = new D3D12_RASTERIZER_DESC
            {
                FillMode = D3D12_FILL_MODE_SOLID,
                CullMode = desc.CullMode switch
                {
                    RhiCullMode.None => D3D12_CULL_MODE_NONE,
                    RhiCullMode.Front => D3D12_CULL_MODE_FRONT,
                    _ => D3D12_CULL_MODE_BACK
                },
                FrontCounterClockwise = BOOL.TRUE,
                DepthClipEnable = BOOL.TRUE
            };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_RASTERIZER, in raster, 4);

            var depthStencil = CreateDepthStencilDesc(desc.DepthMode, desc.Stencil);
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_DEPTH_STENCIL, in depthStencil, 4);

            var rtvFormats = new D3D12_RT_FORMAT_ARRAY { NumRenderTargets = (uint)desc.ColorTargetFormats.Length };
            for (int i = 0; i < desc.ColorTargetFormats.Length && i < 8; i++)
            {
                rtvFormats.RTFormats[i] = ToDxgiFormat(desc.ColorTargetFormats[i]);
            }
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_RENDER_TARGET_FORMATS, in rtvFormats, 4);

            DXGI_FORMAT dsvFormat = (desc.DepthMode != RhiDepthMode.Disabled || desc.Stencil.Enabled)
                ? ToDxgiFormat(desc.DepthTargetFormat)
                : DXGI_FORMAT_UNKNOWN;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_DEPTH_STENCIL_FORMAT, in dsvFormat, 4);

            var sampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_SAMPLE_DESC, in sampleDesc, 4);

            var streamDesc = new D3D12_PIPELINE_STATE_STREAM_DESC
            {
                SizeInBytes = writer.SizeInBytes,
                pPipelineStateSubobjectStream = streamBuf
            };

            Guid psoGuid = typeof(ID3D12PipelineState).GUID;
            ID3D12PipelineState* pso = null;
            Marshal.ThrowExceptionForHR(_device2->CreatePipelineState(&streamDesc, &psoGuid, (void**)&pso));

            _pipelines[id] = new PipelineEntry
            {
                Pso = pso,
                Kind = RhiPipelineKind.Mesh,
                Topology = D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST,
                Active = true
            };
        }

        return new RhiPipelineHandle(id);
    }

    /// <summary>Destroys pipeline.</summary>
    public void DestroyPipeline(RhiPipelineHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxPipelines) return;
        ref var entry = ref _pipelines[handle.Value];
        if (!entry.Active) return;
        if (entry.Pso != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.Pso, pipelineSlotToFree: handle.Value);
            entry.Pso = null;
        }
        else if (_freePipelineSlotCount < MaxPipelines)
        {
            _freePipelineSlots[_freePipelineSlotCount++] = handle.Value;
        }
        entry.Active = false;
    }

    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RhiBufferHandle handle) => _buffers[handle.Value].BindlessIndex;
    /// <summary>Gets the bindless index.</summary>
    public BindlessDescriptorIndex GetBindlessIndex(RhiTextureHandle handle) => _textures[handle.Value].BindlessIndex;
    /// <summary>Gets the bindless UAV index.</summary>
    public BindlessDescriptorIndex GetBindlessUavIndex(RhiTextureHandle handle) => _textures[handle.Value].BindlessUavIndex;

    private uint AllocateBindlessSlot()
    {
        if (_freeBindlessSlotCount > 0)
        {
            return _freeBindlessSlots[--_freeBindlessSlotCount];
        }
        if (_nextBindlessIndex >= MaxBindlessDescriptors)
        {
            throw new InvalidOperationException("D3D12 bindless descriptor heap exhausted.");
        }
        return _nextBindlessIndex++;
    }

    private void FreeBindlessSlot(uint slot)
    {
        if (slot < MaxBindlessDescriptors && _freeBindlessSlotCount < (int)MaxBindlessDescriptors)
        {
            _freeBindlessSlots[_freeBindlessSlotCount++] = slot;
        }
    }

    private uint AllocateAccelSlot()
    {
        if (_freeAccelSlotCount > 0)
        {
            return _freeAccelSlots[--_freeAccelSlotCount];
        }
        if (_nextAccelHandle >= MaxAccelStructures)
        {
            throw new InvalidOperationException("D3D12 acceleration structure table exhausted.");
        }
        return _nextAccelHandle++;
    }

    /// <summary>Creates a bottom-level acceleration structure from triangle mesh vertex and index buffers.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "COM QueryInterface populates cmd4 via address-of (&).")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 and ID3D12GraphicsCommandList4 are dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public RhiAccelerationStructureHandle CreateBottomLevelAS(
        RhiBufferHandle vertexBuffer,
        uint vertexCount,
        uint vertexStride,
        RhiBufferHandle indexBuffer,
        uint indexCount)
    {
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }
        if (!vertexBuffer.IsValid || !indexBuffer.IsValid || vertexCount == 0 || indexCount == 0 || vertexStride == 0)
        {
            throw new ArgumentException("Valid non-empty vertex and index buffers are required to build a BLAS.");
        }

        ref readonly var vb = ref _buffers[vertexBuffer.Value];
        ref readonly var ib = ref _buffers[indexBuffer.Value];
        if (!vb.Active || !ib.Active)
        {
            throw new InvalidOperationException("Vertex or index buffer handle is inactive.");
        }

        var geomDesc = new D3D12_RAYTRACING_GEOMETRY_DESC
        {
            Type = D3D12_RAYTRACING_GEOMETRY_TYPE.D3D12_RAYTRACING_GEOMETRY_TYPE_TRIANGLES,
            Flags = D3D12_RAYTRACING_GEOMETRY_FLAGS.D3D12_RAYTRACING_GEOMETRY_FLAG_OPAQUE,
            Anonymous = new D3D12_RAYTRACING_GEOMETRY_DESC._Anonymous_e__Union
            {
                Triangles = new D3D12_RAYTRACING_GEOMETRY_TRIANGLES_DESC
                {
                    Transform3x4 = 0,
                    IndexFormat = DXGI_FORMAT_R32_UINT,
                    VertexFormat = DXGI_FORMAT_R32G32B32_FLOAT,
                    IndexCount = indexCount,
                    VertexCount = vertexCount,
                    IndexBuffer = ib.GpuVirtualAddress,
                    VertexBuffer = new D3D12_GPU_VIRTUAL_ADDRESS_AND_STRIDE
                    {
                        StartAddress = vb.GpuVirtualAddress,
                        StrideInBytes = vertexStride
                    }
                }
            }
        };

        var inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
        {
            Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL,
            Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_TRACE,
            NumDescs = 1,
            DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY,
            Anonymous = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS._Anonymous_e__Union
            {
                pGeometryDescs = &geomDesc
            }
        };

        D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO prebuild = default;
        _device5->GetRaytracingAccelerationStructurePrebuildInfo(&inputs, &prebuild);

        ulong resultSize = (System.Math.Max(256UL, prebuild.ResultDataMaxSizeInBytes) + 255UL) & ~255UL;
        ulong scratchSize = (System.Math.Max(256UL, prebuild.ScratchDataSizeInBytes) + 255UL) & ~255UL;

        ID3D12Resource* resultBuffer = CreateRawBufferResource(
            resultSize,
            D3D12_HEAP_TYPE_DEFAULT,
            D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

        ID3D12Resource* scratchBuffer = CreateRawBufferResource(
            scratchSize,
            D3D12_HEAP_TYPE_DEFAULT,
            D3D12_RESOURCE_STATE_COMMON,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

        ulong resultGpuVa = resultBuffer->GetGPUVirtualAddress();
        ulong scratchGpuVa = scratchBuffer->GetGPUVirtualAddress();

        var buildDesc = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC
        {
            DestAccelerationStructureData = resultGpuVa,
            Inputs = inputs,
            SourceAccelerationStructureData = 0,
            ScratchAccelerationStructureData = scratchGpuVa
        };
        D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC* pBuildDesc = &buildDesc;

        ExecuteImmediateUpload(cmd =>
        {
            Guid cl4Guid = typeof(ID3D12GraphicsCommandList4).GUID;
            ID3D12GraphicsCommandList4* cmd4 = null;
            Marshal.ThrowExceptionForHR(cmd->QueryInterface(&cl4Guid, (void**)&cmd4));
            try
            {
                var toUav = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = scratchBuffer,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = D3D12_RESOURCE_STATE_COMMON,
                        StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS
                    }
                };
                cmd->ResourceBarrier(1, &toUav);

                cmd4->BuildRaytracingAccelerationStructure(pBuildDesc, 0, null);

                var uavBarrier = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV,
                    Anonymous = new D3D12_RESOURCE_BARRIER._Anonymous_e__Union
                    {
                        UAV = new D3D12_RESOURCE_UAV_BARRIER { pResource = resultBuffer }
                    }
                };
                cmd->ResourceBarrier(1, &uavBarrier);
            }
            finally
            {
                if (cmd4 != null) cmd4->Release();
            }
        });

        scratchBuffer->Release();

        uint id = AllocateAccelSlot();
        _accelStructures[id] = new AccelerationStructureEntry
        {
            ResultBuffer = resultBuffer,
            ScratchBuffer = null,
            InstanceBuffer = null,
            InstanceMappedPtr = null,
            ResultGpuAddress = resultGpuVa,
            ResultSizeBytes = resultSize,
            ScratchSizeBytes = 0,
            MaxInstances = 0,
            BindlessIndex = BindlessDescriptorIndex.Invalid,
            IsTopLevel = false,
            Active = true
        };
        _budgets?.RecordAllocation(MemoryDomain.GpuResident, (long)resultSize);
        return new RhiAccelerationStructureHandle(id);
    }

    /// <summary>Creates a top-level acceleration structure with persistent scratch and instance upload buffers and a bindless SRV.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 is dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances)
    {
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }

        uint capacity = System.Math.Max(1u, maxInstances);
        var inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
        {
            Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL,
            Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_BUILD,
            NumDescs = capacity,
            DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY
        };

        D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO prebuild = default;
        _device5->GetRaytracingAccelerationStructurePrebuildInfo(&inputs, &prebuild);

        ulong resultSize = (System.Math.Max(256UL, prebuild.ResultDataMaxSizeInBytes) + 255UL) & ~255UL;
        ulong scratchSize = (System.Math.Max(256UL, prebuild.ScratchDataSizeInBytes) + 255UL) & ~255UL;
        // Ring-buffer instance descriptors across FrameLatency slots so CPU never overwrites in-flight GPU TLAS builds.
        ulong instanceSize = (ulong)capacity * (ulong)FrameLatency * (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC);

        ID3D12Resource* resultBuffer = CreateRawBufferResource(
            resultSize,
            D3D12_HEAP_TYPE_DEFAULT,
            D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

        ID3D12Resource* scratchBuffer = CreateRawBufferResource(
            scratchSize,
            D3D12_HEAP_TYPE_DEFAULT,
            D3D12_RESOURCE_STATE_COMMON,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

        ID3D12Resource* instanceBuffer = CreateRawBufferResource(
            instanceSize,
            D3D12_HEAP_TYPE_UPLOAD,
            D3D12_RESOURCE_STATE_GENERIC_READ,
            D3D12_RESOURCE_FLAG_NONE);

        void* mapped = null;
        var emptyRange = new D3D12_RANGE { Begin = 0, End = 0 };
        Marshal.ThrowExceptionForHR(instanceBuffer->Map(0, &emptyRange, &mapped));

        ulong resultGpuVa = resultBuffer->GetGPUVirtualAddress();
        uint srvSlot = AllocateBindlessSlot();
        var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
        {
            Format = DXGI_FORMAT_UNKNOWN,
            ViewDimension = D3D12_SRV_DIMENSION_RAYTRACING_ACCELERATION_STRUCTURE,
            Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
            RaytracingAccelerationStructure = new D3D12_RAYTRACING_ACCELERATION_STRUCTURE_SRV
            {
                Location = resultGpuVa
            }
        };
        _device->CreateShaderResourceView(null, &srvDesc, GetSrvCpuHandle(srvSlot));

        // Transition persistent scratch buffer to UAV state once.
        ExecuteImmediateUpload(cmd =>
        {
            var toUav = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = scratchBuffer,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = D3D12_RESOURCE_STATE_COMMON,
                    StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS
                }
            };
            cmd->ResourceBarrier(1, &toUav);
        });

        uint id = AllocateAccelSlot();
        _accelStructures[id] = new AccelerationStructureEntry
        {
            ResultBuffer = resultBuffer,
            ScratchBuffer = scratchBuffer,
            InstanceBuffer = instanceBuffer,
            InstanceMappedPtr = mapped,
            ResultGpuAddress = resultGpuVa,
            ResultSizeBytes = resultSize,
            ScratchSizeBytes = scratchSize,
            MaxInstances = capacity,
            BindlessIndex = new BindlessDescriptorIndex(srvSlot),
            IsTopLevel = true,
            Active = true
        };
        _budgets?.RecordAllocation(MemoryDomain.GpuResident, (long)(resultSize + scratchSize));
        _budgets?.RecordAllocation(MemoryDomain.GpuUpload, (long)instanceSize);
        return new RhiAccelerationStructureHandle(id);
    }

    /// <summary>Updates the persistent instance upload buffer and records a TLAS build + UAV barrier on <paramref name="commandList"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12GraphicsCommandList4 is dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public void UpdateTopLevelAS(
        IRhiCommandList commandList,
        RhiAccelerationStructureHandle tlas,
        ReadOnlySpan<RhiRayTracingInstance> instances)
    {
        ArgumentNullException.ThrowIfNull(commandList);
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }
        if (!tlas.IsValid || tlas.Value >= MaxAccelStructures)
        {
            throw new ArgumentException("Invalid TLAS handle.", nameof(tlas));
        }

        ref var entry = ref _accelStructures[tlas.Value];
        if (!entry.Active || !entry.IsTopLevel)
        {
            throw new InvalidOperationException("Handle does not refer to an active TLAS.");
        }

        var d3dList = (D3D12CommandList)commandList;
        if (d3dList.Native4 == null)
        {
            throw new NotSupportedException("Command list does not support ID3D12GraphicsCommandList4.");
        }

        uint maxWrite = (uint)System.Math.Min(instances.Length, (int)entry.MaxInstances);
        ulong frameSlotElemOffset = (ulong)_frameSlot * (ulong)entry.MaxInstances;
        ulong frameSlotByteOffset = frameSlotElemOffset * (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC);
        var dst = (D3D12_RAYTRACING_INSTANCE_DESC*)entry.InstanceMappedPtr + frameSlotElemOffset;
        uint written = 0;

        for (uint i = 0; i < maxWrite; i++)
        {
            ref readonly var src = ref instances[(int)i];
            if (!src.BlasHandle.IsValid || src.BlasHandle.Value >= MaxAccelStructures)
                continue;

            ref readonly var blas = ref _accelStructures[src.BlasHandle.Value];
            if (!blas.Active || blas.IsTopLevel)
                continue;

            D3D12_RAYTRACING_INSTANCE_DESC* d = dst + written;
            ref readonly var m = ref src.Transform;
            // Transpose upper-left 3x3 + row-4 translation from System.Numerics row-vector Matrix4x4 to DXR 3x4 row-major matrix.
            d->Transform[0] = m.M11; d->Transform[1] = m.M21; d->Transform[2] = m.M31; d->Transform[3] = m.M41;
            d->Transform[4] = m.M12; d->Transform[5] = m.M22; d->Transform[6] = m.M32; d->Transform[7] = m.M42;
            d->Transform[8] = m.M13; d->Transform[9] = m.M23; d->Transform[10] = m.M33; d->Transform[11] = m.M43;
            d->InstanceID = src.InstanceId & 0xFFFFFFu;
            d->InstanceMask = src.InstanceMask == 0 ? 0xFFu : src.InstanceMask;
            d->InstanceContributionToHitGroupIndex = 0;
            d->Flags = (uint)D3D12_RAYTRACING_INSTANCE_FLAGS.D3D12_RAYTRACING_INSTANCE_FLAG_NONE;
            d->AccelerationStructure = blas.ResultGpuAddress;
            written++;
        }

        var buildDesc = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC
        {
            DestAccelerationStructureData = entry.ResultGpuAddress,
            Inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
            {
                Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL,
                Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_BUILD,
                NumDescs = written,
                DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY,
                Anonymous = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS._Anonymous_e__Union
                {
                    InstanceDescs = written > 0 ? entry.InstanceBuffer->GetGPUVirtualAddress() + frameSlotByteOffset : 0UL
                }
            },
            SourceAccelerationStructureData = 0,
            ScratchAccelerationStructureData = entry.ScratchBuffer->GetGPUVirtualAddress()
        };

        d3dList.Native4->BuildRaytracingAccelerationStructure(&buildDesc, 0, null);

        var uavBarrier = new D3D12_RESOURCE_BARRIER
        {
            Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Anonymous = new D3D12_RESOURCE_BARRIER._Anonymous_e__Union
            {
                UAV = new D3D12_RESOURCE_UAV_BARRIER { pResource = entry.ResultBuffer }
            }
        };
        d3dList.Native->ResourceBarrier(1, &uavBarrier);
    }

    /// <summary>Gets the bindless SRV descriptor index for an active top-level acceleration structure.</summary>
    public uint GetAccelerationStructureSrvIndex(RhiAccelerationStructureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxAccelStructures)
        {
            return BindlessDescriptorIndex.Invalid.Index;
        }
        ref readonly var entry = ref _accelStructures[handle.Value];
        return entry.Active ? entry.BindlessIndex.Index : BindlessDescriptorIndex.Invalid.Index;
    }

    /// <summary>Destroys an acceleration structure, retiring its GPU buffers and returning its bindless SRV slot.</summary>
    public void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxAccelStructures) return;
        ref var entry = ref _accelStructures[handle.Value];
        if (!entry.Active) return;

        if (entry.InstanceBuffer != null)
        {
            if (entry.InstanceMappedPtr != null)
            {
                entry.InstanceBuffer->Unmap(0, null);
                entry.InstanceMappedPtr = null;
            }
            EnqueueDeferredRelease((IUnknown*)entry.InstanceBuffer);
            entry.InstanceBuffer = null;
            _budgets?.RecordRelease(MemoryDomain.GpuUpload, (long)((ulong)entry.MaxInstances * (ulong)FrameLatency * (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC)));
        }
        if (entry.ScratchBuffer != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.ScratchBuffer);
            entry.ScratchBuffer = null;
        }
        if (entry.ResultBuffer != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.ResultBuffer);
            entry.ResultBuffer = null;
        }

        _budgets?.RecordRelease(MemoryDomain.GpuResident, (long)(entry.ResultSizeBytes + entry.ScratchSizeBytes));
        if (entry.BindlessIndex.IsValid)
        {
            FreeBindlessSlot(entry.BindlessIndex.Index);
            entry.BindlessIndex = BindlessDescriptorIndex.Invalid;
        }

        entry.Active = false;
        if (_freeAccelSlotCount < MaxAccelStructures)
        {
            _freeAccelSlots[_freeAccelSlotCount++] = handle.Value;
        }
    }

    /// <summary>Performs the begin frame operation.</summary>
    public void BeginFrame()
    {
        if (_frameActive)
        {
            // Ensure the previous frame slot's fence is signaled before advancing so we never reset an in-flight command allocator.
            EndFrame();
        }
        _frameActive = true;

        LastFrameUploadBytes = _currentFrameUploadBytes;
        _currentFrameUploadBytes = 0;
        _currentFrameIndex++;
        _frameSlot = (int)(_currentFrameIndex % (ulong)FrameLatency);

        ulong waitVal = _frameFenceValues[_frameSlot];
        if (waitVal != 0 && _fence->GetCompletedValue() < waitVal)
        {
            long waitStart = Stopwatch.GetTimestamp();
            Marshal.ThrowExceptionForHR(_fence->SetEventOnCompletion(waitVal, _fenceEvent));
            _ = Windows.WaitForSingleObject(_fenceEvent, Windows.INFINITE);
            LastFrameFenceWaitMs = (Stopwatch.GetTimestamp() - waitStart) * 1000.0 / Stopwatch.Frequency;
        }
        else
        {
            LastFrameFenceWaitMs = 0.0;
        }

        // Retire any COM resources whose GPU work has completed
        FlushDeferredReleases(_fence->GetCompletedValue());

        // Read back completed GPU timestamp for this slot if available.
        if (_timestampQueryHeap != null && _timestampReadbackBuffer != null && _currentFrameIndex > (ulong)FrameLatency)
        {
            void* mapped = null;
            int baseIndex = _frameSlot * TimestampSlotsPerFrame;
            int count = _scopeCounts[_frameSlot];
            var range = new D3D12_RANGE { Begin = (nuint)(baseIndex * sizeof(ulong)), End = (nuint)((baseIndex + 2 + count * 2) * sizeof(ulong)) };
            if (_timestampReadbackBuffer->Map(0, &range, &mapped) >= 0)
            {
                ulong* ts = (ulong*)mapped + baseIndex;
                _lastGpuPassCount = 0;
                if (ts[1] > ts[0] && _gpuTimestampFrequency > 0)
                {
                    LastGpuFrameTimeMs = (ts[1] - ts[0]) * 1000.0 / _gpuTimestampFrequency;
                    for (int i = 0; i < count; i++)
                    {
                        ulong start = ts[2 + i * 2];
                        ulong end = ts[3 + i * 2];
                        if (end < start || start < ts[0]) continue;
                        _lastGpuPassTimings[_lastGpuPassCount++] = new GpuPassTiming(
                            _scopeNames[_frameSlot * MaxProfileScopes + i]!,
                            (start - ts[0]) * 1000.0 / _gpuTimestampFrequency,
                            (end - start) * 1000.0 / _gpuTimestampFrequency);
                    }
                }
                var empty = new D3D12_RANGE { Begin = 0, End = 0 };
                _timestampReadbackBuffer->Unmap(0, &empty);
            }
            _scopeCounts[_frameSlot] = 0;
            _scopeDepth = 0;
            _ignoredScopeDepth = 0;
        }

        Marshal.ThrowExceptionForHR(_graphicsAllocators[_frameSlot]->Reset());
        Marshal.ThrowExceptionForHR(_computeAllocators[_frameSlot]->Reset());
        Marshal.ThrowExceptionForHR(_copyAllocators[_frameSlot]->Reset());
    }

    /// <summary>Performs the acquire command list operation.</summary>
    public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics)
    {
        switch (queueType)
        {
            case RhiQueueType.Compute:
                _computeCmdList.Reset(_computeAllocators[_frameSlot]);
                return _computeCmdList;
            case RhiQueueType.Transfer:
                _copyCmdList.Reset(_copyAllocators[_frameSlot]);
                return _copyCmdList;
            default:
                _graphicsCmdList.Reset(_graphicsAllocators[_frameSlot]);
                if (_timestampQueryHeap != null)
                {
                    _graphicsCmdList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP, (uint)(_frameSlot * TimestampSlotsPerFrame));
                }
                return _graphicsCmdList;
        }
    }

    internal void BeginProfileScope(D3D12CommandList commandList, string name)
    {
        if (commandList.QueueType != RhiQueueType.Graphics || _timestampQueryHeap == null)
            return;

        if (_ignoredScopeDepth > 0 || _scopeDepth >= MaxProfileScopes || _scopeCounts[_frameSlot] >= MaxProfileScopes)
        {
            _ignoredScopeDepth++;
            return;
        }

        int scope = _scopeCounts[_frameSlot]++;
        _scopeStack[_scopeDepth++] = scope;
        _scopeNames[_frameSlot * MaxProfileScopes + scope] = name;
        commandList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP,
            (uint)(_frameSlot * TimestampSlotsPerFrame + 2 + scope * 2));
    }

    internal void EndProfileScope(D3D12CommandList commandList)
    {
        if (commandList.QueueType != RhiQueueType.Graphics || _timestampQueryHeap == null || _scopeDepth == 0)
        {
            if (_ignoredScopeDepth > 0) _ignoredScopeDepth--;
            return;
        }

        if (_ignoredScopeDepth > 0)
        {
            _ignoredScopeDepth--;
            return;
        }
        --_scopeDepth;
        int scope = _scopeStack[_scopeDepth];
        commandList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP,
            (uint)(_frameSlot * TimestampSlotsPerFrame + 3 + scope * 2));
    }

    /// <summary>Performs the submit operation.</summary>
    public void Submit(IRhiCommandList commandList)
    {
        var d3dList = (D3D12CommandList)commandList;
        if (d3dList.QueueType == RhiQueueType.Graphics && _timestampQueryHeap != null && _timestampReadbackBuffer != null)
        {
            uint endIdx = (uint)(_frameSlot * TimestampSlotsPerFrame + 1);
            d3dList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP, endIdx);
            d3dList.Native->ResolveQueryData(
                _timestampQueryHeap,
                D3D12_QUERY_TYPE_TIMESTAMP,
                (uint)(_frameSlot * TimestampSlotsPerFrame),
                (uint)(2 + _scopeCounts[_frameSlot] * 2),
                _timestampReadbackBuffer,
                (ulong)(_frameSlot * TimestampSlotsPerFrame * sizeof(ulong)));
        }

        d3dList.Close();
        ID3D12CommandList* raw = (ID3D12CommandList*)d3dList.Native;
        ID3D12CommandQueue* queue = d3dList.QueueType switch
        {
            RhiQueueType.Compute => _computeQueue,
            RhiQueueType.Transfer => _copyQueue,
            _ => _graphicsQueue
        };
        queue->ExecuteCommandLists(1, &raw);
    }

    /// <summary>Performs the end frame operation.</summary>
    public void EndFrame()
    {
        ulong signalValue = ++_fenceValue;
        Marshal.ThrowExceptionForHR(_graphicsQueue->Signal(_fence, signalValue));
        _frameFenceValues[_frameSlot] = signalValue;
        _frameActive = false;
    }

    /// <summary>Performs the wait idle operation.</summary>
    public void WaitIdle()
    {
        ulong signalValue = ++_fenceValue;
        Marshal.ThrowExceptionForHR(_graphicsQueue->Signal(_fence, signalValue));
        ulong completed = _fence->GetCompletedValue();
        if (completed == ulong.MaxValue)
        {
            int reason = _device->GetDeviceRemovedReason();
            throw new InvalidOperationException($"D3D12 device removed (GetDeviceRemovedReason = 0x{reason:X8}).");
        }
        if (completed < signalValue)
        {
            Marshal.ThrowExceptionForHR(_fence->SetEventOnCompletion(signalValue, _fenceEvent));
            _ = Windows.WaitForSingleObject(_fenceEvent, Windows.INFINITE);
            if (_fence->GetCompletedValue() == ulong.MaxValue)
            {
                int reason = _device->GetDeviceRemovedReason();
                throw new InvalidOperationException($"D3D12 device removed during WaitIdle (GetDeviceRemovedReason = 0x{reason:X8}).");
            }
        }
    }

    /// <summary>Attempts to readback texture 2D.</summary>
    public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
    {
        ref var entry = ref _textures[texture.Value];
        width = entry.Width;
        height = entry.Height;
        uint bytesPerPixel = entry.Format == RhiFormat.R8_UNorm ? 1u : 4u;
        uint rowBytes = width * bytesPerPixel;
        uint rowPitch = (rowBytes + 255u) & ~255u;
        ulong totalSize = (ulong)rowPitch * height;
        if ((uint)destinationRgba.Length < rowBytes * height) return false;

        WaitIdle();
        ID3D12Resource* readback = CreateRawBufferResource(totalSize, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_FLAG_NONE);

        ID3D12Resource* srcRes = entry.Resource;
        DXGI_FORMAT srcFmt = ToDxgiFormat(entry.Format);
        D3D12_RESOURCE_STATES readbackState = (entry.Usage & RhiTextureUsage.RenderTarget) != 0
            ? D3D12_RESOURCE_STATE_RENDER_TARGET
            : entry.CurrentState;
        uint w = width;
        uint h = height;
        ExecuteImmediateUpload(cmd =>
        {
            var toCopy = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = srcRes,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = readbackState,
                    StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE
                }
            };
            cmd->ResourceBarrier(1, &toCopy);

            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = srcRes,
                Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                SubresourceIndex = 0
            };
            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = readback,
                Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                {
                    Offset = 0,
                    Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                    {
                        Format = srcFmt,
                        Width = w,
                        Height = h,
                        Depth = 1,
                        RowPitch = rowPitch
                    }
                }
            };
            cmd->CopyTextureRegion(&dstLoc, 0, 0, 0, &srcLoc, null);

            var backToRt = toCopy;
            backToRt.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_SOURCE;
            backToRt.Transition.StateAfter = readbackState;
            cmd->ResourceBarrier(1, &backToRt);
        });

        void* mapped = null;
        Marshal.ThrowExceptionForHR(readback->Map(0, null, &mapped));
        fixed (byte* dst = destinationRgba)
        {
            for (uint y = 0; y < height; y++)
            {
                Buffer.MemoryCopy((byte*)mapped + y * rowPitch, dst + y * rowBytes, rowBytes, rowBytes);
            }
        }
        var empty = new D3D12_RANGE { Begin = 0, End = 0 };
        readback->Unmap(0, &empty);
        readback->Release();
        return true;
    }

    private unsafe delegate void ImmediateRecordCallback(ID3D12GraphicsCommandList* cmd);

    private void ExecuteImmediateUpload(ImmediateRecordCallback record)
    {
        Guid allocGuid = typeof(ID3D12CommandAllocator).GUID;
        Guid listGuid = typeof(ID3D12GraphicsCommandList).GUID;
        ID3D12CommandAllocator* alloc = null;
        ID3D12GraphicsCommandList* list = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, &allocGuid, (void**)&alloc));
        Marshal.ThrowExceptionForHR(_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, alloc, null, &listGuid, (void**)&list));
        record(list);
        Marshal.ThrowExceptionForHR(list->Close());
        ID3D12CommandList* raw = (ID3D12CommandList*)list;
        _graphicsQueue->ExecuteCommandLists(1, &raw);
        WaitIdle();
        list->Release();
        alloc->Release();
    }

    internal ID3D12Resource* GetBufferResource(RhiBufferHandle h) => _buffers[h.Value].Resource;
    internal ref readonly BufferEntry GetBufferInfo(RhiBufferHandle h) => ref _buffers[h.Value];
    internal ulong GetBufferGpuAddress(RhiBufferHandle h) => _buffers[h.Value].GpuVirtualAddress;
    internal ID3D12Resource* GetTextureResource(RhiTextureHandle h) => _textures[h.Value].Resource;
    internal RhiFormat GetTextureFormat(RhiTextureHandle h) => _textures[h.Value].Format;
    internal D3D12_CPU_DESCRIPTOR_HANDLE GetRtvHandle(RhiTextureHandle h) => GetRtvCpuHandle(_textures[h.Value].RtvIndex);
    internal D3D12_CPU_DESCRIPTOR_HANDLE GetDsvHandle(RhiTextureHandle h) => GetDsvCpuHandle(_textures[h.Value].DsvIndex);
    internal ref readonly PipelineEntry GetPipeline(RhiPipelineHandle h) => ref _pipelines[h.Value];

    private D3D12_CPU_DESCRIPTOR_HANDLE GetSrvCpuHandle(uint index)
    {
        var start = ShaderVisibleSrvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + index * _srvDescriptorSize };
    }

    private D3D12_CPU_DESCRIPTOR_HANDLE GetRtvCpuHandle(int index)
    {
        var start = _rtvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)(index * (int)_rtvDescriptorSize) };
    }

    private D3D12_CPU_DESCRIPTOR_HANDLE GetDsvCpuHandle(int index)
    {
        var start = _dsvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)(index * (int)_dsvDescriptorSize) };
    }

    private static D3D12_DEPTH_STENCIL_DESC CreateDepthStencilDesc(RhiDepthMode depthMode, RhiStencilDesc stencil)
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
            DepthEnable = depthMode != RhiDepthMode.Disabled ? BOOL.TRUE : BOOL.FALSE,
            DepthWriteMask = (depthMode == RhiDepthMode.ReadWriteLessEqual || depthMode == RhiDepthMode.WriteAlways)
                ? D3D12_DEPTH_WRITE_MASK_ALL
                : D3D12_DEPTH_WRITE_MASK_ZERO,
            DepthFunc = depthMode == RhiDepthMode.WriteAlways
                ? D3D12_COMPARISON_FUNC_ALWAYS
                : D3D12_COMPARISON_FUNC_LESS_EQUAL,
            StencilEnable = stencil.Enabled ? BOOL.TRUE : BOOL.FALSE,
            StencilReadMask = stencil.ReadMask,
            StencilWriteMask = stencil.WriteMask,
            FrontFace = faceOp,
            BackFace = faceOp
        };
    }

    private static D3D12_COMPARISON_FUNC ToD3D12CompareFunc(RhiCompareFunc func) => func switch
    {
        RhiCompareFunc.Never => D3D12_COMPARISON_FUNC_NEVER,
        RhiCompareFunc.Less => D3D12_COMPARISON_FUNC_LESS,
        RhiCompareFunc.Equal => D3D12_COMPARISON_FUNC_EQUAL,
        RhiCompareFunc.LessEqual => D3D12_COMPARISON_FUNC_LESS_EQUAL,
        RhiCompareFunc.Greater => D3D12_COMPARISON_FUNC_GREATER,
        RhiCompareFunc.NotEqual => D3D12_COMPARISON_FUNC_NOT_EQUAL,
        RhiCompareFunc.GreaterEqual => D3D12_COMPARISON_FUNC_GREATER_EQUAL,
        _ => D3D12_COMPARISON_FUNC_ALWAYS
    };

    private static D3D12_STENCIL_OP ToD3D12StencilOp(RhiStencilOp op) => op switch
    {
        RhiStencilOp.Zero => D3D12_STENCIL_OP.D3D12_STENCIL_OP_ZERO,
        RhiStencilOp.Replace => D3D12_STENCIL_OP.D3D12_STENCIL_OP_REPLACE,
        RhiStencilOp.IncrementClamp => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INCR_SAT,
        RhiStencilOp.DecrementClamp => D3D12_STENCIL_OP.D3D12_STENCIL_OP_DECR_SAT,
        RhiStencilOp.Invert => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INVERT,
        RhiStencilOp.IncrementWrap => D3D12_STENCIL_OP.D3D12_STENCIL_OP_INCR,
        RhiStencilOp.DecrementWrap => D3D12_STENCIL_OP.D3D12_STENCIL_OP_DECR,
        _ => D3D12_STENCIL_OP.D3D12_STENCIL_OP_KEEP
    };

    private static D3D12_BLEND ToD3D12Blend(RhiBlendFactor factor) => factor switch
    {
        RhiBlendFactor.Zero => D3D12_BLEND.D3D12_BLEND_ZERO,
        RhiBlendFactor.One => D3D12_BLEND.D3D12_BLEND_ONE,
        RhiBlendFactor.SrcColor => D3D12_BLEND.D3D12_BLEND_SRC_COLOR,
        RhiBlendFactor.InvSrcColor => D3D12_BLEND.D3D12_BLEND_INV_SRC_COLOR,
        RhiBlendFactor.SrcAlpha => D3D12_BLEND.D3D12_BLEND_SRC_ALPHA,
        RhiBlendFactor.InvSrcAlpha => D3D12_BLEND.D3D12_BLEND_INV_SRC_ALPHA,
        RhiBlendFactor.DstColor => D3D12_BLEND.D3D12_BLEND_DEST_COLOR,
        RhiBlendFactor.InvDstColor => D3D12_BLEND.D3D12_BLEND_INV_DEST_COLOR,
        RhiBlendFactor.DstAlpha => D3D12_BLEND.D3D12_BLEND_DEST_ALPHA,
        RhiBlendFactor.InvDstAlpha => D3D12_BLEND.D3D12_BLEND_INV_DEST_ALPHA,
        RhiBlendFactor.BlendFactor => D3D12_BLEND.D3D12_BLEND_BLEND_FACTOR,
        RhiBlendFactor.InvBlendFactor => D3D12_BLEND.D3D12_BLEND_INV_BLEND_FACTOR,
        _ => D3D12_BLEND.D3D12_BLEND_ONE
    };

    private static D3D12_BLEND_OP ToD3D12BlendOp(RhiBlendOp op) => op switch
    {
        RhiBlendOp.Subtract => D3D12_BLEND_OP.D3D12_BLEND_OP_SUBTRACT,
        RhiBlendOp.RevSubtract => D3D12_BLEND_OP.D3D12_BLEND_OP_REV_SUBTRACT,
        RhiBlendOp.Min => D3D12_BLEND_OP.D3D12_BLEND_OP_MIN,
        RhiBlendOp.Max => D3D12_BLEND_OP.D3D12_BLEND_OP_MAX,
        _ => D3D12_BLEND_OP.D3D12_BLEND_OP_ADD
    };

    private static D3D12_RENDER_TARGET_BLEND_DESC ToD3D12RenderTargetBlend(in RhiBlendDesc b) => new()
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
        RhiBlendDesc[]? targetBlends,
        RhiBlendDesc? blendState,
        RhiBlendMode fallbackMode,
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
                int count = System.Math.Min(8, System.Math.Max(targetCount, targetBlends.Length));
                for (int i = 0; i < count; i++)
                {
                    RhiBlendDesc tb = i < targetBlends.Length ? targetBlends[i] : targetBlends[^1];
                    desc.RenderTarget[i] = ToD3D12RenderTargetBlend(in tb);
                }
            }
            else
            {
                desc.RenderTarget[0] = ToD3D12RenderTargetBlend(in targetBlends[0]);
            }

            return desc;
        }

        RhiBlendDesc resolved = blendState ?? RhiBlendDesc.FromMode(fallbackMode, colorWriteEnabled);
        desc.RenderTarget[0] = ToD3D12RenderTargetBlend(in resolved);
        return desc;
    }

    internal static D3D12_RESOURCE_STATES ToD3D12State(RhiResourceState state) => state switch
    {
        RhiResourceState.VertexAndConstantBuffer => D3D12_RESOURCE_STATE_VERTEX_AND_CONSTANT_BUFFER,
        RhiResourceState.IndexBuffer => D3D12_RESOURCE_STATE_INDEX_BUFFER,
        RhiResourceState.RenderTarget => D3D12_RESOURCE_STATE_RENDER_TARGET,
        RhiResourceState.UnorderedAccess => D3D12_RESOURCE_STATE_UNORDERED_ACCESS,
        RhiResourceState.DepthWrite => D3D12_RESOURCE_STATE_DEPTH_WRITE,
        RhiResourceState.DepthRead => D3D12_RESOURCE_STATE_DEPTH_READ,
        RhiResourceState.ShaderResource => D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
        RhiResourceState.IndirectArgument => D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT,
        RhiResourceState.CopyDest => D3D12_RESOURCE_STATE_COPY_DEST,
        RhiResourceState.CopySource => D3D12_RESOURCE_STATE_COPY_SOURCE,
        RhiResourceState.Present => D3D12_RESOURCE_STATE_PRESENT,
        _ => D3D12_RESOURCE_STATE_COMMON
    };

    internal static DXGI_FORMAT ToDxgiFormat(RhiFormat fmt) => fmt switch
    {
        RhiFormat.R8G8B8A8_UNorm => DXGI_FORMAT_R8G8B8A8_UNORM,
        RhiFormat.R8G8B8A8_UNorm_Srgb => DXGI_FORMAT_R8G8B8A8_UNORM_SRGB,
        RhiFormat.B8G8R8A8_UNorm => DXGI_FORMAT_B8G8R8A8_UNORM,
        RhiFormat.R16G16B16A16_Float => DXGI_FORMAT_R16G16B16A16_FLOAT,
        RhiFormat.R16G16_Float => DXGI_FORMAT_R16G16_FLOAT,
        RhiFormat.R32G32B32A32_Float => DXGI_FORMAT_R32G32B32A32_FLOAT,
        RhiFormat.R32_Float => DXGI_FORMAT_R32_FLOAT,
        RhiFormat.D32_Float => DXGI_FORMAT_D32_FLOAT,
        RhiFormat.D24_UNorm_S8_UInt => DXGI_FORMAT_D24_UNORM_S8_UINT,
        RhiFormat.R16_UInt => DXGI_FORMAT_R16_UINT,
        RhiFormat.R32_UInt => DXGI_FORMAT_R32_UINT,
        RhiFormat.R8_UNorm => DXGI_FORMAT_R8_UNORM,
        RhiFormat.R8_UInt => DXGI_FORMAT_R8_UINT,
        RhiFormat.D16_UNorm => DXGI_FORMAT_D16_UNORM,
        _ => DXGI_FORMAT_UNKNOWN
    };

    internal static uint GetBytesPerPixel(RhiFormat fmt) => fmt switch
    {
        RhiFormat.R8_UNorm or RhiFormat.R8_UInt => 1u,
        RhiFormat.R16_UInt or RhiFormat.D16_UNorm => 2u,
        RhiFormat.R16G16B16A16_Float => 8u,
        RhiFormat.R32G32B32A32_Float => 16u,
        _ => 4u
    };

    /// <summary>Releases all resources used by this instance.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 is dynamically obtained via COM QueryInterface.")]
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        WaitIdle();

        for (int i = 0; i < MaxAccelStructures; i++) if (_accelStructures[i].Active) DestroyAccelerationStructure(new RhiAccelerationStructureHandle((uint)i));
        for (int i = 0; i < MaxBuffers; i++) if (_buffers[i].Active) DestroyBuffer(new RhiBufferHandle((uint)i));
        for (int i = 0; i < MaxTextures; i++) if (_textures[i].Active) DestroyTexture(new RhiTextureHandle((uint)i));
        for (int i = 0; i < MaxPipelines; i++) if (_pipelines[i].Active) DestroyPipeline(new RhiPipelineHandle((uint)i));
        FlushDeferredReleases(ulong.MaxValue);

        if (_uploadRingResource != null)
        {
            _uploadRingResource->Unmap(0, null);
            _uploadRingResource->Release();
            _uploadRingResource = null;
            _budgets?.RecordRelease(MemoryDomain.GpuUpload, (long)UploadRingCapacityBytes);
        }

        if (_timestampReadbackBuffer != null) _timestampReadbackBuffer->Release();
        if (_timestampQueryHeap != null) _timestampQueryHeap->Release();
        if (DrawIndexedIndirectSignature != null) DrawIndexedIndirectSignature->Release();
        if (DrawIndirectSignature != null) DrawIndirectSignature->Release();
        if (DispatchIndirectSignature != null) DispatchIndirectSignature->Release();
        if (_graphicsCmdList != null) _graphicsCmdList.ReleaseNative();
        if (_computeCmdList != null) _computeCmdList.ReleaseNative();
        if (_copyCmdList != null) _copyCmdList.ReleaseNative();

        for (int i = 0; i < FrameLatency; i++)
        {
            if (_graphicsAllocators[i] != null) _graphicsAllocators[i]->Release();
            if (_computeAllocators[i] != null) _computeAllocators[i]->Release();
            if (_copyAllocators[i] != null) _copyAllocators[i]->Release();
        }

        if (_swapChain != null) _swapChain->Release();
        if (ShaderVisibleSrvHeap != null) ShaderVisibleSrvHeap->Release();
        if (_rtvHeap != null) _rtvHeap->Release();
        if (_dsvHeap != null) _dsvHeap->Release();
        if (RootSignature != null) RootSignature->Release();
        if (_fence != null) _fence->Release();
        if (_fenceEvent != HANDLE.NULL) Windows.CloseHandle(_fenceEvent);
        if (_graphicsQueue != null) _graphicsQueue->Release();
        if (_computeQueue != null) _computeQueue->Release();
        if (_copyQueue != null) _copyQueue->Release();
        if (_device5 != null) _device5->Release();
        if (_device2 != null) _device2->Release();
        if (_device != null) _device->Release();
        if (_factory != null) _factory->Release();
    }
}
