using System.Diagnostics;
using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.World;

namespace Aibou.Benchmarks.Core;

/// <summary>Headless, fixed-seed arena shared by desktop and cooperative hosts.</summary>
public sealed class AegisArenaSimulation : IDisposable
{
    private const int Movers = 100_000, Shots = 20_000, Churn = 128, Scripts = 600;
    private const float Dt = 1f / 60;
    private readonly IAibouHost _host;
#pragma warning disable CA2213 // Host-owned subsystem and service, both disposed by _host.
    private readonly EntityWorld _world;
    private readonly JobScheduler _jobs;
#pragma warning restore CA2213
    private readonly EntityId[] _shots = new EntityId[Shots];
    private readonly EntityId[] _owners = new EntityId[Scripts];
    private readonly int[] _events = new int[Scripts];
    private readonly JobGraph[] _joins = new JobGraph[60];
    private readonly int[] _results = new int[60];
    private readonly TimelinePlayer _player;
    private readonly JobGraph[] _load;
    private readonly JobHandle[] _background;
    private readonly int[] _decoded = new int[3];
    private readonly Motion[] _players = new Motion[100], _physics = new Motion[2_000],
        _agents = new Motion[500], _particles = new Motion[50_000];
    private int _tick, _cursor;

    private struct Motion(Vector2 position, Vector2 velocity)
    {
        internal Vector2 Position = position;
        internal Vector2 Velocity = velocity;
    }
    private record struct Projectile(Vector2 Position, Vector2 Velocity);

    private sealed class System<T>(Action update) : IWorldSystem where T : unmanaged
    {
        public TickPhase Phase => TickPhase.FixedPhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Write<T>();
        public void Execute(EntityWorld world, float deltaTime) => update();
    }

    public long StartupBytes { get; }
    public long ResumeBytes { get; private set; }
    public int MeasuredFrames { get; private set; }
    public int Pumped { get; private set; }
    public long Resumes { get; private set; }

