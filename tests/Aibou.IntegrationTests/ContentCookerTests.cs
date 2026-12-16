using System.Diagnostics;
using System.Text.Json;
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
    public async Task ChangingCompressionRepacksUnchangedAssetsForBrowserAndDesktop()
    {
        byte[] bytes = new byte[4096];
        File.WriteAllBytes(Path.Combine(Source, "data.bin"), bytes);
        foreach (bool compress in new[] { true, false, true })
        {
            await ContentCooker.BuildAsync(Source, Output, compress);
            using var archive = AibouPakArchive.OpenFile(Pak);
            Assert.True(archive.TryGetEntry("data.bin", out var entry));
            Assert.Equal(compress, entry.IsCompressed);
            Assert.Equal(bytes, archive.ReadBytes("data.bin"));
        }
    }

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
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(clean, file)), File.ReadAllBytes(Path.Combine(Output, file)));
        }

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

    [Fact]
    public async Task BuildEmitsActivitySpansForCookAndAssetCacheResults()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Aibou.Core",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);

        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output));

        Activity[] roots = activities.Where(activity => activity.OperationName == "Aibou.ContentCook").ToArray();
        Activity[] assets = activities.Where(activity => activity.OperationName == "Aibou.ContentCook.Asset").ToArray();
        Assert.Equal(2, roots.Length);
        Assert.Equal(2, assets.Length);
        Assert.Equal("tone.wav", assets[0].GetTagItem("aibou.cooker.source"));
        Assert.Equal(false, assets[0].GetTagItem("aibou.cooker.cache_hit"));
        Assert.Equal(true, assets[1].GetTagItem("aibou.cooker.cache_hit"));
        Assert.Equal(1, roots[0].GetTagItem("aibou.cooker.assets_cooked"));
        Assert.Equal(1, roots[1].GetTagItem("aibou.cooker.assets_reused"));
    }

    [Fact]
    public async Task BuildStopsActivityWhenPathValidationThrows()
    {
        var stopped = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Aibou.Core",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Add
        };
        ActivitySource.AddActivityListener(listener);

        await Assert.ThrowsAsync<ArgumentNullException>(() => ContentCooker.BuildAsync(null!, Output));

        Assert.Contains(stopped, activity => activity.OperationName == "Aibou.ContentCook");
    }

    [Fact]
    public async Task ManifestRecordsDeterministicLevelAndPrefabDependencies()
    {
        Directory.CreateDirectory(Path.Combine(Source, "models"));
        File.WriteAllBytes(Path.Combine(Source, "models", "hero.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllText(
            Path.Combine(Source, "level.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument
            {
                Name = "Level",
                Entities = [new LevelEntityDesc { Id = "hero", Model = "models/hero.glb" }]
            }));
        File.WriteAllText(
            Path.Combine(Source, "derived.aibouprefab.json"),
            PrefabSerializer.SerializeJson(new PrefabDocument
            {
                Name = "Derived",
                BasePrefabUri = "prefabs/base.aibouprefab",
                Entities = [new LevelEntityDesc { Id = "hero", Model = "models/hero.glb" }],
                Overrides = [new PrefabPropertyOverride { EntityId = "hero", Model = "models/hero-variant.glb" }]
            }));

        await ContentCooker.BuildAsync(Source, Output);

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "manifest.json")));
        JsonElement assets = manifest.RootElement.GetProperty("assets");
        JsonElement level = Assert.Single(assets.EnumerateArray(), asset => asset.GetProperty("sourcePath").GetString() == "level.aiboulvl.json");
        JsonElement prefab = Assert.Single(assets.EnumerateArray(), asset => asset.GetProperty("sourcePath").GetString() == "derived.aibouprefab.json");
        Assert.Equal(["models/hero.glb"], level.GetProperty("dependencies").EnumerateArray().Select(value => value.GetString()!).ToArray());
        Assert.Equal(
            ["models/hero-variant.glb", "models/hero.glb", "prefabs/base.aibouprefab"],
            prefab.GetProperty("dependencies").EnumerateArray().Select(value => value.GetString()!).ToArray());
    }
}
