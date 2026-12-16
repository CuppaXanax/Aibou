using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

/// <summary>
/// Authoritative integer-tick fixed-step driver for networked <see cref="EntityWorld"/> simulation.
/// Runs before <see cref="EntityWorld"/> (<see cref="ExecutionOrder"/> = -30), claims <see cref="SimulationClock.TryClaimFixedStepDriver"/>, steps <see cref="EntityWorld.StepFixed"/> exactly once per <see cref="NetTick"/>, pumps <see cref="ReplicationManager"/>, and publishes <see cref="SimulationClock.PublishFixedStep"/> for render interpolation.
/// </summary>
public sealed class NetTickDriver : IEngineSubsystem
{
    private readonly InProcessNetTransport? _inProcessTransport;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Borrowed from host IAibouServiceProvider; the host owns EntityWorld lifetime.")]
    private EntityWorld? _world;
    private SimulationClock? _clock;
    private double _accumulator;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetTickDriver"/> class.
    /// </summary>
    /// <param name="role">Whether this driver runs on a server or client host.</param>
    /// <param name="transport">The network transport pumped each tick.</param>
    /// <param name="replication">The replication manager polled and flushed each tick.</param>
    /// <param name="tickRateHz">The fixed network simulation tick rate in Hz. Defaults to 60.</param>
    /// <param name="maxCatchUpTicksPerFrame">The maximum number of catch-up fixed ticks executed in a single host frame after a hitch. Defaults to 64.</param>
    public NetTickDriver(
        ReplicationRole role,
        INetTransport transport,
        ReplicationManager replication,
        int tickRateHz = 60,
        int maxCatchUpTicksPerFrame = 64)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(replication);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tickRateHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCatchUpTicksPerFrame);

        Role = role;
        Transport = transport;
        _inProcessTransport = transport as InProcessNetTransport;
        Replication = replication;
        TickRateHz = tickRateHz;
        FixedDeltaTime = 1.0f / tickRateHz;
        MaxCatchUpTicksPerFrame = maxCatchUpTicksPerFrame;
    }

    /// <inheritdoc />
    public string Name => "Aibou.Networking.TickDriver";

    /// <inheritdoc />
    public int ExecutionOrder => -30;

    /// <summary>
    /// Gets the replication role of this tick driver.
    /// </summary>
    public ReplicationRole Role { get; }

    /// <summary>
    /// Gets the network transport driven by this subsystem.
    /// </summary>
    public INetTransport Transport { get; }

    /// <summary>
    /// Gets the replication manager driven by this subsystem.
    /// </summary>
    public ReplicationManager Replication { get; }

    /// <summary>
    /// Gets the configured fixed network tick rate in Hz.
    /// </summary>
    public int TickRateHz { get; }

    /// <summary>
    /// Gets the fixed simulation timestep duration in seconds (<c>1 / TickRateHz</c>).
    /// </summary>
    public float FixedDeltaTime { get; }

    /// <summary>
    /// Gets or sets the maximum number of fixed simulation ticks executed in one frame to catch up after a hitch.
    /// </summary>
    public int MaxCatchUpTicksPerFrame
    {
        get => _maxCatchUpTicksPerFrame;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxCatchUpTicksPerFrame = value;
        }
    }
    private int _maxCatchUpTicksPerFrame;

    /// <summary>
    /// Gets the current wrapping authoritative <see cref="NetTick"/>.
    /// </summary>
    public NetTick CurrentTick { get; private set; }

    /// <summary>
    /// Gets the cumulative count of fixed ticks executed since initialization.
    /// </summary>
    public long TotalFixedSteps { get; private set; }

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        EntityWorld world = services.GetRequiredService<EntityWorld>();
        SimulationClock clock = services.GetRequiredService<SimulationClock>();
        if (!clock.TryClaimFixedStepDriver(this))
        {
            throw new InvalidOperationException("Another subsystem already owns fixed-step consumption for this clock.");
        }

        clock.FixedDeltaTime = FixedDeltaTime;
        _world = world;
        _clock = clock;
    }

    /// <inheritdoc />
    public void Tick(FrameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_world is null || _clock is null)
        {
            return;
        }

        double rawDt = context.NetworkDeltaTimeSeconds;
        if (rawDt > 0.0)
        {
            _inProcessTransport?.AdvanceConditioner(rawDt);
            _accumulator += rawDt;
        }

        double stepSeconds = 1.0 / TickRateHz;
        int stepsExecuted = 0;

        while (_accumulator + 1e-9 >= stepSeconds && stepsExecuted < MaxCatchUpTicksPerFrame)
        {
            _accumulator -= stepSeconds;
            if (_accumulator < 0.0)
            {
                _accumulator = 0.0;
            }

            Replication.ProcessTransportEvents(Transport, _world);
            _world.StepFixed(FixedDeltaTime);
            CurrentTick++;
            TotalFixedSteps++;
            Replication.FlushTick(_world, Transport, CurrentTick);
            stepsExecuted++;
        }

        if (stepsExecuted == 0)
        {
            Replication.ProcessTransportEvents(Transport, _world);
        }

        float alpha = (float)System.Math.Clamp(_accumulator / stepSeconds, 0.0, 1.0);
        _clock.PublishFixedStep(TotalFixedSteps, alpha);
    }

    /// <summary>
    /// Drives a complete standalone frame (<see cref="EntityWorld.BeginFrame"/>, zero or more fixed ticks, and <see cref="EntityWorld.EndFrame"/>) outside an <see cref="IAibouHost"/> loop.
    /// </summary>
    /// <param name="world">The target <see cref="EntityWorld"/>.</param>
    /// <param name="clock">The <see cref="SimulationClock"/> to update.</param>
    /// <param name="deltaTimeSeconds">The raw frame delta time in seconds.</param>
    public void StepStandaloneFrame(EntityWorld world, SimulationClock clock, double deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(clock);

        if (!clock.TryClaimFixedStepDriver(this))
        {
            throw new InvalidOperationException("Another subsystem already owns fixed-step consumption for this clock.");
        }

        clock.FixedDeltaTime = FixedDeltaTime;
        _world = world;
        _clock = clock;

        float varDt = (float)System.Math.Clamp(deltaTimeSeconds, 0.0, clock.MaxDeltaTime > 0f ? clock.MaxDeltaTime : 0.1f);
        world.BeginFrame(varDt);

        if (deltaTimeSeconds > 0.0)
        {
            _inProcessTransport?.AdvanceConditioner(deltaTimeSeconds);
            _accumulator += deltaTimeSeconds;
        }

        double stepSeconds = 1.0 / TickRateHz;
        int stepsExecuted = 0;
        while (_accumulator + 1e-9 >= stepSeconds && stepsExecuted < MaxCatchUpTicksPerFrame)
        {
            _accumulator -= stepSeconds;
            if (_accumulator < 0.0)
            {
                _accumulator = 0.0;
            }

            Replication.ProcessTransportEvents(Transport, world);
            world.StepFixed(FixedDeltaTime);
            CurrentTick++;
            TotalFixedSteps++;
            Replication.FlushTick(world, Transport, CurrentTick);
            stepsExecuted++;
        }

        if (stepsExecuted == 0)
        {
            Replication.ProcessTransportEvents(Transport, world);
        }

        float alpha = (float)System.Math.Clamp(_accumulator / stepSeconds, 0.0, 1.0);
        clock.PublishFixedStep(TotalFixedSteps, alpha);
        world.EndFrame(varDt);
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        _accumulator = 0.0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Shutdown();
    }
}
