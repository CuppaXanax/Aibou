using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PakArchiveTests
{
    [Fact]
    public async Task AibouPakArchive_CompressesWithZstandardAndServesThroughContentManager()
    {
        byte[] pbrGlb = SampleAssetGenerator.GeneratePbrGltf2Glb();
        byte[] vrmBin = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();

        using var pakStream = new MemoryStream();
        AibouPakArchive.Create(pakStream,
        [
            ("models/gold.glb", pbrGlb),
            ("avatars/hero.vrm", vrmBin)
        ], compress: true);

        pakStream.Position = 0;
        using var archive = AibouPakArchive.Open(pakStream, leaveOpen: true);

        Assert.Equal(2, archive.EntryCount);
        Assert.True(archive.TryGetEntry("avatars/hero.vrm", out var vrmEntry));
        Assert.True(vrmEntry.IsCompressed);
        Assert.True(vrmEntry.CompressedSize < vrmEntry.UncompressedSize);

        // Mount into ContentManager via PakContentProvider and load asynchronously
        using var host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddContentProvider(_ => new PakContentProvider(archive))
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();

        var modelHandle = await content.LoadModelAsync("pak://avatars/hero.vrm");
        Assert.True(content.TryGetModel(modelHandle, out var model) && model is not null);
        Assert.True(model!.Skeleton.IsValid);
        Assert.True(content.TryGetMaterial(model.Materials[0], out var mat) && mat is not null);
        Assert.Equal(MaterialShadingModel.MToon, mat!.ShadingModel);
    }
}
