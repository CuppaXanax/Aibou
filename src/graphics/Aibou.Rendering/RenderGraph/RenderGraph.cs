using System.Diagnostics;
using System.Runtime.InteropServices;
using Aibou.Rhi;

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

    private readonly IRhiDevice _device;
    private readonly List<PassEntry> _passes = [];
    private readonly List<IRenderPass> _passView = [];
    private GraphTextureNode[] _resources = new GraphTextureNode[InitialResourceCapacity];
    private ResourceUsageEntry[] _usages = new ResourceUsageEntry[InitialUsageCapacity];
    private GraphCopyEntry[] _copies = new GraphCopyEntry[InitialCopyCapacity];
    private readonly RhiResourceBarrier[] _barrierScratch = new RhiResourceBarrier[BarrierBatchSize];
    private readonly Dictionary<RenderGraphTextureKey, PooledTexture> _transientPool = [];
    private readonly Dictionary<RenderGraphTextureKey, HistoryTexturePair> _historyPool = [];
    private readonly List<RenderGraphTextureKey> _historyKeys = [];
    private readonly RenderGraphBuilder _builder;
    private readonly RenderGraphContext _context = new();
    private RenderPassProfileEntry[] _lastPassProfiles = new RenderPassProfileEntry[InitialProfileCapacity];
    private int _lastPassProfileCount;
    private long _frameStartTimestamp;

    private int _resourceCount;
    private int _usageCount;
    private int _copyCount;
    private int _nextPassIndex;
    private bool _passesSorted;
    private int _activeViewIndex = -1;

    /// <summary>Gets the pass count.</summary>
    public int PassCount => _passes.Count;
    /// <summary>Gets the passes.</summary>
    public IReadOnlyList<IRenderPass> Passes => _passView;
    /// <summary>Gets cumulative work across completed scopes since <see cref="BeginFrame"/>.</summary>
    public RenderGraphCost LastFrameCost { get; private set; }
    /// <summary>Gets or sets the last frame barrier count.</summary>
    public int LastFrameBarrierCount { get; private set; }
    /// <summary>Gets CPU timings from the latest frame and GPU timings from the last completed GPU frame.</summary>
    public ReadOnlySpan<RenderPassProfileEntry> LastPassProfiles => _lastPassProfiles.AsSpan(0, _lastPassProfileCount);

    /// <summary>Initializes a new instance of <see cref="RenderGraph"/>.</summary>
    public RenderGraph(IRhiDevice device)
    {
        _device = device;
        _builder = new RenderGraphBuilder(this);
        _context.BindGraph(this);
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
            if (dispose && entry.OwnsPass && entry.Pass is IDisposable disposable)
            {
                disposable.Dispose();
            }

            return true;
        }
        return false;
    }

    /// <summary>Resets per-frame graph state, advances history-texture slots, and sorts passes when needed; it does not wait for GPU work.</summary>
    public void BeginFrame()
    {
        _activeViewIndex = -1;
        _frameStartTimestamp = Stopwatch.GetTimestamp();
        Array.Clear(_lastPassProfiles, 0, _lastPassProfileCount);
        Array.Clear(_resources, 0, _resourceCount);
        _lastPassProfileCount = 0;
        _resourceCount = 0;
        _usageCount = 0;
        _copyCount = 0;
        LastFrameCost = default;
        LastFrameBarrierCount = 0;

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
    public RenderGraphResourceId ImportExternalTexture(string name, RhiTextureHandle handle, RhiResourceState initialState) =>
        ImportExternalTexture(name, handle, initialState, -1);

    internal RenderGraphResourceId ImportExternalTexture(string name, RhiTextureHandle handle, RhiResourceState initialState, int viewIndex)
    {
        EnsureCapacity(ref _resources, _resourceCount + 1);
        int idx = _resourceCount++;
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

    internal RenderGraphResourceId DeclareTransientTexture(string name, in RhiTextureDesc desc)
    {
        var existing = FindTexture(name);
        if (existing.IsValid)
        {
            return existing;
        }

        EnsureCapacity(ref _resources, _resourceCount + 1);
        RhiTextureHandle handle;
        RhiResourceState initialState;
        var key = new RenderGraphTextureKey(name, _activeViewIndex);
        if (_transientPool.TryGetValue(key, out var pooled)
            && pooled.Desc.Width == desc.Width
            && pooled.Desc.Height == desc.Height
            && pooled.Desc.Format == desc.Format
            && pooled.Desc.Usage == desc.Usage)
        {
            handle = pooled.Handle;
            initialState = pooled.LastState;
        }
        else
        {
            if (pooled.Handle.IsValid)
            {
                _device.DestroyTexture(pooled.Handle);
            }

            handle = _device.CreateTexture(desc);
            initialState = (desc.Usage & RhiTextureUsage.DepthStencil) != 0
                ? RhiResourceState.DepthWrite
                : (desc.Usage & RhiTextureUsage.RenderTarget) != 0
                    ? RhiResourceState.RenderTarget
                    : RhiResourceState.Common;
            _transientPool[key] = new PooledTexture { Handle = handle, LastState = initialState, Desc = desc };
        }

        int idx = _resourceCount++;
        _resources[idx] = new GraphTextureNode
        {
            Name = name,
            Handle = handle,
            Desc = desc,
            CurrentState = initialState,
            IsExternal = false,
            ViewIndex = _activeViewIndex
        };
        return new RenderGraphResourceId(idx);
    }

    internal (RenderGraphResourceId Current, RenderGraphResourceId Previous) DeclareHistoryTexture(string name, in RhiTextureDesc desc)
    {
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
        bool matches = exists
            && pair.Desc.Width == desc.Width
            && pair.Desc.Height == desc.Height
            && pair.Desc.Format == desc.Format
            && pair.Desc.Usage == desc.Usage;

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

            RhiResourceState initialState = (desc.Usage & RhiTextureUsage.DepthStencil) != 0
                ? RhiResourceState.DepthWrite
                : (desc.Usage & RhiTextureUsage.RenderTarget) != 0
                    ? RhiResourceState.RenderTarget
                    : RhiResourceState.Common;

            RhiTextureDesc desc0 = desc with { DebugName = desc.DebugName is not null ? desc.DebugName + "_0" : name + "_0" };
            RhiTextureDesc desc1 = desc with { DebugName = desc.DebugName is not null ? desc.DebugName + "_1" : name + "_1" };

            var newPair = new HistoryTexturePair
            {
                Slot0 = new PooledTexture { Handle = _device.CreateTexture(desc0), LastState = initialState, Desc = desc },
                Slot1 = new PooledTexture { Handle = _device.CreateTexture(desc1), LastState = initialState, Desc = desc },
                Desc = desc,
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
        _resources[currentIdx] = new GraphTextureNode
        {
            Name = name,
            Handle = currentTex.Handle,
            Desc = desc,
            CurrentState = currentTex.LastState,
            IsExternal = false,
            ViewIndex = _activeViewIndex,
            HistoryKey = key,
            HistorySlot = currentSlot
        };

        int prevIdx = _resourceCount++;
        _resources[prevIdx] = new GraphTextureNode
        {
            Name = pair.PreviousName,
            Handle = prevTex.Handle,
            Desc = desc,
            CurrentState = prevTex.LastState,
            IsExternal = false,
            ViewIndex = _activeViewIndex,
            HistoryKey = key,
            HistorySlot = prevSlot
        };

        return (new RenderGraphResourceId(currentIdx), new RenderGraphResourceId(prevIdx));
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

    internal void RecordUsage(int passIndex, int resourceIndex, RhiResourceState state)
    {
        ValidateIndex(passIndex, _passes.Count, nameof(passIndex));
        ValidateIndex(resourceIndex, _resourceCount, nameof(resourceIndex));
        EnsureCapacity(ref _usages, _usageCount + 1);
        _usages[_usageCount++] = new ResourceUsageEntry
        {
            PassIndex = passIndex,
            ResourceIndex = resourceIndex,
            DesiredState = state,
            ViewIndex = _activeViewIndex
        };
    }

    internal RhiTextureHandle GetTextureHandle(RenderGraphResourceId id) =>
        id.IsValid && id.Index < _resourceCount ? _resources[id.Index].Handle : RhiTextureHandle.Invalid;

    internal uint GetRenderWidth(int viewIndex) => viewIndex >= 0 ? _context.RenderWidth : _context.Renderer.Options.RenderWidth;
    internal uint GetRenderHeight(int viewIndex) => viewIndex >= 0 ? _context.RenderHeight : _context.Renderer.Options.RenderHeight;
    internal uint GetPostWidth(int viewIndex) => viewIndex >= 0 ? _context.PostWidth : _context.Renderer.Options.PostWidth;
    internal uint GetPostHeight(int viewIndex) => viewIndex >= 0 ? _context.PostHeight : _context.Renderer.Options.PostHeight;

    /// <summary>Runs pass setup and execution callbacks while recording copies, barriers, and commands into <paramref name="cmd"/>; the caller remains responsible for submitting that command list.</summary>
    public void CompileAndExecute(IRhiCommandList cmd, RenderScene scene, RendererSubsystem renderer, ulong frameIndex, double totalTime)
    {
        RendererOptions? options = renderer?.Options;
        CompileAndExecuteCore(cmd, scene, renderer!, frameIndex, totalTime, null, -1,
            options?.RenderWidth ?? 0, options?.RenderHeight ?? 0, options?.PostWidth ?? 0, options?.PostHeight ?? 0,
            options?.Width ?? 0, options?.Height ?? 0, uint.MaxValue);
    }

    /// <summary>Sets up and executes passes in one split-screen scope.</summary>
    internal void CompileAndExecuteScoped(
        IRhiCommandList cmd,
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
            renderWidth, renderHeight, postWidth, postHeight, outputWidth, outputHeight, cullMask);
    }

    private void CompileAndExecuteCore(
        IRhiCommandList cmd,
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
        uint cullMask)
    {
        _activeViewIndex = viewIndex;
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

        // Phase 1: Setup declarations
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

        // Phase 2: Execute passes with automatic barrier synthesis
        for (int p = 0; p < _passes.Count; p++)
        {
            if (scope.HasValue && _passes[p].Pass.Scope != scope.Value)
            {
                continue;
            }

            // First execute any scheduled texture copies for this pass with automatic CopySrc/CopyDst barriers.
            for (int c = 0; c < _copyCount; c++)
            {
                if (_copies[c].PassIndex != p || _copies[c].ViewIndex != viewIndex)
                {
                    continue;
                }

                int srcIdx = _copies[c].SrcIndex;
                int dstIdx = _copies[c].DstIndex;
                int copyBarrierCount = 0;

                if (_resources[srcIdx].CurrentState != RhiResourceState.CopySource)
                {
                    _barrierScratch[copyBarrierCount++] = RhiResourceBarrier.Transition(
                        _resources[srcIdx].Handle, _resources[srcIdx].CurrentState, RhiResourceState.CopySource);
                    _resources[srcIdx].CurrentState = RhiResourceState.CopySource;
                }
                if (_resources[dstIdx].CurrentState != RhiResourceState.CopyDest)
                {
                    _barrierScratch[copyBarrierCount++] = RhiResourceBarrier.Transition(
                        _resources[dstIdx].Handle, _resources[dstIdx].CurrentState, RhiResourceState.CopyDest);
                    _resources[dstIdx].CurrentState = RhiResourceState.CopyDest;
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
                if (_usages[u].PassIndex != p || _usages[u].ViewIndex != viewIndex)
                {
                    continue;
                }

                int rIdx = _usages[u].ResourceIndex;
                RhiResourceState desired = _usages[u].DesiredState;
                RhiResourceState current = _resources[rIdx].CurrentState;
                if (current != desired || desired == RhiResourceState.UnorderedAccess)
                {
                    _barrierScratch[barrierCount++] = RhiResourceBarrier.Transition(_resources[rIdx].Handle, current, desired);
                    _resources[rIdx].CurrentState = desired;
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

            IRenderPass pass = _passes[p].Pass;
            long t0 = Stopwatch.GetTimestamp();
            cmd.BeginProfileScope(pass.Name);
            try
            {
                pass.Execute(_context);
            }
            finally
            {
                cmd.EndProfileScope();
            }
            long t1 = Stopwatch.GetTimestamp();
            EnsureCapacity(ref _lastPassProfiles, _lastPassProfileCount + 1);
            double gpuStart = 0;
            double gpuDuration = 0;
            ReadOnlySpan<GpuPassTiming> gpuPasses = _device.GetLastGpuPassTimings();
            for (int i = 0; i < gpuPasses.Length; i++)
            {
                if (!string.Equals(gpuPasses[i].Name, pass.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                gpuStart = gpuPasses[i].StartMs;
                gpuDuration = gpuPasses[i].DurationMs;
                break;
            }
            _lastPassProfiles[_lastPassProfileCount++] = new RenderPassProfileEntry(
                pass.Name,
                (t0 - _frameStartTimestamp) * 1000.0 / Stopwatch.Frequency,
                (t1 - t0) * 1000.0 / Stopwatch.Frequency,
                gpuStart, gpuDuration);
        }

        // Ensure external backbuffer returns to Present or RenderTarget state cleanly,
        // and persist final states of pooled transient and history textures for the next frame.
        for (int r = 0; r < _resourceCount; r++)
        {
            if (_resources[r].IsExternal)
            {
                if (_resources[r].Name == "BackBuffer" && _resources[r].ViewIndex >= 0 &&
                    _resources[r].CurrentState != RhiResourceState.RenderTarget)
                {
                    _barrierScratch[0] = RhiResourceBarrier.Transition(
                        _resources[r].Handle, _resources[r].CurrentState, RhiResourceState.RenderTarget);
                    cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                    _resources[r].CurrentState = RhiResourceState.RenderTarget;
                    LastFrameBarrierCount++;
                }
                else if (_resources[r].Name == "BackBuffer" && _resources[r].ViewIndex == -1 &&
                    _resources[r].CurrentState != RhiResourceState.Present)
                {
                    _barrierScratch[0] = RhiResourceBarrier.Transition(_resources[r].Handle, _resources[r].CurrentState, RhiResourceState.Present);
                    cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                    _resources[r].CurrentState = RhiResourceState.Present;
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

        LastFrameCost = new RenderGraphCost(_lastPassProfileCount, _resourceCount, _usageCount, _copyCount, LastFrameBarrierCount);
    }

    /// <summary>Clears transient pool.</summary>
    public void ClearTransientPool()
    {
        foreach (var kv in _transientPool)
        {
            _device.DestroyTexture(kv.Value.Handle);
        }
        _transientPool.Clear();

        foreach (var kv in _historyPool)
        {
            if (kv.Value.Slot0.Handle.IsValid)
            {
                _device.DestroyTexture(kv.Value.Slot0.Handle);
            }

            if (kv.Value.Slot1.Handle.IsValid)
            {
                _device.DestroyTexture(kv.Value.Slot1.Handle);
            }
        }
        _historyPool.Clear();
        _historyKeys.Clear();
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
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
}
