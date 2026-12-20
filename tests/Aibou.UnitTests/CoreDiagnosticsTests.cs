using System.Diagnostics.Metrics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Memory;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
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
        {
            middleware.Invoke(context, next);
        }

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
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.frame.count")
            {
                frames += measurement;
            }
        });
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "aibou.frame.duration")
            {
                durationSamples++;
            }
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
    public void FrameProfiler_EmitsEventSourceFrameEvents()
    {
        using var listener = new CapturingEventListener();
        using var arena = new LinearArena(1024);
        var middleware = new FrameProfilerMiddleware(new FrameProfiler(8));

        middleware.Invoke(new FrameContext(arena), static _ => { });

        Assert.True(listener.FrameEvents >= 1);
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
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.jobs.dispatch.count")
            {
                dispatches += measurement;
            }
        });
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "aibou.jobs.wait.duration")
            {
                waitSamples++;
            }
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
        var observedCounts = new Dictionary<long, long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "Aibou.World")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, tags, _) =>
        {
            long worldId = 0;
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "world.id")
                {
                    worldId = (long)tag.Value!;
                }
            }
            observedCounts[worldId] = measurement;
        });
        listener.Start();
        listener.RecordObservableInstruments();
        var existingWorlds = new HashSet<long>(observedCounts.Keys);

        using var world = new EntityWorld(maxEntities: 8);
        world.Spawn();
        world.Spawn();

        listener.RecordObservableInstruments();
        long worldId = Assert.Single(observedCounts, entry =>
            !existingWorlds.Contains(entry.Key) && entry.Value == 2).Key;
        Assert.Equal(2, observedCounts[worldId]);

        world.Reset();
        listener.RecordObservableInstruments();
        Assert.Equal(0, observedCounts[worldId]);

        world.Spawn();
        world.Dispose();
        observedCounts.Remove(worldId);
        listener.RecordObservableInstruments();
        Assert.False(observedCounts.ContainsKey(worldId));
    }

    [Fact]
    public void EntityCountRegistry_DoesNotRootAbandonedWorlds()
    {
        WeakReference<EntityWorld> world = CreateAbandonedWorld();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(world.TryGetTarget(out _));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000",
        Justification = "Disposing the world unregisters it and would bypass the weak-reference regression.")]
    private static WeakReference<EntityWorld> CreateAbandonedWorld() =>
        new(new EntityWorld(maxEntities: 8));

    private sealed class CapturingEventListener : EventListener
    {
        public int FrameEvents { get; private set; }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == EngineDiagnostics.EventSourceName)
            {
                EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventSource.Name == EngineDiagnostics.EventSourceName && eventData.EventId == 1)
            {
                FrameEvents++;
            }
        }
    }
}
