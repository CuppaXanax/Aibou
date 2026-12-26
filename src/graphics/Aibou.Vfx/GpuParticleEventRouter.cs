using Aibou.Rhi;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>
/// GPU-resident bounded particle event generator, router, and child spawner integrated with <see cref="GpuParticlePool"/>.
/// Routing and child spawning execute entirely on the GPU via <see cref="IRhiCommandList.DispatchIndirect"/> with no CPU readback.
/// </summary>
public sealed class GpuParticleEventRouter : IDisposable
{
    internal readonly record struct SourceBinding(
        GpuParticlePool Pool,
        uint StateOffset,
        uint RouteStart,
        uint RouteCount,
        bool EnableFloorCollision,
        float FloorY,
        float FloorEpsilon);

    internal readonly record struct TargetBinding(
        GpuParticlePool Pool,
        uint TargetIndex,
        uint FreeListOffset);

    private const int SingleBarrierCount = 1;
    private const int BaseCounterWordCount = 12;

    private readonly IRhiDevice _device;
    private readonly GpuParticleEventPipelines _pipelines;
    private readonly SourceBinding[] _sources;
    private readonly TargetBinding[] _targets;

    private readonly RhiResourceBarrier[] _barrier1 = new RhiResourceBarrier[SingleBarrierCount];

    private RhiBufferHandle _counters;
    private RhiBufferHandle _events;
    private RhiBufferHandle _routes;
    private RhiBufferHandle _prevState;
    private RhiBufferHandle _freeList;
    private RhiBufferHandle _indirectArgs;
    private readonly RhiBufferHandle[] _sourceParamBuffers;
    private readonly RhiBufferHandle[] _collectParamBuffers;
    private readonly RhiBufferHandle[] _spawnParamBuffers;

    private RhiResourceState _countersState = RhiResourceState.Common;
    private RhiResourceState _eventsState = RhiResourceState.Common;
    private RhiResourceState _routesState = RhiResourceState.Common;
    private RhiResourceState _prevStateState = RhiResourceState.Common;
    private RhiResourceState _freeListState = RhiResourceState.Common;
    private RhiResourceState _indirectArgsState = RhiResourceState.Common;
    private bool _staticParamsTransitioned;

    private bool _disposed;

    internal GpuParticleEventRouter(
        IRhiDevice device,
        GpuParticleEventPipelines pipelines,
        SourceBinding[] sources,
        TargetBinding[] targets,
        GpuEventRouteDesc[] routes,
        uint totalSourceSlots,
        uint totalTargetSlots,
        uint maxEvents,
        uint maxSpawns)
    {
        _device = device;
        _pipelines = pipelines;
        _sources = sources;
        _targets = targets;
        MaxEvents = maxEvents;
        MaxSpawns = maxSpawns;
        RouteCount = routes.Length;

        _sourceParamBuffers = new RhiBufferHandle[sources.Length];
        _collectParamBuffers = new RhiBufferHandle[targets.Length];
        _spawnParamBuffers = new RhiBufferHandle[targets.Length];

        int counterWords = BaseCounterWordCount + targets.Length * 2;

        try
        {
            // Debug ABI: StructuredBuffer<uint> with first words [eventCount, droppedEvents, spawnedCount, droppedSpawns],
            // followed by cumulative totals [4..7], internal cursors/frame state [8..11], and per-target free-list state [12..].
            _counters = device.CreateBuffer(new RhiBufferDesc(
                (ulong)counterWords * sizeof(uint),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                sizeof(uint)));
            device.UploadBufferData<uint>(_counters, new uint[counterWords]);

            _events = device.CreateBuffer(new RhiBufferDesc(
                (ulong)maxEvents * 32UL,
                RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                32));

            _routes = device.CreateBuffer(new RhiBufferDesc(
                (ulong)routes.Length * 64UL,
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                64));
            device.UploadBufferData<GpuEventRouteDesc>(_routes, routes);

            _prevState = device.CreateBuffer(new RhiBufferDesc(
                (ulong)totalSourceSlots * 16UL,
                RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                16));
            device.UploadBufferData<GpuParticleEventSnapshot>(_prevState, new GpuParticleEventSnapshot[totalSourceSlots]);

            _freeList = device.CreateBuffer(new RhiBufferDesc(
                (ulong)totalTargetSlots * sizeof(uint),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                sizeof(uint)));

            _indirectArgs = device.CreateBuffer(new RhiBufferDesc(
                4UL * sizeof(uint),
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument | RhiBufferUsage.CopySrc | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                sizeof(uint)));
            device.UploadBufferData<uint>(_indirectArgs, [0u, 1u, 1u, 0u]);

            for (int i = 0; i < sources.Length; i++)
            {
                SourceBinding src = sources[i];
                var genCfg = new VfxEventGenerateShader.Constants
                {
                    ParticleCount = src.Pool.Count,
                    StateOffset = src.StateOffset,
                    RouteStart = src.RouteStart,
                    RouteCount = src.RouteCount,
                    MaxEvents = maxEvents,
                    EnableFloorCollision = src.EnableFloorCollision ? 1u : 0u,
                    FloorY = src.FloorY,
                    FloorEpsilon = src.FloorEpsilon
                };
                _sourceParamBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                    32UL,
                    RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default,
                    32));
                device.UploadBufferData<VfxEventGenerateShader.Constants>(_sourceParamBuffers[i], [genCfg]);
            }

