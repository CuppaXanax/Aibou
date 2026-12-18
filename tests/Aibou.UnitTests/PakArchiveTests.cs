using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Compression;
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
        ], compress: true, codecs: PakCompressionCodecs.CreateRegistry());

        pakStream.Position = 0;
        using var archive = AibouPakArchive.Open(pakStream, leaveOpen: true, PakCompressionCodecs.CreateRegistry());

        Assert.Equal(2, archive.EntryCount);
        Assert.True(archive.TryGetEntry("avatars/hero.vrm", out var vrmEntry));
        Assert.True(vrmEntry.IsCompressed);
        Assert.Equal(PakCodec.Zstandard, vrmEntry.Codec);
        Assert.True(vrmEntry.CompressedSize < vrmEntry.UncompressedSize);
        Assert.Equal(16, vrmEntry.Alignment);
        Assert.Equal(0, vrmEntry.Offset % vrmEntry.Alignment);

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
        AibouPakArchive.Create(output, [("large.bin", source)], codec, codecs: PakCompressionCodecs.CreateRegistry());
        output.Position = 0;
        using var archive = AibouPakArchive.Open(output, leaveOpen: true, PakCompressionCodecs.CreateRegistry());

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
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source)), entry.Sha256.ToHexString());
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

    [Fact]
    public void AibouPakArchive_RoundTripsPerEntryAlignmentAndRejectsMisalignedTocEntry()
    {
        using var invalidAlignmentOutput = new MemoryStream();
        Assert.Throws<ArgumentOutOfRangeException>(() => AibouPakArchive.Create(
            invalidAlignmentOutput,
            [new PakArchivePayload("invalid.bin", [0], 3)],
            PakCodec.None));

        using var output = new MemoryStream();
        AibouPakArchive.Create(
            output,
            [
                new PakArchivePayload("small.bin", [1, 2, 3]),
                new PakArchivePayload("gpu.bin", [4, 5, 6], 4096)
            ],
            PakCodec.None);

        output.Position = 0;
        using (var archive = AibouPakArchive.Open(output, leaveOpen: true))
        {
            Assert.True(archive.TryGetEntry("small.bin", out PakEntry small));
            Assert.True(archive.TryGetEntry("gpu.bin", out PakEntry gpu));
            Assert.Equal(16, small.Alignment);
            Assert.Equal(4096, gpu.Alignment);
            Assert.Equal(0, small.Offset % small.Alignment);
            Assert.Equal(0, gpu.Offset % gpu.Alignment);
        }

        using (var reader = new BinaryReader(output, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            output.Position = output.Length - 12;
            long tocOffset = reader.ReadInt64();
            output.Position = tocOffset + sizeof(int);
            _ = reader.ReadString();
            output.Position += sizeof(long) + sizeof(int) + sizeof(int) + sizeof(byte);
            output.WriteByte(5);
        }

        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => AibouPakArchive.Open(output, leaveOpen: true));
    }

    [Fact]
    public void AibouPakArchive_RequiresRegisteredCodecAndNamesExtensionPackage()
    {
        using var output = new MemoryStream();
        AibouPakArchive.Create(
            output,
            [("compressed.bin", Enumerable.Repeat((byte)0x42, 4096).ToArray())],
            PakCodec.Zstandard,
            codecs: PakCompressionCodecs.CreateRegistry());
        output.Position = 0;
        using var archive = AibouPakArchive.Open(output, leaveOpen: true);

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => archive.ReadBytes("compressed.bin"));
        Assert.Contains("Zstandard", error.Message);
        Assert.Contains("Aibou.Content.Compression", error.Message);
    }

    [Fact]
    public async Task WebBundleContentProvider_LazilyFetchesAndVerifiesHashNamedPak()
    {
        using var output = new MemoryStream();
        AibouPakArchive.Create(output, [("levels/start.aiboulvl", new byte[] { 1, 2, 3 })], PakCodec.None);
        byte[] bundle = output.ToArray();
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bundle));
        string fileName = $"bundles/{hash}.pak";
        byte[] manifest = PakContentManifest.Serialize(new PakContentManifest(
            1,
            "web",
            [new PakContentPackage(fileName, hash)],
            [new PakContentAsset("levels/start.aiboulvl", fileName)],
            [new PakContentLevel("levels/start.aiboulvl", [fileName])]));
        int fetchCount = 0;
        using var provider = new WebBundleContentProvider(
            manifest,
            "./Content/",
            (url, _, _) =>
            {
                Assert.Equal("./Content/" + fileName, url);
                fetchCount++;
                return Task.FromResult(bundle);
            });

        Assert.True(provider.CanHandle("pak://levels/start.aiboulvl"));
        Assert.True(provider.CanHandle("Content/levels/start.aiboulvl"));
        using Stream content = await provider.OpenReadAsync("pak://levels/start.aiboulvl");
        using var actual = new MemoryStream();
        await content.CopyToAsync(actual);

        Assert.Equal(new byte[] { 1, 2, 3 }, actual.ToArray());
        Assert.Equal(1, fetchCount);
    }

    [Fact]
    public async Task WebBundleContentProvider_RefCountsAndReleasesLevelBundles()
    {
        using var output = new MemoryStream();
        AibouPakArchive.Create(
            output,
            [("levels/one.aiboulvl", [1]), ("levels/two.aiboulvl", [2])],
            PakCodec.None);
        byte[] bundle = output.ToArray();
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bundle));
        string fileName = $"bundles/{hash}.pak";
        byte[] manifest = PakContentManifest.Serialize(new PakContentManifest(
            1,
            "web",
            [new PakContentPackage(fileName, hash)],
            [
                new PakContentAsset("levels/one.aiboulvl", fileName),
                new PakContentAsset("levels/two.aiboulvl", fileName)
            ],
            [
                new PakContentLevel("levels/one.aiboulvl", [fileName]),
                new PakContentLevel("levels/two.aiboulvl", [fileName])
            ]));
        int fetchCount = 0;
        using var provider = new WebBundleContentProvider(
            manifest,
            "./Content/",
            (_, _, _) =>
            {
                fetchCount++;
                return Task.FromResult(bundle);
            });

        await provider.PrefetchLevelAsync("Content/levels/one.aiboulvl");
        await provider.PrefetchLevelAsync("pak://levels/two.aiboulvl");
        provider.ReleaseLevel("levels/one.aiboulvl");
        using (await provider.OpenReadAsync("pak://levels/two.aiboulvl"))
        {
        }

        Assert.Equal(1, fetchCount);
        provider.ReleaseLevel("levels/two.aiboulvl");
        using (await provider.OpenReadAsync("pak://levels/one.aiboulvl"))
        {
        }

        Assert.Equal(2, fetchCount);
    }

    [Fact]
    public async Task WebBundleContentProvider_RejectsBundleThatDoesNotMatchManifestHash()
    {
        byte[] manifest = PakContentManifest.Serialize(new PakContentManifest(
            1,
            "web",
            [new PakContentPackage("bundles/mismatch.pak", new string('0', 64))],
            [new PakContentAsset("data.bin", "bundles/mismatch.pak")],
            []));
        using var provider = new WebBundleContentProvider(
            manifest,
            "./Content/",
            static (_, _, _) => Task.FromResult(new byte[] { 0 }));

        await Assert.ThrowsAsync<InvalidDataException>(() => provider.OpenReadAsync("pak://data.bin"));
    }

    [Fact]
    public void MultiPakContentProvider_RejectsWebPackageManifest()
    {
        string packageDirectory = Path.Combine(Environment.CurrentDirectory, $"web-package-{Guid.NewGuid():N}");
        Directory.CreateDirectory(packageDirectory);
        try
        {
            byte[] manifest = PakContentManifest.Serialize(new PakContentManifest(1, "web", [], [], []));
            File.WriteAllBytes(Path.Combine(packageDirectory, "manifest.json"), manifest);
            Assert.Throws<InvalidDataException>(() => Open(packageDirectory));
        }
        finally
        {
            Directory.Delete(packageDirectory, recursive: true);
        }

        static void Open(string directory)
        {
            using var provider = new MultiPakContentProvider(directory);
        }
    }
}
