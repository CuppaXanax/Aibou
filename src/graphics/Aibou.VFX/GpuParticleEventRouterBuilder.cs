using Aibou.RHI;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>Fluent builder for a GPU-resident bounded particle event router integrated with <see cref="GpuParticlePool"/>.</summary>
public sealed class GpuParticleEventRouterBuilder
{
    private readonly List<RouteEntry> _routes = [];
    private readonly Dictionary<GpuParticlePool, FloorConfig> _floors = [];
    private GpuParticlePool? _currentSource;
    private uint _maxEvents = 256u;
    private uint _maxSpawns = 512u;

    /// <summary>Creates an empty builder. Call <see cref="From"/> or pass source pools to <see cref="On(GpuParticlePool, VFXParticleEventKind, GpuParticlePool, Action{GpuParticleEventRouteBuilder}?)"/>.</summary>
    public GpuParticleEventRouterBuilder() { }

    internal GpuParticleEventRouterBuilder(GpuParticlePool defaultSource)
    {
        _currentSource = defaultSource ?? throw new ArgumentNullException(nameof(defaultSource));
    }

    /// <summary>Sets the active source pool for subsequent fluent <see cref="Floor(float, float)"/> and <see cref="On(VFXParticleEventKind, GpuParticlePool, int, float)"/> calls.</summary>
    public GpuParticleEventRouterBuilder From(GpuParticlePool source)
    {
        _currentSource = source ?? throw new ArgumentNullException(nameof(source));
        return this;
    }

