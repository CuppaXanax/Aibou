using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace HeadLab;

sealed class ResolvePass : IRenderPass, IDisposable
{
    readonly IRhiDevice device;
    readonly RhiPipelineHandle pipeline;
    RenderGraphResourceId source, target;

    public string Name => "Head comparison SSAA";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public RenderPassScope Scope => RenderPassScope.AfterViews;
    public int Order => 0;

    public ResolvePass(IRhiDevice device, IShaderCompiler compiler)
    {
        this.device = device;
        pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Resolve.Module, Resolve.Pass, desc => desc with
        {
            VertexLayout = [],
            ColorTargetFormats = [device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            DebugName = Name
        });
    }

    public void Setup(RenderGraphBuilder builder)
    {
        source = builder.FindTexture(StudyPass.ColorTarget);
        target = builder.FindTexture("BackBuffer");
        builder.UseTexture(source, RhiResourceState.ShaderResource);
        builder.UseTexture(target, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        cmd.SetRenderTargets([context.GetTexture(target)]);
        cmd.SetViewport(new RhiViewport(0, 0, Program.Size * 3, Program.Size));
        cmd.SetScissor(new RhiScissorRect(0, 0, Program.Size * 3, Program.Size));
        cmd.SetPipeline(pipeline);
        Resolve.Bindings.SetSource(cmd, context.GetTexture(source));
        cmd.DrawInstanced(3);
    }

    public void Dispose() => device.DestroyPipeline(pipeline);
}

[AibouShader("LabResolve")]
internal static partial class Resolve
{
    [ShaderBinding(1, 0)]
    static GpuTexture2D<Float4> Source;

    [ShaderBinding(2, 0)]
    static GpuSampler LinearClamp;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Varyings o;
        o.Position = new Float4(uv * new Float2(2f, -2f) + new Float2(-1f, 1f), 0f, 1f);
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 PS(Varyings input)
    {
        UInt2 size = Source.GetDimensions(0);
        Float2 center = input.Position.xy * 2f;
        float panel = (float)size.y;
        float left = Floor(center.x / panel) * panel;
        // Four bilinear taps give separable 1:3:3:1 weights. Never filter across panel boundaries.
        Float2 lo = Max(center - new Float2(.75f), new Float2(left + .5f, .5f));
        Float2 hi = Min(center + new Float2(.75f), new Float2(left + panel - .5f, panel - .5f));
        Float2 dimensions = new Float2(size.x, size.y);
        return .25f * (Source.SampleLevel(LinearClamp, lo / dimensions, 0f)
            + Source.SampleLevel(LinearClamp, new Float2(lo.x, hi.y) / dimensions, 0f)
            + Source.SampleLevel(LinearClamp, new Float2(hi.x, lo.y) / dimensions, 0f)
            + Source.SampleLevel(LinearClamp, hi / dimensions, 0f));
    }
}
