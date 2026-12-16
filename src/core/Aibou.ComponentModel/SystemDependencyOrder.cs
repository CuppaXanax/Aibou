namespace Aibou.ComponentModel;

/// <summary>Orders registered systems using generated dependency metadata.</summary>
public static class SystemDependencyOrder
{
    /// <summary>Returns a stable topological order, preserving input order whenever dependencies permit.</summary>
    /// <exception cref="ArgumentException">System names are null, empty, or duplicated.</exception>
    /// <exception cref="InvalidOperationException">The active dependency graph contains a cycle.</exception>
    public static string[] Order(
        ReadOnlySpan<string> systems,
        ReadOnlySpan<SystemDependencyMetadata> dependencies)
    {
        var indexByName = new Dictionary<string, int>(systems.Length, StringComparer.Ordinal);
        for (int i = 0; i < systems.Length; i++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(systems[i]);
            if (!indexByName.TryAdd(systems[i], i))
            {
                throw new ArgumentException($"System '{systems[i]}' is listed more than once.", nameof(systems));
            }
        }

        var outgoing = new List<int>[systems.Length];
        var indegree = new int[systems.Length];
        for (int i = 0; i < dependencies.Length; i++)
        {
            SystemDependencyMetadata dependency = dependencies[i];
            string beforeName = dependency.Before ? dependency.SystemTypeName : dependency.DependencyTypeName;
            string afterName = dependency.Before ? dependency.DependencyTypeName : dependency.SystemTypeName;
            if (!indexByName.TryGetValue(beforeName, out int before) ||
                !indexByName.TryGetValue(afterName, out int after))
            {
                continue;
            }

            List<int> targets = outgoing[before] ??= [];
            if (!targets.Contains(after))
            {
                targets.Add(after);
                indegree[after]++;
            }
        }

        var ready = new PriorityQueue<int, int>();
        for (int i = 0; i < systems.Length; i++)
        {
            if (indegree[i] == 0)
            {
                ready.Enqueue(i, i);
            }
        }

        var ordered = new string[systems.Length];
        int written = 0;
        while (ready.TryDequeue(out int current, out _))
        {
            ordered[written++] = systems[current];
            List<int>? targets = outgoing[current];
            if (targets is null)
            {
                continue;
            }

            foreach (int target in targets)
            {
                if (--indegree[target] == 0)
                {
                    ready.Enqueue(target, target);
                }
            }
        }

        if (written != systems.Length)
        {
            throw new InvalidOperationException("System dependency metadata contains a cycle.");
        }

        return ordered;
    }
}
