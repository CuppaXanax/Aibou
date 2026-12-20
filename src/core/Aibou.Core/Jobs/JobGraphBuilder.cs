namespace Aibou.Core.Jobs;

/// <summary>Builds a reusable directed acyclic graph of callbacks bound to scheduler nodes.</summary>
public sealed class JobGraphBuilder
{
    private readonly object _identity = new();
    private readonly List<Action> _callbacks = [];
    private readonly List<int[]> _predecessors = [];

    /// <summary>Adds a node with no predecessors.</summary>
    public JobNodeHandle Add(Action callback) => Add(callback, ReadOnlySpan<JobNodeHandle>.Empty);

    /// <summary>Adds a node with one predecessor.</summary>
    public JobNodeHandle Add(Action callback, JobNodeHandle predecessor) =>
        Add(callback, new[] { predecessor });

    /// <summary>Adds a node with two predecessors.</summary>
    public JobNodeHandle Add(Action callback, JobNodeHandle firstPredecessor, JobNodeHandle secondPredecessor) =>
        Add(callback, new[] { firstPredecessor, secondPredecessor });

    /// <summary>Adds a node with the specified predecessors.</summary>
    public JobNodeHandle Add(Action callback, ReadOnlySpan<JobNodeHandle> predecessors)
    {
        ArgumentNullException.ThrowIfNull(callback);
        int index = _callbacks.Count;
        int[] copiedPredecessors = new int[predecessors.Length];
        for (int i = 0; i < predecessors.Length; i++)
        {
            JobNodeHandle predecessor = predecessors[i];
            if (!ReferenceEquals(predecessor.BuilderIdentity, _identity)
                || predecessor.Index < 0
                || predecessor.Index >= index)
            {
                throw new ArgumentException("A predecessor must be an earlier node from this builder.", nameof(predecessors));
            }

            for (int previous = 0; previous < i; previous++)
            {
                if (copiedPredecessors[previous] == predecessor.Index)
                {
                    throw new ArgumentException("A predecessor may only be specified once.", nameof(predecessors));
                }
            }

            copiedPredecessors[i] = predecessor.Index;
        }

        _callbacks.Add(callback);
        _predecessors.Add(copiedPredecessors);
        return new JobNodeHandle(_identity, index);
    }

    /// <summary>Compiles the nodes and edges into an immutable graph reusable across executions.</summary>
    public JobGraph Compile()
    {
        int nodeCount = _callbacks.Count;
        var callbacks = _callbacks.ToArray();
        var prerequisiteCounts = new int[nodeCount];
        var successorCounts = new int[nodeCount];
        int edgeCount = 0;
        for (int node = 0; node < nodeCount; node++)
        {
            int[] predecessors = _predecessors[node];
            prerequisiteCounts[node] = predecessors.Length;
            edgeCount += predecessors.Length;
            foreach (int predecessor in predecessors)
            {
                successorCounts[predecessor]++;
            }
        }

        var successorOffsets = new int[nodeCount + 1];
        for (int node = 0; node < nodeCount; node++)
        {
            successorOffsets[node + 1] = successorOffsets[node] + successorCounts[node];
        }

        var successors = new int[edgeCount];
        var cursors = (int[])successorOffsets.Clone();
        for (int node = 0; node < nodeCount; node++)
        {
            foreach (int predecessor in _predecessors[node])
            {
                successors[cursors[predecessor]++] = node;
            }
        }

        return new JobGraph(callbacks, prerequisiteCounts, successorOffsets, successors);
    }
}
