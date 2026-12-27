using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.World;
using Aibou.World.Components;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class FullStackE2ETests
{
    [Fact]
    public async Task FullStack_WorldAnimationAndD3D12Rendering_ZeroSteadyStateAllocations()
    {
        var profiler = new FrameProfiler(256);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
            })
            .AddContentSystem()
            .AddContentProvider(_ => new InMemoryAssetProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .AddWorld()
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
        var root = world.SpawnActor("Root");
        root.Position = new Vector3(0f, 0f, 0f);

        var child = world.SpawnActor("AvatarChild");
        child.SetParent(root);
        child.Position = new Vector3(0f, 0.2f, 0f);
        world.BindModelAnimation(child.Entity, modelHandle);
        child.Set(RenderModelData.Create(modelHandle));

        var cam = world.Spawn("MainCam");
        cam.Position = new Vector3(0f, 0.4f, 2.2f);
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 0.2f, 0f)));

        host.RunFrames(25);
        profiler.Reset();
        host.RunFrames(60);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);

        // Verify non-empty rendered pixels on the GPU backbuffer
        byte[] rgba = new byte[320 * 180 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint w, out uint h));
        Assert.Equal(320u, w);
        Assert.Equal(180u, h);
        long nonZero = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 5 || rgba[i + 1] > 5 || rgba[i + 2] > 5)
            {
                nonZero++;
            }
        }
        Assert.True(nonZero > 1000);
    }

    [Fact]
    public async Task RealVrmSample_SeedSan_LoadsAndRendersEndToEndWhenPresent()
    {
        string? seedSanPath = TryFindRepoAsset("Seed-san.vrm");
        if (seedSanPath is null)
        {
            return;
        }

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = 320;
                o.InitialHeight = 180;
            })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath)!; })
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 320;
                o.Height = 180;
            })
            .AddWorld()
            .AddWorldRendering()
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var handle = await content.LoadModelAsync(seedSanPath);
        Assert.True(content.TryGetModel(handle, out var model) && model is not null);
        Assert.True(model!.Primitives.Length >= 15);
        Assert.True(model.Materials.Length >= 10);

        var avatar = world.Spawn("Seed-san");
        avatar.Set(RenderModelData.Create(handle, lodBias: 0.25f));

        var cam = world.Spawn("Cam");
        cam.Position = model.Bounds.Center + new Vector3(0, 0.2f, 2.5f);
        cam.Set(CameraData.CreatePrimary(model.Bounds.Center));

        host.RunFrames(5);

        byte[] rgba = new byte[320 * 180 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint w, out uint h));
        Assert.Equal(320u, w);
        Assert.Equal(180u, h);
    }

    private static string? TryFindRepoAsset(string fileName)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "assets", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private sealed class InMemoryAssetProvider : IContentProvider
    {
        public string Name => "InMemoryTest";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar(), writable: false));
    }
}
