using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Benchmarks;

/// <summary>Aggregated metrics collected across a 60-frame benchmark window.</summary>
internal readonly struct BenchmarkWindowMetrics
{
    public double AvgFenceWaitMs { get; init; }
    public double AvgGpuMs { get; init; }
    public double P99GpuMs { get; init; }
    public double MaxGpuMs { get; init; }
    public int MaxDrawsDropped { get; init; }
    public int MaxSkinnedDrawsDropped { get; init; }
    public ulong LastFrameUploadBytes { get; init; }
    public long AllocatedBytes { get; init; }
}

/// <summary>Collects optional per-frame trace events and prints the final per-pass breakdown.</summary>
internal static class BenchmarkPassReport
{
    internal const int WarmupFrames = 35;
    internal const int MeasuredFrames = 60;
    private const double FrameStepMs = 1000.0 / 60.0;

    internal static PerfettoTraceRecorder? RunMeasuredFrames(
        IAibouHost host,
        RendererSubsystem renderer,
        IRHIDevice rhi,
        string? tracePath,
        out BenchmarkWindowMetrics metrics)
    {
        double[] gpuSamples = new double[MeasuredFrames];
        PerfettoTraceRecorder? recorder = tracePath is not null ? new PerfettoTraceRecorder() : null;

        double fenceWaitSum = 0.0;
        double gpuSum = 0.0;
        int maxDrawsDropped = 0;
        int maxSkinnedDropped = 0;

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int i = 0; i < MeasuredFrames; i++)
        {
            long threadBefore = recorder is not null ? GC.GetAllocatedBytesForCurrentThread() : 0;
            host.RunFrames(1, 1.0 / 60.0);

            double gpuMs = rhi.LastGpuFrameTimeMs;
            gpuSamples[i] = gpuMs;
            gpuSum += gpuMs;
            fenceWaitSum += rhi.LastFrameFenceWaitMs;

            int drawsDropped = renderer.DrawsDroppedLastFrame;
            if (drawsDropped > maxDrawsDropped)
            {
                maxDrawsDropped = drawsDropped;
            }

            int skinnedDropped = renderer.SkinnedDrawsDroppedLastFrame;
            if (skinnedDropped > maxSkinnedDropped)
            {
                maxSkinnedDropped = skinnedDropped;
            }

            if (recorder is not null)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread() - threadBefore;
                recorder.BeginFrame(i * FrameStepMs);
                ReadOnlySpan<RenderPassProfileEntry> passes = renderer.LastPassProfiles;
                for (int p = 0; p < passes.Length; p++)
                {
                    recorder.RecordCpuSpan(passes[p].PassName, passes[p].CpuStartMs, passes[p].CpuDurationMs);
                }

                recorder.RecordCounter("DrawCalls", renderer.DrawCallsLastFrame);
                recorder.RecordCounter("Barriers", renderer.RenderGraphBarriersLastFrame);
                recorder.RecordCounter("ManagedAllocBytes", allocated);
                recorder.RecordCounter("Gen0Collections", GC.CollectionCount(0));
                recorder.RecordCounter("Gen1Collections", GC.CollectionCount(1));
                recorder.RecordCounter("Gen2Collections", GC.CollectionCount(2));
                if (i > 0)
                {
                    RecordUploads(recorder, rhi, i - 1);
                }

                if (i >= rhi.FrameLatency)
                {
                    RecordGpuPasses(recorder, rhi, i - rhi.FrameLatency);
                }
            }
        }
        ulong uploadBytes = rhi.LastFrameUploadBytes;
        rhi.WaitIdle();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        Array.Sort(gpuSamples);
        int p99Idx = System.Math.Clamp((int)System.Math.Ceiling(MeasuredFrames * 0.99) - 1, 0, MeasuredFrames - 1);
        metrics = new BenchmarkWindowMetrics
        {
            AvgFenceWaitMs = fenceWaitSum / MeasuredFrames,
            AvgGpuMs = gpuSum / MeasuredFrames,
            P99GpuMs = gpuSamples[p99Idx],
            MaxGpuMs = gpuSamples[MeasuredFrames - 1],
            MaxDrawsDropped = maxDrawsDropped,
            MaxSkinnedDrawsDropped = maxSkinnedDropped,
            LastFrameUploadBytes = uploadBytes,
            AllocatedBytes = procAlloc
        };
        return recorder;
    }

    internal static void CompleteTrace(IAibouHost host, IRHIDevice rhi, PerfettoTraceRecorder recorder, string path)
    {
        // Timestamp readback is delayed by the device's frame latency; drain the outstanding slots.
        for (int i = 60; i < 60 + rhi.FrameLatency; i++)
        {
            host.RunFrames(1, 1.0 / 60.0);
            if (i == 60)
            {
                RecordUploads(recorder, rhi, 59);
            }

            RecordGpuPasses(recorder, rhi, i - rhi.FrameLatency);
        }
        recorder.WriteJson(path);
        Console.WriteLine($"Perfetto trace: {path}");
    }

    private static void RecordUploads(PerfettoTraceRecorder recorder, IRHIDevice rhi, int frame)
    {
        recorder.BeginFrame(frame * FrameStepMs);
        recorder.RecordCounter("UploadMB", rhi.LastFrameUploadBytes / (1024.0 * 1024.0));
    }

    private static void RecordGpuPasses(PerfettoTraceRecorder recorder, IRHIDevice rhi, int frame)
    {
        recorder.BeginFrame(frame * FrameStepMs);
        ReadOnlySpan<GpuPassTiming> passes = rhi.GetLastGpuPassTimings();
        for (int p = 0; p < passes.Length; p++)
        {
            recorder.RecordGpuSpan(passes[p].Name, passes[p].StartMs, passes[p].DurationMs);
        }
    }

    internal static void Print(RendererSubsystem renderer, ulong uploadBytes)
    {
        Console.WriteLine("  Per-pass (latest CPU frame / last completed GPU frame):");
        Console.WriteLine($"  {"Pass",-32} {"CPU ms",8} {"GPU ms",8}  Visual Bar");
        ReadOnlySpan<RenderPassProfileEntry> passes = renderer.LastPassProfiles;
        for (int i = 0; i < passes.Length; i++)
        {
            ref readonly RenderPassProfileEntry pass = ref passes[i];
            int bars = System.Math.Clamp((int)System.Math.Round(pass.GpuDurationMs * 3), 0, 40);
            Console.WriteLine($"  {pass.PassName,-32} {pass.CpuDurationMs,8:F3} {pass.GpuDurationMs,8:F3}  {new string('#', bars)}");
        }
        Console.WriteLine($"  Upload: {uploadBytes / (1024.0 * 1024.0):F3} MB/frame");
    }
}
