using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Core.Time;
using Aibou.Animation.Vector;
using Aibou.Cinematics.Movie;
using Aibou.Cinematics.Animation;
using Aibou.Animation.Curves;
using Aibou.Compositing;
using Aibou.Media;
using Aibou.Plugin.FFmpeg;
using Aibou.World;

namespace Aibou.Benchmarks;

/// <summary>Runs deterministic CPU-side floors without requiring a graphics adapter.</summary>
internal static class PerformanceFloorRunner
{
    public static void Run()
    {
        PerformanceBudget budget = PerformanceBudget.FromEnvironment();
        Console.WriteLine("=== Aibou Engine Performance Floors ===");
        Console.WriteLine($"Budget: allocations <= {budget.MaxMeasuredAllocations:N0} B; " +
                          $"arena {budget.MaxArenaMs:F0} ms; pool {budget.MaxPoolMs:F0} ms; world {budget.MaxWorldMs:F0} ms");

        FrameRate picture = new(30000, 1001);
        var track = new VectorTransformTrack("title",
            [new(0, VectorTransform2D.Identity), new(1, new(Vector2.One, 0, Vector2.One))]);
        int cursor = 0;
        float focus = 0;
        FloatCurve curve = new();
        curve.AddKey(0, 1);
        curve.AddKey(1, 4);
        var player = new SequenceDefinition(picture, 30).AddFloatClip("focus", 0, 30, curve).Prepare()
            .CreatePlayer(new SequenceFloatBinding("focus", () => focus, value => focus = value));
        Measure("SequenceSeek", 100_000, double.PositiveInfinity,
            () => player.Seek(cursor++ % 30), budget.MaxMeasuredAllocations);
        var capture = new CapturePlaybackProbe();
        Measure("CaptureReplay", 100_000, double.PositiveInfinity,
            () => capture.Sample(cursor++ % 120), budget.MaxMeasuredAllocations);
        Measure("VectorPlayback", 100_000, double.PositiveInfinity,
            () => track.Sample((cursor++ % 24) / 24f), budget.MaxMeasuredAllocations);
        FrameRate audio = new(48000);
        long frame = -120;
        Measure("FrameToSample", 100_000, double.PositiveInfinity,
            () => picture.ConvertFloor(frame++, audio), budget.MaxMeasuredAllocations);
        var format = new MediaFormat(MediaStreamKind.Video, "rawvideo", "rawvideo", picture, 16, 16);
        var codecs = new FfmpegCapabilities(["rawvideo"], [], ["rawvideo"], [], [], []);
        LinearRgba[] source = new LinearRgba[256];
        Array.Fill(source, LinearRgba.FromStraight(1, 0, 0, .5f));
        CompositingLayer[] layers = [new(16, 16, source, Matrix3x2.Identity)];
        LinearRgba[] output = new LinearRgba[256];
        Measure("TimedComposite", 2_000, double.PositiveInfinity, () =>
        {
            var context = new MovieSampleContext(frame, picture, 0, 1, 0, 1, 0, 0,
                (frame + .5) * 1001 / 30000, IsCut: false, IsWarmup: false, ResetHistory: false);
            frame++;
            var timestamp = new MediaTimestamp(context.FrameIndex, 1, context.FrameRate);
            if (!codecs.CanEncode(format) || timestamp.ConvertDurationFloor(audio) < 1601)
            {
                throw new InvalidOperationException("Invalid video format or audio boundary.");
            }

            LinearCompositor.Compose(layers, output, 16, 16);
        }, budget.MaxMeasuredAllocations);

        using (var arena = new LinearArena(1024 * 1024))
        {
            var context = new FrameContext(arena);
            var profiler = new FrameProfilerMiddleware(new FrameProfiler(128));
            FrameDelegate next = static _ => { };
            Measure("EmptyFrame", 100_000, double.PositiveInfinity, () => next(context), budget.MaxMeasuredAllocations);
            Measure("ProfilerNoListener", 100_000, double.PositiveInfinity,
                () => profiler.Invoke(context, next), budget.MaxMeasuredAllocations);

            Measure("LinearArena", budget.ArenaIterations, budget.MaxArenaMs, [Aibou.Core.Diagnostics.ThreadAffine] () =>
            {
                arena.Reset();
                _ = arena.Allocate<Matrix4x4>(1024);
            }, budget.MaxMeasuredAllocations);
        }

        using (var pool = new UnmanagedPool<Matrix4x4>(4096))
        {
            Measure("UnmanagedPool", budget.PoolIterations, budget.MaxPoolMs, () =>
            {
                var handle = pool.Allocate(Matrix4x4.Identity);
                if (!pool.Free(handle))
                {
                    throw new InvalidOperationException("UnmanagedPool failed to free a benchmark allocation.");
                }
            }, budget.MaxMeasuredAllocations, budget.PoolIterations);
        }

        using (var world = new EntityWorld(maxEntities: 131072))
        {
            var table = world.Table<Velocity>();
            for (int i = 0; i < 100_000; i++)
            {
                var entity = world.Spawn();
                table.Set(entity.Id, new Velocity { Linear = new Vector3(1, 0.5f, -0.25f) });
            }

            Measure("WorldVelocityTick", budget.WorldIterations, budget.MaxWorldMs, () =>
            {
                var velocities = table.Values;
                var entities = table.Entities;
                var positions = world.Transforms.Positions;
                for (int i = 0; i < velocities.Length; i++)
                {
                    positions[entities[i].SlotIndex] += velocities[i].Linear * (1.0f / 60.0f);
                }
            }, budget.MaxMeasuredAllocations, budget.WorldIterations);
        }
    }

    private static void Measure(string name, int iterations, double maxMs, Action action, long maxAllocations, int? reportIterations = null)
    {
        action();
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            action();
        }

        double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocations = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        Console.WriteLine($"  {name,-20} {elapsedMs,8:F1} ms | {allocations,10:N0} B | {(reportIterations ?? iterations):N0} iterations");
        if (elapsedMs > maxMs)
        {
            throw new InvalidOperationException($"{name} exceeded its {maxMs:F0} ms performance floor.");
        }

        if (allocations > maxAllocations)
        {
            throw new InvalidOperationException($"{name} allocated {allocations:N0} B; budget is {maxAllocations:N0} B.");
        }
    }

    private struct Velocity
    {
        public Vector3 Linear;
    }
}
