using System.Text.Json;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;

namespace Aibou.GameTest.Rendering;

/// <summary>Fixed-capacity renderer measurement window. Record after each frame; export off the hot path.</summary>
public sealed class GameTestRenderProfile
{
    private readonly RendererSubsystem _renderer;
    private readonly string _scenario;
    private readonly Frame[] _frames;
    private readonly RenderPassProfileEntry[] _passes;
    private readonly int _passLimit;
    private readonly uint _width;
    private readonly uint _height;

    private readonly record struct Frame(ulong Index, double Cpu, double Gpu, long Allocated, long Misses,
        long Draws, int Dropped, long Assets, uint RenderWidth, uint RenderHeight, int PassCount);

    /// <summary>Creates a measurement window. Identify the scene, device and quality settings in the scenario.</summary>
    public GameTestRenderProfile(RendererSubsystem renderer, string scenario, int frames = 120, int maxPassesPerFrame = 256)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentException.ThrowIfNullOrWhiteSpace(scenario);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPassesPerFrame);
        _renderer = renderer;
        _scenario = scenario;
        _width = renderer.Options.Width;
        _height = renderer.Options.Height;
        _passLimit = maxPassesPerFrame;
        _passes = new RenderPassProfileEntry[checked(frames * maxPassesPerFrame)];
        _frames = new Frame[frames];
    }

    /// <summary>Number of frames recorded so far.</summary>
    public int FrameCount { get; private set; }

    /// <summary>Records one completed frame. Rejects gaps, duplicates, resizes and truncated samples.</summary>
    public void RecordFrame()
    {
        ulong index = _renderer.RhiDevice.CurrentFrameIndex;
        RendererOptions options = _renderer.Options;
        RendererMetrics metrics = _renderer.RendererMetrics;
        ReadOnlySpan<RenderPassProfileEntry> passes = _renderer.LastPassProfiles;
        if (FrameCount == _frames.Length || passes.Length > _passLimit)
        {
            throw new InvalidOperationException("The render profile frame or pass capacity was exceeded.");
        }
        if (options.Width != _width || options.Height != _height || metrics.CpuFrameMilliseconds <= 0 ||
            (FrameCount > 0 && index != _frames[FrameCount - 1].Index + 1))
        {
            throw new InvalidOperationException("Record consecutive completed frames at a fixed output size.");
        }
        passes.CopyTo(_passes.AsSpan(FrameCount * _passLimit));
        _frames[FrameCount++] = new Frame(index, metrics.CpuFrameMilliseconds, metrics.GpuFrameMilliseconds,
            metrics.ManagedAllocatedBytesLastFrame, metrics.PipelineMissesLastFrame, metrics.DrawCallsLastFrame,
            _renderer.DrawsDroppedLastFrame, metrics.GpuAssetResidentBytes, options.RenderWidth, options.RenderHeight, passes.Length);
    }

    /// <summary>Exports a complete window as JSON for Compare-RenderProfiles.cs. GPU observations can lag CPU frames.</summary>
    public void WriteJson(string path)
    {
        if (FrameCount != _frames.Length)
        {
            throw new InvalidOperationException("Finish recording the measurement window before exporting.");
        }
        using var file = File.Create(path);
        using var writer = new Utf8JsonWriter(file);
        writer.WriteStartObject();
        writer.WriteNumber("version", 1);
        writer.WriteString("scenario", _scenario);
        writer.WriteString("backend", _renderer.RhiDevice.BackendName);
        writer.WriteNumber("width", _width);
        writer.WriteNumber("height", _height);
        writer.WriteStartArray("frames");
        for (int i = 0; i < FrameCount; i++)
        {
            Frame frame = _frames[i];
            writer.WriteStartObject();
            writer.WriteNumber("index", frame.Index);
            writer.WriteNumber("cpu.ms", frame.Cpu);
            writer.WriteNumber("gpu.ms", frame.Gpu);
            writer.WriteNumber("allocated.bytes", frame.Allocated);
            writer.WriteNumber("pipeline.misses", frame.Misses);
            writer.WriteNumber("draws", frame.Draws);
            writer.WriteNumber("dropped", frame.Dropped);
            writer.WriteNumber("assets.bytes", frame.Assets);
            writer.WriteNumber("render.width", frame.RenderWidth);
            writer.WriteNumber("render.height", frame.RenderHeight);
            foreach (ref readonly var pass in _passes.AsSpan(i * _passLimit, frame.PassCount))
            {
                string key = FormattableString.Invariant($"{pass.Queue}/{pass.ViewIndex}/{pass.PassIndex}/{pass.PassName}");
                writer.WriteNumber($"cpu.ms/{key}", pass.CpuDurationMs);
                if (pass.HasGpuTiming)
                {
                    writer.WriteNumber($"gpu.ms/{key}", pass.GpuDurationMs);
                }
                else
                {
                    writer.WriteNull($"gpu.ms/{key}");
                }
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
