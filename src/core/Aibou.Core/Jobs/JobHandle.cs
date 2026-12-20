namespace Aibou.Core.Jobs;

/// <summary>
/// Represents a generation-tagged completion token for a scheduled job batch.
/// </summary>
public readonly record struct JobHandle(ulong Generation)
{
    internal JobHandle(ulong generation, JobGraph graph, JobScheduler owner)
        : this(generation)
    {
        Graph = graph;
        Owner = owner;
    }

    internal JobGraph? Graph { get; }
    internal JobScheduler? Owner { get; }

    /// <summary>Gets the default sentinel used when no job needs waiting because the work is already complete.</summary>
    public static JobHandle Completed => default;
    /// <summary>Returns <see langword="true"/> when <see cref="Generation"/> is nonzero; it does not report completion, and <see cref="Completed"/> is the zero-generation sentinel.</summary>
    public bool IsValid => Generation != 0;
}
