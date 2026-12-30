namespace Aibou.Core.Jobs;

/// <summary>Controls eligibility for the frame and budgeted background queues.</summary>
public enum JobPriority : byte
{
    /// <summary>Latency-sensitive simulation work.</summary>
    Frame,
    /// <summary>Independent work that can be deferred between frames.</summary>
    Background
}
