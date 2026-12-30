using System.Numerics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CoreTests
{
    [Fact]
    public void SimulationClock_ExposesDomainsAndSmoothsFps()
    {
        var clock = new SimulationClock { SmoothingFactor = 1f, FixedDeltaTime = 0.02f };
        clock.BeginFrame(0.5, 1);

        Assert.Equal(0.1f, clock.UnscaledDeltaTime);
        Assert.Equal(0.1, clock.GetDelta(TimeDomain.Unscaled), precision: 3);
        Assert.Equal(clock.DeltaTime, clock.GetDelta(TimeDomain.Simulation), precision: 3);
        Assert.Equal(10f, clock.SmoothedFps, precision: 3);
        Assert.Equal(0.08f, clock.FixedAccumulator, precision: 3);
        Assert.Equal(4, clock.ConsumeFixedSteps(8));
        Assert.True(clock.DroppedFixedTime > 0.0);
        clock.MaxCatchUpSteps = 2;
        clock.BeginFrame(0.5, 2);
        Assert.Equal(2, clock.ConsumeFixedSteps(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.MaxCatchUpSteps = 0);
    }

    [Fact]
    public void PausedAndScaledFramesKeepUnscaledTimeAndCatchUpBounded()
    {
        var clock = new SimulationClock { FixedDeltaTime = 0.02f, MaxCatchUpSteps = 2 };
        clock.IsPaused = true;
        clock.BeginFrame(0.1, 1);
        Assert.Equal(0f, clock.DeltaTime);
        Assert.Equal(0.1f, clock.UnscaledDeltaTime);
        Assert.Equal(0f, clock.FixedAccumulator);

        clock.IsPaused = false;
        clock.TimeScale = 0.5f;
        clock.BeginFrame(0.1, 2);
        Assert.Equal(0.05f, clock.DeltaTime, precision: 6);
        Assert.Equal(0.1f, clock.UnscaledDeltaTime, precision: 6);
        Assert.Equal(0.01, clock.DroppedFixedTime, precision: 5);
        Assert.Equal(2, clock.ConsumeFixedSteps(8));
        Assert.Equal(0f, clock.FixedAccumulator, precision: 5);
        Assert.Equal(2UL, clock.FixedStepIndex);
    }

    [Fact]
    public void FrameRecordingReplaysTheExactFrameDeltaSequence()
    {
        var recording = new FrameRecording();
        using (IAibouHost source = AibouHostBuilder.Create()
            .UseFrameMiddleware(_ => new FrameRecordingMiddleware(recording))
            .Build())
        {
            source.Tick(0.01);
            source.Tick(0.025);
            source.Tick(0.04);
        }

        var replayedDeltas = new List<double>();
        using IAibouHost replay = AibouHostBuilder.Create()
            .AddSubsystem(_ => new DeltaRecordingSubsystem(replayedDeltas))
            .Build();

        Assert.Equal(3, recording.Replay(replay));
        Assert.Equal([0.01, 0.025, 0.04], replayedDeltas);
        Assert.Equal(3, recording.Count);
    }

    [Fact]
    public void FrameRecordingDoesNotRecordFramesWhosePipelineFails()
    {
        var recording = new FrameRecording();
        using var host = AibouHostBuilder.Create()
            .UseFrameMiddleware(_ => new FrameRecordingMiddleware(recording))
            .UseFrameMiddleware(_ => new ThrowingMiddleware())
            .Build();

        Assert.Throws<InvalidOperationException>(() => host.Tick(0.1));
        Assert.Equal(0, recording.Count);
    }

    [Fact]
    public void MemoryProfiles_ApplyAndRejectInvalidDomains()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.ApplyProfile(MemoryProfile.LowMemory);
        Assert.Equal(32L * 1024 * 1024, tracker.GetStats(MemoryDomain.UnmanagedArena).BudgetBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.GetStats((MemoryDomain)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.SetBudget(MemoryDomain.AssetCache, -1));
    }

    [Fact]
    public unsafe void LinearArena_RejectsOverflowWithoutAdvancing()
    {
        using var arena = new LinearArena(64);
        arena.AllocateRaw(1);
        Assert.Throws<OutOfMemoryException>(() => { arena.AllocateRaw(nuint.MaxValue); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { arena.AllocateRaw(1, 0); });
        if (Environment.Is64BitProcess)
        {
            Assert.Throws<OutOfMemoryException>(() => { arena.Allocate<long>(1 << 29); });
        }
        Assert.Equal((nuint)1, arena.UsedBytes);
    }

    [Fact]
    public void LinearArena_AllocatesResetsAndTracksBudget()
    {
        var tracker = new MemoryBudgetTracker();
        using (var arena = new LinearArena(64 * 1024, 64, tracker))
        {
            var span = arena.Allocate<Matrix4x4>(16, zeroInit: true);
            Assert.Equal(16, span.Length);
            Assert.True(arena.UsedBytes >= 16 * 64);

            arena.Reset();
            Assert.Equal((nuint)0, arena.UsedBytes);
            Assert.True(arena.HighWaterMarkBytes >= 16 * 64);

            Assert.Throws<OutOfMemoryException>(() => arena.Allocate<Matrix4x4>(2000));
        }
        Assert.Equal(0, tracker.GetStats(MemoryDomain.UnmanagedArena).CurrentBytes);
    }

    [Fact]
    public void UnmanagedPool_RejectsStaleHandlesAndEnforcesCapacity()
    {
        using var pool = new UnmanagedPool<Vector4>(2);
        var h1 = pool.Allocate(new Vector4(1, 2, 3, 4));
        var h2 = pool.Allocate(new Vector4(5, 6, 7, 8));
        Assert.Throws<InvalidOperationException>(() => pool.Allocate());

        Assert.True(pool.Free(h1));
        Assert.False(pool.IsValid(h1));
        Assert.Throws<InvalidOperationException>(() => pool.GetRef(h1));

        var h3 = pool.Allocate(new Vector4(9, 10, 11, 12));
        Assert.Equal(h1.Index, h3.Index);
        Assert.NotEqual(h1.Generation, h3.Generation);
        Assert.True(pool.IsValid(h3));
        Assert.True(pool.IsValid(h2));
    }

    [Fact]
    public void UnmanagedPool_RejectsForgedFreeSlotHandlesAndPreventsSlotAliasing()
    {
        using var pool = new UnmanagedPool<int>(2);

        // Forged handle targeting an unallocated slot with initial generation 1 must be rejected.
        var forgedInitial = new Handle<int>(0, 1);
        Assert.False(pool.IsValid(forgedInitial));
        Assert.False(pool.Free(forgedInitial));
        Assert.Throws<InvalidOperationException>(() => pool.GetRef(forgedInitial));

        var h0 = pool.Allocate(42);
        Assert.True(pool.Free(h0));

        // Forged gen+1 handle targeting the just-freed slot before reallocation must also be rejected.
        byte nextGen = (byte)(h0.Generation + 1 == 0 ? 1 : h0.Generation + 1);
        var forgedNext = new Handle<int>(h0.Index, nextGen);
        Assert.False(pool.IsValid(forgedNext));
        Assert.False(pool.Free(forgedNext));

        // Allocating full capacity must never alias two live handles onto the same slot.
        var a = pool.Allocate(1);
        var b = pool.Allocate(2);
        Assert.NotEqual(a.Index, b.Index);
        Assert.Equal(1, pool.GetRef(a));
        Assert.Equal(2, pool.GetRef(b));
    }

    [Fact]
    public void FixedRingQueue_EnforcesPowerOfTwoAndFifoOrder()
    {
        Assert.Throws<ArgumentException>(() => new FixedRingQueue<int>(3));
        var q = new FixedRingQueue<int>(4);
        Assert.True(q.TryEnqueue(10));
        Assert.True(q.TryEnqueue(20));
        Assert.True(q.TryEnqueue(30));
        Assert.True(q.TryEnqueue(40));
        Assert.False(q.TryEnqueue(50));

        Assert.True(q.TryDequeue(out int a) && a == 10);
        Assert.True(q.TryDequeue(out int b) && b == 20);
        Assert.True(q.TryEnqueue(50));
        Assert.Equal(3, q.Count);
        q.Clear();
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void MemoryBudgetTracker_EnforcesHardReserveAndTracksPeak()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.SetBudget(MemoryDomain.AssetCache, 1000);
        Assert.True(tracker.TryReserve(MemoryDomain.AssetCache, 600, allowOverBudget: false));
        Assert.False(tracker.TryReserve(MemoryDomain.AssetCache, 500, allowOverBudget: false));
        Assert.Equal(600, tracker.GetStats(MemoryDomain.AssetCache).CurrentBytes);
        tracker.RecordRelease(MemoryDomain.AssetCache, 600);
        Assert.Equal(0, tracker.GetStats(MemoryDomain.AssetCache).CurrentBytes);
        Assert.Equal(600, tracker.GetStats(MemoryDomain.AssetCache).PeakBytes);
    }

    [Fact]
    public async Task MemoryBudgetTracker_ConcurrentReservationsNeverExceedHardLimit()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.SetPolicy(MemoryDomain.AssetCache, new MemoryBudgetPolicy(advisoryBytes: 150, hardLimitBytes: 100));
        Task<bool>[] reservations = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => tracker.TryReserveHard(MemoryDomain.AssetCache, 10)))
            .ToArray();

        bool[] accepted = await Task.WhenAll(reservations);

        Assert.Equal(10, accepted.Count(static reserved => reserved));
        MemoryDomainStats stats = tracker.GetStats(MemoryDomain.AssetCache);
        Assert.Equal(100, stats.CurrentBytes);
        Assert.Equal(150, stats.AdvisoryBudgetBytes);
        Assert.Equal(100, stats.HardLimitBytes);
        Assert.False(tracker.TryReserve(MemoryDomain.AssetCache, 1));
    }

    [Fact]
    public void MemoryBudgetTracker_RecordAllocationCannotExceedHardLimit()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.SetPolicy(MemoryDomain.AssetCache, new MemoryBudgetPolicy(advisoryBytes: 4096, hardLimitBytes: 512));

        tracker.RecordAllocation(MemoryDomain.AssetCache, 400);
        Assert.Throws<InvalidOperationException>(() => tracker.RecordAllocation(MemoryDomain.AssetCache, 113));

        MemoryDomainStats stats = tracker.GetStats(MemoryDomain.AssetCache);
        Assert.Equal(400, stats.CurrentBytes);
        Assert.Equal(512, stats.BudgetBytes);
    }

    [Fact]
    public void MemoryBudgetTracker_AcceptsGpuHardLimitsForReservationBasedRHIs()
    {
        var tracker = new MemoryBudgetTracker();

        tracker.SetPolicy(MemoryDomain.GpuResident, new MemoryBudgetPolicy(4096, 512));
        tracker.SetPolicy(MemoryDomain.GpuUpload, new MemoryBudgetPolicy(2048, 1024));

        using IAibouHost host = AibouHostBuilder.Create()
            .ConfigureMemoryBudget(MemoryDomain.GpuResident, new MemoryBudgetPolicy(4096, 512))
            .ConfigureMemoryBudget(MemoryDomain.GpuUpload, new MemoryBudgetPolicy(2048, 1024))
            .Build();

        Assert.Equal(512, host.MemoryBudgets.GetPolicy(MemoryDomain.GpuResident).HardLimitBytes);
        Assert.Equal(1024, host.MemoryBudgets.GetPolicy(MemoryDomain.GpuUpload).HardLimitBytes);
    }

    [Fact]
    public void MemoryBudgetTracker_ApplyProfilePreservesExplicitPoliciesAndHardLimits()
    {
        var tracker = new MemoryBudgetTracker();
        var explicitPolicy = new MemoryBudgetPolicy(advisoryBytes: 4096, hardLimitBytes: 512);
        tracker.SetPolicy(MemoryDomain.AssetCache, explicitPolicy);
        tracker.SetBudget(MemoryDomain.UnmanagedArena, 1234);

        tracker.ApplyProfile(MemoryProfile.LowMemory);

        Assert.Equal(explicitPolicy, tracker.GetPolicy(MemoryDomain.AssetCache));
        Assert.Equal(1234, tracker.GetPolicy(MemoryDomain.UnmanagedArena).AdvisoryBytes);
    }

    [Fact]
    public void TrackedAllocators_RejectHardBudgetAndRollBackFailedReservation()
    {
        var tracker = new MemoryBudgetTracker();
        tracker.SetPolicy(MemoryDomain.UnmanagedArena, new MemoryBudgetPolicy(0, 32));
        tracker.SetPolicy(MemoryDomain.UnmanagedPool, new MemoryBudgetPolicy(0, 32));

        Assert.Throws<OutOfMemoryException>(() => new LinearArena(64, tracker: tracker));
        Assert.Throws<OutOfMemoryException>(() => new UnmanagedPool<long>(3, tracker));
        Assert.Equal(0, tracker.GetStats(MemoryDomain.UnmanagedArena).CurrentBytes);
        Assert.Equal(0, tracker.GetStats(MemoryDomain.UnmanagedPool).CurrentBytes);
    }

    [Fact]
    public void HostBuilder_MemoryDomainOverridesProfileWithTypedPolicy()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .ConfigureMemoryProfile(MemoryProfile.HighThroughput)
            .ConfigureMemoryBudget(MemoryDomain.AssetCache, new MemoryBudgetPolicy(2048, 1024))
            .Build();

        MemoryDomainStats stats = host.MemoryBudgets.GetStats(MemoryDomain.AssetCache);
        Assert.Equal(2048, stats.AdvisoryBudgetBytes);
        Assert.Equal(1024, stats.HardLimitBytes);
    }

    [Fact]
    public void MemoryBudgetConfiguration_RejectsInvalidLimitsAndDomains()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryBudgetPolicy(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryBudgetPolicy(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AibouHostBuilder.Create().ConfigureMemoryBudget((MemoryDomain)99, new MemoryBudgetPolicy(0)));
    }

    [Fact]
    public void SpatialTypes_TransformAndBoundsOperateCorrectly()
    {
        var box = BoundingBox.Empty;
        box.Encapsulate(new Vector3(-1, -2, -3));
        box.Encapsulate(new Vector3(1, 2, 3));
        Assert.Equal(Vector3.Zero, box.Center);
        Assert.Equal(new Vector3(1, 2, 3), box.Extents);

        var sphere = box.ToBoundingSphere().Transform(Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(5, 0, 0));
        Assert.Equal(new Vector3(5, 0, 0), sphere.Center);
        Assert.True(sphere.Radius > 7.0f);
    }

    [Fact]
    public void FrameProfiler_ComputesPercentilesAndMiddlewareRecordsFrames()
    {
        var profiler = new FrameProfiler(64);
        using var host = AibouHostBuilder.Create()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.RunFrames(25);
        var summary = profiler.ComputeSummary(warmupFramesToSkip: 5);
        Assert.Equal(20, summary.SampleCount);
        Assert.True(summary.P99FrameMs >= summary.P50FrameMs);
    }

    [Fact]
    public void HostBuilder_NamedPhasesAliasesAndStableOrderAreDeterministic()
    {
        var order = new List<string>();
        using IAibouHost host = AibouHostBuilder.Create()
            .AddPhase("Simulation", o => o.After.Add("Input"))
            .AddPhase("Input", o => o.Aliases.Add("InputAlias"))
            .AddSubsystem(_ => new RecordingSubsystem("late", order), "Simulation")
            .AddSubsystem(_ => new RecordingSubsystem("early", order), "InputAlias")
            .AddSubsystem(_ => new RecordingSubsystem("same-a", order), "InputAlias")
            .AddSubsystem(_ => new RecordingSubsystem("same-b", order), "InputAlias")
            .Build();

        host.Tick(1.0 / 60.0);
        Assert.Equal(["early", "same-a", "same-b", "late"], order);
    }

    [Fact]
    public void HostBuilder_PhaseCyclesRollBackCreatedSubsystems()
    {
        var disposed = new List<string>();
        var builder = AibouHostBuilder.Create()
            .AddPhase("A", o => o.After.Add("B"))
            .AddPhase("B", o => o.After.Add("A"))
            .AddSubsystem(_ => new DisposableSubsystem("one", disposed), "A");

        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Equal(["one"], disposed);
    }

    private sealed class RecordingSubsystem(string name, List<string> order) : IEngineSubsystem
    {
        public string Name => name;
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => order.Add(name);
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class DisposableSubsystem(string name, List<string> disposed) : IEngineSubsystem
    {
        public string Name => name;
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) { }
        public void Shutdown() { }
        public void Dispose() => disposed.Add(name);
    }

    private sealed class DeltaRecordingSubsystem(List<double> deltas) : IEngineSubsystem
    {
        public string Name => nameof(DeltaRecordingSubsystem);
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => deltas.Add(context.DeltaTimeSeconds);
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class ThrowingMiddleware : IFrameMiddleware
    {
        public void Invoke(FrameContext context, FrameDelegate next) =>
            throw new InvalidOperationException("frame failed");
    }
}
