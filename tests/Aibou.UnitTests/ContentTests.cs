using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;
using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ContentTests
{
    [Fact]
    public async Task GltfAndVrmImporters_ProduceDecoupledRuntimeAssetsAndCookRoundTrip()
    {
        var importer = new GltfVrmAssetImporter();

        using var pbrStream = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pbrPkg = await importer.ImportModelAsync("test.glb", pbrStream);
        Assert.Single(pbrPkg.Meshes);
        Assert.Equal(3, pbrPkg.Meshes[0].Lods.Length);
        Assert.NotEmpty(pbrPkg.Meshes[0].Lods[0].Meshlets);
        Assert.Equal(MaterialShadingModel.PbrMetallicRoughness, pbrPkg.Materials[0].ShadingModel);

        // .aiboubin binary codec round-trip + bad magic rejection
        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteMesh(cooked, pbrPkg.Meshes[0]);
        cooked.Position = 0;
        AibouMesh decoded = AibouBinaryCodec.ReadMesh(cooked);
        Assert.Equal(pbrPkg.Meshes[0].Vertices.Length, decoded.Vertices.Length);
        Assert.Equal(pbrPkg.Meshes[0].Lods.Length, decoded.Lods.Length);

        using var badStream = new MemoryStream([0, 1, 2, 3, 4, 5, 6, 7]);
        Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMesh(badStream));

        using var vrmStream = new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
        var vrmPkg = await importer.ImportModelAsync("avatar.vrm", vrmStream);
        Assert.Equal(MaterialShadingModel.MToon, vrmPkg.Materials[0].ShadingModel);
        Assert.NotNull(vrmPkg.Skeleton);
        Assert.Equal(4, vrmPkg.Skeleton!.Joints.Length);
        Assert.True(vrmPkg.ExpressionMorphMap.ContainsKey("happy"));
        Assert.Single(vrmPkg.Animations);
    }

    [Fact]
    public async Task ContentManager_CachesAsyncLoadsAndEvictsLru()
    {
        using var host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddContentProvider(_ => new MemoryTestProvider())
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();

        var h1 = await content.LoadModelAsync("mem://a.glb");
        var h1Cached = await content.LoadModelAsync("mem://a.glb");
        Assert.Equal(h1, h1Cached);

        host.Tick(1.0 / 60.0);
        var h2 = await content.LoadModelAsync("mem://b.vrm");
        Assert.Equal(2, content.LoadedModelCount);
        Assert.True(content.TryGetModel(h2, out var m2) && m2 is not null);
        Assert.True(content.TryDequeueUpload(out _));

        int evicted = content.EvictUnused(targetBytesToFree: 1);
        Assert.True(evicted >= 1);
        Assert.True(content.LoadedModelCount < 2);
    }

    private sealed class MemoryTestProvider : IContentProvider
    {
        public string Name => "MemoryTest";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] bytes = uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)
                ? SampleAssetGenerator.GenerateVrm1HumanoidAvatar()
                : SampleAssetGenerator.GeneratePbrGltf2Glb();
            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }
}
