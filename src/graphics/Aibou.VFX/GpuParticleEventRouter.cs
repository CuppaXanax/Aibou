using Aibou.RHI;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>
/// GPU-resident bounded particle event generator, router, and child spawner integrated with <see cref="GpuParticlePool"/>.
/// Routing and child spawning execute entirely on the GPU via <see cref="IRHICommandList.DispatchIndirect"/> with no CPU readback.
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

    private readonly IRHIDevice _device;
    private readonly GpuParticleEventPipelines _pipelines;
    private readonly SourceBinding[] _sources;
    private readonly TargetBinding[] _targets;

    private readonly RHIResourceBarrier[] _barrier1 = new RHIResourceBarrier[SingleBarrierCount];

    private RHIBufferHandle _counters;
    private RHIBufferHandle _events;
    private RHIBufferHandle _routes;
    private RHIBufferHandle _prevState;
    private RHIBufferHandle _freeList;
    private RHIBufferHandle _indirectArgs;
    private readonly RHIBufferHandle[] _sourceParamBuffers;
    private readonly RHIBufferHandle[] _collectParamBuffers;
    private readonly RHIBufferHandle[] _spawnParamBuffers;

    private RHIResourceState _countersState = RHIResourceState.Common;
    private RHIResourceState _eventsState = RHIResourceState.Common;
    private RHIResourceState _routesState = RHIResourceState.Common;
    private RHIResourceState _prevStateState = RHIResourceState.Common;
    private RHIResourceState _freeListState = RHIResourceState.Common;
    private RHIResourceState _indirectArgsState = RHIResourceState.Common;
    private bool _staticParamsTransitioned;

    private bool _disposed;

    internal GpuParticleEventRouter(
        IRHIDevice device,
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

        _sourceParamBuffers = new RHIBufferHandle[sources.Length];
        _collectParamBuffers = new RHIBufferHandle[targets.Length];
        _spawnParamBuffers = new RHIBufferHandle[targets.Length];

        int counterWords = BaseCounterWordCount + targets.Length * 2;

        try
        {
            // Debug ABI: StructuredBuffer<uint> with first words [eventCount, droppedEvents, spawnedCount, droppedSpawns],
            // followed by cumulative totals [4..7], internal cursors/frame state [8..11], and per-target free-list state [12..].
            _counters = device.CreateBuffer(new RHIBufferDesc(
                (ulong)counterWords * sizeof(uint),
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                sizeof(uint)));
            device.UploadBufferData<uint>(_counters, new uint[counterWords]);

            _events = device.CreateBuffer(new RHIBufferDesc(
                (ulong)maxEvents * 32UL,
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                32));

            _routes = device.CreateBuffer(new RHIBufferDesc(
                (ulong)routes.Length * 64UL,
                RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                64));
            device.UploadBufferData<GpuEventRouteDesc>(_routes, routes);

            _prevState = device.CreateBuffer(new RHIBufferDesc(
                (ulong)totalSourceSlots * 16UL,
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                16));
            device.UploadBufferData<GpuParticleEventSnapshot>(_prevState, new GpuParticleEventSnapshot[totalSourceSlots]);

            _freeList = device.CreateBuffer(new RHIBufferDesc(
                (ulong)totalTargetSlots * sizeof(uint),
                RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                sizeof(uint)));

            _indirectArgs = device.CreateBuffer(new RHIBufferDesc(
                4UL * sizeof(uint),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.IndirectArgument | RHIBufferUsage.CopySrc | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                sizeof(uint)));
            device.UploadBufferData<uint>(_indirectArgs, [0u, 1u, 1u, 0u]);

            for (int i = 0; i < sources.Length; i++)
            {
                SourceBinding src = sources[i];
                var genCfg = new VFXEventGenerateShader.Constants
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
                _sourceParamBuffers[i] = device.CreateBuffer(new RHIBufferDesc(
                    32UL,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default,
                    32));
                device.UploadBufferData<VFXEventGenerateShader.Constants>(_sourceParamBuffers[i], [genCfg]);
            }

            for (int i = 0; i < targets.Length; i++)
            {
                TargetBinding tgt = targets[i];
                var collectCfg = new VFXEventCollectFreeShader.Constants
                {
                    ParticleCount = tgt.Pool.Count,
                    FreeListOffset = tgt.FreeListOffset,
                    TargetPoolIndex = tgt.TargetIndex
                };
                _collectParamBuffers[i] = device.CreateBuffer(new RHIBufferDesc(
                    16UL,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default,
                    16));
                device.UploadBufferData<VFXEventCollectFreeShader.Constants>(_collectParamBuffers[i], [collectCfg]);

                var spawnCfg = new VFXEventSpawnShader.Constants
                {
                    TargetPoolIndex = tgt.TargetIndex,
                    FreeListOffset = tgt.FreeListOffset,
                    TargetPoolCapacity = tgt.Pool.Count,
                    MaxEvents = maxEvents,
                    MaxSpawns = maxSpawns
                };
                _spawnParamBuffers[i] = device.CreateBuffer(new RHIBufferDesc(
                    32UL,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default,
                    32));
                device.UploadBufferData<VFXEventSpawnShader.Constants>(_spawnParamBuffers[i], [spawnCfg]);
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
    /// GPU counter buffer (<c>StructuredBuffer&lt;uint&gt;</c>) transitioned to <see cref="RHIResourceState.ShaderResource"/> after <see cref="Route"/>.
    /// First four words are <c>[eventCount, droppedEvents, spawnedCount, droppedSpawns]</c>.
    /// </summary>
    public RHIBufferHandle Counters => _counters;

    /// <summary>GPU bounded event payload buffer transitioned to <see cref="RHIResourceState.ShaderResource"/> after <see cref="Route"/>.</summary>
    public RHIBufferHandle Events => _events;

    /// <summary>GPU indirect dispatch argument buffer (<c>[groupCountX, 1, 1]</c>) written by the prepare stage.</summary>
    public RHIBufferHandle IndirectDispatchArgs => _indirectArgs;

    /// <summary>
    /// Snapshots all registered source pools on the GPU before simulation so pre-existing alive particles
    /// are detected accurately on the first routing step.
    /// </summary>
    public void Capture(IRHICommandList commands)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(commands);

        Transition(commands, _prevState, ref _prevStateState, RHIResourceState.UnorderedAccess);
        commands.SetPipeline(_pipelines.Capture);

        for (int i = 0; i < _sources.Length; i++)
        {
            SourceBinding source = _sources[i];
            source.Pool.Transition(commands, RHIResourceState.ShaderResource);

            var constants = new VFXEventCaptureShader.Constants
            {
                ParticleCount = source.Pool.Count,
                StateOffset = source.StateOffset
            };
            VFXEventCaptureShader.Bindings.SetParams(commands, in constants);
            VFXEventCaptureShader.Bindings.SetParticles(commands, source.Pool.Buffer);
            VFXEventCaptureShader.Bindings.SetPrevStateUav(commands, _prevState);
            commands.Dispatch((source.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        UavBarrier(commands, _prevState);
    }

    /// <summary>
    /// Records the complete GPU-resident event generation, free-list collection, indirect dispatch preparation,
    /// and child spawning pipeline with zero CPU readback.
    /// Leaves <see cref="Counters"/> and all target <see cref="GpuParticlePool.Buffer"/> resources in <see cref="RHIResourceState.ShaderResource"/>.
    /// </summary>
    public void Route(IRHICommandList commands, VFXFrame frame, bool resetCumulativeCounters = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(commands);

        // Ensure immutable descriptor buffers are in SRV state once.
        Transition(commands, _routes, ref _routesState, RHIResourceState.ShaderResource);
        if (!_staticParamsTransitioned)
        {
            for (int i = 0; i < _sourceParamBuffers.Length; i++)
            {
                _barrier1[0] = RHIResourceBarrier.Transition(_sourceParamBuffers[i], RHIResourceState.Common, RHIResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
            }
            for (int i = 0; i < _collectParamBuffers.Length; i++)
            {
                _barrier1[0] = RHIResourceBarrier.Transition(_collectParamBuffers[i], RHIResourceState.Common, RHIResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
                _barrier1[0] = RHIResourceBarrier.Transition(_spawnParamBuffers[i], RHIResourceState.Common, RHIResourceState.ShaderResource);
                commands.ResourceBarrier(_barrier1);
            }
            _staticParamsTransitioned = true;
        }

        // 1. Reset per-step counters, atomic cursors, frame seed/time, and target free-list counts.
        Transition(commands, _counters, ref _countersState, RHIResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.Reset);
        var resetConstants = new VFXEventResetShader.Constants
        {
            ResetCumulative = resetCumulativeCounters ? 1u : 0u,
            TargetPoolCount = (uint)_targets.Length,
            Seed = frame.Seed,
            TimeBits = BitConverter.SingleToUInt32Bits(frame.Time)
        };
        VFXEventResetShader.Bindings.SetParams(commands, in resetConstants);
        VFXEventResetShader.Bindings.SetCountersUav(commands, _counters);
        commands.Dispatch(1u, 1u, 1u);

        UavBarrier(commands, _counters);

        // 2. Generate bounded birth/death/collision events from all source pools.
        Transition(commands, _events, ref _eventsState, RHIResourceState.UnorderedAccess);
        Transition(commands, _prevState, ref _prevStateState, RHIResourceState.ShaderResource);

        commands.SetPipeline(_pipelines.Generate);
        for (int i = 0; i < _sources.Length; i++)
        {
            SourceBinding source = _sources[i];
            source.Pool.Transition(commands, RHIResourceState.ShaderResource);

            VFXEventGenerateShader.Bindings.SetEventsUav(commands, _events);
            VFXEventGenerateShader.Bindings.SetCountersUav(commands, _counters);
            VFXEventGenerateShader.Bindings.SetParticles(commands, source.Pool.Buffer);
            VFXEventGenerateShader.Bindings.SetRoutes(commands, _routes);
            VFXEventGenerateShader.Bindings.SetPrevState(commands, _prevState);
            VFXEventGenerateShader.Bindings.SetSourceParams(commands, _sourceParamBuffers[i]);
            commands.Dispatch((source.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        // 3. Collect free (inactive) slot indices for each target child pool.
        Transition(commands, _freeList, ref _freeListState, RHIResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.CollectFree);
        for (int i = 0; i < _targets.Length; i++)
        {
            TargetBinding target = _targets[i];
            target.Pool.Transition(commands, RHIResourceState.ShaderResource);

            VFXEventCollectFreeShader.Bindings.SetFreeListUav(commands, _freeList);
            VFXEventCollectFreeShader.Bindings.SetCountersUav(commands, _counters);
            VFXEventCollectFreeShader.Bindings.SetParticles(commands, target.Pool.Buffer);
            VFXEventCollectFreeShader.Bindings.SetTargetParams(commands, _collectParamBuffers[i]);
            commands.Dispatch((target.Pool.Count + 63u) / 64u, 1u, 1u);
        }

        // Synchronize Generate + CollectFree outputs before PrepareDispatch and Spawn.
        Transition(commands, _counters, ref _countersState, RHIResourceState.ShaderResource);
        Transition(commands, _events, ref _eventsState, RHIResourceState.ShaderResource);
        Transition(commands, _freeList, ref _freeListState, RHIResourceState.ShaderResource);

        // 4. Compute DispatchIndirect arguments on the GPU from Counters[0].
        Transition(commands, _indirectArgs, ref _indirectArgsState, RHIResourceState.UnorderedAccess);

        commands.SetPipeline(_pipelines.PrepareDispatch);
        var prepConstants = new VFXEventPrepareDispatchShader.Constants
        {
            MaxEvents = MaxEvents
        };
        VFXEventPrepareDispatchShader.Bindings.SetParams(commands, in prepConstants);
        VFXEventPrepareDispatchShader.Bindings.SetIndirectArgsUav(commands, _indirectArgs);
        VFXEventPrepareDispatchShader.Bindings.SetCounters(commands, _counters);
        commands.Dispatch(1u, 1u, 1u);

        Transition(commands, _indirectArgs, ref _indirectArgsState, RHIResourceState.IndirectArgument);
        Transition(commands, _counters, ref _countersState, RHIResourceState.UnorderedAccess);

        // 5. Indirectly dispatch child spawning for each target pool.
        commands.SetPipeline(_pipelines.Spawn);
        for (int i = 0; i < _targets.Length; i++)
        {
            TargetBinding target = _targets[i];
            target.Pool.Transition(commands, RHIResourceState.UnorderedAccess);

            VFXEventSpawnShader.Bindings.SetTargetParticlesUav(commands, target.Pool.Buffer);
            VFXEventSpawnShader.Bindings.SetCountersUav(commands, _counters);
            VFXEventSpawnShader.Bindings.SetEvents(commands, _events);
            VFXEventSpawnShader.Bindings.SetRoutes(commands, _routes);
            VFXEventSpawnShader.Bindings.SetFreeList(commands, _freeList);
            VFXEventSpawnShader.Bindings.SetTargetParams(commands, _spawnParamBuffers[i]);
            commands.DispatchIndirect(_indirectArgs, argsOffsetBytes: 0u);

            target.Pool.Transition(commands, RHIResourceState.ShaderResource);
            if (i + 1 < _targets.Length)
            {
                UavBarrier(commands, _counters);
            }
        }

        // 6. Advance source snapshots on the GPU for the next routing step.
        Capture(commands);

        // 7. Debug ABI: expose Counters as ShaderResource after routing.
        Transition(commands, _counters, ref _countersState, RHIResourceState.ShaderResource);
    }

    /// <summary>
    /// Convenience helper recording optional pre-simulation capture, source simulation, and GPU event routing in sequence.
    /// </summary>
    public void Step(
        IRHICommandList commands,
        Action<IRHICommandList> simulateSources,
        VFXFrame frame,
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

    private void Transition(IRHICommandList commands, RHIBufferHandle buffer, ref RHIResourceState current, RHIResourceState target)
    {
        if (current == target && target != RHIResourceState.UnorderedAccess)
        {
            return;
        }
        _barrier1[0] = RHIResourceBarrier.Transition(buffer, current, target);
        commands.ResourceBarrier(_barrier1);
        current = target;
    }

    private void UavBarrier(IRHICommandList commands, RHIBufferHandle buffer)
    {
        _barrier1[0] = RHIResourceBarrier.Transition(buffer, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess);
        commands.ResourceBarrier(_barrier1);
    }

    private void DestroyBuffer(ref RHIBufferHandle buffer)
    {
        if (buffer.IsValid)
        {
            _device.DestroyBuffer(buffer);
            buffer = default;
        }
    }
}
