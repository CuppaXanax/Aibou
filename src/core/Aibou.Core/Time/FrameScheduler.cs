using Aibou.Core.Jobs;
using static Aibou.Core.Time.FrameWaitQueue;

namespace Aibou.Core.Time;

/// <summary>Single-consumer frame waits. Registrations are thread-safe; the owner pumps each explicit boundary.</summary>
public sealed class FrameScheduler : IDisposable
{
    private readonly FrameWaitQueue _queue = new();
    private readonly TimeProvider _time;
    private readonly long _origin;
    internal SimulationClock Clock { get; set; } = new();
    internal Func<bool>? AcquireLane { get; init; }
    internal Action? ReleaseLane { get; init; }
    private int _pumping;

    /// <summary>Uses a monotonic time provider for real-time delays.</summary>
    public FrameScheduler(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _origin = _time.GetTimestamp();
    }

    /// <summary>Gets the number of fixed simulation steps begun since creation.</summary>
    public ulong FixedStep => Volatile.Read(ref _step);
    private ulong _step;
    /// <summary>Gets the session script lifetime.</summary>
    public FrameScriptScope Scripts { get; } = new(0);

    /// <summary>Resumes at the next variable update.</summary>
    public ValueTask NextAsync(CancellationToken ct = default) => _queue.Add(Phase.Begin, 0, ct);
    /// <summary>Resumes at the beginning of the next simulation step.</summary>
    public ValueTask NextFixedUpdateAsync(CancellationToken ct = default) => _queue.Add(Phase.Fixed, FixedStep + 1, ct);
    /// <summary>Resumes after render synchronization, not GPU completion.</summary>
    public ValueTask EndOfFrameAsync(CancellationToken ct = default) => _queue.Add(Phase.End, 0, ct);
    /// <summary>Converts the delay to whole fixed updates, rounding up.</summary>
    public ValueTask DelayGameAsync(TimeSpan delay, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        ulong steps = checked((ulong)System.Math.Ceiling(delay.TotalSeconds / Clock.FixedDeltaTime));
        return _queue.Add(Phase.Fixed, checked(FixedStep + System.Math.Max(1UL, steps)), ct);
    }
    /// <summary>Resumes at an owner pump after monotonic elapsed time reaches the deadline.</summary>
    public ValueTask DelayRealAsync(TimeSpan delay, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        return _queue.Add(Phase.Real, RealTicks + (ulong)delay.Ticks, ct);
    }
    /// <summary>Joins a job on the owner lane at the specified absolute simulation step.</summary>
    public ValueTask JoinAtFixedStepAsync(JobHandle job, ulong step, CancellationToken ct = default) =>
        _queue.Add(Phase.Fixed, step, ct, job);

    private ulong RealTicks => (ulong)_time.GetElapsedTime(_origin).Ticks;

    /// <summary>Pumps real deadlines and cancellations even while simulation is paused.</summary>
    public void PumpReal()
    {
        Pump(Phase.Real);
    }
    /// <summary>Drains a snapshot of next-frame waits.</summary>
    public void BeginFrame() => Pump(Phase.Begin);
    /// <summary>Advances one fixed step and drains due waits.</summary>
    public void StepFixed() => Pump(Phase.Fixed);
    /// <summary>Drains the CPU end-of-frame snapshot.</summary>
    public void EndFrame() => Pump(Phase.End);

    private void Pump(Phase phase)
    {
        bool release = AcquireLane?.Invoke() == true;
        try
        {
            if (Interlocked.Exchange(ref _pumping, 1) != 0)
            {
                throw new InvalidOperationException("Frame pumps cannot overlap.");
            }
            try
            {
                ulong now = phase switch
                {
                    Phase.Fixed => ++_step,
                    Phase.Real => RealTicks,
                    _ => 0
                };
                _queue.Drain(phase, now);
                Scripts.Observe();
            }
            finally
            {
                Volatile.Write(ref _pumping, 0);
            }
        }
        finally
        {
            if (release)
            {
                ReleaseLane?.Invoke();
            }
        }
    }
    /// <summary>Cancels session scripts and outstanding waits synchronously.</summary>
    public void Dispose()
    {
        try
        {
            Scripts.Dispose();
        }
        finally
        {
            _queue.Drain(Phase.Shutdown, 0);
        }
    }
}
