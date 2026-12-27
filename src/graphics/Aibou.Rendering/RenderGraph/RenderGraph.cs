using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using Aibou.Core.Math;
using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Schedules built-in and application-defined render passes each frame, pooling transient GPU textures and inserting explicit resource state barriers without steady-state managed allocations.
/// </summary>
public sealed class RenderGraph : IDisposable
{
    private const int InitialResourceCapacity = 256;
    private const int InitialUsageCapacity = 1024;
    private const int InitialCopyCapacity = 128;
    private const int InitialProfileCapacity = 64;
    private const int BarrierBatchSize = 32;
    private const int MaxParallelBatchPassCount = 8;
    private const int MaxParallelWorkerCount = MaxParallelBatchPassCount - 1;
    private const RHITextureUsage SupportedTransientUsages =
        RHITextureUsage.ShaderResource | RHITextureUsage.RenderTarget | RHITextureUsage.DepthStencil |
        RHITextureUsage.UnorderedAccess | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst;

    private readonly IRHIDevice _device;
    private readonly List<PassEntry> _passes = [];
    private readonly List<IRenderPass> _passView = [];
    private GraphTextureNode[] _resources = new GraphTextureNode[InitialResourceCapacity];
    private ResourceUsageEntry[] _usages = new ResourceUsageEntry[InitialUsageCapacity];
    private GraphCopyEntry[] _copies = new GraphCopyEntry[InitialCopyCapacity];
    private int[] _firstUsePass = new int[InitialResourceCapacity];
    private int[] _lastUsePass = new int[InitialResourceCapacity];
    private int[] _firstUseOrder = new int[InitialResourceCapacity];
    private byte[] _firstUseKind = new byte[InitialResourceCapacity];
    private RHIResourceState[] _firstUseState = new RHIResourceState[InitialResourceCapacity];
    private int[] _aliasPredecessor = new int[InitialResourceCapacity];
    private int[] _aliasSlotForResource = new int[InitialResourceCapacity];
    private RHIResourceState[] _aliasClearState = new RHIResourceState[InitialResourceCapacity];
    private bool[] _resourceWasAliased = new bool[InitialResourceCapacity];
    private bool[] _aliasProcessed = new bool[InitialResourceCapacity];
    private RenderGraphResourceLifetime[] _resourceLifetimes = new RenderGraphResourceLifetime[InitialResourceCapacity];
    private AliasSlot[] _aliasSlots = new AliasSlot[InitialResourceCapacity];
    private int _aliasSlotCount;
    private readonly List<RenderGraphTextureKey> _staleTransientKeys = [];
    private readonly List<RHITextureHandle> _releasedTextureHandles = [];
    private readonly List<RHITextureHandle> _pendingTransientDestroy = [];
    private readonly RHIResourceBarrier[] _barrierScratch = new RHIResourceBarrier[BarrierBatchSize];
    private readonly Dictionary<RenderGraphTextureKey, PooledTexture> _transientPool = [];
    private readonly Dictionary<RenderGraphTextureKey, HistoryTexturePair> _historyPool = [];
    private readonly List<RenderGraphTextureKey> _historyKeys = [];
    private readonly RenderGraphBuilder _builder;
    private readonly RenderGraphContext _context = new();
    private RenderPassProfileEntry[] _lastPassProfiles = new RenderPassProfileEntry[InitialProfileCapacity];
    private bool[] _gpuTimingConsumed = new bool[InitialProfileCapacity];
    private readonly IRHICommandList?[] _parallelCommandLists = new IRHICommandList?[MaxParallelBatchPassCount];
    private readonly IRenderPass?[] _parallelPasses = new IRenderPass?[MaxParallelBatchPassCount];
    private readonly RenderGraphContext[] _parallelContexts = new RenderGraphContext[MaxParallelBatchPassCount];
    private readonly long[] _parallelStartTimes = new long[MaxParallelBatchPassCount];
    private readonly long[] _parallelEndTimes = new long[MaxParallelBatchPassCount];
    private readonly ParallelPassWorker?[] _parallelWorkers = new ParallelPassWorker[MaxParallelWorkerCount];
    private int _lastPassProfileCount;
    private long _frameStartTimestamp;
    private int _parallelPassCount;
    private int _gpuTimingOrdinal;
    private ulong _lastFrameIndex;
    private bool _hasCompletedGraphFrame;

    private int _resourceCount;
    private int _usageCount;
    private int _copyCount;
    private int _nextPassIndex;
    private bool _passesSorted;
    private int _activeViewIndex = -1;
    private bool _rgba16FloatReadbackEnabled;
    private string? _inspectionResourceName;
    private int _inspectionViewIndex;
    private int _inspectionMaxBytes;
    private bool _inspectionCopySrcResolved;
    private bool _inspectionFrameStarted;
    private RenderGraphResourceInspection? _inspectionFailure;
    internal IRHICommandList LastCommandList { get; private set; } = null!;

    /// <summary>Gets the pass count.</summary>
    public int PassCount => _passes.Count;
    /// <summary>Gets the passes.</summary>
    public IReadOnlyList<IRenderPass> Passes => _passView;
    /// <summary>Gets cumulative work across completed scopes since <see cref="BeginFrame"/>.</summary>
    public RenderGraphCost LastFrameCost { get; private set; }
    /// <summary>Gets pass-indexed resource lifetimes and their assigned physical texture handles.</summary>
    public ReadOnlySpan<RenderGraphResourceLifetime> LastFrameResourceLifetimes => _resourceLifetimes.AsSpan(0, _resourceCount);
    /// <summary>Gets estimated transient allocation and peak-live memory statistics for the completed scopes.</summary>
    public RenderGraphTransientMemory LastFrameTransientMemory { get; private set; }
    /// <summary>Gets or sets the last frame barrier count.</summary>
    public int LastFrameBarrierCount { get; private set; }
    /// <summary>Gets CPU timings from the latest frame and GPU timings from the last completed GPU frame.</summary>
    public ReadOnlySpan<RenderPassProfileEntry> LastPassProfiles => _lastPassProfiles.AsSpan(0, _lastPassProfileCount);
    /// <summary>Gets the number of pass callbacks recorded concurrently during the latest frame.</summary>
    public int LastFrameParallelPassCount => _parallelPassCount;

