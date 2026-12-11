using System.Runtime.InteropServices;
using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Schedules built-in and application-defined render passes each frame, pooling transient GPU textures and inserting explicit resource state barriers without steady-state managed allocations.
/// </summary>
public sealed class RenderGraph : IDisposable
{
    private const int MaxResources = 64;
    private const int MaxUsages = 256;

    private readonly IRhiDevice _device;
    private readonly List<IRenderPass> _passes = [];
    private readonly GraphTextureNode[] _resources = new GraphTextureNode[MaxResources];
    private readonly ResourceUsageEntry[] _usages = new ResourceUsageEntry[MaxUsages];
    private readonly RhiResourceBarrier[] _barrierScratch = new RhiResourceBarrier[32];
    private readonly Dictionary<string, PooledTexture> _transientPool = new(StringComparer.Ordinal);
    private readonly RenderGraphBuilder _builder;
    private readonly RenderGraphContext _context = new();

    private int _resourceCount;
    private int _usageCount;
    private bool _passesSorted;

    public int PassCount => _passes.Count;
    public IReadOnlyList<IRenderPass> Passes => _passes;
    public int LastFrameBarrierCount { get; private set; }

    public RenderGraph(IRhiDevice device)
    {
        _device = device;
        _builder = new RenderGraphBuilder(this);
        _context.BindGraph(this);
    }

    public void AddPass(IRenderPass pass)
    {
        _passes.Add(pass);
        _passesSorted = false;
    }

    public void BeginFrame()
    {
        _resourceCount = 0;
        _usageCount = 0;
        LastFrameBarrierCount = 0;
        if (!_passesSorted)
        {
            _passes.Sort(static (a, b) =>
            {
                int cmp = a.Stage.CompareTo(b.Stage);
                return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
            });
            _passesSorted = true;
        }
    }

    public RenderGraphResourceId ImportExternalTexture(string name, RhiTextureHandle handle, RhiResourceState initialState)
    {
        int idx = _resourceCount++;
        _resources[idx] = new GraphTextureNode
        {
            Name = name,
            Handle = handle,
            CurrentState = initialState,
            IsExternal = true
        };
        return new RenderGraphResourceId(idx);
    }

    internal RenderGraphResourceId FindTexture(string name)
    {
        for (int i = 0; i < _resourceCount; i++)
        {
            if (string.Equals(_resources[i].Name, name, StringComparison.Ordinal))
                return new RenderGraphResourceId(i);
        }
        return RenderGraphResourceId.Invalid;
    }

    internal RenderGraphResourceId DeclareTransientTexture(string name, in RhiTextureDesc desc)
    {
        var existing = FindTexture(name);
        if (existing.IsValid) return existing;

        RhiTextureHandle handle;
        RhiResourceState initialState;
        if (_transientPool.TryGetValue(name, out var pooled)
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
                _device.DestroyTexture(pooled.Handle);
            handle = _device.CreateTexture(desc);
            initialState = (desc.Usage & RhiTextureUsage.DepthStencil) != 0
                ? RhiResourceState.DepthWrite
                : (desc.Usage & RhiTextureUsage.RenderTarget) != 0
                    ? RhiResourceState.RenderTarget
                    : RhiResourceState.Common;
            _transientPool[name] = new PooledTexture { Handle = handle, LastState = initialState, Desc = desc };
        }

        int idx = _resourceCount++;
        _resources[idx] = new GraphTextureNode
        {
            Name = name,
            Handle = handle,
            Desc = desc,
            CurrentState = initialState,
            IsExternal = false
        };
        return new RenderGraphResourceId(idx);
    }

    internal void RecordUsage(int passIndex, int resourceIndex, RhiResourceState state)
    {
        if (resourceIndex < 0 || resourceIndex >= _resourceCount || _usageCount >= MaxUsages) return;
        _usages[_usageCount++] = new ResourceUsageEntry
        {
            PassIndex = passIndex,
            ResourceIndex = resourceIndex,
            DesiredState = state
        };
    }

    internal RhiTextureHandle GetTextureHandle(RenderGraphResourceId id) =>
        id.IsValid && id.Index < _resourceCount ? _resources[id.Index].Handle : RhiTextureHandle.Invalid;

    public void CompileAndExecute(IRhiCommandList cmd, RenderScene scene, RendererSubsystem renderer, ulong frameIndex, double totalTime)
    {
        // Phase 1: Setup declarations
        for (int p = 0; p < _passes.Count; p++)
        {
            _builder.SetCurrentPass(p);
            _passes[p].Setup(_builder);
        }

        // Phase 2: Execute passes with automatic barrier synthesis
        _context.Device = _device;
        _context.CommandList = cmd;
        _context.Scene = scene;
        _context.Renderer = renderer;
        _context.FrameIndex = frameIndex;
        _context.TotalTimeSeconds = totalTime;

        for (int p = 0; p < _passes.Count; p++)
        {
            int barrierCount = 0;
            for (int u = 0; u < _usageCount; u++)
            {
                if (_usages[u].PassIndex != p) continue;
                int rIdx = _usages[u].ResourceIndex;
                RhiResourceState desired = _usages[u].DesiredState;
                RhiResourceState current = _resources[rIdx].CurrentState;
                if (current != desired && barrierCount < _barrierScratch.Length)
                {
                    _barrierScratch[barrierCount++] = RhiResourceBarrier.Transition(_resources[rIdx].Handle, current, desired);
                    _resources[rIdx].CurrentState = desired;
                }
            }

            if (barrierCount > 0)
            {
                cmd.ResourceBarrier(_barrierScratch.AsSpan(0, barrierCount));
                LastFrameBarrierCount += barrierCount;
            }

            _passes[p].Execute(_context);
        }

        // Ensure external backbuffer returns to Present or RenderTarget state cleanly,
        // and persist final states of pooled transient textures for the next frame.
        for (int r = 0; r < _resourceCount; r++)
        {
            if (_resources[r].IsExternal)
            {
                if (_resources[r].Name == "BackBuffer" && _resources[r].CurrentState != RhiResourceState.Present)
                {
                    _barrierScratch[0] = RhiResourceBarrier.Transition(_resources[r].Handle, _resources[r].CurrentState, RhiResourceState.Present);
                    cmd.ResourceBarrier(_barrierScratch.AsSpan(0, 1));
                    _resources[r].CurrentState = RhiResourceState.Present;
                    LastFrameBarrierCount++;
                }
            }
            else
            {
                ref var pooled = ref CollectionsMarshal.GetValueRefOrNullRef(_transientPool, _resources[r].Name);
                if (!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref pooled))
                {
                    pooled.LastState = _resources[r].CurrentState;
                }
            }
        }
    }

    public void ClearTransientPool()
    {
        foreach (var kv in _transientPool)
        {
            _device.DestroyTexture(kv.Value.Handle);
        }
        _transientPool.Clear();
    }

    public void Dispose() => ClearTransientPool();
}