    public AegisArenaSimulation(int workers, bool background)
    {
        _host = AibouHostBuilder.Create().AddJobScheduler(workerCount: workers)
            .AddWorld(Movers + Shots + Scripts, WorldSpace.None).Build();
        _host.Start();
        _world = _host.Services.GetRequiredService<EntityWorld>();
        _jobs = _host.Services.GetRequiredService<JobScheduler>();
        var timeline = new AnimationTimeline { Duration = 4, WrapMode = CurveWrapMode.Loop };
        timeline.AddCue(1, "hit");
        _player = new(timeline);
        for (int i = 0; i < Movers; i++)
        {
            _world.Spawn().Set(Seed(i));
        }
        for (int i = 0; i < Shots; i++)
        {
            SpawnShot(i);
        }
        foreach (var group in new[] { _players, _physics, _agents, _particles })
        {
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = Seed(i + 1);
            }
        }
        JobRangeDelegate move = Move;
        JobRangeDelegate fire = Fire;
        _world.AddSystem(new System<Motion>(() => _jobs.DispatchParallelFor(Movers, 1024, move)));
        _world.AddSystem(new System<Projectile>(() => _jobs.DispatchParallelFor(Shots, 512, fire)));
        _world.AddSystem(new System<float>(UpdateDynamics));
        _world.AddSystem(new System<byte>(UpdateParticles));
        for (int i = 0; i < _joins.Length; i++)
        {
            int slot = i;
            var builder = new JobGraphBuilder();
            builder.Add(() => _results[slot] = unchecked(_results[slot] * 31 + slot + 1));
            _joins[i] = builder.Compile();
        }
        _load = background ? [Load(0, 1), Load(1, 10), Load(2, 100)] : [];
        _background = new JobHandle[_load.Length];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Scripts; i++)
        {
            Start(i);
        }
        StartupBytes = GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static Motion Seed(int i) => new(new(i % 257, i % 113), new(i % 11 - 5, i % 17 - 8));

    private void Move(int start, int end, int worker)
    {
        var movers = _world.Table<Motion>().Values;
        foreach (ref var body in movers[start..end])
        {
            body.Position += body.Velocity * Dt;
        }
    }

    private void Fire(int start, int end, int worker)
    {
        var projectiles = _world.Table<Projectile>().Values;
        foreach (ref var shot in projectiles[start..end])
        {
            shot.Position += shot.Velocity * Dt;
        }
    }

    private void UpdateDynamics()
    {
        for (int i = 0; i < _players.Length; i++)
        {
            ref var bot = ref _players[i];
            bot.Velocity += (_agents[i].Position - bot.Position) * Dt;
            bot.Position += bot.Velocity * Dt;
        }
        for (int i = 0; i < _agents.Length; i++)
        {
            ref var agent = ref _agents[i];
            Vector2 path = _players[(i + 7) % _players.Length].Position - agent.Position;
            agent.Velocity = path / MathF.Max(1, path.Length()) * 5;
            agent.Position += agent.Velocity * Dt;
        }
        foreach (ref var body in _physics.AsSpan())
        {
            body.Velocity.Y -= 9.81f * Dt;
            body.Position += body.Velocity * Dt;
            if (body.Position.Y < 0)
            {
                body.Position.Y = -body.Position.Y;
                body.Velocity.Y *= -0.8f;
            }
        }
    }

    private void UpdateParticles()
    {
        foreach (ref var particle in _particles.AsSpan())
        {
            particle.Velocity *= 0.998f;
            particle.Position += particle.Velocity * Dt;
        }
    }

    private void SpawnShot(int i)
    {
        var entity = _world.Spawn();
        var origin = Seed(i + _tick);
        entity.Set(new Projectile(origin.Position, origin.Velocity * 8));
        _shots[i] = entity.Id;
    }

    private void Start(int i)
    {
        var id = _world.Spawn().Id;
        _owners[i] = id;
        var scope = _world.ScriptsFor(_world.Registry.GetLifetime(id));
        _ = scope.Start(token => Script(i, token));
    }

    private async ValueTask Script(int i, CancellationToken token)
    {
        var frames = _world.Frames;
        while (!token.IsCancellationRequested)
        {
            if (i < 300)
            {
                await frames.DelayGameAsync(TimeSpan.FromMilliseconds(17 + i % 100), token);
            }
            else if (i < 450)
            {
                await frames.NextFixedUpdateAsync(token);
            }
            else if (i < 540)
            {
                await _player.WaitForCueAsync("hit", token);
            }
            else
            {
                int slot = i - 540;
                await frames.JoinAtFixedStepAsync(_jobs.Execute(_joins[slot]), frames.FixedStep + 1, token);
                _events[i] ^= _results[slot];
            }
            _events[i]++;
            Resumes++;
        }
    }

    private JobGraph Load(int slot, int slices)
    {
        // A single-threaded browser can yield between 100 us slices of the long jobs.
        var builder = new JobGraphBuilder();
        int nodes = _jobs.WorkerCount == 0 ? slices : 1;
        var duration = TimeSpan.FromMicroseconds(100 * slices / nodes);
        void Decode()
        {
            long start = Stopwatch.GetTimestamp();
            int state = _decoded[slot];
            do
            {
                for (int j = 0; j < 256; j++)
                {
                    state = unchecked(state * 1664525 + 1013904223);
                }
            } while (Stopwatch.GetElapsedTime(start) < duration);
            _decoded[slot] = state;
        }
        var previous = builder.Add(Decode);
        for (int i = 1; i < nodes; i++)
        {
            previous = builder.Add(Decode, previous);
        }
        return builder.Compile();
    }

    public ulong Step()
    {
        _tick++;
        for (int i = 0; i < _load.Length; i++)
        {
            if (_jobs.IsCompleted(_background[i]))
            {
                _jobs.Complete(_background[i]);
                _background[i] = _jobs.Execute(_load[i], JobPriority.Background);
            }
        }
        if (_jobs.WorkerCount == 0 && _load.Length != 0)
        {
            Pumped += _jobs.PumpBackground(TimeSpan.FromMilliseconds(1));
        }
        _world.BeginFrame(Dt);
        long before = GC.GetAllocatedBytesForCurrentThread();
        _world.StepFixed(Dt);
        _player.Advance(1);
        if (_tick > 16)
        {
            ResumeBytes += GC.GetAllocatedBytesForCurrentThread() - before;
            MeasuredFrames++;
        }
        bool burst = _tick % 24 == 0;
        for (int i = 0; i < Churn; i++)
        {
            _world.Despawn(_shots[(_cursor + i) % Shots]);
        }
        if (burst)
        {
            for (int i = 0; i < 540; i += 3)
            {
                _world.Despawn(_owners[i]);
            }
        }
        _world.EndFrame(Dt);
        for (int i = 0; i < Churn; i++)
        {
            SpawnShot(_cursor);
            _cursor = (_cursor + 1) % Shots;
        }
        if (burst)
        {
            for (int i = 0; i < 540; i += 3)
            {
                Start(i);
            }
        }
        return Digest();
    }

    private ulong Digest()
    {
        ulong hash = (ulong)_tick;
        void Mix(uint word) => hash = unchecked((hash ^ word) * 1099511628211UL);
        void Include(ReadOnlySpan<Motion> group)
        {
            foreach (var word in System.Runtime.InteropServices.MemoryMarshal.Cast<Motion, uint>(group))
            {
                Mix(word);
            }
        }
        Include(_world.Table<Motion>().ReadOnlyValues);
        Include(_players);
        Include(_physics);
        Include(_agents);
        Include(_particles);
        foreach (var word in System.Runtime.InteropServices.MemoryMarshal.Cast<Projectile, uint>(_world.Table<Projectile>().ReadOnlyValues))
        {
            Mix(word);
        }
        foreach (var id in _shots)
        {
            Mix(id.RawValue);
        }
        foreach (int e in _events)
        {
            Mix(unchecked((uint)e));
        }
        return hash;
    }

    public void Dispose()
    {
        foreach (var handle in _background)
        {
            _jobs.Cancel(handle);
        }
        _host.Dispose();
    }
}
