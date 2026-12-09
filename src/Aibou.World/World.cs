using Aibou.Animation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;

namespace Aibou.World;

/// <summary>
/// First-party optional hybrid World subsystem:
/// - Data-oriented TransformStorage underneath (flat contiguous arrays, zero-alloc propagation)
/// - Idiomatic C# Actor + ActorComponent facade on top for gameplay authors
/// </summary>
public sealed class World : IEngineSubsystem
{
    private readonly List<Actor> _actors = [];
    private readonly List<Actor> _pendingDestroy = [];

    public string Name => "Aibou.World";
    public int ExecutionOrder => -20; // Runs before Animation (-10) and Rendering (100)

    public TransformStorage Transforms { get; }
    public IAibouServiceProvider Services { get; private set; } = null!;
    internal RendererSubsystem? Renderer { get; private set; }
    internal IAnimationSystem? Animation { get; private set; }

    public int ActorCount => _actors.Count;

    public World(int maxActors = 4096)
    {
        Transforms = new TransformStorage(maxActors);
    }

    public void Initialize(IAibouServiceProvider services)
    {
        Services = services;
        Renderer = services.GetService<RendererSubsystem>();
        Animation = services.GetService<IAnimationSystem>();
    }

    public TActor Spawn<TActor>(string? name = null, Transform? initialTransform = null) where TActor : Actor, new()
    {
        var actor = new TActor();
        return RegisterActor(actor, name ?? typeof(TActor).Name, initialTransform ?? Transform.Identity);
    }

    public Actor SpawnActor(string? name = null, Transform? initialTransform = null) =>
        RegisterActor(new Actor(), name ?? "Actor", initialTransform ?? Transform.Identity);

    private TActor RegisterActor<TActor>(TActor actor, string name, in Transform initialTransform) where TActor : Actor
    {
        actor.Id = Transforms.Allocate(initialTransform);
        actor.Name = name;
        actor.World = this;
        _actors.Add(actor);
        actor.OnSpawn();
        return actor;
    }

    public void Destroy(Actor actor)
    {
        if (actor.IsDestroyed) return;
        actor.IsDestroyed = true;
        _pendingDestroy.Add(actor);
    }

    public void Tick(FrameContext context)
    {
        float dt = (float)context.DeltaTimeSeconds;

        // 1. Gameplay tick (Actors + Components)
        for (int i = 0; i < _actors.Count; i++)
        {
            var actor = _actors[i];
            if (actor.IsDestroyed) continue;
            actor.OnTick(dt);
            actor.TickComponents(dt);
        }

        // 2. Contiguous DOD transform hierarchy propagation (0 managed allocations)
        Transforms.PropagateWorldMatrices();

        // 3. Sync world transforms & camera/lights to RenderScene (0 managed allocations)
        for (int i = 0; i < _actors.Count; i++)
        {
            var actor = _actors[i];
            if (!actor.IsDestroyed)
            {
                actor.SyncComponentsToEngine();
            }
        }

        // 4. Deferred safe destruction
        if (_pendingDestroy.Count > 0)
        {
            for (int i = 0; i < _pendingDestroy.Count; i++)
            {
                var dead = _pendingDestroy[i];
                dead.OnDestroy();
                dead.DetachAllComponents();
                Transforms.Free(dead.Id);
                _actors.Remove(dead);
            }
            _pendingDestroy.Clear();
        }
    }

    public void Shutdown()
    {
        for (int i = _actors.Count - 1; i >= 0; i--)
        {
            _actors[i].OnDestroy();
            _actors[i].DetachAllComponents();
            Transforms.Free(_actors[i].Id);
        }
        _actors.Clear();
        _pendingDestroy.Clear();
    }

    public void Dispose() => Shutdown();
}