            for (int i = 0; i < targets.Length; i++)
            {
                TargetBinding tgt = targets[i];
                var collectCfg = new VfxEventCollectFreeShader.Constants
                {
                    ParticleCount = tgt.Pool.Count,
                    FreeListOffset = tgt.FreeListOffset,
                    TargetPoolIndex = tgt.TargetIndex
                };
                _collectParamBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                    16UL,
                    RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default,
                    16));
                device.UploadBufferData<VfxEventCollectFreeShader.Constants>(_collectParamBuffers[i], [collectCfg]);

                var spawnCfg = new VfxEventSpawnShader.Constants
                {
                    TargetPoolIndex = tgt.TargetIndex,
                    FreeListOffset = tgt.FreeListOffset,
                    TargetPoolCapacity = tgt.Pool.Count,
                    MaxEvents = maxEvents,
                    MaxSpawns = maxSpawns
                };
                _spawnParamBuffers[i] = device.CreateBuffer(new RhiBufferDesc(
                    32UL,
                    RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default,
                    32));
                device.UploadBufferData<VfxEventSpawnShader.Constants>(_spawnParamBuffers[i], [spawnCfg]);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Bounded per-step GPU event buffer capacity.</summary>
    public uint MaxEvents { get; }

    /// <summary>Bounded per-step child spawn budget across all routes.</summary>
    public uint MaxSpawns { get; }

    /// <summary>Number of configured event routes.</summary>
    public int RouteCount { get; }

    /// <summary>
    /// GPU counter buffer (<c>StructuredBuffer&lt;uint&gt;</c>) transitioned to <see cref="RhiResourceState.ShaderResource"/> after <see cref="Route"/>.
    /// First four words are <c>[eventCount, droppedEvents, spawnedCount, droppedSpawns]</c>.
    /// </summary>
    public RhiBufferHandle Counters => _counters;

    /// <summary>GPU bounded event payload buffer transitioned to <see cref="RhiResourceState.ShaderResource"/> after <see cref="Route"/>.</summary>
    public RhiBufferHandle Events => _events;

    /// <summary>GPU indirect dispatch argument buffer (<c>[groupCountX, 1, 1]</c>) written by the prepare stage.</summary>
    public RhiBufferHandle IndirectDispatchArgs => _indirectArgs;

    /// <summary>
    /// Snapshots all registered source pools on the GPU before simulation so pre-existing alive particles
    /// are detected accurately on the first routing step.
    /// </summary>
    public void Capture(IRhiCommandList commands)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(commands);

        Transition(commands, _prevState, ref _prevStateState, RhiResourceState.UnorderedAccess);
        commands.SetPipeline(_pipelines.Capture);

        for (int i = 0; i < _sources.Length; i++)
        {
            SourceBinding source = _sources[i];
            source.Pool.Transition(commands, RhiResourceState.ShaderResource);

            var constants = new VfxEventCaptureShader.Constants
            {
                ParticleCount = source.Pool.Count,
                StateOffset = source.StateOffset
            };
            VfxEventCaptureShader.Bindings.SetParams(commands, in constants);
            VfxEventCaptureShader.Bindings.SetParticles(commands, source.Pool.Buffer);
            VfxEventCaptureShader.Bindings.SetPrevStateUav(commands, _prevState);
            commands.Dispatch((source.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        UavBarrier(commands, _prevState);
    }

    /// <summary>
    /// Records the complete GPU-resident event generation, free-list collection, indirect dispatch preparation,
    /// and child spawning pipeline with zero CPU readback.
    /// Leaves <see cref="Counters"/> and all target <see cref="GpuParticlePool.Buffer"/> resources in <see cref="RhiResourceState.ShaderResource"/>.
    /// </summary>
    public void Route(IRhiCommandList commands, VfxFrame frame, bool resetCumulativeCounters = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(commands);

        // Ensure immutable descriptor buffers are in SRV state once.
        Transition(commands, _routes, ref _routesState, RhiResourceState.ShaderResource);
        if (!_staticParamsTransitioned)
        {
            for (int i = 0; i < _sourceParamBuffers.Length; i++)
            {
                _barrier1[0] = RhiResourceBarrier.Transition(_sourceParamBuffers[i], RhiResourceState.Common, RhiResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
            }
            for (int i = 0; i < _collectParamBuffers.Length; i++)
            {
                _barrier1[0] = RhiResourceBarrier.Transition(_collectParamBuffers[i], RhiResourceState.Common, RhiResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
                _barrier1[0] = RhiResourceBarrier.Transition(_spawnParamBuffers[i], RhiResourceState.Common, RhiResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
            }
            _staticParamsTransitioned = true;
        }

        // 1. Reset per-step counters, atomic cursors, frame seed/time, and target free-list counts.
        Transition(commands, _counters, ref _countersState, RhiResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.Reset);
        var resetConstants = new VfxEventResetShader.Constants
        {
            ResetCumulative = resetCumulativeCounters ? 1u : 0u,
            TargetPoolCount = (uint)_targets.Length,
            Seed = frame.Seed,
            TimeBits = BitConverter.SingleToUInt32Bits(frame.Time)
        };
        VfxEventResetShader.Bindings.SetParams(commands, in resetConstants);
        VfxEventResetShader.Bindings.SetCountersUav(commands, _counters);
        commands.Dispatch(1u, 1u, 1u);

        UavBarrier(commands, _counters);

        // 2. Generate bounded birth/death/collision events from all source pools.
        Transition(commands, _events, ref _eventsState, RhiResourceState.UnorderedAccess);
        Transition(commands, _prevState, ref _prevStateState, RhiResourceState.ShaderResource);

        commands.SetPipeline(_pipelines.Generate);
        for (int i = 0; i < _sources.Length; i++)
        {
            SourceBinding source = _sources[i];
            source.Pool.Transition(commands, RhiResourceState.ShaderResource);

            VfxEventGenerateShader.Bindings.SetEventsUav(commands, _events);
            VfxEventGenerateShader.Bindings.SetCountersUav(commands, _counters);
            VfxEventGenerateShader.Bindings.SetParticles(commands, source.Pool.Buffer);
            VfxEventGenerateShader.Bindings.SetRoutes(commands, _routes);
            VfxEventGenerateShader.Bindings.SetPrevState(commands, _prevState);
            VfxEventGenerateShader.Bindings.SetSourceParams(commands, _sourceParamBuffers[i]);
            commands.Dispatch((source.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        // 3. Collect free (inactive) slot indices for each target child pool.
        Transition(commands, _freeList, ref _freeListState, RhiResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.CollectFree);
        for (int i = 0; i < _targets.Length; i++)
        {
            TargetBinding target = _targets[i];
            target.Pool.Transition(commands, RhiResourceState.ShaderResource);

            VfxEventCollectFreeShader.Bindings.SetFreeListUav(commands, _freeList);
            VfxEventCollectFreeShader.Bindings.SetCountersUav(commands, _counters);
            VfxEventCollectFreeShader.Bindings.SetParticles(commands, target.Pool.Buffer);
            VfxEventCollectFreeShader.Bindings.SetTargetParams(commands, _collectParamBuffers[i]);
            commands.Dispatch((target.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        // Synchronize Generate + CollectFree outputs before PrepareDispatch and Spawn.
        Transition(commands, _counters, ref _countersState, RhiResourceState.ShaderResource);
        Transition(commands, _events, ref _eventsState, RhiResourceState.ShaderResource);
        Transition(commands, _freeList, ref _freeListState, RhiResourceState.ShaderResource);

        // 4. Compute DispatchIndirect arguments on the GPU from Counters[0].
        Transition(commands, _indirectArgs, ref _indirectArgsState, RhiResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.PrepareDispatch);
        var prepConstants = new VfxEventPrepareDispatchShader.Constants
        {
            MaxEvents = MaxEvents
        };
        VfxEventPrepareDispatchShader.Bindings.SetParams(commands, in prepConstants);
        VfxEventPrepareDispatchShader.Bindings.SetIndirectArgsUav(commands, _indirectArgs);
        VfxEventPrepareDispatchShader.Bindings.SetCounters(commands, _counters);
        commands.Dispatch(1u, 1u, 1u);

        Transition(commands, _indirectArgs, ref _indirectArgsState, RhiResourceState.IndirectArgument);
        Transition(commands, _counters, ref _countersState, RhiResourceState.UnorderedAccess);

        // 5. Indirectly dispatch child spawning for each target pool.
        commands.SetPipeline(_pipelines.Spawn);
        for (int i = 0; i < _targets.Length; i++)
        {
            TargetBinding target = _targets[i];
            target.Pool.Transition(commands, RhiResourceState.UnorderedAccess);

            VfxEventSpawnShader.Bindings.SetTargetParticlesUav(commands, target.Pool.Buffer);
            VfxEventSpawnShader.Bindings.SetCountersUav(commands, _counters);
            VfxEventSpawnShader.Bindings.SetEvents(commands, _events);
            VfxEventSpawnShader.Bindings.SetRoutes(commands, _routes);
            VfxEventSpawnShader.Bindings.SetFreeList(commands, _freeList);
            VfxEventSpawnShader.Bindings.SetTargetParams(commands, _spawnParamBuffers[i]);
            commands.DispatchIndirect(_indirectArgs, argsOffsetBytes: 0u);

            target.Pool.Transition(commands, RhiResourceState.ShaderResource);
            if (i + 1 < _targets.Length)
            {
                UavBarrier(commands, _counters);
            }
        }

        // 6. Advance source snapshots on the GPU for the next routing step.
        Capture(commands);

        // 7. Debug ABI: expose Counters as ShaderResource after routing.
        Transition(commands, _counters, ref _countersState, RhiResourceState.ShaderResource);
    }

    /// <summary>
    /// Convenience helper recording optional pre-simulation capture, source simulation, and GPU event routing in sequence.
    /// </summary>
    public void Step(
        IRhiCommandList commands,
        Action<IRhiCommandList> simulateSources,
        VfxFrame frame,
        bool captureBeforeSim = false,
        bool resetCumulativeCounters = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(simulateSources);

        if (captureBeforeSim)
        {
            Capture(commands);
        }

        simulateSources(commands);
        Route(commands, frame, resetCumulativeCounters);
    }

    /// <summary>Destroys all GPU buffers owned by this router after recorded GPU work has completed.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        for (int i = 0; i < _spawnParamBuffers.Length; i++)
        {
            DestroyBuffer(ref _spawnParamBuffers[i]);
        }
        for (int i = 0; i < _collectParamBuffers.Length; i++)
        {
            DestroyBuffer(ref _collectParamBuffers[i]);
        }
        for (int i = 0; i < _sourceParamBuffers.Length; i++)
        {
            DestroyBuffer(ref _sourceParamBuffers[i]);
        }
        DestroyBuffer(ref _indirectArgs);
        DestroyBuffer(ref _freeList);
        DestroyBuffer(ref _prevState);
        DestroyBuffer(ref _routes);
        DestroyBuffer(ref _events);
        DestroyBuffer(ref _counters);
    }

    private void Transition(IRhiCommandList commands, RhiBufferHandle buffer, ref RhiResourceState current, RhiResourceState target)
    {
        if (current == target && target != RhiResourceState.UnorderedAccess)
        {
            return;
        }
        _barrier1[0] = RhiResourceBarrier.Transition(buffer, current, target);
        commands.ResourceBarrier(_barrier1);
        current = target;
    }

    private void UavBarrier(IRhiCommandList commands, RhiBufferHandle buffer)
    {
        _barrier1[0] = RhiResourceBarrier.Transition(buffer, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        commands.ResourceBarrier(_barrier1);
    }

    private void DestroyBuffer(ref RhiBufferHandle buffer)
    {
        if (buffer.IsValid)
        {
            _device.DestroyBuffer(buffer);
            buffer = default;
        }
    }
}
