using Aibou.Core.Jobs;

namespace Aibou.World;

// A compiled node owns its output across executions. Child ranges inherit the node,
// but not the parent's chunk index; worker identity never participates in ordering.
internal sealed class SystemOutput(EntityWorld world, IWorldSystem system, SystemAccessDescriptor? access)
{
    private readonly record struct Entry(int Chunk, int Sequence, Signal Signal, EntityId Despawn,
        Action<EntityWorld>? Execute, Action? Discard);

    private readonly List<Entry> _entries = [];
    private readonly Lock _gate = new();
    internal EntityWorld World => world;
    internal SystemAccessDescriptor? Access => access;
    internal static SystemOutput? Current => JobScheduler.RangeContext as SystemOutput;

    internal void Execute(float dt)
    {
        var previous = JobScheduler.RangeContext;
        JobScheduler.RangeContext = this;
        try
        {
            world.ExecuteSystem(system, dt);
        }
        finally
        {
            JobScheduler.RangeContext = previous;
        }
    }

    internal void Add(Signal signal = default, EntityId despawn = default,
        Action<EntityWorld>? execute = null, Action? discard = null)
    {
        lock (_gate)
        {
            _entries.Add(new(JobScheduler.InRange ? JobScheduler.ChunkStart : -1,
                _entries.Count, signal, despawn, execute, discard));
        }
    }

    internal void Flush(bool success)
    {
        if (_entries.Count == 0)
        {
            return;
        }
        _entries.Sort(static (a, b) => a.Chunk != b.Chunk
            ? a.Chunk.CompareTo(b.Chunk) : a.Sequence.CompareTo(b.Sequence));
        try
        {
            foreach (var entry in _entries)
            {
                if (!success)
                {
                    entry.Discard?.Invoke();
                }
                else if (entry.Execute is not null)
                {
                    world.EnqueueCommand(entry.Execute, entry.Discard);
                }
                else if (entry.Despawn.IsValid)
                {
                    world.MergeDespawn(entry.Despawn);
                }
                else
                {
                    world.Signals.Emit(entry.Signal);
                }
            }
        }
        finally
        {
            _entries.Clear();
        }
    }
}
