using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>Runs one game lifetime. Serialize frame and lifecycle calls on the owning thread.</summary>
/// <remarks>
/// Stop before releasing borrowed dependencies. Disposal stops the host and releases owned services
/// in reverse construction order. Prefer asynchronous disposal when services require async cleanup;
/// synchronous disposal waits for async-only services.
/// </remarks>
public interface IAibouHost : IDisposable, IAsyncDisposable
{
    /// <summary>Gets the services.</summary>
    IAibouServiceProvider Services { get; }
    /// <summary>Gets the memory budgets.</summary>
    MemoryBudgetTracker MemoryBudgets { get; }
    /// <summary>Gets the frame count.</summary>
    ulong FrameCount { get; }
    /// <summary>Gets whether a frame has requested application exit.</summary>
    bool IsExitRequested { get; }
    /// <summary>Initializes subsystems in execution order. A stopped or failed host cannot be restarted.</summary>
    void Start();
    /// <summary>Starts if needed, resets transient storage and runs one frame with a nonnegative elapsed time in seconds.</summary>
    void Tick(double deltaTimeSeconds);
    /// <summary>Runs up to the requested number of frames at a fixed interval in seconds, stopping early on exit.</summary>
    void RunFrames(int frameCount, double fixedDeltaTimeSeconds = 1.0 / 60.0);
    /// <summary>Shuts down initialized subsystems in reverse execution order without releasing services.</summary>
    void Stop();
}
