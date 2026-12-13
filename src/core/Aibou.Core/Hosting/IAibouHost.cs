using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>Defines the contract for aibou host operations.</summary>
public interface IAibouHost : IDisposable
{
    /// <summary>Gets the services.</summary>
    IAibouServiceProvider Services { get; }
    /// <summary>Gets the memory budgets.</summary>
    MemoryBudgetTracker MemoryBudgets { get; }
    /// <summary>Gets the frame count.</summary>
    ulong FrameCount { get; }
    /// <summary>Performs the start operation.</summary>
    void Start();
    /// <summary>Performs the tick operation.</summary>
    void Tick(double deltaTimeSeconds);
    /// <summary>Performs the run frames operation.</summary>
    void RunFrames(int frameCount, double fixedDeltaTimeSeconds = 1.0 / 60.0);
    /// <summary>Performs the stop operation.</summary>
    void Stop();
}
