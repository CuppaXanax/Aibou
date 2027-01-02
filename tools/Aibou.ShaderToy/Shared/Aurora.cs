using System.Diagnostics;
using Aibou.Avalonia.Rhi;
using Aibou.RHI;
using Aibou.Shaders;
using Avalonia;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.ShaderToy;

[AibouShader("ShaderToyAurora", LogicalPath = "ShaderToy/Aurora")]
internal static partial class Aurora
{
    [ConstantBuffer, ShaderBinding(0, 0)]
    private static Parameters Frame;

    internal struct Parameters
    {
        public float Time;
        public float Aspect;
        public Float2 Padding;
    }

    internal struct Vertex
    {
        [SvPosition]
        public Float4 Position;
        public Float2 Uv;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static Vertex MainVS([SvVertexId] uint id)
    {
        Vertex vertex;
        vertex.Uv = new Float2((float)((id << 1) & 2u), (float)(id & 2u));
        vertex.Position = new Float4(vertex.Uv.x * 2f - 1f, 1f - vertex.Uv.y * 2f, 0f, 1f);
        return vertex;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 MainPS(Vertex input)
    {
        float x = (input.Uv.x - 0.5f) * Frame.Aspect;
        float y = input.Uv.y - 0.5f;
        float t = Frame.Time * 0.65f;
        Float3 color = new Float3(0.025f, 0.04f, 0.11f);
        for (int i = 0; i < 12; i++)
        {
            float k = (float)i / 12f;
            float phase = 4f * x + t + k * 2.6f;
            float wave = 0.19f * Sin(phase) + 0.09f * Cos(7f * x - t + k) + 0.18f * (k - 0.5f);
            float d = Abs(y - wave);
            float glow = 0.0012f / (0.002f + d) + 0.002f / (0.04f + d);
            color = color + new Float3(0.12f + k, 0.91f - k * 0.79f, 0.98f) * glow;
        }
        return new Float4(color.x, color.y, color.z, 1f);
    }
}

internal sealed class AuroraSource : IRhiViewportSource, IDisposable
{
    private readonly IRHIDevice _device;
    private readonly RHIPipelineHandle _pipeline;
    private readonly long _start = Stopwatch.GetTimestamp();

    public AuroraSource(IRHIDevice device, IShaderCompiler compiler)
    {
        _device = device;
        var module = Aurora.Module;
        var vertex = module.FindEntry(nameof(Aurora.MainVS)) ?? throw new InvalidOperationException();
        var pixel = module.FindEntry(nameof(Aurora.MainPS)) ?? throw new InvalidOperationException();
        var vs = ShaderEntryCompiler.CreateTypedCompileRequest(module, device.ShaderTarget, vertex, null, null, device);
        var ps = ShaderEntryCompiler.CreateTypedCompileRequest(module, device.ShaderTarget, pixel, null, null, device);
        _pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = compiler.Compile(vs).Bytecode,
            PixelShaderBytecode = compiler.Compile(ps).Bytecode,
            VertexEntryPoint = vs.EntryPoint,
            PixelEntryPoint = ps.EntryPoint,
            ShaderLayout = ShaderResourceLayout.Link(module.Contract!, [vertex, pixel]),
            CullMode = RHICullMode.None,
            DepthMode = RHIDepthMode.Disabled,
            DepthTargetFormat = RHIFormat.Unknown,
            DebugName = "Aurora"
        });
    }

    public void Draw(IRHICommandList commands, PixelSize size)
    {
        float seconds = (float)Stopwatch.GetElapsedTime(_start).TotalSeconds;
        commands.SetPipeline(_pipeline);
        commands.SetShaderConstants(0, 0,
            [BitConverter.SingleToUInt32Bits(seconds), BitConverter.SingleToUInt32Bits((float)size.Width / size.Height), 0, 0]);
        commands.DrawInstanced(3);
    }

    public void Dispose() => _device.DestroyPipeline(_pipeline);
}
