using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

public interface IAibouHost : IDisposable
{
    IAibouServiceProvider Services { get; }
    MemoryBudgetTracker MemoryBudgets { get; }
    ulong FrameCount { get; }
    void Start();
    void Tick(double deltaTimeSeconds);
    void RunFrames(int frameCount, double fixedDeltaTimeSeconds = 1.0 / 60.0);
    void Stop();
}
