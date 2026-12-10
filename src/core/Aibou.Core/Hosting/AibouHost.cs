using Aibou.Core.Memory;
using Aibou.Core.Time;

namespace Aibou.Core.Hosting;

internal sealed class AibouHost : IAibouHost
{
    private readonly IEngineSubsystem[] _subsystems;
    private readonly FrameDelegate _pipeline;
    private readonly FrameContext _frameContext;
    private readonly LinearArena _frameArena;
    private readonly SimulationClock _clock;
    private bool _started;
    private bool _disposed;

    public IAibouServiceProvider Services { get; }
    public MemoryBudgetTracker MemoryBudgets { get; }
    public ulong FrameCount => _frameContext.FrameIndex;

    public AibouHost(
        IAibouServiceProvider services,
        MemoryBudgetTracker budgets,
        SimulationClock clock,
        LinearArena frameArena,
        IEngineSubsystem[] subsystems,
        IFrameMiddleware[] middlewares)
    {
        Services = services;
        MemoryBudgets = budgets;
        _clock = clock;
        _frameArena = frameArena;
        _subsystems = subsystems;
        _frameContext = new FrameContext(frameArena);

        // Compile middleware chain once at startup -> zero per-frame allocation.
        FrameDelegate terminal = ExecuteSubsystems;
        for (int i = middlewares.Length - 1; i >= 0; i--)
        {
            var mw = middlewares[i];
            var next = terminal;
            terminal = ctx => mw.Invoke(ctx, next);
        }
        _pipeline = terminal;
    }

    public void Start()
    {
        if (_started) return;
        for (int i = 0; i < _subsystems.Length; i++)
        {
            _subsystems[i].Initialize(Services);
        }
        _started = true;
    }

    public void Tick(double deltaTimeSeconds)
    {
        if (!_started) Start();

        _frameArena.Reset();
        _frameContext.FrameIndex++;
        _frameContext.DeltaTimeSeconds = deltaTimeSeconds;
        _frameContext.TotalTimeSeconds += deltaTimeSeconds;
        _clock.BeginFrame(deltaTimeSeconds, _frameContext.FrameIndex);

        _pipeline(_frameContext);
    }

    public void RunFrames(int frameCount, double fixedDeltaTimeSeconds = 1.0 / 60.0)
    {
        if (!_started) Start();
        for (int i = 0; i < frameCount && !_frameContext.ShouldExit; i++)
        {
            Tick(fixedDeltaTimeSeconds);
        }
    }

    public void Stop()
    {
        if (!_started) return;
        for (int i = _subsystems.Length - 1; i >= 0; i--)
        {
            _subsystems[i].Shutdown();
        }
        _started = false;
    }

    private void ExecuteSubsystems(FrameContext context)
    {
        for (int i = 0; i < _subsystems.Length; i++)
        {
            _subsystems[i].Tick(context);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        for (int i = _subsystems.Length - 1; i >= 0; i--)
        {
            _subsystems[i].Dispose();
        }
        _frameArena.Dispose();
    }
}
