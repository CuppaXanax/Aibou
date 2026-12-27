using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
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
    public void OpaqueGeometryOccludesTexturedSpritesAndRibbons()
    {
        var pass = new VfxRenderPass();
        using var host = MaterialShaderE2ETests.CreateWarpHost(options => options.UseVfx(pass));
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 4f), Vector3.Zero);

        var compiler = new DxcShaderCompiler();
        RhiPipelineHandle simulate = ShaderPipelineFactory.CreateCompute(device, compiler,
            VfxRenderPassIdentity.Module, VfxRenderPassIdentity.Pass);
        RhiPipelineHandle sprites = CreateGraphics(device, compiler, VfxShaders.Sprites, VfxShaders.SpritePass);
        RhiPipelineHandle ribbon = CreateGraphics(device, compiler, VfxShaders.Ribbons, VfxShaders.RibbonPass);
        RhiTextureHandle texture = device.CreateTexture(new RhiTextureDesc(1, 1,
            RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst));
        device.UploadTexture2D(texture, [255, 255, 255, 255], 1, 1);
        var initial = new[]
        {
            new VfxParticle
            {
                Position = Vector3.Zero,
                Lifetime = 5f,
                Color = new Vector4(1f, 0f, 0f, 1f),
                Size = 36f,
                Alive = 1
            }
        };
        using var pool = new GpuParticlePool(device, initial);
        var trail = new RibbonTrail(capacity: 4) { BaseColor = new Vector4(1f, 0f, 0f, 1f) };
        trail.PushPoint(new Vector3(-1f, 0f, 0f));
        trail.PushPoint(new Vector3(1f, 0f, 0f));
        using var ribbonRenderer = new VfxRibbonRenderer(device, 4);
        pass.AddParticles(pool, simulate, sprites, texture: texture);
        pass.AddRibbon(trail, ribbonRenderer, ribbon, texture: texture);

        try
        {
            host.RunFrames(1);
            device.WaitIdle();
            byte[] unobstructed = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
            var vfxPixel = MaterialShaderE2ETests.Pixel(unobstructed, width, (int)width / 2, (int)width / 2);
            Assert.True(vfxPixel.R > vfxPixel.G + 20, $"Expected visible red VFX before the occluder: {vfxPixel}.");

            ContentManager content = host.Services.GetRequiredService<ContentManager>();
            AssetHandle<AibouMesh> quad = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(3f, 3f));
            AssetHandle<AibouMaterial> green = content.RegisterMaterial(new AibouMaterial
            {
                Name = "VfxDepthOccluder",
                ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = new Vector4(0f, 1f, 0f, 1f),
                    [MaterialParameterNames.Emissive] = new Vector4(0f, 1f, 0f, 1f)
                }
            });
            renderer.Scene.AddInstance(quad, green, Matrix4x4.CreateTranslation(0f, 0f, 0.5f));
            host.RunFrames(1);
            device.WaitIdle();
            byte[] occluded = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out _);
            var occluderPixel = MaterialShaderE2ETests.Pixel(occluded, width, (int)width / 2, (int)width / 2);
            Assert.True(occluderPixel.G > occluderPixel.R + 20,
                $"Expected opaque green geometry to cover both red VFX renderers: {occluderPixel}.");
        }
        finally
        {
            device.WaitIdle();
            device.DestroyTexture(texture);
            device.DestroyPipeline(ribbon);
            device.DestroyPipeline(sprites);
            device.DestroyPipeline(simulate);
        }
    }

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
            DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
            DepthMode = RhiDepthMode.ReadOnlyLessEqual,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.PremultipliedAlpha
        });
}

[AibouVfx("VfxRenderPassIdentity")]
internal static partial class VfxRenderPassIdentity
{
    private static VfxPoint Update(VfxPoint particle, VfxFrame frame, uint slot) => particle;
}
