namespace Aibou.Core.Jobs;

/// <summary>An immutable, reusable dependency graph whose callbacks execute on persistent scheduler workers.</summary>
public sealed class JobGraph
{
    internal readonly object Sync = new();
    internal readonly Action[] Callbacks;
    internal readonly int[] InitialPrerequisiteCounts;
    internal readonly int[] SuccessorOffsets;
    internal readonly int[] Successors;
    internal readonly int[] RemainingPrerequisites;
    internal readonly byte[] NodeStates;
    internal JobScheduler? Owner;
    internal ulong Generation;
    internal int UnfinishedNodes;
    internal int CompletedNodes;
    internal long AllocatedBytes;
    internal bool IsRunning;
    internal bool IsCancelled;
    internal bool StopRequested;
    internal System.Runtime.ExceptionServices.ExceptionDispatchInfo? Fault;

    internal JobGraph(Action[] callbacks, int[] prerequisiteCounts, int[] successorOffsets, int[] successors)
    {
        Callbacks = callbacks;
        InitialPrerequisiteCounts = prerequisiteCounts;
        SuccessorOffsets = successorOffsets;
        Successors = successors;
        RemainingPrerequisites = new int[callbacks.Length];
        NodeStates = new byte[callbacks.Length];
    }

    /// <summary>Gets the number of callback nodes in this graph.</summary>
    public int NodeCount => Callbacks.Length;
}
