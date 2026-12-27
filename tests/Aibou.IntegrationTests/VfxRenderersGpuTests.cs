using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Vfx;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class VfxRenderersGpuTests
{
    [Fact]
    public void StandardRendererDrawsRibbonAndSceneLitMeshParticles()
    {
        var pass = new VfxRenderPass();
        using var host = MaterialShaderE2ETests.CreateWarpHost(options => options.UseVfx(pass));
        host.Start();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        var compiler = new DxcShaderCompiler();
        RhiPipelineHandle simulate = ShaderPipelineFactory.CreateCompute(device, compiler,
            VfxRenderPassIdentity.Module, VfxRenderPassIdentity.Pass);
        RhiPipelineHandle collision = ShaderPipelineFactory.CreateCompute(device, compiler,
            VfxShaders.SceneDepthCollision, VfxShaders.SceneDepthCollisionPass);
        RhiPipelineHandle ribbon = CreateGraphics(device, compiler, VfxShaders.Ribbons, VfxShaders.RibbonPass);
        RhiPipelineHandle meshParticles = CreateGraphics(device, compiler,
            VfxShaders.LitMeshParticles, VfxShaders.LitMeshParticlePass);
        var initial = new[]
        {
            new VfxParticle
            {
                Position = new Vector3(0f, 0f, 0f),
                Velocity = Vector3.UnitY,
                Lifetime = 5f,
                Color = Vector4.One,
                Size = 0.2f,
                Alive = 1
            }
        };
        using var pool = new GpuParticlePool(device, initial);
        VfxMeshVertex[] vertices =
        [
            new() { Position = new Vector3(-0.5f, 0f, 0f), Normal = Vector3.UnitZ },
            new() { Position = new Vector3(0.5f, 0f, 0f), Normal = Vector3.UnitZ },
            new() { Position = new Vector3(0f, 1f, 0f), Normal = Vector3.UnitZ }
        ];
        using var mesh = new GpuVfxMesh(device, vertices, [0u, 1u, 2u]);
        var trail = new RibbonTrail(capacity: 4);
        trail.PushPoint(new Vector3(-1f, 0f, 0f));
        trail.PushPoint(new Vector3(1f, 0f, 0f));
        using var ribbonRenderer = new VfxRibbonRenderer(device, maxPoints: 4);
        var meshRenderer = new VfxMeshParticleRenderer { Metallic = 0.25f, Roughness = 0.4f };
        pass.AddParticles(pool, simulate, depthCollision: collision, collision: new VfxDepthCollisionSettings
        {
            Restitution = 0.6f,
            Friction = 0.2f,
            SurfaceThickness = 0.01f
        });
        pass.AddRibbon(trail, ribbonRenderer, ribbon);
        pass.AddMeshParticles(pool, mesh, meshRenderer, meshParticles);

        try
        {
            host.RunFrames(1);
            Assert.Contains(pass, host.Services.GetRequiredService<RendererSubsystem>().RenderGraphPasses);
        }
        finally
        {
            device.WaitIdle();
            device.DestroyPipeline(meshParticles);
            device.DestroyPipeline(ribbon);
            device.DestroyPipeline(collision);
            device.DestroyPipeline(simulate);
        }
    }

    private static RhiPipelineHandle CreateGraphics(IRhiDevice device, DxcShaderCompiler compiler,
        GeneratedShaderModule module, ShaderProgramReference pass) =>
        ShaderPipelineFactory.CreateGraphics(device, compiler, module, pass, state => state with
        {
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.PremultipliedAlpha
        });
}

[AibouVfx("VfxRenderPassIdentity")]
internal static partial class VfxRenderPassIdentity
{
    private static VfxPoint Update(VfxPoint particle, VfxFrame frame, uint slot) => particle;
}
