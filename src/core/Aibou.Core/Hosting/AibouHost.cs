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
    private readonly AibouServiceProvider _serviceProvider;
    private bool _started;
    private bool _stopped;
    private bool _disposed;

    public IAibouServiceProvider Services { get; }
    public MemoryBudgetTracker MemoryBudgets { get; }
    public ulong FrameCount => _frameContext.FrameIndex;
    public bool IsExitRequested => _frameContext.ShouldExit;

    public AibouHost(
        IAibouServiceProvider services,
        MemoryBudgetTracker budgets,
        SimulationClock clock,
        [Diagnostics.TransfersOwnership] LinearArena frameArena,
        IEngineSubsystem[] subsystems,
        IFrameMiddleware[] middlewares)
    {
        _serviceProvider = (AibouServiceProvider)services;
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stopped)
        {
            throw new InvalidOperationException("A stopped host cannot be restarted. Build a new host.");
        }

        if (_started)
        {
            return;
        }

        int initialized = 0;
        try
        {
            for (; initialized < _subsystems.Length; initialized++)
            {
                _subsystems[initialized].Initialize(Services);
            }
        }
        catch (Exception startError)
        {
            _stopped = true;
            try
            { Shutdown(initialized); }
            catch (Exception cleanupError) { throw new AggregateException(startError, cleanupError); }
            throw;
        }
        _started = true;
    }

    [Diagnostics.HotPath, Diagnostics.FrameThreadOnly, Diagnostics.ThreadAffine]
    public void Tick(double deltaTimeSeconds)
    {
        if (!_started)
        {
            Start();
        }

        _frameArena.Reset();
        _frameContext.FrameIndex++;
        _frameContext.DeltaTimeSeconds = deltaTimeSeconds;
        _clock.BeginFrame(deltaTimeSeconds, _frameContext.FrameIndex);
        _frameContext.TotalTimeSeconds += deltaTimeSeconds;
        _frameContext.WallClockDeltaTimeSeconds = _clock.RawDeltaTime;
        _frameContext.SimulationDeltaTimeSeconds = _clock.DeltaTime;
        _frameContext.FixedDeltaTimeSeconds = _clock.FixedDeltaTime;
        _frameContext.RenderDeltaTimeSeconds = _clock.UnscaledDeltaTime;
        _frameContext.AnimationDeltaTimeSeconds = _clock.DeltaTime;
        _frameContext.FixedInterpolationAlpha = _clock.FixedInterpolationAlpha;

        _pipeline(_frameContext);
    }

    [Diagnostics.ThreadAffine]
    public void RunFrames(int frameCount, double fixedDeltaTimeSeconds = 1.0 / 60.0)
    {
        if (!_started)
        {
            Start();
        }

        for (int i = 0; i < frameCount && !_frameContext.ShouldExit; i++)
        {
            Tick(fixedDeltaTimeSeconds);
        }
    }

    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _stopped = true;
        Shutdown(_subsystems.Length);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Report all failures after every initialized subsystem has shut down.")]
    private void Shutdown(int initialized)
    {
        List<Exception>? failures = null;
        for (int i = initialized - 1; i >= 0; i--)
        {
            try
            { _subsystems[i].Shutdown(); }
            catch (Exception ex) { (failures ??= []).Add(ex); }
        }
        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }

    [Diagnostics.AllocationFree]
    private void ExecuteSubsystems(FrameContext context)
    {
        for (int i = 0; i < _subsystems.Length; i++)
        {
            _subsystems[i].Tick(context);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        { Stop(); }
        finally
        {
            try
            { _serviceProvider.Dispose(); }
            finally { _frameArena.Dispose(); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        { Stop(); }
        finally
        {
            try
            { await _serviceProvider.DisposeAsync().ConfigureAwait(false); }
            finally { _frameArena.Dispose(); }
        }
    }
}
