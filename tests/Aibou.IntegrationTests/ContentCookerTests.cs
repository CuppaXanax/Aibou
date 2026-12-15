using Aibou.Audio;
using Aibou.Content.Importers;
using Aibou.Content.Pak;
using Aibou.Cooker;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class ContentCookerTests : IDisposable
{
    private readonly string _root = Path.Combine(Environment.CurrentDirectory, $"cook-{Guid.NewGuid():N}");
    private string Source => Path.Combine(_root, "Content");
    private string Output => Path.Combine(_root, "build");
    private string Pak => Path.Combine(Output, "content.pak");

    public ContentCookerTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Output);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task RebuildMatchesCleanCookAndServesRuntimeAssets()
    {
        var levels = Directory.CreateDirectory(Path.Combine(Source, "Levels"));
        string level = Path.Combine(levels.FullName, "start.aiboulvl.json");
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "One" }));
        File.WriteAllText(Path.Combine(Source, "hero.aibouprefab.json"), PrefabSerializer.SerializeJson(new PrefabDocument { Name = "Hero" }));
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        string model = Path.Combine(Source, "ball.glb");
        File.WriteAllBytes(model, SampleAssetGenerator.GeneratePbrGltf2Glb());

        Assert.Equal((4, 0), await ContentCooker.BuildAsync(Source, Output));
        var timestamp = File.GetLastWriteTimeUtc(Pak);
        Assert.Equal((0, 4), await ContentCooker.BuildAsync(Source, Output));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(Pak));

        File.Delete(model);
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "Two" }));
        File.SetLastWriteTimeUtc(level, timestamp.AddDays(-1));
        Assert.Equal((1, 2), await ContentCooker.BuildAsync(Source, Output));
        string clean = Path.Combine(_root, "clean");
        await ContentCooker.BuildAsync(Source, clean);
        foreach (string file in new[] { "content.pak", "manifest.json" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(clean, file)), File.ReadAllBytes(Path.Combine(Output, file)));

        using var archive = AibouPakArchive.OpenFile(Pak);
        Assert.False(archive.Contains("ball.glb"));
        Assert.Equal("Two", LevelLoader.Deserialize(archive.ReadBytes("Levels/start.aiboulvl")).Name);
        Assert.Equal("Hero", PrefabSerializer.Deserialize(archive.ReadBytes("hero.aibouprefab")).Name);
        Assert.Equal(Wav16PcmDecoder.CreateSilentWav(), archive.ReadBytes("tone.wav"));
    }

    [Theory]
    [InlineData("bad.png")]
    [InlineData("bad.wav")]
    [InlineData("bad.glb")]
    [InlineData("bad.aibouprefab.json")]
    public async Task InvalidInputNamesTheAssetAndPreservesPreviousBuild(string file)
    {
        await ContentCooker.BuildAsync(Source, Output);
        byte[] original = File.ReadAllBytes(Pak);
        File.WriteAllText(Path.Combine(Source, file), "invalid");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ContentCooker.BuildAsync(Source, Output));
        Assert.Contains(file, error.Message);
        Assert.Equal(original, File.ReadAllBytes(Pak));
    }

    [Fact]
    public async Task RejectsOverlappingOutputAndUnownedPak()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ContentCooker.BuildAsync(Source, Path.Combine(Source, "build")));
        File.WriteAllText(Pak, "user data");
        await Assert.ThrowsAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output));
        Assert.Equal("user data", File.ReadAllText(Pak));
    }
}
