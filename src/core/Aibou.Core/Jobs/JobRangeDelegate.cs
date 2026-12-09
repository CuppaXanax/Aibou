namespace Aibou.Core.Jobs;

/// <summary>
/// Processes a contiguous half-open range [<paramref name="startInclusive"/>, <paramref name="endExclusive"/>) on a worker thread.
/// </summary>
public delegate void JobRangeDelegate(int startInclusive, int endExclusive, int workerIndex);
