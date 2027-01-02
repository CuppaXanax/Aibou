using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Avalonia.Rhi;
using Aibou.RHI;
using Aibou.Shaders;
using Aibou.ShaderToy.Compiler;
using Avalonia;

namespace Aibou.ShaderToy;

internal sealed record PreparedShader(ShaderCompilation Document, RHIGraphicsPipelineDesc?[] Passes)
{
    public static PreparedShader Prepare(ShaderCompilation document, IShaderCompiler compiler, RHIShaderTarget target,
        CancellationToken cancellation)
    {
        var passes = new RHIGraphicsPipelineDesc?[5];
        if (!document.Success)
        {
            return new(document, passes);
        }
        var contract = document.ReadContract();
        ReadOnlyMemory<byte> Compile(ShaderEntry entry, ShaderStage stage)
        {
            cancellation.ThrowIfCancellationRequested();
            var request = new ShaderCompileRequest("ShaderToy", target.IsWgsl ? entry.Wgsl : entry.Hlsl,
                entry.Name, stage, TargetProfile: target.Profile);
            return compiler.Compile(request).Bytecode;
        }
        var vertex = document.Entries.Single(static entry => entry.Name == "MainVS");
        var vs = Compile(vertex, ShaderStage.Vertex);
        foreach (var pixel in document.Entries.Where(static entry => entry.Name != "MainVS"))
        {
            int slot = pixel.Name switch
            {
                "BufferAPS" => 0,
                "BufferBPS" => 1,
                "BufferCPS" => 2,
                "BufferDPS" => 3,
                "ImagePS" => 4,
                _ => throw new InvalidOperationException("Unsupported pass " + pixel.Name)
            };
            passes[slot] = new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs,
                PixelShaderBytecode = Compile(pixel, ShaderStage.Pixel),
                VertexEntryPoint = vertex.Name,
                PixelEntryPoint = pixel.Name,
                ShaderLayout = ShaderResourceLayout.Link(contract,
                    [new(vertex.Name, ShaderStageKind.Vertex), new(pixel.Name, ShaderStageKind.Pixel)]),
                CullMode = RHICullMode.None,
                DepthMode = RHIDepthMode.Disabled,
                DepthTargetFormat = RHIFormat.Unknown,
                ColorTargetFormats = [slot == 4 ? RHIFormat.R8G8B8A8_UNorm : RHIFormat.R16G16B16A16_Float],
                DebugName = pixel.Name
            };
        }
        return new(document, passes);
    }
}

/// <summary>A candidate owns all five pipelines until publication or rollback. RHI destroys defer
/// native release until the consuming frame retires (WebGPU retains submitted resources).</summary>
internal sealed class LiveShader : IDisposable
{
    private readonly IRHIDevice _device;
    private readonly RHIPipelineHandle[] _handles = new RHIPipelineHandle[5];
    private readonly RHIShaderBinding[][] _bindings = new RHIShaderBinding[5][];
    private readonly RHITextureHandle[] _history = new RHITextureHandle[8];
    private readonly float[] _constants;
    private PixelSize _size;
    private int _read;
    private bool _disposed;

