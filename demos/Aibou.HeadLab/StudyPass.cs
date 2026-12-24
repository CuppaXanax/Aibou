using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Samples.Materials;
using Aibou.Shaders;

namespace HeadLab;

sealed class StudyPass : IRenderPass, IDisposable
{
    internal const string ColorTarget = "LabSupersampled";
    const int PanelSize = 2 * Program.Size;
    readonly IRhiDevice device;
    readonly RhiPipelineHandle pipeline;
    readonly RhiBufferHandle original, rebuilt;
    readonly RhiTextureHandle atlas, prints;
    readonly uint sourceCount, fitCount, headOriginal, headRebuilt;
    readonly float roughness;
    RenderGraphResourceId target, depth;

    public string Name => "Head comparison";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public RenderPassScope Scope => RenderPassScope.AfterViews;
    public int Order => -1;

    public StudyPass(IRhiDevice device, IShaderCompiler compiler, Study study)
    {
        this.device = device;
        pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Studio.Module, Studio.Pass, desc => desc with
        {
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
            DepthTargetFormat = RhiFormat.D32_Float,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            CullMode = RhiCullMode.None,
            DebugName = Name
        });
        original = Upload(study.Original);
        rebuilt = Upload(study.Rebuilt);
        sourceCount = (uint)study.Original.Count / 3;
        fitCount = (uint)study.Rebuilt.Count / 3;
        headOriginal = study.HeadOriginal;
        headRebuilt = study.HeadRebuilt;
        roughness = study.Roughness;
        atlas = Texture(study.Atlas.Width, study.Atlas.Height, study.Atlas.RgbaPixels);
        prints = Texture(ClayPrints.Size, ClayPrints.Size, ClayPrints.Generate());
    }

    RhiBufferHandle Upload(List<Vector4> points)
    {
        var handle = device.CreateBuffer(new RhiBufferDesc((ulong)points.Count * 16, RhiBufferUsage.ShaderResource,
            RhiHeapType.Upload, StructureStrideBytes: 16));
        device.UploadBufferData<Vector4>(handle, CollectionsMarshal.AsSpan(points));
        return handle;
    }

    RhiTextureHandle Texture(uint width, uint height, byte[] rgba)
    {
        var handle = device.CreateTexture(new RhiTextureDesc(width, height, RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst));
        device.UploadTexture2D(handle, rgba, width, height);
        return handle;
    }

    public void Setup(RenderGraphBuilder builder)
    {
        target = builder.DeclareTransientTexture(ColorTarget, new RhiTextureDesc(
            PanelSize * 3, PanelSize, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource));
        depth = builder.DeclareTransientTexture("LabDepth", new RhiTextureDesc(
            PanelSize * 3, PanelSize, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil));
        builder.UseTexture(target, RhiResourceState.RenderTarget);
        builder.UseTexture(depth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext context)
    {
        var cmd = context.CommandList;
        var color = context.GetTexture(target);
        var z = context.GetTexture(depth);
        cmd.SetRenderTargets([color], z);
        cmd.ClearRenderTarget(color, new Color4(.248f, .323f, .348f));
        cmd.ClearDepthStencil(z, 1, 0);
        cmd.SetPipeline(pipeline);
        const int size = PanelSize;
        for (int i = 0; i < 3; i++)
        {
            cmd.SetViewport(new RhiViewport(i * size, 0, size, size));
            cmd.SetScissor(new RhiScissorRect(i * size, 0, (i + 1) * size, size));
            var settings = Studio.C;
            settings.Mode = new Float4(i == 2 ? Studio.C.Mode.x : 0, roughness, Studio.C.Mode.z, 0);
            Studio.Bindings.SetC(cmd, in settings);
            Studio.Bindings.SetPoints(cmd, i == 0 ? original : rebuilt);
            Studio.Bindings.SetAtlas(cmd, atlas);
            Studio.Bindings.SetPrints(cmd, prints);
            bool headOnly = settings.Focus.w > 0;
            uint count = i == 0 ? (headOnly ? headOriginal : sourceCount) : (headOnly ? headRebuilt : fitCount);
            cmd.DrawInstanced(count);
        }
    }

    public void Dispose()
    {
        device.DestroyPipeline(pipeline);
        device.DestroyTexture(atlas);
        device.DestroyTexture(prints);
        device.DestroyBuffer(original);
        device.DestroyBuffer(rebuilt);
    }
}
