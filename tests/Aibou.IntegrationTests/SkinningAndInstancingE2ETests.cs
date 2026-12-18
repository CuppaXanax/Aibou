using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class SkinningAndInstancingE2ETests
{
    private sealed class SyntheticVrmProvider : IContentProvider
    {
        public string Name => "SyntheticVrm";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar()));
    }

    private static (IAibouHost Host, RendererSubsystem Renderer, IContentManager Content, AnimationSubsystem Anim)
        CreateTestHost(bool enableComputeSkinCache)
    {
        var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.ShadowMapSize = 256;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableComputeSkinCache = enableComputeSkinCache;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var anim = host.Services.GetRequiredService<AnimationSubsystem>();
        return (host, renderer, content, anim);
    }

    [Fact]
    public async Task InstancedSkinnedDraws_CollapseDrawCallsAndRenderZeroAlloc()
    {
        var (host, renderer, content, anim) = CreateTestHost(enableComputeSkinCache: false);
        using (host)
        {
            var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
            Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);

            const int characterCount = 16;
            for (int i = 0; i < characterCount; i++)
            {
                DeformationHandle deform = anim.CreateInstance(model!.Skeleton, morphTargetCount: 1);
                anim.PlayClip(deform, model.Animations[0], loop: true);
                float x = (i % 4 - 1.5f) * 1.5f;
                float z = (i / 4 - 1.5f) * 1.5f;
                renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], Matrix4x4.CreateTranslation(x, 0f, z), deformation: deform);
            }

            renderer.Scene.Camera.Position = new Vector3(0f, 2f, 10f);
            renderer.Scene.Camera.Target = Vector3.Zero;

            // Warmup
            host.RunFrames(6);

            Assert.Equal(characterCount, renderer.UniqueSkinnedPalettesLastFrame);
            // 16 skinned characters across DepthPre + 4x CSM + Main + Outline (~112 unbatched draws) must collapse to <= 16 total draws!
            Assert.True(renderer.DrawCallsLastFrame <= 16,
                $"Expected instanced skinned batching to collapse 16 characters to <= 16 total draws, got {renderer.DrawCallsLastFrame}");

            long before = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(10);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }

    [Fact]
    public async Task ComputeSkinCache_PreSkinsMeshesOncePerFrame_ZeroAlloc()
    {
        var (host, renderer, content, anim) = CreateTestHost(enableComputeSkinCache: true);
        using (host)
        {
            var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
            Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);
            Assert.True(content.TryGetMesh(model!.Meshes[0], out var mesh) && mesh is not null);

            const int characterCount = 4;
            for (int i = 0; i < characterCount; i++)
            {
                DeformationHandle deform = anim.CreateInstance(model.Skeleton, morphTargetCount: 1);
                anim.PlayClip(deform, model.Animations[0], loop: true);
                renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], Matrix4x4.CreateTranslation((i - 1.5f) * 1.5f, 0f, 0f), deformation: deform);
            }

            renderer.Scene.Camera.Position = new Vector3(0f, 1.5f, 6f);
            renderer.Scene.Camera.Target = Vector3.Zero;

            // Warmup
            host.RunFrames(6);

            Assert.Equal(characterCount, renderer.SkinCacheMeshesLastFrame);
            Assert.Equal((uint)(characterCount * mesh!.Vertices.Length), renderer.SkinCacheVerticesLastFrame);

            long before = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(10);
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
