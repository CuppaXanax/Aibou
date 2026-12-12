using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Benchmarks;

/// <summary>Collects optional per-frame trace events and prints the final per-pass breakdown.</summary>
internal static class BenchmarkPassReport
{
    private const double FrameStepMs = 1000.0 / 60.0;

    internal static PerfettoTraceRecorder? RunFrames(IAibouHost host, RendererSubsystem renderer, IRhiDevice rhi, string? tracePath)
    {
        if (tracePath is null)
        {
            host.RunFrames(60, 1.0 / 60.0);
            return null;
        }

        var recorder = new PerfettoTraceRecorder();
        for (int i = 0; i < 60; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(1, 1.0 / 60.0);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            recorder.BeginFrame(i * FrameStepMs);
            ReadOnlySpan<RenderPassProfileEntry> passes = renderer.LastPassProfiles;
            for (int p = 0; p < passes.Length; p++)
                recorder.RecordCpuSpan(passes[p].PassName, passes[p].CpuStartMs, passes[p].CpuDurationMs);
            recorder.RecordCounter("DrawCalls", renderer.DrawCallsLastFrame);
            recorder.RecordCounter("Barriers", renderer.RenderGraphBarriersLastFrame);
            recorder.RecordCounter("ManagedAllocBytes", allocated);
            recorder.RecordCounter("Gen0Collections", GC.CollectionCount(0));
            recorder.RecordCounter("Gen1Collections", GC.CollectionCount(1));
            recorder.RecordCounter("Gen2Collections", GC.CollectionCount(2));
            if (i > 0) RecordUploads(recorder, rhi, i - 1);
            if (i >= rhi.FrameLatency) RecordGpuPasses(recorder, rhi, i - rhi.FrameLatency);
        }

        return recorder;
    }

    internal static void CompleteTrace(IAibouHost host, IRhiDevice rhi, PerfettoTraceRecorder recorder, string path)
    {
        // Timestamp readback is delayed by the device's frame latency; drain the outstanding slots.
        for (int i = 60; i < 60 + rhi.FrameLatency; i++)
        {
            host.RunFrames(1, 1.0 / 60.0);
            if (i == 60) RecordUploads(recorder, rhi, 59);
            RecordGpuPasses(recorder, rhi, i - rhi.FrameLatency);
        }
        recorder.WriteJson(path);
        Console.WriteLine($"Perfetto trace: {path}");
    }

    private static void RecordUploads(PerfettoTraceRecorder recorder, IRhiDevice rhi, int frame)
    {
        recorder.BeginFrame(frame * FrameStepMs);
        recorder.RecordCounter("UploadMB", rhi.LastFrameUploadBytes / (1024.0 * 1024.0));
    }

    private static void RecordGpuPasses(PerfettoTraceRecorder recorder, IRhiDevice rhi, int frame)
    {
        recorder.BeginFrame(frame * FrameStepMs);
        ReadOnlySpan<GpuPassTiming> passes = rhi.GetLastGpuPassTimings();
        for (int p = 0; p < passes.Length; p++)
            recorder.RecordGpuSpan(passes[p].Name, passes[p].StartMs, passes[p].DurationMs);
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
