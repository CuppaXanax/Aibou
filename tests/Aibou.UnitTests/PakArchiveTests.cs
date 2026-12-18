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
        Assert.Equal(PakCodec.Zstandard, vrmEntry.Codec);
        Assert.True(vrmEntry.CompressedSize < vrmEntry.UncompressedSize);
        Assert.Equal(0, vrmEntry.Offset % (64 * 1024));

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

    [Theory]
    [InlineData(PakCodec.Zstandard)]
    [InlineData(PakCodec.LZ4)]
    public void AibouPakArchive_StreamsCompressedDataAndVerifiesEntryHash(PakCodec codec)
    {
        byte[] source = Enumerable.Repeat((byte)0x5A, 256 * 1024).ToArray();
        using var output = new MemoryStream();
        AibouPakArchive.Create(output, [("large.bin", source)], codec);
        output.Position = 0;
        using var archive = AibouPakArchive.Open(output, leaveOpen: true);

        using Stream stream = archive.OpenReadStream("large.bin");
        using var actual = new MemoryStream();
        byte[] chunk = new byte[4093];
        int read;
        while ((read = stream.Read(chunk)) != 0)
        {
            actual.Write(chunk, 0, read);
        }

        Assert.Equal(source, actual.ToArray());
        Assert.True(archive.TryGetEntry("large.bin", out PakEntry entry));
        Assert.Equal(codec, entry.Codec);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source)), entry.Sha256);
    }

    [Fact]
    public void AibouPakArchive_RejectsTamperedUncompressedEntry()
    {
        byte[] source = Enumerable.Repeat((byte)0x31, 1024).ToArray();
        using var output = new MemoryStream();
        AibouPakArchive.Create(output, [("data.bin", source)], compress: false);
        output.Position = 0;
        using (var index = AibouPakArchive.Open(output, leaveOpen: true))
        {
            Assert.True(index.TryGetEntry("data.bin", out PakEntry entry));
            output.GetBuffer()[entry.Offset + 4] ^= 0xFF;
        }

        output.Position = 0;
        using var archive = AibouPakArchive.Open(output, leaveOpen: true);
        Assert.Throws<InvalidDataException>(() => archive.ReadBytes("data.bin"));
    }
}