    public LiveShader(IRHIDevice device, PreparedShader prepared)
    {
        _device = device;
        Document = prepared.Document;
        _constants = new float[ShaderCompilerService.BuiltinBytes / 4 + Document.Parameters.Length * 4];
        foreach (var parameter in Document.Parameters)
        {
            parameter.Initial.CopyTo(_constants, parameter.ByteOffset / 4);
        }
        try
        {
            for (int i = 0; i < _handles.Length; i++)
            {
                if (prepared.Passes[i] is { } pass)
                {
                    _bindings[i] = pass.ShaderLayout!.Bindings.ToArray();
                    _handles[i] = device.CreateGraphicsPipeline(pass);
                    if (!_handles[i].IsValid)
                    {
                        throw new InvalidOperationException($"Failed to create {pass.DebugName}.");
                    }
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public ShaderCompilation Document { get; }
    public Span<float> Value(ShaderParameter parameter) => _constants.AsSpan(parameter.ByteOffset / 4, parameter.Initial.Length);

    public void Reset()
    {
        for (int i = 0; i < _history.Length; i++)
        {
            if (_history[i].IsValid)
            {
                _device.DestroyTexture(_history[i]);
                _history[i] = default;
            }
        }
        _size = default;
        _read = 0;
    }

    private void Resize(IRHICommandList commands, PixelSize size)
    {
        Reset();
        for (int i = 0; i < _history.Length; i++)
        {
            if (!_handles[i % 4].IsValid)
            {
                continue;
            }
            var texture = _device.CreateTexture(new((uint)size.Width, (uint)size.Height, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "ShaderToyFeedback"));
            _history[i] = texture;
            commands.SetRenderTargets([texture]);
            commands.ClearRenderTarget(texture, default);
            Transition(commands, texture, sampled: true);
        }
        _size = size;
    }

    private static void Transition(IRHICommandList commands, RHITextureHandle texture, bool sampled)
    {
        commands.ResourceBarrier([RHIResourceBarrier.Transition(texture,
            sampled ? RHIResourceState.RenderTarget : RHIResourceState.ShaderResource,
            sampled ? RHIResourceState.ShaderResource : RHIResourceState.RenderTarget)]);
    }

    public void Render(IRHICommandList commands, RHITextureHandle target, PixelSize size, Playback clock)
    {
        bool advance = _size != size || clock.AdvanceHistory;
        if (size != _size)
        {
            Resize(commands, size);
        }
        clock.Write(_constants, size);
        int write = advance ? 4 - _read : _read;
        for (int i = advance ? 0 : 4; i < _handles.Length; i++)
        {
            if (!_handles[i].IsValid)
            {
                continue;
            }
            var output = i == 4 ? target : _history[write + i];
            if (i < 4)
            {
                Transition(commands, output, sampled: false);
            }
            commands.SetRenderTargets([output]);
            commands.SetViewport(new RHIViewport(0, 0, size.Width, size.Height));
            commands.SetScissor(new RHIScissorRect(0, 0, size.Width, size.Height));
            commands.SetPipeline(_handles[i]);
            foreach (var binding in _bindings[i])
            {
                if (binding.Kind == RHIBindingKind.UniformBuffer)
                {
                    commands.SetShaderConstants(binding.Group, binding.Binding, MemoryMarshal.Cast<float, uint>(_constants));
                }
                else if (binding.Kind == RHIBindingKind.Sampler)
                {
                    commands.SetShaderSampler(binding.Group, binding.Binding, binding.SamplerType);
                }
                else
                {
                    int slot = (int)binding.Binding;
                    var input = slot switch
                    {
                        4 => clock.Noise,
                        5 => clock.Picture,
                        _ => _history[(slot < i ? write : _read) + slot]
                    };
                    commands.SetShaderTexture(binding.Group, binding.Binding, input.IsValid ? input : clock.Black);
                }
            }
            commands.DrawInstanced(3);
            if (i < 4)
            {
                Transition(commands, output, sampled: true);
            }
        }
        _read = write;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Reset();
        foreach (var pipeline in _handles)
        {
            if (pipeline.IsValid)
            {
                _device.DestroyPipeline(pipeline);
            }
        }
    }
}

internal sealed class Playback : IRhiViewportSource, IDisposable
{
    private readonly IRHIDevice _device;
    private long _previous;
    private double _seconds;
    private uint _frame;
    private bool _step;
    private bool _initial = true;
    private bool _dirty = true;
    private bool _disposed;
    public LiveShader? Shader { get; private set; }
    public bool Paused { get; set; }
    public float Speed { get; set; } = 1;
    public Vector2 Mouse { get; set; }
    public Vector2 Press { get; set; }
    public uint Buttons { get; set; }
    public RHITextureHandle Noise { get; }
    public RHITextureHandle Black { get; }
    public RHITextureHandle Picture { get; private set; }

    public Playback(IRHIDevice device)
    {
        _device = device;
        try
        {
            Black = Upload([0, 0, 0, 0], 1, 1);
            var pixels = new byte[256 * 256 * 4];
            new Random(1234).NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
            Noise = Upload(pixels, 256, 256);
            Picture = Black;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private RHITextureHandle Upload(ReadOnlySpan<byte> pixels, uint width, uint height)
    {
        var texture = _device.CreateTexture(new(width, height, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
        try
        {
            _device.UploadTexture2D(texture, pixels, width, height);
            return texture;
        }
        catch
        {
            _device.DestroyTexture(texture);
            throw;
        }
    }

    public void SetPicture(ReadOnlySpan<byte> pixels, uint width, uint height)
    {
        var old = Picture;
        Picture = Upload(pixels, width, height);
        if (old != Black)
        {
            _device.DestroyTexture(old);
        }
        Invalidate();
    }

    public void Publish(LiveShader shader)
    {
        var old = Shader;
        Shader = shader;
        old?.Dispose();
        Seek(0);
    }

    public void Seek(double seconds)
    {
        _seconds = Math.Max(0, seconds);
        _initial = true;
        _frame = 0;
        _previous = 0;
        Shader?.Reset();
        Invalidate();
    }

    public void Invalidate() => _dirty = true;
    public void Step()
    {
        Paused = true;
        _step = true;
    }
    public double Seconds => _seconds;
    public bool AdvanceHistory => !Paused || _step || _initial;
    public bool NeedsFrame => Shader is not null && (!Paused || _dirty || _step);
    public void Draw(IRHICommandList commands, RHITextureHandle target, PixelSize size)
    {
        if (Shader is { } shader)
        {
            shader.Render(commands, target, size, this);
        }
        else
        {
            commands.SetRenderTargets([target]);
            commands.ClearRenderTarget(target, default);
        }
    }

    public void Write(Span<float> data, PixelSize size)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = _previous == 0 ? 0 : Stopwatch.GetElapsedTime(_previous, now).TotalSeconds;
        _previous = now;
        double delta = Paused ? 0 : Math.Min(0.1, elapsed) * Speed;
        if (_step)
        {
            delta = 1d / 60;
            _step = false;
        }
        _seconds += delta;
        _initial = false;
        _dirty = false;
        var date = DateTime.Now;
        data[0] = size.Width;
        data[1] = size.Height;
        data[2] = (float)_seconds;
        data[3] = (float)delta;
        data[4] = BitConverter.UInt32BitsToSingle(_frame);
        data[5] = BitConverter.UInt32BitsToSingle(Buttons);
        data[6] = Mouse.X * size.Width;
        data[7] = Mouse.Y * size.Height;
        data[8] = Buttons == 0 ? 0 : (Mouse.X - Press.X) * size.Width;
        data[9] = Buttons == 0 ? 0 : (Mouse.Y - Press.Y) * size.Height;
        data[10] = Press.X * size.Width;
        data[11] = Press.Y * size.Height;
        data[12] = date.Year;
        data[13] = date.Month;
        data[14] = date.Day;
        data[15] = (float)date.TimeOfDay.TotalSeconds;
        data[16] = 1f / size.Width;
        data[17] = 1f / size.Height;
        data[18] = (float)size.Width / size.Height;
        data[19] = Speed;
        if (!Paused || delta != 0)
        {
            _frame++;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Shader?.Dispose();
        if (Picture.IsValid && Picture != Black)
        {
            _device.DestroyTexture(Picture);
        }
        if (Noise.IsValid)
        {
            _device.DestroyTexture(Noise);
        }
        if (Black.IsValid)
        {
            _device.DestroyTexture(Black);
        }
    }
}
