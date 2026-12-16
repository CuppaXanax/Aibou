using System.Diagnostics.Metrics;
using System.Diagnostics.CodeAnalysis;

namespace Aibou.Rendering;

/// <summary>Per-renderer frame and GPU resource metrics.</summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "RendererSubsystem owns this meter and disposes it when the host shuts down.")]
public sealed class RendererMetrics
{
    private readonly Meter _meter;
    private readonly KeyValuePair<string, object?>[] _tags;
    private readonly Histogram<double> _cpuFrameTime;
    private readonly Histogram<double> _gpuFrameTime;
    private readonly Histogram<long> _managedAllocations;
    private readonly Counter<long> _drawCalls;
    private readonly Counter<long> _pipelineMisses;
    private long _gpuResidentBytes;
    private long _gpuResidentResources;

    /// <summary>Gets the unique identifier used to distinguish renderer instances in metric tags.</summary>
    public string InstanceId { get; } = Guid.NewGuid().ToString("N");
    /// <summary>Gets the most recently completed frame's CPU time in milliseconds.</summary>
    public double CpuFrameMilliseconds { get; private set; }
    /// <summary>Gets the latest device frame timing in milliseconds, or zero when unavailable. GPU results can lag CPU frames.</summary>
    public double GpuFrameMilliseconds { get; private set; }
    /// <summary>Gets the most recently completed frame's managed allocation in bytes.</summary>
    public long ManagedAllocatedBytesLastFrame { get; private set; }
    /// <summary>Gets the most recently completed frame's pipeline cache misses.</summary>
    public long PipelineMissesLastFrame { get; private set; }
    /// <summary>Gets the most recently completed frame's draw calls.</summary>
    public long DrawCallsLastFrame { get; private set; }
    /// <summary>Gets the most recently completed frame's visible scene entity count.</summary>
    public long EntitiesLastFrame { get; private set; }
    /// <summary>Gets the GPU bytes held by content meshes and textures.</summary>
    public long GpuAssetResidentBytes => Volatile.Read(ref _gpuResidentBytes);
    /// <summary>Gets the number of GPU resources owned by the content asset uploader.</summary>
    public long GpuAssetResidentResources => Volatile.Read(ref _gpuResidentResources);
    internal bool IsShutdown { get; private set; }

    internal RendererMetrics()
    {
        _tags = [new KeyValuePair<string, object?>("renderer.id", InstanceId)];
        _meter = new Meter("Aibou.Rendering", "1.0.0");
        _cpuFrameTime = _meter.CreateHistogram<double>("aibou.render.frame.cpu", "ms");
        _gpuFrameTime = _meter.CreateHistogram<double>("aibou.render.frame.gpu", "ms");
        _managedAllocations = _meter.CreateHistogram<long>("aibou.render.frame.allocations", "By");
        _drawCalls = _meter.CreateCounter<long>("aibou.render.draw.calls");
        _pipelineMisses = _meter.CreateCounter<long>("aibou.render.pipeline.cache_misses");
        _meter.CreateObservableGauge("aibou.render.assets.gpu.resident.bytes",
            () => new Measurement<long>(GpuAssetResidentBytes, _tags), "By");
        _meter.CreateObservableGauge("aibou.render.assets.gpu.resident.resources",
            () => new Measurement<long>(GpuAssetResidentResources, _tags));
        _meter.CreateObservableGauge("aibou.render.entities.active",
            () => new Measurement<long>(EntitiesLastFrame, _tags));
    }

    internal void UpdateGpuResidency(long bytes, long resources)
    {
        Volatile.Write(ref _gpuResidentBytes, bytes);
        Volatile.Write(ref _gpuResidentResources, resources);
    }

    internal void RecordFrame(
        double cpuMilliseconds,
        double gpuMilliseconds,
        long allocatedBytes,
        long drawCalls,
        long pipelineMisses,
        long entities)
    {
        CpuFrameMilliseconds = cpuMilliseconds;
        GpuFrameMilliseconds = gpuMilliseconds;
        ManagedAllocatedBytesLastFrame = allocatedBytes;
        DrawCallsLastFrame = drawCalls;
        PipelineMissesLastFrame = pipelineMisses;
        EntitiesLastFrame = entities;
        _cpuFrameTime.Record(cpuMilliseconds, _tags);
        if (gpuMilliseconds > 0)
        {
            _gpuFrameTime.Record(gpuMilliseconds, _tags);
        }
        _managedAllocations.Record(allocatedBytes, _tags);
        if (drawCalls > 0)
        {
            _drawCalls.Add(drawCalls, _tags);
        }
        if (pipelineMisses > 0)
        {
            _pipelineMisses.Add(pipelineMisses, _tags);
        }
    }

    internal void Shutdown()
    {
        if (IsShutdown)
        {
            return;
        }
        _meter.Dispose();
        IsShutdown = true;
    }
}
