using System.Diagnostics.Metrics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Memory;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CoreDiagnosticsTests
{
    [Fact]
    public void FrameProfilerMiddleware_AllocatesNothingWithoutDiagnosticsListeners()
    {
        using var arena = new LinearArena(1024);
        var context = new FrameContext(arena);
        var middleware = new FrameProfilerMiddleware(new FrameProfiler(128));
        FrameDelegate next = static _ => { };
        middleware.Invoke(context, next);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
            middleware.Invoke(context, next);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void FrameProfiler_EmitsMeterMeasurements()
    {
        long frames = 0;
        int durationSamples = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == EngineDiagnostics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.frame.count")
                frames += measurement;
        });
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "aibou.frame.duration")
                durationSamples++;
        });
        listener.Start();

        var profiler = new FrameProfiler(8);
        using var host = AibouHostBuilder.Create()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();
        host.RunFrames(3);

        Assert.True(frames >= 3);
        Assert.True(durationSamples >= 3);
    }

    [Fact]
    public void JobScheduler_ReportsParallelDispatchAndWaitMetrics()
    {
        long dispatches = 0;
        int waitSamples = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == EngineDiagnostics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.jobs.dispatch.count")
                dispatches += measurement;
        });
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "aibou.jobs.wait.duration")
                waitSamples++;
        });
        listener.Start();

        using var scheduler = new JobScheduler(workerCount: 2);
        scheduler.DispatchParallelFor(1024, 8, static (_, _, _) => { }, adaptiveInlineThreshold: 0);

        Assert.True(dispatches >= 1);
        Assert.True(waitSamples >= 1);
    }

    [Fact]
    public void EntityCountGauge_TracksWorldLifetimeAndReset()
    {
        long? observedCount = null;
        int worldId = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "Aibou.World")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "world.id" && Equals(tag.Value, worldId))
                    observedCount = measurement;
            }
        });
        listener.Start();

        using var world = new EntityWorld(maxEntities: 8);
        worldId = world.GetHashCode();
        world.Spawn();
        world.Spawn();

        listener.RecordObservableInstruments();
        Assert.Equal(2, observedCount);

        world.Reset();
        listener.RecordObservableInstruments();
        Assert.Equal(0, observedCount);

        world.Spawn();
        world.Dispose();
        observedCount = null;
        listener.RecordObservableInstruments();
        Assert.Null(observedCount);
    }
}