    /// <summary>Sets the bounded per-step GPU event queue capacity and child spawn budget.</summary>
    public GpuParticleEventRouterBuilder Budget(uint maxEvents, uint maxSpawns)
    {
        ArgumentOutOfRangeException.ThrowIfZero(maxEvents);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxEvents, 65535u * 64u);
        ArgumentOutOfRangeException.ThrowIfZero(maxSpawns);
        _maxEvents = maxEvents;
        _maxSpawns = maxSpawns;
        return this;
    }

    /// <summary>Enables horizontal floor-plane collision detection on the active source pool.</summary>
    public GpuParticleEventRouterBuilder Floor(float height, float epsilon = 1e-4f)
    {
        var source = _currentSource ?? throw new InvalidOperationException("Call From(source) or use pool.CreateEventRouter() before configuring Floor.");
        return Floor(source, height, epsilon);
    }

    /// <summary>Enables horizontal floor-plane collision detection on <paramref name="source"/>.</summary>
    public GpuParticleEventRouterBuilder Floor(GpuParticlePool source, float height, float epsilon = 1e-4f)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!float.IsFinite(height)) { throw new ArgumentOutOfRangeException(nameof(height)); }
        if (!float.IsFinite(epsilon) || epsilon < 0f) { throw new ArgumentOutOfRangeException(nameof(epsilon)); }
        _floors[source] = new FloorConfig(height, epsilon);
        return this;
    }

    /// <summary>Adds an event route from the active source pool to <paramref name="target"/>.</summary>
    public GpuParticleEventRouterBuilder On(
        VFXParticleEventKind kind,
        GpuParticlePool target,
        int count = 1,
        float inheritVelocity = 0f)
    {
        var source = _currentSource ?? throw new InvalidOperationException("Call From(source) or use pool.CreateEventRouter() before calling On.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        return On(source, kind, target, route => route.Count((uint)count).InheritVelocity(inheritVelocity));
    }

    /// <summary>Adds a configured event route from the active source pool to <paramref name="target"/>.</summary>
    public GpuParticleEventRouterBuilder On(
        VFXParticleEventKind kind,
        GpuParticlePool target,
        Action<GpuParticleEventRouteBuilder>? configure)
    {
        var source = _currentSource ?? throw new InvalidOperationException("Call From(source) or use pool.CreateEventRouter() before calling On.");
        return On(source, kind, target, configure);
    }

    /// <summary>Adds a configured event route from <paramref name="source"/> to <paramref name="target"/>.</summary>
    public GpuParticleEventRouterBuilder On(
        GpuParticlePool source,
        VFXParticleEventKind kind,
        GpuParticlePool target,
        Action<GpuParticleEventRouteBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var routeBuilder = new GpuParticleEventRouteBuilder();
        configure?.Invoke(routeBuilder);
        _routes.Add(new RouteEntry(source, kind, target, routeBuilder));
        return this;
    }

    /// <summary>Allocates bounded GPU buffers and uploads the immutable route table.</summary>
    public GpuParticleEventRouter Build(IRHIDevice device, GpuParticleEventPipelines pipelines)
    {
        ArgumentNullException.ThrowIfNull(device);
        pipelines.Validate();
        if (_routes.Count == 0)
        {
            throw new InvalidOperationException("Add at least one event route before building a GPU particle event router.");
        }

        // Preserve deterministic declaration order for distinct source and target pools.
        var sourceList = new List<GpuParticlePool>();
        var sourceMap = new Dictionary<GpuParticlePool, int>();
        var targetList = new List<GpuParticlePool>();
        var targetMap = new Dictionary<GpuParticlePool, uint>();

        foreach (var entry in _routes)
        {
            if (!sourceMap.ContainsKey(entry.Source))
            {
                sourceMap[entry.Source] = sourceList.Count;
                sourceList.Add(entry.Source);
            }
            if (!targetMap.ContainsKey(entry.Target))
            {
                targetMap[entry.Target] = (uint)targetList.Count;
                targetList.Add(entry.Target);
            }
        }

        // Group routes by source pool so each source dispatches one contiguous range [RouteStart, RouteStart + RouteCount).
        var orderedRoutes = new GpuEventRouteDesc[_routes.Count];
        var sourceBindings = new GpuParticleEventRouter.SourceBinding[sourceList.Count];
        uint stateOffset = 0u;
        uint routeCursor = 0u;

        for (int s = 0; s < sourceList.Count; s++)
        {
            GpuParticlePool source = sourceList[s];
            uint routeStart = routeCursor;
            foreach (var entry in _routes)
            {
                if (!ReferenceEquals(entry.Source, source))
                {
                    continue;
                }
                var route = entry.Builder.Build(entry.Kind, targetMap[entry.Target]);
                if (route.SpawnCount > uint.MaxValue / _maxEvents)
                {
                    throw new InvalidOperationException("The event budget and burst size can overflow the GPU spawn counter.");
                }
                orderedRoutes[routeCursor++] = route;
            }

            bool hasFloor = _floors.TryGetValue(source, out FloorConfig floor);
            sourceBindings[s] = new GpuParticleEventRouter.SourceBinding(
                source,
                stateOffset,
                routeStart,
                routeCursor - routeStart,
                hasFloor,
                hasFloor ? floor.Height : 0f,
                hasFloor ? floor.Epsilon : 1e-4f);
            stateOffset = checked(stateOffset + source.Count);
        }

        var targetBindings = new GpuParticleEventRouter.TargetBinding[targetList.Count];
        uint freeListOffset = 0u;
        for (int t = 0; t < targetList.Count; t++)
        {
            GpuParticlePool target = targetList[t];
            targetBindings[t] = new GpuParticleEventRouter.TargetBinding(target, (uint)t, freeListOffset);
            freeListOffset = checked(freeListOffset + target.Count);
        }

        return new GpuParticleEventRouter(
            device,
            pipelines,
            sourceBindings,
            targetBindings,
            orderedRoutes,
            stateOffset,
            freeListOffset,
            _maxEvents,
            _maxSpawns);
    }

    private readonly record struct FloorConfig(float Height, float Epsilon);
    private readonly record struct RouteEntry(
        GpuParticlePool Source,
        VFXParticleEventKind Kind,
        GpuParticlePool Target,
        GpuParticleEventRouteBuilder Builder);
}