    internal RenderGraphCapture Capture(
        string backendName,
        double frameCpuMilliseconds,
        double frameGpuMilliseconds,
        double cpuWarningThresholdMs,
        double gpuWarningThresholdMs)
    {
        if (!_hasCompletedGraphFrame)
        {
            throw new InvalidOperationException("A render-graph capture is only available after a completed frame.");
        }
        if (!double.IsFinite(cpuWarningThresholdMs) || cpuWarningThresholdMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cpuWarningThresholdMs));
        }
        if (!double.IsFinite(gpuWarningThresholdMs) || gpuWarningThresholdMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gpuWarningThresholdMs));
        }

        var passes = new RenderGraphPassCapture[_lastPassProfileCount];
        for (int i = 0; i < passes.Length; i++)
        {
            RenderPassProfileEntry profile = _lastPassProfiles[i];
            if ((uint)profile.PassIndex >= (uint)_passes.Count)
            {
                throw new InvalidOperationException("The render pass profile no longer maps to the completed graph.");
            }

            IRenderPass pass = _passes[profile.PassIndex].Pass;
            passes[i] = new RenderGraphPassCapture(
                profile.PassIndex,
                profile.PassName,
                profile.ViewIndex,
                pass.Stage,
                pass.Order,
                pass.Scope,
                profile.Queue,
                profile.CpuStartMs,
                profile.CpuDurationMs,
                profile.GpuStartMs,
                profile.GpuDurationMs,
                profile.HasGpuTiming);
        }

        var resources = new RenderGraphResourceCapture[_resourceCount];
        for (int i = 0; i < resources.Length; i++)
        {
            GraphTextureNode node = _resources[i];
            RenderGraphResourceLifetime lifetime = _resourceLifetimes[i];
            resources[i] = new RenderGraphResourceCapture(
                i,
                node.Name,
                node.ViewIndex,
                node.Desc,
                lifetime.FirstPass,
                lifetime.LastPass,
                lifetime.PhysicalAllocationId,
                lifetime.EstimatedBytes,
                lifetime.IsAliased,
                lifetime.IsExternal,
                lifetime.IsHistory);
        }

        var usages = new RenderGraphUsageCapture[_usageCount];
        for (int i = 0; i < usages.Length; i++)
        {
            ResourceUsageEntry usage = _usages[i];
            usages[i] = new RenderGraphUsageCapture(
                usage.PassIndex,
                _passes[usage.PassIndex].Pass.Name,
                usage.ViewIndex,
                usage.ResourceIndex,
                _resources[usage.ResourceIndex].Name,
                usage.DesiredState);
        }

        var copies = new RenderGraphCopyCapture[_copyCount];
        for (int i = 0; i < copies.Length; i++)
        {
            GraphCopyEntry copy = _copies[i];
            copies[i] = new RenderGraphCopyCapture(
                copy.PassIndex,
                _passes[copy.PassIndex].Pass.Name,
                copy.ViewIndex,
                copy.SrcIndex,
                _resources[copy.SrcIndex].Name,
                copy.DstIndex,
                _resources[copy.DstIndex].Name);
        }

        return new RenderGraphCapture(
            backendName,
            _lastFrameIndex,
            DateTimeOffset.UtcNow,
            frameCpuMilliseconds,
            frameGpuMilliseconds,
            cpuWarningThresholdMs,
            gpuWarningThresholdMs,
            LastFrameCost,
            LastFrameTransientMemory,
            passes,
            resources,
            usages,
            copies);
    }

    /// <summary>Initializes a new instance of <see cref="RenderGraph"/>.</summary>
    public RenderGraph(IRHIDevice device)
    {
        _device = device;
        _builder = new RenderGraphBuilder(this);
        _context.BindGraph(this);
    }

    internal void SetRgba16FloatReadbackEnabled(bool enabled) =>
        _rgba16FloatReadbackEnabled = enabled;

    internal void RequestResourceInspection(string resourceName, int viewIndex, int maxBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(viewIndex, -1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, RenderGraphResourceInspection.MaximumDataBytes);
        _inspectionResourceName = resourceName;
        _inspectionViewIndex = viewIndex;
        _inspectionMaxBytes = maxBytes;
        _inspectionCopySrcResolved = false;
        _inspectionFrameStarted = false;
        _inspectionFailure = null;
    }

    internal RenderGraphResourceInspection? CaptureRequestedResourceInspection()
    {
        if (_inspectionFailure is { } failure && _inspectionResourceName is null)
        {
            _inspectionFailure = null;
            return failure;
        }
        if (_inspectionResourceName is not { } requestedName)
        {
            return null;
        }
        if (!_inspectionFrameStarted || !_hasCompletedGraphFrame)
        {
            throw new InvalidOperationException("A render-graph resource inspection is only available after a completed frame.");
        }

        string name = requestedName;
        _inspectionResourceName = null;
        _inspectionFrameStarted = false;
        if (_inspectionFailure is { } resolvedFailure)
        {
            _inspectionFailure = null;
            return resolvedFailure;
        }

        int index = -1;
        for (int i = 0; i < _resourceCount; i++)
        {
            GraphTextureNode node = _resources[i];
            if (string.Equals(node.Name, name, StringComparison.Ordinal) &&
                node.ViewIndex == _inspectionViewIndex)
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ResourceNotFound,
                name,
                $"No texture named '{name}' was declared for view {_inspectionViewIndex} in the completed graph frame.",
                _lastFrameIndex);
        }

        GraphTextureNode resource = _resources[index];
        RenderGraphResourceLifetime lifetime = _resourceLifetimes[index];
        if (lifetime.LastPass < 0 || !resource.Handle.IsValid)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ResourceNotFound,
                name,
                "The texture was not used by a render-graph pass in the completed frame.",
                _lastFrameIndex);
        }
        if (lifetime.IsAliased)
        {
            for (int i = 0; i < _resourceCount; i++)
            {
                if (i != index &&
                    _resources[i].Handle == resource.Handle &&
                    _resourceLifetimes[i].LastPass >= lifetime.LastPass)
                {
                    return RenderGraphResourceInspection.Failure(
                        RenderGraphInspectionStatus.TransientAllocationReused,
                        name,
                        "The transient allocation was reused by another graph resource before the frame completed.",
                        _lastFrameIndex,
                        resource.Desc.Width,
                        resource.Desc.Height,
                        resource.Desc.Format);
                }
            }
        }

        RHITextureDesc desc = resource.Desc;
        bool isRgba8 = desc.Format is RHIFormat.R8G8B8A8_UNorm or RHIFormat.R8G8B8A8_UNorm_Srgb;
        bool isRgba16Float = desc.Format == RHIFormat.R16G16B16A16_Float;
        if (desc.Width == 0 || desc.Height == 0 || desc.SampleCount != 1 ||
            desc.ArraySize != 1 || (!isRgba8 && !isRgba16Float))
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.UnsupportedResource,
                name,
                "Only single-sample, single-slice RGBA8 and RGBA16F textures can be previewed.",
                _lastFrameIndex,
                desc.Width,
                desc.Height,
                desc.Format);
        }
        uint bytesPerPixel = isRgba16Float ? 8u : 4u;
        ulong pixelCount = (ulong)desc.Width * desc.Height;
        ulong maxPixels = (uint)_inspectionMaxBytes / bytesPerPixel;
        if (pixelCount > maxPixels)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ByteLimitExceeded,
                name,
                $"The texture exceeds the {_inspectionMaxBytes}-byte inspection limit.",
                _lastFrameIndex,
                desc.Width,
                desc.Height,
                desc.Format);
        }
        ulong byteCount = pixelCount * bytesPerPixel;
        if ((desc.Usage & RHITextureUsage.CopySrc) == 0)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ReadbackUnavailable,
                name,
                "The graph texture was not created with copy-source usage.",
                _lastFrameIndex,
                desc.Width,
                desc.Height,
                desc.Format);
        }

        try
        {
            if (isRgba16Float)
            {
                var halfPixels = new Half[checked((int)(byteCount / 2))];
                if (!_device.TryReadbackRgba16Float(resource.Handle, halfPixels, out uint width, out uint height) ||
                    width != desc.Width || height != desc.Height)
                {
                    return RenderGraphResourceInspection.Failure(
                        RenderGraphInspectionStatus.ReadbackUnavailable,
                        name,
                        $"Backend '{_device.BackendName}' cannot read back this RGBA16F texture.",
                        _lastFrameIndex,
                        desc.Width,
                        desc.Height,
                        desc.Format);
                }

                return RenderGraphResourceInspection.Rgba16FloatTexture(
                    name, _lastFrameIndex, desc.Width, desc.Height, halfPixels);
            }

            byte[] pixels = new byte[(int)byteCount];
            if (!_device.TryReadbackTexture2D(resource.Handle, pixels, out uint readWidth, out uint readHeight) ||
                readWidth != desc.Width || readHeight != desc.Height)
            {
                return RenderGraphResourceInspection.Failure(
                    RenderGraphInspectionStatus.ReadbackUnavailable,
                    name,
                    $"Backend '{_device.BackendName}' cannot read back this texture.",
                    _lastFrameIndex,
                    desc.Width,
                    desc.Height,
                    desc.Format);
            }

            return RenderGraphResourceInspection.Texture(name, _lastFrameIndex, desc.Width, desc.Height, desc.Format, pixels);
        }
        catch (InvalidOperationException exception)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ReadbackUnavailable,
                name,
                exception.Message,
                _lastFrameIndex,
                desc.Width,
                desc.Height,
                desc.Format);
        }
        catch (NotSupportedException exception)
        {
            return RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.ReadbackUnavailable,
                name,
                exception.Message,
                _lastFrameIndex,
                desc.Width,
                desc.Height,
                desc.Format);
        }

    }

    /// <summary>Adds pass.</summary>
    public void AddPass(IRenderPass pass, bool ownsPass = true)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if (_passes.Any(p => ReferenceEquals(p.Pass, pass)))
        {
            throw new InvalidOperationException("A render pass instance may only be added to one graph.");
        }

        _passes.Add(new PassEntry(pass, ownsPass, _nextPassIndex++));
        _passView.Add(pass);
        _passesSorted = false;
        _hasCompletedGraphFrame = false;
    }

    /// <summary>Removes a pass and disposes it when this graph owns it.</summary>
    public bool RemovePass(IRenderPass pass, bool dispose = true)
    {
        for (int i = 0; i < _passes.Count; i++)
        {
            if (!ReferenceEquals(_passes[i].Pass, pass))
            {
                continue;
            }

            PassEntry entry = _passes[i];
            _passes.RemoveAt(i);
            _passView.RemoveAt(i);
            _hasCompletedGraphFrame = false;
            if (dispose && entry.OwnsPass && entry.Pass is IDisposable disposable)
            {
                disposable.Dispose();
            }

            return true;
        }
        return false;
    }

    private bool IsInspectionResource(int index) =>
        _inspectionResourceName is { } name &&
        string.Equals(_resources[index].Name, name, StringComparison.Ordinal) &&
        _resources[index].ViewIndex == _inspectionViewIndex;

    /// <summary>Resets per-frame graph state, advances history-texture slots, and sorts passes when needed; it does not wait for GPU work.</summary>
    public void BeginFrame()
    {
        if (_inspectionFrameStarted && _inspectionResourceName is { } expiredName)
        {
            _inspectionFailure = RenderGraphResourceInspection.Failure(
                RenderGraphInspectionStatus.SnapshotExpired,
                expiredName,
                "The next graph frame began before the requested snapshot was captured.",
                _lastFrameIndex);
            _inspectionResourceName = null;
            _inspectionFrameStarted = false;
        }
        else if (_inspectionResourceName is not null)
        {
            _inspectionFrameStarted = true;
        }

        EnsurePlannerCapacity(_resourceCount);
        _activeViewIndex = -1;
        _frameStartTimestamp = Stopwatch.GetTimestamp();
        _hasCompletedGraphFrame = false;
        _inspectionCopySrcResolved = false;
        Array.Clear(_lastPassProfiles, 0, _lastPassProfileCount);
        Array.Clear(_gpuTimingConsumed);
        Array.Clear(_resources, 0, _resourceCount);
        Array.Clear(_resourceLifetimes, 0, _resourceCount);
        Array.Fill(_aliasPredecessor, -1, 0, _resourceCount);
        Array.Fill(_aliasSlotForResource, -1, 0, _resourceCount);
        Array.Clear(_resourceWasAliased, 0, _resourceCount);
        _lastPassProfileCount = 0;
        _parallelPassCount = 0;
        _gpuTimingOrdinal = 0;
        _resourceCount = 0;
        _usageCount = 0;
        _copyCount = 0;
        LastFrameCost = default;
        LastFrameTransientMemory = default;
        LastFrameBarrierCount = 0;
        _aliasSlotCount = 0;
        DestroyUnreferencedTransientTextures();

        for (int i = 0; i < _historyKeys.Count; i++)
        {
            ref var pair = ref CollectionsMarshal.GetValueRefOrNullRef(_historyPool, _historyKeys[i]);
            if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref pair))
            {
                pair.CurrentSlot ^= 1;
            }
        }

        if (!_passesSorted)
        {
            _passes.Sort(static (a, b) =>
            {
                int cmp = a.Pass.Stage.CompareTo(b.Pass.Stage);
                cmp = cmp != 0 ? cmp : a.Pass.Order.CompareTo(b.Pass.Order);
                return cmp != 0 ? cmp : a.Registration.CompareTo(b.Registration);
            });
            _passView.Clear();
            for (int i = 0; i < _passes.Count; i++)
            {
                _passView.Add(_passes[i].Pass);
            }

            _passesSorted = true;
        }
    }

    private static void EnsureCapacity<T>(ref T[] entries, int required)
    {
        if (required > entries.Length)
        {
            int capacity = (int)System.Math.Min(Array.MaxLength, entries.Length * 2L);
            Array.Resize(ref entries, System.Math.Max(required, capacity));
        }
    }

    /// <summary>Imports an external texture resource and returns its frame-local identifier.</summary>
    public RenderGraphResourceId ImportExternalTexture(string name, RHITextureHandle handle, RHIResourceState initialState) =>
        ImportExternalTexture(name, handle, initialState, -1);

    internal RenderGraphResourceId ImportExternalTexture(string name, RHITextureHandle handle, RHIResourceState initialState, int viewIndex)
    {
        EnsureCapacity(ref _resources, _resourceCount + 1);
        int idx = _resourceCount++;
        InitializeAliasSlot(idx);
        _resources[idx] = new GraphTextureNode
        {
            Name = name,
            Handle = handle,
            CurrentState = initialState,
            IsExternal = true,
            ViewIndex = viewIndex
        };
        return new RenderGraphResourceId(idx);
    }

    internal RenderGraphResourceId FindTexture(string name)
        => FindTexture(name, _activeViewIndex);

    internal RenderGraphResourceId FindTexture(string name, int viewIndex)
    {
        RenderGraphResourceId shared = RenderGraphResourceId.Invalid;
        for (int i = 0; i < _resourceCount; i++)
        {
            if (!string.Equals(_resources[i].Name, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (_resources[i].ViewIndex == viewIndex)
            {
                return new RenderGraphResourceId(i);
            }

            if (viewIndex >= 0 && _resources[i].ViewIndex == -1)
            {
                shared = new RenderGraphResourceId(i);
            }
        }
        return shared;
    }

    internal RenderGraphResourceId DeclareTransientTexture(string name, in RHITextureDesc desc)
    {
        RHITextureDesc effectiveDesc = _rgba16FloatReadbackEnabled &&
            IsHdrCaptureTextureName(name) &&
            desc.Format == RHIFormat.R16G16B16A16_Float
                ? desc with { Usage = desc.Usage | RHITextureUsage.CopySrc }
                : desc;
        var existing = FindTexture(name);
        if (existing.IsValid)
        {
            return existing;
        }

        EnsureCapacity(ref _resources, _resourceCount + 1);
        RHITextureHandle handle;
        RHIResourceState initialState;
        var key = new RenderGraphTextureKey(name, _activeViewIndex);
        bool hasPooled = _transientPool.TryGetValue(key, out var pooled) && pooled.Handle.IsValid;
        // A later pass may have upgraded this attachment for readback on the previous frame.
        if (hasPooled && (pooled.Desc.Usage & RHITextureUsage.CopySrc) != 0 &&
            CompatibleTextureDescs(pooled.Desc, effectiveDesc with { Usage = effectiveDesc.Usage | RHITextureUsage.CopySrc }))
        {
            effectiveDesc = pooled.Desc;
        }
        if (hasPooled && CompatibleTextureDescs(pooled.Desc, effectiveDesc))
        {
            handle = pooled.Handle;
            initialState = pooled.LastState;
        }
        else
        {
            if (pooled.Handle.IsValid && !IsTransientHandleShared(key, pooled.Handle))
            {
                _device.DestroyTexture(pooled.Handle);
            }

            handle = _device.CreateTexture(effectiveDesc);
            initialState = (effectiveDesc.Usage & RHITextureUsage.DepthStencil) != 0
                ? RHIResourceState.DepthWrite
                : (effectiveDesc.Usage & RHITextureUsage.RenderTarget) != 0
                    ? RHIResourceState.RenderTarget
                    : RHIResourceState.Common;
            _transientPool[key] = new PooledTexture { Handle = handle, LastState = initialState, Desc = effectiveDesc };
        }

        int idx = _resourceCount++;
        InitializeAliasSlot(idx);
        _resources[idx] = new GraphTextureNode
        {
            Name = name,
            Handle = handle,
            Desc = effectiveDesc,
            CurrentState = initialState,
            IsExternal = false,
            ViewIndex = _activeViewIndex
        };
        return new RenderGraphResourceId(idx);
    }

    internal (RenderGraphResourceId Current, RenderGraphResourceId Previous) DeclareHistoryTexture(string name, in RHITextureDesc desc)
    {
        RHITextureDesc effectiveDesc = desc.Format == RHIFormat.R16G16B16A16_Float
            ? desc with { Usage = desc.Usage | RHITextureUsage.CopySrc }
            : desc;
        var key = new RenderGraphTextureKey(name, _activeViewIndex);
        ref var pair = ref CollectionsMarshal.GetValueRefOrNullRef(_historyPool, key);
        bool exists = !System.Runtime.CompilerServices.Unsafe.IsNullRef(ref pair);
        if (exists)
        {
            var existingCurrent = FindTexture(name);
            var existingPrev = FindTexture(pair.PreviousName);
            if (existingCurrent.IsValid && existingPrev.IsValid)
            {
                return (existingCurrent, existingPrev);
            }
        }

        EnsureCapacity(ref _resources, _resourceCount + 2);
        bool matches = exists && CompatibleTextureDescs(pair.Desc, effectiveDesc);

        if (!matches)
        {
            if (exists)
            {
                if (pair.Slot0.Handle.IsValid)
                {
                    _device.DestroyTexture(pair.Slot0.Handle);
                }

                if (pair.Slot1.Handle.IsValid)
                {
                    _device.DestroyTexture(pair.Slot1.Handle);
                }
            }
            else
            {
                _historyKeys.Add(key);
            }

            RHIResourceState initialState = (effectiveDesc.Usage & RHITextureUsage.DepthStencil) != 0
                ? RHIResourceState.DepthWrite
                : (effectiveDesc.Usage & RHITextureUsage.RenderTarget) != 0
                    ? RHIResourceState.RenderTarget
                    : RHIResourceState.Common;

            RHITextureDesc desc0 = effectiveDesc with { DebugName = effectiveDesc.DebugName is not null ? effectiveDesc.DebugName + "_0" : name + "_0" };
            RHITextureDesc desc1 = effectiveDesc with { DebugName = effectiveDesc.DebugName is not null ? effectiveDesc.DebugName + "_1" : name + "_1" };

            var newPair = new HistoryTexturePair
            {
                Slot0 = new PooledTexture { Handle = _device.CreateTexture(desc0), LastState = initialState, Desc = effectiveDesc },
                Slot1 = new PooledTexture { Handle = _device.CreateTexture(desc1), LastState = initialState, Desc = effectiveDesc },
                Desc = effectiveDesc,
                CurrentSlot = 0,
                PreviousName = name + "#Previous"
            };
            _historyPool[key] = newPair;
            pair = ref CollectionsMarshal.GetValueRefOrNullRef(_historyPool, key);
        }

        int currentSlot = pair.CurrentSlot;
        int prevSlot = currentSlot ^ 1;
        PooledTexture currentTex = currentSlot == 0 ? pair.Slot0 : pair.Slot1;
        PooledTexture prevTex = prevSlot == 0 ? pair.Slot0 : pair.Slot1;

        int currentIdx = _resourceCount++;
        InitializeAliasSlot(currentIdx);
        _resources[currentIdx] = new GraphTextureNode
        {
            Name = name,
            Handle = currentTex.Handle,
            Desc = effectiveDesc,
            CurrentState = currentTex.LastState,
            IsExternal = false,
            ViewIndex = _activeViewIndex,
            HistoryKey = key,
            HistorySlot = currentSlot
        };

        int prevIdx = _resourceCount++;
        InitializeAliasSlot(prevIdx);
        _resources[prevIdx] = new GraphTextureNode
        {
            Name = pair.PreviousName,
            Handle = prevTex.Handle,
            Desc = effectiveDesc,
            CurrentState = prevTex.LastState,
            IsExternal = false,
            ViewIndex = _activeViewIndex,
            HistoryKey = key,
            HistorySlot = prevSlot
        };

        return (new RenderGraphResourceId(currentIdx), new RenderGraphResourceId(prevIdx));
    }

    internal void RequireTextureUsage(int resourceIndex, RHITextureUsage usage)
    {
        ValidateIndex(resourceIndex, _resourceCount, nameof(resourceIndex));
        ref GraphTextureNode node = ref _resources[resourceIndex];
        if (node.IsExternal)
        {
            throw new NotSupportedException($"External graph texture '{node.Name}' cannot be upgraded for readback.");
        }

        if ((node.Desc.Usage & usage) == usage)
        {
            return;
        }

        if (node.HistoryKey.HasValue)
        {
            throw new NotSupportedException(
                $"History texture '{node.Name}' was not created with the required usage '{usage}'.");
        }

        RHITextureDesc desc = node.Desc with { Usage = node.Desc.Usage | usage };
        var key = new RenderGraphTextureKey(node.Name, node.ViewIndex);
        _transientPool.TryGetValue(key, out PooledTexture pooled);
        RHITextureHandle upgradedHandle = _device.CreateTexture(desc);
        if (pooled.Handle.IsValid && !IsTransientHandleShared(key, pooled.Handle))
        {
            _device.DestroyTexture(pooled.Handle);
        }

        RHIResourceState state = InitialState(desc);
        _transientPool[key] = new PooledTexture { Handle = upgradedHandle, LastState = state, Desc = desc };
        node.Handle = upgradedHandle;
        node.Desc = desc;
        node.CurrentState = state;
    }

    private static void ValidateIndex(int index, int count, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count, name);
    }

    internal void RecordCopy(int passIndex, int srcIndex, int dstIndex)
    {
        ValidateIndex(passIndex, _passes.Count, nameof(passIndex));
        ValidateIndex(srcIndex, _resourceCount, nameof(srcIndex));
        ValidateIndex(dstIndex, _resourceCount, nameof(dstIndex));
        EnsureCapacity(ref _copies, _copyCount + 1);
        _copies[_copyCount++] = new GraphCopyEntry
        {
            PassIndex = passIndex,
            SrcIndex = srcIndex,
            DstIndex = dstIndex,
            ViewIndex = _activeViewIndex
        };
    }

    internal void RecordUsage(int passIndex, int resourceIndex, RHIResourceState state)
    {
        ValidateIndex(passIndex, _passes.Count, nameof(passIndex));
        ValidateIndex(resourceIndex, _resourceCount, nameof(resourceIndex));
        if (!_inspectionCopySrcResolved &&
            _inspectionResourceName is { } inspectionName &&
            string.Equals(_resources[resourceIndex].Name, inspectionName, StringComparison.Ordinal) &&
            _resources[resourceIndex].ViewIndex == _inspectionViewIndex)
        {
            _inspectionCopySrcResolved = true;
            ref GraphTextureNode resource = ref _resources[resourceIndex];
            bool isRgba8 = resource.Desc.Format is RHIFormat.R8G8B8A8_UNorm or RHIFormat.R8G8B8A8_UNorm_Srgb;
            bool isRgba16Float = resource.Desc.Format == RHIFormat.R16G16B16A16_Float;
            uint bytesPerPixel = isRgba16Float ? 8u : 4u;
            ulong pixelCount = (ulong)resource.Desc.Width * resource.Desc.Height;
            ulong maxPixels = (uint)_inspectionMaxBytes / bytesPerPixel;
            if ((!isRgba8 && !isRgba16Float) ||
                resource.Desc.SampleCount != 1 || resource.Desc.ArraySize != 1)
            {
                _inspectionFailure = RenderGraphResourceInspection.Failure(
                    RenderGraphInspectionStatus.UnsupportedResource,
                    inspectionName,
                    "Only single-sample, single-slice RGBA8 and RGBA16F textures can be previewed.",
                    _device.CurrentFrameIndex,
                    resource.Desc.Width,
                    resource.Desc.Height,
                    resource.Desc.Format);
            }
            else if (pixelCount > maxPixels)
            {
                _inspectionFailure = RenderGraphResourceInspection.Failure(
                    RenderGraphInspectionStatus.ByteLimitExceeded,
                    inspectionName,
                    $"The texture exceeds the {_inspectionMaxBytes}-byte inspection limit.",
                    _device.CurrentFrameIndex,
                    resource.Desc.Width,
                    resource.Desc.Height,
                    resource.Desc.Format);
            }
            else if ((resource.Desc.Usage & RHITextureUsage.CopySrc) == 0)
            {
                if (resource.IsExternal || resource.HistoryKey.HasValue)
                {
                    _inspectionFailure = RenderGraphResourceInspection.Failure(
                        RenderGraphInspectionStatus.ReadbackUnavailable,
                        inspectionName,
                        "Imported and history textures must already include copy-source usage to be inspected.",
                        _device.CurrentFrameIndex,
                        resource.Desc.Width,
                        resource.Desc.Height,
                        resource.Desc.Format);
                }
                else
                {
                    try
                    {
                        RequireTextureUsage(resourceIndex, RHITextureUsage.CopySrc);
                    }
                    catch (NotSupportedException exception)
                    {
                        _inspectionFailure = RenderGraphResourceInspection.Failure(
                            RenderGraphInspectionStatus.ReadbackUnavailable,
                            inspectionName,
                            exception.Message,
                            _device.CurrentFrameIndex,
                            resource.Desc.Width,
                            resource.Desc.Height,
                            resource.Desc.Format);
                    }
                }
            }
        }
        EnsureCapacity(ref _usages, _usageCount + 1);
        _usages[_usageCount++] = new ResourceUsageEntry
        {
            PassIndex = passIndex,
            ResourceIndex = resourceIndex,
            DesiredState = state,
            ViewIndex = _activeViewIndex
        };
    }

    internal RHITextureHandle GetTextureHandle(RenderGraphResourceId id) =>
        id.IsValid && id.Index < _resourceCount ? _resources[id.Index].Handle : RHITextureHandle.Invalid;

    internal uint GetRenderWidth(int viewIndex) => viewIndex >= 0 ? _context.RenderWidth : _context.Renderer.Options.RenderWidth;
    internal uint GetRenderHeight(int viewIndex) => viewIndex >= 0 ? _context.RenderHeight : _context.Renderer.Options.RenderHeight;
    internal uint GetPostWidth(int viewIndex) => viewIndex >= 0 ? _context.PostWidth : _context.Renderer.Options.PostWidth;
    internal uint GetPostHeight(int viewIndex) => viewIndex >= 0 ? _context.PostHeight : _context.Renderer.Options.PostHeight;

    private void EnsurePlannerCapacity(int required)
    {
        EnsureCapacity(ref _firstUsePass, required);
        EnsureCapacity(ref _lastUsePass, required);
        EnsureCapacity(ref _firstUseOrder, required);
        EnsureCapacity(ref _firstUseKind, required);
        EnsureCapacity(ref _firstUseState, required);
        EnsureCapacity(ref _aliasPredecessor, required);
        EnsureCapacity(ref _aliasSlotForResource, required);
        EnsureCapacity(ref _aliasClearState, required);
        EnsureCapacity(ref _resourceWasAliased, required);
        EnsureCapacity(ref _aliasProcessed, required);
        EnsureCapacity(ref _resourceLifetimes, required);
        EnsureCapacity(ref _aliasSlots, required);
    }

    private void InitializeAliasSlot(int resourceIndex)
    {
        EnsureCapacity(ref _aliasSlotForResource, resourceIndex + 1);
        _aliasSlotForResource[resourceIndex] = -1;
    }

    private static RHIResourceState InitialState(in RHITextureDesc desc) =>
        (desc.Usage & RHITextureUsage.DepthStencil) != 0
            ? RHIResourceState.DepthWrite
            : (desc.Usage & RHITextureUsage.RenderTarget) != 0
                ? RHIResourceState.RenderTarget
                : RHIResourceState.Common;

    private static bool CompatibleTextureDescs(in RHITextureDesc left, in RHITextureDesc right) =>
        left.Width == right.Width &&
        left.Height == right.Height &&
        left.Format == right.Format &&
        left.SampleCount == right.SampleCount &&
        left.Usage == right.Usage &&
        left.MipLevels == right.MipLevels &&
        left.ArraySize == right.ArraySize;

    private static bool IsHdrCaptureTextureName(string name) =>
        name is "CustomPostBeforeTonemapping" or "RetroGlow" or "MotionBlurColor" or
            "DofColor" or "CustomPostBeforeTemporal" or "SsrColor" or "HdrColor";

    private static bool TextureCopyCompatible(in RHITextureDesc source, in RHITextureDesc destination) =>
        source.Width == destination.Width &&
        source.Height == destination.Height &&
        source.Format == destination.Format &&
        source.SampleCount == destination.SampleCount &&
        source.MipLevels == destination.MipLevels &&
        source.ArraySize == destination.ArraySize;

    private bool IsTransientHandleShared(RenderGraphTextureKey key, RHITextureHandle handle)
    {
        foreach (var pair in _transientPool)
        {
            if (pair.Key != key && pair.Value.Handle == handle)
            {
                return true;
            }
        }
        return false;
    }

    private bool IsResourceAliasable(int index, int viewIndex, out RHIResourceState clearState)
    {
        clearState = default;
        ref GraphTextureNode node = ref _resources[index];
        if (IsInspectionResource(index) ||
            node.IsExternal || node.HistoryKey.HasValue ||
            node.Name is ProbeAtlasNames.A or ProbeAtlasNames.B || node.ViewIndex != viewIndex ||
            _firstUsePass[index] < 0 || !node.Handle.IsValid ||
            node.Desc.Width == 0 || node.Desc.Height == 0 || node.Desc.MipLevels != 1 || node.Desc.ArraySize != 1 ||
            node.Desc.Format is <= RHIFormat.Unknown or > RHIFormat.ASTC_4x4_UNorm ||
            node.Desc.Usage == RHITextureUsage.None ||
            (node.Desc.Usage & ~SupportedTransientUsages) != 0 ||
            (node.Desc.Usage & RHITextureUsage.UnorderedAccess) != 0)
        {
            return false;
        }

        if (_firstUseKind[index] == 2 && (node.Desc.Usage & RHITextureUsage.CopyDst) != 0)
        {
            int copyIndex = _firstUseOrder[index] / 2;
            GraphCopyEntry firstCopy = _copies[copyIndex];
            GraphTextureNode source = _resources[firstCopy.SrcIndex];
            return !source.IsExternal && TextureCopyCompatible(source.Desc, node.Desc);
        }

        if (_firstUseKind[index] != 3)
        {
            return false;
        }

        RHIResourceState firstState = _firstUseState[index];
        if (firstState == RHIResourceState.RenderTarget &&
            _device.Capabilities.SupportsOutOfPassTextureClear &&
            (node.Desc.Usage & RHITextureUsage.RenderTarget) != 0 &&
            (node.Desc.Usage & RHITextureUsage.DepthStencil) == 0)
        {
            clearState = RHIResourceState.RenderTarget;
            return true;
        }

        if (firstState == RHIResourceState.DepthWrite &&
            _device.Capabilities.SupportsOutOfPassTextureClear &&
            (node.Desc.Usage & RHITextureUsage.DepthStencil) != 0 &&
            IsDepthFormat(node.Desc.Format))
        {
            clearState = RHIResourceState.DepthWrite;
            return true;
        }

        return false;
    }

    private static bool IsDepthFormat(RHIFormat format) =>
        format is RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt or RHIFormat.D16_UNorm;

    private void TrackLifetime(int resourceIndex, int passIndex, int order, byte kind, RHIResourceState state)
    {
        if (_firstUsePass[resourceIndex] < 0 || passIndex < _firstUsePass[resourceIndex] ||
            (passIndex == _firstUsePass[resourceIndex] && order < _firstUseOrder[resourceIndex]))
        {
            _firstUsePass[resourceIndex] = passIndex;
            _firstUseOrder[resourceIndex] = order;
            _firstUseKind[resourceIndex] = kind;
            _firstUseState[resourceIndex] = state;
        }
        if (passIndex > _lastUsePass[resourceIndex])
        {
            _lastUsePass[resourceIndex] = passIndex;
        }
    }

    private void PlanTransientLifetimes(int scopeResourceStart, int viewIndex, RenderPassScope? scope)
    {
        int resourceCount = _resourceCount;
        EnsurePlannerCapacity(resourceCount);
        Array.Fill(_firstUsePass, -1, 0, resourceCount);
        Array.Fill(_lastUsePass, -1, 0, resourceCount);
        Array.Fill(_aliasPredecessor, -1, scopeResourceStart, resourceCount - scopeResourceStart);
        Array.Fill(_aliasSlotForResource, -1, scopeResourceStart, resourceCount - scopeResourceStart);
        Array.Clear(_aliasClearState, scopeResourceStart, resourceCount - scopeResourceStart);
        Array.Clear(_resourceWasAliased, scopeResourceStart, resourceCount - scopeResourceStart);
        Array.Clear(_aliasProcessed, scopeResourceStart, resourceCount - scopeResourceStart);

        for (int c = 0; c < _copyCount; c++)
        {
            GraphCopyEntry copy = _copies[c];
            TrackLifetime(copy.SrcIndex, copy.PassIndex, c * 2, 1, default);
            TrackLifetime(copy.DstIndex, copy.PassIndex, c * 2 + 1, 2, RHIResourceState.CopyDest);
        }
        int copyOrderOffset = _copyCount * 2;
        for (int u = 0; u < _usageCount; u++)
        {
            ResourceUsageEntry usage = _usages[u];
            TrackLifetime(usage.ResourceIndex, usage.PassIndex, copyOrderOffset + u, 3, usage.DesiredState);
        }

        _aliasSlotCount = 0;
        bool allowAliasing = !scope.HasValue || viewIndex >= 0;
        int aliasableCount = 0;
        for (int index = scopeResourceStart; allowAliasing && index < resourceCount; index++)
        {
            if (IsResourceAliasable(index, viewIndex, out _))
            {
                aliasableCount++;
            }
        }

        for (int processed = 0; processed < aliasableCount; processed++)
        {
            int index = -1;
            int earliestPass = int.MaxValue;
            for (int candidate = scopeResourceStart; candidate < resourceCount; candidate++)
            {
                if (_aliasProcessed[candidate] || !IsResourceAliasable(candidate, viewIndex, out _))
                {
                    continue;
                }
                if (_firstUsePass[candidate] < earliestPass)
                {
                    index = candidate;
                    earliestPass = _firstUsePass[candidate];
                }
            }

            if (index < 0)
            {
                break;
            }
            _aliasProcessed[index] = true;
            ref GraphTextureNode node = ref _resources[index];
            int slotIndex = -1;
            int bestEnd = int.MaxValue;
            for (int s = 0; s < _aliasSlotCount; s++)
            {
                ref AliasSlot slot = ref _aliasSlots[s];
                if (slot.ViewIndex == viewIndex && slot.LastPass < _firstUsePass[index] &&
                    CompatibleTextureDescs(slot.Desc, node.Desc) && slot.LastPass < bestEnd)
                {
                    slotIndex = s;
                    bestEnd = slot.LastPass;
                }
            }

            if (slotIndex < 0)
            {
                var key = new RenderGraphTextureKey(node.Name, node.ViewIndex);
                RHITextureHandle handle = node.Handle;
                RHIResourceState state = node.CurrentState;
                if (IsHandleAssignedToAliasSlot(handle) ||
                    HasIncompatibleOrUntrackedPeer(index, handle, viewIndex, scopeResourceStart))
                {
                    handle = _device.CreateTexture(node.Desc);
                    state = InitialState(node.Desc);
                }

                slotIndex = _aliasSlotCount++;
                _aliasSlots[slotIndex] = new AliasSlot
                {
                    Desc = node.Desc,
                    ViewIndex = viewIndex,
                    FirstPass = _firstUsePass[index],
                    LastPass = _lastUsePass[index],
                    LastResource = index,
                    FinalResource = index,
                    Handle = handle,
                    InitialState = state,
                    FirstResource = index
                };
            }
            else
            {
                ref AliasSlot slot = ref _aliasSlots[slotIndex];
                slot.RequiresInitialization = true;
                _aliasPredecessor[index] = slot.LastResource;
                if (IsResourceAliasable(index, viewIndex, out RHIResourceState clearState))
                {
                    _aliasClearState[index] = clearState;
                }
                slot.LastPass = _lastUsePass[index];
                slot.LastResource = index;
                slot.FinalResource = index;
            }

            ref AliasSlot assignedSlot = ref _aliasSlots[slotIndex];
            _aliasSlotForResource[index] = slotIndex;
            node.Handle = assignedSlot.Handle;
            node.CurrentState = assignedSlot.InitialState;
        }

        for (int s = 0; s < _aliasSlotCount; s++)
        {
            AliasSlot slot = _aliasSlots[s];
            if (slot.RequiresInitialization &&
                IsResourceAliasable(slot.FirstResource, viewIndex, out RHIResourceState clearState))
            {
                _aliasClearState[slot.FirstResource] = clearState;
            }
        }

        for (int index = scopeResourceStart; index < resourceCount; index++)
        {
            int slotIndex = _aliasSlotForResource[index];
            _resourceWasAliased[index] = slotIndex >= 0 && _aliasSlots[slotIndex].RequiresInitialization;
        }

        for (int index = scopeResourceStart; index < resourceCount; index++)
        {
            if (_aliasSlotForResource[index] >= 0)
            {
                continue;
            }

            ref GraphTextureNode node = ref _resources[index];
            if (!HasTransientHandlePeer(index, node.Handle, scopeResourceStart))
            {
                continue;
            }

            node.Handle = _device.CreateTexture(node.Desc);
            node.CurrentState = InitialState(node.Desc);
        }

        for (int index = scopeResourceStart; index < resourceCount; index++)
        {
            ref GraphTextureNode node = ref _resources[index];
            if (node.IsExternal || node.HistoryKey.HasValue)
            {
                continue;
            }

            var key = new RenderGraphTextureKey(node.Name, node.ViewIndex);
            PooledTexture pooled = _transientPool[key];
            if (pooled.Handle.IsValid && pooled.Handle != node.Handle)
            {
                AddPendingTransientDestroy(pooled.Handle);
            }
            pooled.Handle = node.Handle;
            pooled.Desc = node.Desc;
            if (_aliasPredecessor[index] < 0)
            {
                pooled.LastState = node.CurrentState;
            }
            _transientPool[key] = pooled;
        }

        if (!scope.HasValue || scope.Value == RenderPassScope.PerView || scope.Value == RenderPassScope.AfterViews)
        {
            PruneUnusedTransientTextures(scope.HasValue && scope.Value == RenderPassScope.AfterViews ? -1 : viewIndex);
        }
        DestroyUnreferencedTransientTextures();
        UpdateResourceLifetimeEntries();
    }

    private bool IsHandleAssignedToAliasSlot(RHITextureHandle handle)
    {
        for (int i = 0; i < _aliasSlotCount; i++)
        {
            if (_aliasSlots[i].Handle == handle)
            {
                return true;
            }
        }
        return false;
    }

    private bool HasIncompatibleOrUntrackedPeer(
        int resourceIndex,
        RHITextureHandle handle,
        int viewIndex,
        int scopeResourceStart)
    {
        for (int i = 0; i < _resourceCount; i++)
        {
            if (i == resourceIndex || _resources[i].Handle != handle)
            {
                continue;
            }

            if (_resources[i].IsExternal || _resources[i].HistoryKey.HasValue)
            {
                return true;
            }
            if (_resources[i].ViewIndex != viewIndex)
            {
                continue;
            }

            if (i < scopeResourceStart || !IsResourceAliasable(i, viewIndex, out _) ||
                !CompatibleTextureDescs(_resources[i].Desc, _resources[resourceIndex].Desc))
            {
                return true;
            }
        }
        return false;
    }

    private bool HasTransientHandlePeer(int resourceIndex, RHITextureHandle handle, int scopeResourceStart)
    {
        for (int i = 0; i < _resourceCount; i++)
        {
            if (i != resourceIndex && _resources[i].Handle == handle &&
                (i >= scopeResourceStart || _resources[i].IsExternal || _resources[i].HistoryKey.HasValue))
            {
                return true;
            }
        }
        return false;
    }

    private bool IsTransientHandleUsedByResource(RHITextureHandle handle)
    {
        for (int i = 0; i < _resourceCount; i++)
        {
            if (!_resources[i].IsExternal && !_resources[i].HistoryKey.HasValue && _resources[i].Handle == handle)
            {
                return true;
            }
        }
        return false;
    }

    private void PruneUnusedTransientTextures(int viewIndex)
    {
        _staleTransientKeys.Clear();
        foreach (var pair in _transientPool)
        {
            if (pair.Key.ViewIndex == viewIndex && !IsTransientHandleUsedByResource(pair.Value.Handle))
            {
                _staleTransientKeys.Add(pair.Key);
            }
        }

        for (int i = 0; i < _staleTransientKeys.Count; i++)
        {
            RenderGraphTextureKey key = _staleTransientKeys[i];
            if (!_transientPool.TryGetValue(key, out PooledTexture pooled))
            {
                continue;
            }

            if (pooled.Handle.IsValid)
            {
                AddPendingTransientDestroy(pooled.Handle);
            }
            _transientPool.Remove(key);
        }
    }

    private void AddPendingTransientDestroy(RHITextureHandle handle)
    {
        if (handle.IsValid && !_pendingTransientDestroy.Contains(handle))
        {
            _pendingTransientDestroy.Add(handle);
        }
    }

    private bool IsTransientHandlePooled(RHITextureHandle handle)
    {
        foreach (PooledTexture pooled in _transientPool.Values)
        {
            if (pooled.Handle == handle)
            {
                return true;
            }
        }
        return false;
    }

    private void DestroyUnreferencedTransientTextures()
    {
        _releasedTextureHandles.Clear();
        for (int i = _pendingTransientDestroy.Count - 1; i >= 0; i--)
        {
            RHITextureHandle handle = _pendingTransientDestroy[i];
            if (IsTransientHandlePooled(handle) || IsTransientHandleUsedByResource(handle))
            {
                continue;
            }
            if (!_releasedTextureHandles.Contains(handle))
            {
                _releasedTextureHandles.Add(handle);
                _device.DestroyTexture(handle);
            }
            _pendingTransientDestroy.RemoveAt(i);
        }
    }

    private void UpdateResourceLifetimeEntries()
    {
        for (int index = 0; index < _resourceCount; index++)
        {
            ref GraphTextureNode node = ref _resources[index];
            ulong bytes = EstimateTextureBytes(node.Desc);
            int firstPass = _firstUsePass[index];
            int lastPass = _lastUsePass[index];
            _resourceLifetimes[index] = new RenderGraphResourceLifetime(
                node.Name,
                node.ViewIndex,
                firstPass,
                lastPass,
                node.Handle.IsValid ? node.Handle.Value : 0,
                bytes,
                _resourceWasAliased[index],
                node.IsExternal,
                node.HistoryKey.HasValue);
        }
    }

    private static ulong EstimateTextureBytes(in RHITextureDesc desc)
    {
        ulong total = 0;
        uint width = desc.Width;
        uint height = desc.Height;
        for (uint mip = 0; mip < desc.MipLevels; mip++)
        {
            ulong levelBytes = desc.Format switch
            {
                RHIFormat.BC4_UNorm => ((width + 3UL) / 4) * ((height + 3UL) / 4) * 8,
                RHIFormat.BC5_UNorm or RHIFormat.BC7_UNorm or RHIFormat.BC7_UNorm_Srgb or
                    RHIFormat.ETC2_R8G8B8A8_UNorm or RHIFormat.ASTC_4x4_UNorm =>
                    ((width + 3UL) / 4) * ((height + 3UL) / 4) * 16,
                _ => (ulong)width * height * BytesPerPixel(desc.Format)
            };
            total += levelBytes * desc.ArraySize;
            width = System.Math.Max(1, width / 2);
            height = System.Math.Max(1, height / 2);
        }
        return total;
    }

    private static uint BytesPerPixel(RHIFormat format) => format switch
    {
        RHIFormat.R8G8B8A8_UNorm or RHIFormat.R8G8B8A8_UNorm_Srgb or RHIFormat.B8G8R8A8_UNorm or
            RHIFormat.R16G16_Float or RHIFormat.R32_Float or RHIFormat.D32_Float or RHIFormat.R32_UInt or
            RHIFormat.D24_UNorm_S8_UInt => 4,
        RHIFormat.R16G16B16A16_Float => 8,
        RHIFormat.R32G32B32A32_Float => 16,
        RHIFormat.R16_UInt or RHIFormat.D16_UNorm => 2,
        RHIFormat.R8_UNorm or RHIFormat.R8_UInt => 1,
        _ => 0
    };

    private RenderGraphTransientMemory CalculateTransientMemory()
    {
        ulong logical = 0;
        ulong physical = 0;
        ulong peak = 0;
        int physicalCount = 0;
        for (int i = 0; i < _resourceCount; i++)
        {
            ref GraphTextureNode node = ref _resources[i];
            if (node.IsExternal || node.HistoryKey.HasValue)
            {
                continue;
            }

            ulong bytes = EstimateTextureBytes(node.Desc);
            logical += bytes;
            bool seen = false;
            for (int previous = 0; previous < i; previous++)
            {
                if (!_resources[previous].IsExternal && !_resources[previous].HistoryKey.HasValue &&
                    _resources[previous].Handle == node.Handle)
                {
                    seen = true;
                    break;
                }
            }
            if (!seen && node.Handle.IsValid)
            {
                physical += bytes;
                physicalCount++;
            }
        }

        for (int i = 0; i < _resourceCount; i++)
        {
            int viewIndex = _resources[i].ViewIndex;
            bool viewSeen = false;
            for (int previous = 0; previous < i; previous++)
            {
                if (_resources[previous].ViewIndex == viewIndex)
                {
                    viewSeen = true;
                    break;
                }
            }
            if (viewSeen)
            {
                continue;
            }

            for (int pass = 0; pass < _passes.Count; pass++)
            {
                ulong live = 0;
                for (int resource = 0; resource < _resourceCount; resource++)
                {
                    RenderGraphResourceLifetime lifetime = _resourceLifetimes[resource];
                    if (!_resources[resource].IsExternal && !_resources[resource].HistoryKey.HasValue &&
                        (_resources[resource].ViewIndex == viewIndex || _resources[resource].ViewIndex == -1) &&
                        lifetime.FirstPass >= 0 && lifetime.FirstPass <= pass && lifetime.LastPass >= pass)
                    {
                        live += lifetime.EstimatedBytes;
                    }
                }
                peak += live > peak ? live - peak : 0;
            }
        }

        return new RenderGraphTransientMemory(logical, peak, physical, physicalCount);
    }

    private void PreparePassCommands(int passIndex, int scopeResourceStart, int viewIndex, IRHICommandList cmd)
    {
        for (int r = scopeResourceStart; r < _resourceCount; r++)
        {
            if (_firstUsePass[r] != passIndex ||
                (_aliasPredecessor[r] < 0 && _aliasClearState[r] == RHIResourceState.Undefined))
            {
                continue;
            }

            ref GraphTextureNode node = ref _resources[r];
            RHIResourceState inheritedState = _aliasPredecessor[r] >= 0
                ? _resources[_aliasPredecessor[r]].CurrentState
                : node.CurrentState;
            node.CurrentState = inheritedState;
            RHIResourceState clearState = _aliasClearState[r];
            if (clearState == RHIResourceState.Undefined)
            {
                continue;
            }

            if (inheritedState != clearState)
            {
                _barrierScratch[0] = RHIResourceBarrier.Transition(node.Handle, inheritedState, clearState);
                cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                LastFrameBarrierCount++;
            }

            if (clearState == RHIResourceState.DepthWrite)
            {
                cmd.ClearDepthStencil(node.Handle, 1f, 0);
            }
            else
            {
                cmd.ClearRenderTarget(node.Handle, Color4.Transparent);
            }
            node.CurrentState = clearState;
        }

        for (int c = 0; c < _copyCount; c++)
        {
            if (_copies[c].PassIndex != passIndex || _copies[c].ViewIndex != viewIndex)
            {
                continue;
            }

            int srcIdx = _copies[c].SrcIndex;
            int dstIdx = _copies[c].DstIndex;
            int copyBarrierCount = 0;
            if (_resources[srcIdx].CurrentState != RHIResourceState.CopySource)
            {
                _barrierScratch[copyBarrierCount++] = RHIResourceBarrier.Transition(
                    _resources[srcIdx].Handle, _resources[srcIdx].CurrentState, RHIResourceState.CopySource);
                _resources[srcIdx].CurrentState = RHIResourceState.CopySource;
            }
            if (_resources[dstIdx].CurrentState != RHIResourceState.CopyDest)
            {
                _barrierScratch[copyBarrierCount++] = RHIResourceBarrier.Transition(
                    _resources[dstIdx].Handle, _resources[dstIdx].CurrentState, RHIResourceState.CopyDest);
                _resources[dstIdx].CurrentState = RHIResourceState.CopyDest;
            }
            if (copyBarrierCount > 0)
            {
                cmd.ResourceBarrier(_barrierScratch.AsSpan(0, copyBarrierCount));
                LastFrameBarrierCount += copyBarrierCount;
            }
            cmd.CopyTexture(_resources[dstIdx].Handle, _resources[srcIdx].Handle);
        }

        int barrierCount = 0;
        for (int u = 0; u < _usageCount; u++)
        {
            if (_usages[u].PassIndex != passIndex || _usages[u].ViewIndex != viewIndex)
            {
                continue;
            }

            int resourceIndex = _usages[u].ResourceIndex;
            RHIResourceState desired = _usages[u].DesiredState;
            RHIResourceState current = _resources[resourceIndex].CurrentState;
            if (current != desired || desired == RHIResourceState.UnorderedAccess)
            {
                _barrierScratch[barrierCount++] = RHIResourceBarrier.Transition(
                    _resources[resourceIndex].Handle, current, desired);
                _resources[resourceIndex].CurrentState = desired;
                if (barrierCount == _barrierScratch.Length)
                {
                    cmd.ResourceBarrier(_barrierScratch);
                    LastFrameBarrierCount += barrierCount;
                    barrierCount = 0;
                }
            }
        }
        if (barrierCount > 0)
        {
            cmd.ResourceBarrier(_barrierScratch.AsSpan(0, barrierCount));
            LastFrameBarrierCount += barrierCount;
        }
    }

    private int FindParallelBatchEnd(int firstPass, int viewIndex, RenderPassScope? scope, bool computePending)
    {
        if (!_device.SupportsParallelCommandRecording ||
            !_passes[firstPass].Pass.CanRecordConcurrently ||
            (computePending && _passes[firstPass].Pass is not IAsyncComputeIndependentPass) ||
            RunsOnAsyncCompute(_passes[firstPass].Pass))
        {
            return firstPass + 1;
        }

        int end = firstPass + 1;
        for (; end < _passes.Count && end - firstPass < MaxParallelBatchPassCount; end++)
        {
            IRenderPass candidate = _passes[end].Pass;
            if ((scope.HasValue && candidate.Scope != scope.Value) ||
                candidate.Scope != _passes[firstPass].Pass.Scope ||
                !candidate.CanRecordConcurrently ||
                (computePending && candidate is not IAsyncComputeIndependentPass) ||
                RunsOnAsyncCompute(candidate))
            {
                break;
            }

            bool conflicts = false;
            for (int earlier = firstPass; earlier < end && !conflicts; earlier++)
            {
                conflicts = PassesShareResource(earlier, end, viewIndex);
            }
            if (conflicts)
            {
                break;
            }
        }
        return end;
    }

    private bool RunsOnAsyncCompute(IRenderPass pass) =>
        _device.SupportsAsyncCompute &&
        pass is IAsyncComputeRenderPass { RunsOnAsyncCompute: true };

    private int FindAsyncComputeGraphicsPass(int computePass, int viewIndex, RenderPassScope? scope)
    {
        if (!_device.SupportsParallelCommandRecording ||
            _passes[computePass].Pass is not IAsyncComputeIndependentPass ||
            !_passes[computePass].Pass.CanRecordConcurrently)
        {
            return -1;
        }

        int graphicsPass = computePass + 1;
        if (graphicsPass >= _passes.Count)
        {
            return -1;
        }

        IRenderPass compute = _passes[computePass].Pass;
        IRenderPass graphics = _passes[graphicsPass].Pass;
        if (scope.HasValue && graphics.Scope != scope.Value ||
            graphics.Scope != compute.Scope ||
            !graphics.CanRecordConcurrently ||
            graphics is not IAsyncComputeIndependentPass ||
            RunsOnAsyncCompute(graphics) ||
            PassesShareResource(computePass, graphicsPass, viewIndex))
        {
            return -1;
        }

        return graphicsPass;
    }

    private bool PassesShareResource(int firstPass, int secondPass, int viewIndex)
    {
        for (int firstUsage = 0; firstUsage < _usageCount; firstUsage++)
        {
            ResourceUsageEntry first = _usages[firstUsage];
            if (first.PassIndex != firstPass || first.ViewIndex != viewIndex)
            {
                continue;
            }
            RHITextureHandle handle = _resources[first.ResourceIndex].Handle;
            for (int secondUsage = 0; secondUsage < _usageCount; secondUsage++)
            {
                ResourceUsageEntry second = _usages[secondUsage];
                if (second.PassIndex == secondPass && second.ViewIndex == viewIndex &&
                    _resources[second.ResourceIndex].Handle == handle &&
                    (first.DesiredState != second.DesiredState || !IsReadOnlyState(first.DesiredState)))
                {
                    return true;
                }
            }
            if (PassCopiesHandle(secondPass, viewIndex, handle))
            {
                return true;
            }
        }

        for (int firstCopy = 0; firstCopy < _copyCount; firstCopy++)
        {
            GraphCopyEntry copy = _copies[firstCopy];
            if (copy.PassIndex != firstPass || copy.ViewIndex != viewIndex)
            {
                continue;
            }
            if (PassUsesHandle(secondPass, viewIndex, _resources[copy.SrcIndex].Handle) ||
                PassUsesHandle(secondPass, viewIndex, _resources[copy.DstIndex].Handle) ||
                PassCopiesHandle(secondPass, viewIndex, _resources[copy.SrcIndex].Handle) ||
                PassCopiesHandle(secondPass, viewIndex, _resources[copy.DstIndex].Handle))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsReadOnlyState(RHIResourceState state) =>
        state is RHIResourceState.ShaderResource or RHIResourceState.CopySource or
            RHIResourceState.ResolveSource or RHIResourceState.DepthRead or RHIResourceState.Present;

    private bool PassUsesHandle(int passIndex, int viewIndex, RHITextureHandle handle)
    {
        for (int usageIndex = 0; usageIndex < _usageCount; usageIndex++)
        {
            ResourceUsageEntry usage = _usages[usageIndex];
            if (usage.PassIndex == passIndex && usage.ViewIndex == viewIndex &&
                _resources[usage.ResourceIndex].Handle == handle)
            {
                return true;
            }
        }
        return false;
    }

    private bool PassCopiesHandle(int passIndex, int viewIndex, RHITextureHandle handle)
    {
        for (int copyIndex = 0; copyIndex < _copyCount; copyIndex++)
        {
            GraphCopyEntry copy = _copies[copyIndex];
            if (copy.PassIndex == passIndex && copy.ViewIndex == viewIndex &&
                (_resources[copy.SrcIndex].Handle == handle || _resources[copy.DstIndex].Handle == handle))
            {
                return true;
            }
        }
        return false;
    }

    private void ConfigurePassContext(RenderGraphContext context, IRHICommandList cmd)
    {
        context.Device = _device;
        context.CommandList = cmd;
        context.Scene = _context.Scene;
        context.Renderer = _context.Renderer;
        context.FrameIndex = _context.FrameIndex;
        context.TotalTimeSeconds = _context.TotalTimeSeconds;
        context.ViewIndex = _context.ViewIndex;
        context.RenderWidth = _context.RenderWidth;
        context.RenderHeight = _context.RenderHeight;
        context.PostWidth = _context.PostWidth;
        context.PostHeight = _context.PostHeight;
        context.Width = _context.Width;
        context.Height = _context.Height;
        context.CullMask = _context.CullMask;
        context.BindGraph(this);
    }

    private void EnsureParallelWorkers(int workerCount)
    {
        for (int i = 0; i < workerCount; i++)
        {
            _parallelWorkers[i] ??= new ParallelPassWorker($"Aibou RenderGraph {i}");
        }
    }

    private void RecordPassProfile(
        IRenderPass pass,
        long startTimestamp,
        long endTimestamp,
        bool includeGpuTiming,
        int passIndex,
        RHIQueueType queue)
    {
        EnsureCapacity(ref _lastPassProfiles, _lastPassProfileCount + 1);
        double gpuStart = 0;
        double gpuDuration = 0;
        bool hasGpuTiming = false;
        if (includeGpuTiming)
        {
            ReadOnlySpan<GpuPassTiming> timings = _device.GetLastGpuPassTimings();
            EnsureCapacity(ref _gpuTimingConsumed, timings.Length);
            int expectedIndex = _gpuTimingOrdinal++;
            if ((uint)expectedIndex < (uint)timings.Length &&
                !_gpuTimingConsumed[expectedIndex] &&
                timings[expectedIndex].Queue == queue &&
                string.Equals(timings[expectedIndex].Name, pass.Name, StringComparison.Ordinal))
            {
                _gpuTimingConsumed[expectedIndex] = true;
                gpuStart = timings[expectedIndex].StartMs;
                gpuDuration = timings[expectedIndex].DurationMs;
                hasGpuTiming = true;
            }
            else
            {
                for (int i = 0; i < timings.Length; i++)
                {
                    if (_gpuTimingConsumed[i] ||
                        timings[i].Queue != queue ||
                        !string.Equals(timings[i].Name, pass.Name, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    _gpuTimingConsumed[i] = true;
                    gpuStart = timings[i].StartMs;
                    gpuDuration = timings[i].DurationMs;
                    hasGpuTiming = true;
                    break;
                }
            }
        }
        _lastPassProfiles[_lastPassProfileCount++] = new RenderPassProfileEntry(
            pass.Name,
            (startTimestamp - _frameStartTimestamp) * 1000.0 / Stopwatch.Frequency,
            (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency,
            gpuStart, gpuDuration, passIndex, _activeViewIndex, queue, hasGpuTiming);
    }

    /// <summary>Runs pass setup and execution callbacks while recording into <paramref name="cmd"/>. The caller retains ownership of and must submit this command list; scheduling that replaces it is reserved for the renderer.</summary>
    public void CompileAndExecute(IRHICommandList cmd, RenderScene scene, RendererSubsystem renderer, ulong frameIndex, double totalTime)
    {
        RendererOptions? options = renderer?.Options;
        CompileAndExecuteCore(cmd, scene, renderer!, frameIndex, totalTime, null, -1,
            options?.RenderWidth ?? 0, options?.RenderHeight ?? 0, options?.PostWidth ?? 0, options?.PostHeight ?? 0,
            options?.Width ?? 0, options?.Height ?? 0, uint.MaxValue, allowScheduling: false);
    }

    internal void CompileAndExecuteForRenderer(
        IRHICommandList cmd,
        RenderScene scene,
        RendererSubsystem renderer,
        ulong frameIndex,
        double totalTime)
    {
        RendererOptions options = renderer.Options;
        CompileAndExecuteCore(cmd, scene, renderer, frameIndex, totalTime, null, -1,
            options.RenderWidth, options.RenderHeight, options.PostWidth, options.PostHeight,
            options.Width, options.Height, uint.MaxValue, allowScheduling: true);
    }

    /// <summary>Sets up and executes passes in one split-screen scope.</summary>
    internal void CompileAndExecuteScoped(
        IRHICommandList cmd,
        RenderScene scene,
        RendererSubsystem renderer,
        ulong frameIndex,
        double totalTime,
        RenderPassScope scope,
        int viewIndex,
        uint renderWidth,
        uint renderHeight,
        uint postWidth,
        uint postHeight,
        uint outputWidth,
        uint outputHeight,
        uint cullMask)
    {
        if (scope == RenderPassScope.PerView && viewIndex < 0 ||
            scope != RenderPassScope.PerView && viewIndex != -1)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex), "Per-view passes require a non-negative view index; shared scopes require -1.");
        }

        CompileAndExecuteCore(cmd, scene, renderer, frameIndex, totalTime, scope, viewIndex,
            renderWidth, renderHeight, postWidth, postHeight, outputWidth, outputHeight, cullMask,
            allowScheduling: true);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Parallel pass failures must be captured while all other worker callbacks are joined.")]
    private void CompileAndExecuteCore(
        IRHICommandList cmd,
        RenderScene scene,
        RendererSubsystem renderer,
        ulong frameIndex,
        double totalTime,
        RenderPassScope? scope,
        int viewIndex,
        uint renderWidth,
        uint renderHeight,
        uint postWidth,
        uint postHeight,
        uint outputWidth,
        uint outputHeight,
        uint cullMask,
        bool allowScheduling)
    {
        _activeViewIndex = viewIndex;
        _lastFrameIndex = frameIndex;
        _context.ViewIndex = viewIndex;
        _context.RenderWidth = renderWidth;
        _context.RenderHeight = renderHeight;
        _context.PostWidth = postWidth;
        _context.PostHeight = postHeight;
        _context.Width = outputWidth;
        _context.Height = outputHeight;
        _context.CullMask = cullMask;
        _context.Device = _device;
        _context.CommandList = cmd;
        _context.Scene = scene;
        _context.Renderer = renderer;
        _context.FrameIndex = frameIndex;
        _context.TotalTimeSeconds = totalTime;
        LastCommandList = cmd;

        // Phase 1: Setup declarations
        int scopeResourceStart = _resourceCount;
        int scopeUsageStart = _usageCount;
        int scopeCopyStart = _copyCount;
        for (int p = 0; p < _passes.Count; p++)
        {
            if (scope.HasValue && _passes[p].Pass.Scope != scope.Value)
            {
                continue;
            }

            _builder.SetCurrentPass(p);
            _builder.SetViewIndex(viewIndex);
            _passes[p].Pass.Setup(_builder);
        }

        PlanTransientLifetimes(scopeResourceStart, viewIndex, scope);

        // Phase 2: Execute passes with automatic barrier synthesis
        RHIQueueType activeQueue = cmd.QueueType;
        bool computePending = false;
        for (int p = 0; p < _passes.Count; p++)
        {
            if (scope.HasValue && _passes[p].Pass.Scope != scope.Value)
            {
                continue;
            }

            IRenderPass currentPass = _passes[p].Pass;
            if (allowScheduling && currentPass is IAsyncComputeJoinPass && computePending)
            {
                _device.Submit(cmd);
                _device.SynchronizeQueues(RHIQueueType.Compute, RHIQueueType.Graphics);
                cmd = _device.AcquireCommandList(RHIQueueType.Graphics);
                activeQueue = RHIQueueType.Graphics;
                computePending = false;
            }

            RHIQueueType requiredQueue = allowScheduling && RunsOnAsyncCompute(currentPass)
                ? RHIQueueType.Compute
                : RHIQueueType.Graphics;
            if (requiredQueue != activeQueue)
            {
                _device.Submit(cmd);
                if (requiredQueue == RHIQueueType.Compute)
                {
                    _device.SynchronizeQueues(RHIQueueType.Graphics, RHIQueueType.Compute);
                }
                cmd = _device.AcquireCommandList(requiredQueue);
                activeQueue = requiredQueue;
            }

            int independentGraphicsPass = allowScheduling &&
                requiredQueue == RHIQueueType.Compute &&
                !computePending
                    ? FindAsyncComputeGraphicsPass(p, viewIndex, scope)
                    : -1;
            if (independentGraphicsPass >= 0)
            {
                ExecuteAsyncComputeGraphicsPair(
                    p, independentGraphicsPass, scopeResourceStart, viewIndex, ref cmd, ref activeQueue);
                computePending = true;
                p = independentGraphicsPass;
                continue;
            }

            int batchEnd = !allowScheduling ||
                computePending && currentPass is not IAsyncComputeIndependentPass ||
                activeQueue != RHIQueueType.Graphics
                ? p + 1
                : FindParallelBatchEnd(p, viewIndex, scope, computePending);
            int batchCount = batchEnd - p;
            if (batchCount > 1)
            {
                EnsureParallelWorkers(batchCount - 1);
                _device.Submit(cmd);
                for (int item = 0; item < batchCount; item++)
                {
                    int passIndex = p + item;
                    IRHICommandList commandList = _device.AcquireCommandList(RHIQueueType.Graphics);
                    IRenderPass parallelPass = _passes[passIndex].Pass;
                    _parallelCommandLists[item] = commandList;
                    _parallelPasses[item] = parallelPass;
                    if (_parallelContexts[item] is null)
                    {
                        _parallelContexts[item] = new RenderGraphContext();
                    }
                    ConfigurePassContext(_parallelContexts[item], commandList);
                    PreparePassCommands(passIndex, scopeResourceStart, viewIndex, commandList);
                }

                for (int item = 1; item < batchCount; item++)
                {
                    ParallelPassWorker worker = _parallelWorkers[item - 1]
                        ?? throw new InvalidOperationException("The parallel render worker was not initialized.");
                    IRenderPass parallelPass = _parallelPasses[item]
                        ?? throw new InvalidOperationException("The parallel render pass was not initialized.");
                    worker.Dispatch(parallelPass, _parallelContexts[item]);
                }

                Exception? batchFailure = null;
                for (int item = 0; item < batchCount; item++)
                {
                    if (item == 0)
                    {
                        try
                        {
                            _parallelStartTimes[item] = Stopwatch.GetTimestamp();
                            IRenderPass parallelPass = _parallelPasses[item]
                                ?? throw new InvalidOperationException("The parallel render pass was not initialized.");
                            IRHICommandList parallelCommandList = _parallelCommandLists[item]
                                ?? throw new InvalidOperationException("The parallel command list was not initialized.");
                            parallelCommandList.BeginProfileScope(parallelPass.Name);
                            try
                            {
                                parallelPass.Execute(_parallelContexts[item]);
                            }
                            finally
                            {
                                parallelCommandList.EndProfileScope();
                            }
                        }
                        catch (Exception exception)
                        {
                            batchFailure = exception;
                        }
                        finally
                        {
                            _parallelEndTimes[item] = Stopwatch.GetTimestamp();
                        }
                    }
                    else
                    {
                        ParallelPassWorker worker = _parallelWorkers[item - 1]
                            ?? throw new InvalidOperationException("The parallel render worker was not initialized.");
                        Exception? failure = worker.Wait();
                        if (batchFailure is null && failure is not null)
                        {
                            batchFailure = failure;
                        }
                        _parallelStartTimes[item] = worker.StartTimestamp;
                        _parallelEndTimes[item] = worker.EndTimestamp;
                    }
                }
                if (batchFailure is not null)
                {
                    ExceptionDispatchInfo.Capture(batchFailure).Throw();
                }

                for (int item = 0; item < batchCount; item++)
                {
                    IRenderPass parallelPass = _parallelPasses[item]
                        ?? throw new InvalidOperationException("The parallel render pass was not initialized.");
                    RecordPassProfile(
                        parallelPass, _parallelStartTimes[item], _parallelEndTimes[item],
                        true, p + item, RHIQueueType.Graphics);
                    _parallelPassCount++;
                }
                for (int item = 0; item < batchCount; item++)
                {
                    IRHICommandList commandList = _parallelCommandLists[item]
                        ?? throw new InvalidOperationException("The parallel command list was not initialized.");
                    _device.Submit(commandList);
                }
                cmd = _device.AcquireCommandList(RHIQueueType.Graphics);
                activeQueue = RHIQueueType.Graphics;
                p = batchEnd - 1;
                continue;
            }

            PreparePassCommands(p, scopeResourceStart, viewIndex, cmd);
            IRenderPass pass = currentPass;
            bool recordGpuScope = activeQueue is RHIQueueType.Graphics or RHIQueueType.Compute;
            long t0 = Stopwatch.GetTimestamp();
            if (recordGpuScope)
            {
                cmd.BeginProfileScope(pass.Name);
            }
            try
            {
                _context.CommandList = cmd;
                pass.Execute(_context);
            }
            finally
            {
                if (recordGpuScope)
                {
                    cmd.EndProfileScope();
                }
            }
            computePending |= activeQueue == RHIQueueType.Compute;
            long t1 = Stopwatch.GetTimestamp();
            RecordPassProfile(pass, t0, t1, recordGpuScope, p, activeQueue);
        }

        if (allowScheduling && computePending)
        {
            _device.Submit(cmd);
            _device.SynchronizeQueues(RHIQueueType.Compute, RHIQueueType.Graphics);
            cmd = _device.AcquireCommandList(RHIQueueType.Graphics);
            activeQueue = RHIQueueType.Graphics;
        }

        LastCommandList = cmd;

        // Ensure external backbuffer returns to Present or RenderTarget state cleanly,
        // and persist final states of pooled transient and history textures for the next frame.
        for (int r = 0; r < _resourceCount; r++)
        {
            if (r < scopeResourceStart && !IsResourceReferencedInScope(r, scopeUsageStart, scopeCopyStart))
            {
                continue;
            }
            int slotIndex = _aliasSlotForResource[r];
            if (slotIndex >= 0)
            {
                continue;
            }

            if (_resources[r].IsExternal)
            {
                if (_resources[r].Name == "BackBuffer" && _resources[r].ViewIndex >= 0 &&
                    _resources[r].CurrentState != RHIResourceState.RenderTarget)
                {
                    _barrierScratch[0] = RHIResourceBarrier.Transition(
                        _resources[r].Handle, _resources[r].CurrentState, RHIResourceState.RenderTarget);
                    cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                    _resources[r].CurrentState = RHIResourceState.RenderTarget;
                    LastFrameBarrierCount++;
                }
                else if (_resources[r].Name == "BackBuffer" && _resources[r].ViewIndex == -1 &&
                    _resources[r].CurrentState != RHIResourceState.Present)
                {
                    _barrierScratch[0] = RHIResourceBarrier.Transition(_resources[r].Handle, _resources[r].CurrentState, RHIResourceState.Present);
                    cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                    _resources[r].CurrentState = RHIResourceState.Present;
                    LastFrameBarrierCount++;
                }
            }
            else if (_resources[r].HistoryKey is { } histKey)
            {
                ref var pair = ref CollectionsMarshal.GetValueRefOrNullRef(_historyPool, histKey);
                if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref pair))
                {
                    if (_resources[r].HistorySlot == 0)
                    {
                        pair.Slot0.LastState = _resources[r].CurrentState;
                    }
                    else
                    {
                        pair.Slot1.LastState = _resources[r].CurrentState;
                    }
                }
            }
            else
            {
                var key = new RenderGraphTextureKey(_resources[r].Name, _resources[r].ViewIndex);
                ref var pooled = ref CollectionsMarshal.GetValueRefOrNullRef(_transientPool, key);
                if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref pooled))
                {
                    pooled.LastState = _resources[r].CurrentState;
                }
            }
        }

        for (int s = 0; s < _aliasSlotCount; s++)
        {
            AliasSlot slot = _aliasSlots[s];
            RHIResourceState finalState = _resources[slot.FinalResource].CurrentState;
            for (int r = scopeResourceStart; r < _resourceCount; r++)
            {
                if (_aliasSlotForResource[r] != s)
                {
                    continue;
                }

                var key = new RenderGraphTextureKey(_resources[r].Name, _resources[r].ViewIndex);
                if (_transientPool.TryGetValue(key, out PooledTexture pooled))
                {
                    pooled.Handle = slot.Handle;
                    pooled.Desc = slot.Desc;
                    pooled.LastState = finalState;
                    _transientPool[key] = pooled;
                }
            }
        }

        UpdateResourceLifetimeEntries();
        LastFrameTransientMemory = CalculateTransientMemory();
        LastFrameCost = new RenderGraphCost(_lastPassProfileCount, _resourceCount, _usageCount, _copyCount, LastFrameBarrierCount);
        _hasCompletedGraphFrame = true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Both queue callbacks must finish before propagating either recording failure.")]
    private void ExecuteAsyncComputeGraphicsPair(
        int computePassIndex,
        int graphicsPassIndex,
        int scopeResourceStart,
        int viewIndex,
        ref IRHICommandList computeCommandList,
        ref RHIQueueType activeQueue)
    {
        EnsureParallelWorkers(1);
        IRHICommandList graphicsCommandList = _device.AcquireCommandList(RHIQueueType.Graphics);
        IRenderPass computePass = _passes[computePassIndex].Pass;
        IRenderPass graphicsPass = _passes[graphicsPassIndex].Pass;
        _parallelCommandLists[0] = computeCommandList;
        _parallelCommandLists[1] = graphicsCommandList;
        _parallelPasses[0] = computePass;
        _parallelPasses[1] = graphicsPass;
        for (int item = 0; item < 2; item++)
        {
            if (_parallelContexts[item] is null)
            {
                _parallelContexts[item] = new RenderGraphContext();
            }
        }

        ConfigurePassContext(_parallelContexts[0], computeCommandList);
        ConfigurePassContext(_parallelContexts[1], graphicsCommandList);
        PreparePassCommands(computePassIndex, scopeResourceStart, viewIndex, computeCommandList);
        PreparePassCommands(graphicsPassIndex, scopeResourceStart, viewIndex, graphicsCommandList);

        ParallelPassWorker worker = _parallelWorkers[0]
            ?? throw new InvalidOperationException("The async-compute render worker was not initialized.");
        worker.Dispatch(computePass, _parallelContexts[0]);
        Exception? batchFailure = null;
        try
        {
            _parallelStartTimes[1] = Stopwatch.GetTimestamp();
            graphicsCommandList.BeginProfileScope(graphicsPass.Name);
            try
            {
                graphicsPass.Execute(_parallelContexts[1]);
            }
            finally
            {
                graphicsCommandList.EndProfileScope();
            }
        }
        catch (Exception exception)
        {
            batchFailure = exception;
        }
        finally
        {
            _parallelEndTimes[1] = Stopwatch.GetTimestamp();
        }

        Exception? computeFailure = worker.Wait();
        _parallelStartTimes[0] = worker.StartTimestamp;
        _parallelEndTimes[0] = worker.EndTimestamp;
        batchFailure ??= computeFailure;
        if (batchFailure is not null)
        {
            ExceptionDispatchInfo.Capture(batchFailure).Throw();
        }

        RecordPassProfile(
            computePass, _parallelStartTimes[0], _parallelEndTimes[0],
            true, computePassIndex, RHIQueueType.Compute);
        RecordPassProfile(
            graphicsPass, _parallelStartTimes[1], _parallelEndTimes[1],
            true, graphicsPassIndex, RHIQueueType.Graphics);
        _parallelPassCount += 2;
        _device.Submit(computeCommandList);
        _device.Submit(graphicsCommandList);
        computeCommandList = _device.AcquireCommandList(RHIQueueType.Graphics);
        activeQueue = RHIQueueType.Graphics;
    }

    private bool IsResourceReferencedInScope(int resourceIndex, int usageStart, int copyStart)
    {
        for (int i = usageStart; i < _usageCount; i++)
        {
            if (_usages[i].ResourceIndex == resourceIndex)
            {
                return true;
            }
        }
        for (int i = copyStart; i < _copyCount; i++)
        {
            if (_copies[i].SrcIndex == resourceIndex || _copies[i].DstIndex == resourceIndex)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Clears transient pool.</summary>
    public void ClearTransientPool()
    {
        _releasedTextureHandles.Clear();
        foreach (var kv in _transientPool)
        {
            if (kv.Value.Handle.IsValid && !_releasedTextureHandles.Contains(kv.Value.Handle))
            {
                _releasedTextureHandles.Add(kv.Value.Handle);
                _device.DestroyTexture(kv.Value.Handle);
            }
        }
        _transientPool.Clear();

        foreach (RHITextureHandle handle in _pendingTransientDestroy)
        {
            if (handle.IsValid && !_releasedTextureHandles.Contains(handle))
            {
                _releasedTextureHandles.Add(handle);
                _device.DestroyTexture(handle);
            }
        }
        _pendingTransientDestroy.Clear();

        foreach (var kv in _historyPool)
        {
            if (kv.Value.Slot0.Handle.IsValid && !_releasedTextureHandles.Contains(kv.Value.Slot0.Handle))
            {
                _releasedTextureHandles.Add(kv.Value.Slot0.Handle);
                _device.DestroyTexture(kv.Value.Slot0.Handle);
            }

            if (kv.Value.Slot1.Handle.IsValid && !_releasedTextureHandles.Contains(kv.Value.Slot1.Handle))
            {
                _releasedTextureHandles.Add(kv.Value.Slot1.Handle);
                _device.DestroyTexture(kv.Value.Slot1.Handle);
            }
        }
        _historyPool.Clear();
        _historyKeys.Clear();
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        for (int i = 0; i < _parallelWorkers.Length; i++)
        {
            _parallelWorkers[i]?.Dispose();
            _parallelWorkers[i] = null;
        }
        ClearTransientPool();
        foreach (PassEntry entry in _passes)
        {
            if (entry.OwnsPass && entry.Pass is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        _passes.Clear();
        _passView.Clear();
    }

    private readonly record struct PassEntry(IRenderPass Pass, bool OwnsPass, int Registration);

    private sealed class ParallelPassWorker : IDisposable
    {
        private readonly AutoResetEvent _ready = new(false);
        private readonly ManualResetEvent _completed = new(false);
        private readonly Thread _thread;
        private IRenderPass? _pass;
        private RenderGraphContext? _context;
        private Exception? _failure;
        private bool _stopping;
        internal long StartTimestamp { get; private set; }
        internal long EndTimestamp { get; private set; }

        internal ParallelPassWorker(string name)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = name };
            _thread.Start();
        }

        internal void Dispatch(IRenderPass pass, RenderGraphContext context)
        {
            _pass = pass;
            _context = context;
            _failure = null;
            _completed.Reset();
            _ready.Set();
        }

        internal Exception? Wait()
        {
            _completed.WaitOne();
            return _failure;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
            Justification = "Worker exceptions must be returned to the render thread instead of escaping a background thread.")]
        private void Run()
        {
            while (true)
            {
                _ready.WaitOne();
                if (_stopping)
                {
                    return;
                }

                StartTimestamp = Stopwatch.GetTimestamp();
                try
                {
                    IRHICommandList commandList = _context!.CommandList;
                    commandList.BeginProfileScope(_pass!.Name);
                    try
                    {
                        _pass.Execute(_context);
                    }
                    finally
                    {
                        commandList.EndProfileScope();
                    }
                }
                catch (Exception exception)
                {
                    _failure = exception;
                }
                finally
                {
                    EndTimestamp = Stopwatch.GetTimestamp();
                    _context!.CommandList = null!;
                    _completed.Set();
                }
            }
        }

        public void Dispose()
        {
            _stopping = true;
            _ready.Set();
            _thread.Join();
            _ready.Dispose();
            _completed.Dispose();
        }
    }

    private struct AliasSlot
    {
        public RHITextureDesc Desc;
        public int ViewIndex;
        public int FirstPass;
        public int LastPass;
        public int LastResource;
        public int FinalResource;
        public RHITextureHandle Handle;
        public RHIResourceState InitialState;
        public int FirstResource;
        public bool RequiresInitialization;
    }
}
