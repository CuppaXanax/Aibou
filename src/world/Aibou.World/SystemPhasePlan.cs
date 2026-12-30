using Aibou.Core.Jobs;

namespace Aibou.World;

internal sealed class SystemPhasePlan
{
    private readonly record struct Segment(int Start, int End, JobGraph? Graph);

    private readonly EntityWorld _world;
    private readonly IWorldSystem[] _systems;
    private readonly SystemOutput[] _outputs;
    private readonly Segment[] _segments;
    private float _deltaTime;

    internal SystemPhasePlan(EntityWorld world, List<IWorldSystem> systems, bool parallel)
    {
        _world = world;
        _systems = systems.ToArray();
        _outputs = new SystemOutput[_systems.Length];
        for (int i = 0; i < _systems.Length; i++)
        {
            _outputs[i] = new(world, _systems[i], world.RegisteredAccess(_systems[i]));
        }
        if (!parallel || _systems.Length < 2)
        {
            _segments = [];
            return;
        }

        List<Segment> segments = [];
        int start = 0;
        while (start < _systems.Length)
        {
            // Undeclared systems run on the caller, with a full join on each side.
            int end = start + 1;
            bool declared = world.RegisteredAccess(_systems[start]) is not null;
            while (end < _systems.Length && (world.RegisteredAccess(_systems[end]) is not null) == declared)
            {
                end++;
            }

            var graph = declared && end - start > 1 ? Compile(start, end) : null;
            segments.Add(new Segment(start, end, graph));
            start = end;
        }
        _segments = segments.ToArray();
    }

    private JobGraph Compile(int start, int end)
    {
        var builder = new JobGraphBuilder();
        var writers = new Dictionary<Type, JobNodeHandle>();
        var readers = new Dictionary<Type, List<JobNodeHandle>>();
        var dependencies = new HashSet<JobNodeHandle>();
        var predecessors = new JobNodeHandle[end - start];
        for (int i = start; i < end; i++)
        {
            var system = _systems[i];
            var access = _world.RegisteredAccess(system) ?? throw new InvalidOperationException("System access changed during planning.");
            dependencies.Clear();
            foreach (var type in access.Reads)
            {
                if (writers.TryGetValue(type, out var writer))
                {
                    dependencies.Add(writer);
                }
            }
            foreach (var type in access.Writes)
            {
                if (writers.TryGetValue(type, out var writer))
                {
                    dependencies.Add(writer);
                }
                if (readers.TryGetValue(type, out var priorReaders))
                {
                    dependencies.UnionWith(priorReaders);
                    priorReaders.Clear();
                }
            }

            dependencies.CopyTo(predecessors);
            var output = _outputs[i];
            var node = builder.Add(() => output.Execute(_deltaTime), predecessors.AsSpan(0, dependencies.Count));
            foreach (var type in access.Reads)
            {
                if (!readers.TryGetValue(type, out var group))
                {
                    group = [];
                    readers.Add(type, group);
                }
                group.Add(node);
            }
            foreach (var type in access.Writes)
            {
                writers[type] = node;
            }
        }
        return builder.Compile();
    }

    internal void Run(JobScheduler? scheduler, float deltaTime)
    {
        bool success = false;
        try
        {
            RunSystems(scheduler, deltaTime);
            success = true;
        }
        finally
        {
            foreach (var output in _outputs)
            {
                output.Flush(success);
            }
        }
    }

    private void RunSystems(JobScheduler? scheduler, float deltaTime)
    {
        if (_segments.Length == 0 || scheduler is null || scheduler.IsExecutingOnCurrentThread)
        {
            RunSerial(0, _systems.Length, deltaTime);
            return;
        }

        _deltaTime = deltaTime;
        foreach (var segment in _segments)
        {
            if (segment.Graph is { } graph)
            {
                scheduler.Complete(scheduler.Execute(graph));
            }
            else
            {
                RunSerial(segment.Start, segment.End, deltaTime);
            }
        }
    }

    private void RunSerial(int start, int end, float deltaTime)
    {
        for (int i = start; i < end; i++)
        {
            _outputs[i].Execute(deltaTime);
        }
    }
}
