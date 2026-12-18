using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Aibou.Audio;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Cooking;
using Aibou.Content.Importers;
using Aibou.Content.Pak;
using Aibou.Content.Serialization;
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
    private string Package => Path.Combine(Output, "package");
    private string Pak => Path.Combine(Package, "content.pak");

    public ContentCookerTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Output);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task IncrementalContentAddressedCookRebuildsRuntimePackage()
    {
        Directory.CreateDirectory(Path.Combine(Source, "Levels"));
        string level = Path.Combine(Source, "Levels", "start.aiboulvl.json");
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "One" }));
        File.WriteAllText(Path.Combine(Source, "hero.aibouprefab.json"), PrefabSerializer.SerializeJson(new PrefabDocument { Name = "Hero" }));
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        File.WriteAllBytes(Path.Combine(Source, "ball.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());

        Assert.Equal((4, 0), await ContentCooker.BuildAsync(Source, Output, "windows"));
        string firstPak = File.ReadAllText(Path.Combine(Output, "cook-manifest.json"));
        DateTime pakTimestamp = File.GetLastWriteTimeUtc(Pak);
        Assert.Equal((0, 4), await ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Equal(pakTimestamp, File.GetLastWriteTimeUtc(Pak));

        using JsonDocument cookManifest = JsonDocument.Parse(firstPak);
        JsonElement assets = cookManifest.RootElement.GetProperty("assets");
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            string hash = asset.GetProperty("objectSha256").GetString()!;
            string objectPath = Path.Combine(Output, "objects", hash + ".object");
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(objectPath))));
        }

        string sourceHash = File.ReadAllText(level);
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "Two" }));
        Assert.NotEqual(sourceHash, File.ReadAllText(level));
        Assert.Equal((1, 3), await ContentCooker.BuildAsync(Source, Output, "windows"));
        string clean = Path.Combine(_root, "clean");
        await ContentCooker.BuildAsync(Source, clean, "windows");
        foreach (string file in new[] { "content.pak", "manifest.json" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(clean, "package", file)), File.ReadAllBytes(Path.Combine(Package, file)));
        }

        using var archive = AibouPakArchive.OpenFile(Pak, PakCompressionCodecs.CreateRegistry());
        Assert.Equal("Two", LevelLoader.Deserialize(archive.ReadBytes("Levels/start.aiboulvl")).Name);
        Assert.Equal("Hero", PrefabSerializer.Deserialize(archive.ReadBytes("hero.aibouprefab")).Name);
        Wav16PcmData cookedAudio = OpusOggDecoder.Decode(archive.ReadBytes("tone.opus"));
        Assert.Equal(48000, cookedAudio.SampleRate);
        Assert.Equal(1, cookedAudio.Channels);
        using var cookedModel = new MemoryStream(archive.ReadBytes("ball.aiboubin"), writable: false);
        Assert.NotEmpty(AibouBinaryCodec.ReadModelPackage(cookedModel).Meshes);
        Assert.Equal(new[] { "content.pak", "manifest.json" }, Directory.GetFiles(Package).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public async Task TargetAndConfigurationArePartOfIncrementalCookKey()
    {
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "windows", "Release"));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "web", "Release"));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output, "web", "Release"));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "web", "Debug"));
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        Assert.Equal("web", manifest.RootElement.GetProperty("target").GetString());
        Assert.Equal("Debug", manifest.RootElement.GetProperty("configuration").GetString());
    }

    [Theory]
    [InlineData("windows", Aibou.Content.Assets.AibouTextureFormat.Bc7Srgb)]
    [InlineData("web", Aibou.Content.Assets.AibouTextureFormat.Rgba8Srgb)]
    public async Task TextureCooker_EmitsTargetReadyKtx2(string target, Aibou.Content.Assets.AibouTextureFormat expectedFormat)
    {
        string textures = Path.Combine(Source, "textures");
        Directory.CreateDirectory(textures);
        File.WriteAllBytes(
            Path.Combine(textures, "red.png"),
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));

        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, target));
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        JsonElement asset = Assert.Single(manifest.RootElement.GetProperty("assets").EnumerateArray());
        Assert.Equal("textures/red.ktx2", asset.GetProperty("path").GetString());
        string objectHash = asset.GetProperty("objectSha256").GetString()!;
        byte[] objectBytes = File.ReadAllBytes(Path.Combine(Output, "objects", objectHash + ".object"));
        var texture = Ktx2TextureReader.Read(objectBytes, "textures/red.ktx2");
        Assert.Equal(expectedFormat, texture.Format);
        Assert.Single(texture.MipLevels);
    }

    [Fact]
    public async Task CookedTexturesModelsAndMonoStereoAudioAreByteDeterministicAcrossRoots()
    {
        File.WriteAllBytes(
            Path.Combine(Source, "red.png"),
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));
        File.WriteAllBytes(Path.Combine(Source, "model.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllBytes(
            Path.Combine(Source, "mono.wav"),
            Wav16PcmDecoder.CreateSilentWav(channels: 1, sampleFrames: 2048));
        File.WriteAllBytes(
            Path.Combine(Source, "stereo.wav"),
            Wav16PcmDecoder.CreateSilentWav(channels: 2, sampleFrames: 2048));

        string firstOutput = Path.Combine(_root, "first");
        string secondOutput = Path.Combine(_root, "second");
        await ContentCooker.BuildAsync(Source, firstOutput, "windows");
        await ContentCooker.BuildAsync(Source, secondOutput, "windows");

        Dictionary<string, byte[]> first = ReadCookedObjects(firstOutput);
        Dictionary<string, byte[]> second = ReadCookedObjects(secondOutput);
        Assert.Equal(first.Keys.Order(StringComparer.Ordinal), second.Keys.Order(StringComparer.Ordinal));
        foreach (string path in first.Keys)
        {
            Assert.Equal(first[path], second[path]);
        }

        Assert.Contains("red.ktx2", first.Keys);
        Assert.Contains("model.aiboubin", first.Keys);
        Assert.Equal(1, OpusOggDecoder.Decode(first["mono.opus"]).Channels);
        Assert.Equal(2, OpusOggDecoder.Decode(first["stereo.opus"]).Channels);
    }

    [Fact]
    public async Task WebPackageUsesUncompressedEntriesForServerContentEncoding()
    {
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        await ContentCooker.BuildAsync(Source, Output, "web");
        using var archive = AibouPakArchive.OpenFile(Pak);
        Assert.True(archive.TryGetEntry("tone.opus", out PakEntry entry));
        Assert.Equal(PakCodec.None, entry.Codec);
        Wav16PcmData audio = OpusOggDecoder.Decode(archive.ReadBytes("tone.opus"));
        Assert.Equal(48000, audio.SampleRate);
        Assert.Equal(1, audio.Channels);
    }

    private static Dictionary<string, byte[]> ReadCookedObjects(string output)
    {
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "cook-manifest.json")));
        var assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (JsonElement asset in manifest.RootElement.GetProperty("assets").EnumerateArray())
        {
            string path = asset.GetProperty("path").GetString()!;
            string hash = asset.GetProperty("objectSha256").GetString()!;
            assets.Add(path, File.ReadAllBytes(Path.Combine(output, "objects", hash + ".object")));
        }

        return assets;
    }

    [Fact]
    public async Task MissingAndMistypedReferencesNameReferencingAssetAndPath()
    {
        File.WriteAllText(
            Path.Combine(Source, "level.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument
            {
                Name = "Broken",
                Entities = [new LevelEntityDesc { Id = "missing", Model = "models/missing.glb" }]
            }));
        IOException missing = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Contains("level.aiboulvl.json", missing.Message);
        Assert.Contains("models/missing.glb", missing.Message);

        File.Delete(Path.Combine(Source, "level.aiboulvl.json"));
        File.WriteAllBytes(Path.Combine(Source, "other.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllText(
            Path.Combine(Source, "material.aiboumat"),
            """{"version":1,"template":"Aibou/Standard","textures":{"baseColor":"other.glb"}}""");
        IOException wrongType = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Contains("material.aiboumat", wrongType.Message);
        Assert.Contains("expects texture", wrongType.Message);
        Assert.Contains("other.glb", wrongType.Message);
    }

    [Fact]
    public async Task ReportsAllBrokenReferencesWithDistinctDiagnosticCodes()
    {
        File.WriteAllBytes(Path.Combine(Source, "other.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllText(Path.Combine(Source, "notes.txt"), "not a cookable asset");
        File.WriteAllText(
            Path.Combine(Source, "level.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument
            {
                Name = "Broken",
                Entities =
                [
                    new LevelEntityDesc { Id = "missing-one", Model = "models/one.glb" },
                    new LevelEntityDesc { Id = "missing-two", Model = "models/two.glb" }
                ]
            }));
        File.WriteAllText(
            Path.Combine(Source, "material.aiboumat"),
            """{"version":1,"template":"Aibou/Standard","textures":{"baseColor":"other.glb","normal":"notes.txt"}}""");

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Contains("AIBOU1001", error.Message);
        Assert.Contains("AIBOU1002", error.Message);
        Assert.Contains("AIBOU1005", error.Message);
        Assert.Matches(@"level\.aiboulvl\.json\(\d+,\d+\): error AIBOU1001", error.Message);
        Assert.Contains("models/one.glb", error.Message);
        Assert.Contains("models/two.glb", error.Message);
        Assert.Contains("other.glb", error.Message);
        Assert.Contains("notes.txt", error.Message);
    }

    [Fact]
    public async Task ReportsPrefabDependencyCyclesWithDedicatedCode()
    {
        File.WriteAllText(
            Path.Combine(Source, "first.aibouprefab.json"),
            PrefabSerializer.SerializeJson(new PrefabDocument { Name = "First", BasePrefabUri = "second.aibouprefab" }));
        File.WriteAllText(
            Path.Combine(Source, "second.aibouprefab.json"),
            PrefabSerializer.SerializeJson(new PrefabDocument { Name = "Second", BasePrefabUri = "first.aibouprefab" }));

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Contains("AIBOU1003", error.Message);
        Assert.Contains("first.aibouprefab.json", error.Message);
        Assert.Contains("second.aibouprefab.json", error.Message);
    }

    [Fact]
    public async Task PrunesObjectsNoLongerReferencedBySuccessfulManifest()
    {
        string first = Path.Combine(Source, "first.wav");
        string removed = Path.Combine(Source, "removed.wav");
        File.WriteAllBytes(first, Wav16PcmDecoder.CreateSilentWav());
        File.WriteAllBytes(removed, Wav16PcmDecoder.CreateSilentWav(sampleFrames: 512));
        await ContentCooker.BuildAsync(Source, Output, "windows");
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Output, "objects"), "*.object").Length);

        File.Delete(removed);
        await ContentCooker.BuildAsync(Source, Output, "windows");
        Assert.Single(Directory.GetFiles(Path.Combine(Output, "objects"), "*.object"));
    }

    [Fact]
    public async Task CacheHitsWhenCookerVersionAndTargetMatchAndMissesWhenEitherChanges()
    {
        File.WriteAllBytes(Path.Combine(Source, "data.blob"), [9, 8, 7]);
        AssetCookingPipeline Pipeline(int version) => new AssetCookingPipeline().Register(new BlobCooker(version));

        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "windows", Pipeline(1)));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output, "windows", Pipeline(1)));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "windows", Pipeline(2)));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "linux", Pipeline(2)));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output, "linux", Pipeline(2)));
    }

    [Theory]
    [InlineData("bad.png")]
    [InlineData("bad.wav")]
    [InlineData("bad.glb")]
    [InlineData("bad.aibouprefab.json")]
    [InlineData("bad.aiboumat")]
    public async Task InvalidInputNamesTheAssetAndPreservesPreviousPackage(string file)
    {
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        await ContentCooker.BuildAsync(Source, Output, "windows");
        byte[] original = File.ReadAllBytes(Pak);
        File.WriteAllText(Path.Combine(Source, file), "invalid");
        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Contains(file, error.Message);
        Assert.Equal(original, File.ReadAllBytes(Pak));
    }

    [Fact]
    public async Task RejectsOverlappingOutputAndUnownedPak()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ContentCooker.BuildAsync(Source, Path.Combine(Source, "build"), "windows"));
        Directory.CreateDirectory(Package);
        File.WriteAllText(Pak, "user data");
        await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "windows"));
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
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "windows"));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output, "windows"));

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

        await Assert.ThrowsAsync<ArgumentNullException>(() => ContentCooker.BuildAsync(null!, Output, "windows"));
        Assert.Contains(stopped, activity => activity.OperationName == "Aibou.ContentCook");
    }

    [Fact]
    public async Task ManifestRecordsDeterministicLevelPrefabAndMaterialDependencies()
    {
        Directory.CreateDirectory(Path.Combine(Source, "models"));
        Directory.CreateDirectory(Path.Combine(Source, "prefabs"));
        File.WriteAllBytes(Path.Combine(Source, "models", "hero.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllText(
            Path.Combine(Source, "level.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument
            {
                Name = "Level",
                Entities = [new LevelEntityDesc { Id = "hero", Model = "models/hero.glb" }]
            }));
        File.WriteAllText(
            Path.Combine(Source, "prefabs", "base.aibouprefab.json"),
            PrefabSerializer.SerializeJson(new PrefabDocument { Name = "Base" }));
        File.WriteAllText(
            Path.Combine(Source, "derived.aibouprefab.json"),
            PrefabSerializer.SerializeJson(new PrefabDocument
            {
                Name = "Derived",
                BasePrefabUri = "prefabs/base.aibouprefab",
                Entities = [new LevelEntityDesc { Id = "hero", Model = "models/hero.glb" }],
                Overrides = [new PrefabPropertyOverride { EntityId = "hero", Model = "models/hero.glb" }]
            }));

        await ContentCooker.BuildAsync(Source, Output, "windows");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        JsonElement assets = manifest.RootElement.GetProperty("assets");
        JsonElement level = Assert.Single(assets.EnumerateArray(), asset => asset.GetProperty("sourcePath").GetString() == "level.aiboulvl.json");
        JsonElement prefab = Assert.Single(assets.EnumerateArray(), asset => asset.GetProperty("sourcePath").GetString() == "derived.aibouprefab.json");
        Assert.Equal(["models/hero.glb"], GetDependencyPaths(level));
        Assert.Equal(["models/hero.glb", "prefabs/base.aibouprefab"], GetDependencyPaths(prefab));

        static string[] GetDependencyPaths(JsonElement asset) =>
            asset.GetProperty("dependencies").EnumerateArray()
                .Select(dependency => dependency.GetProperty("path").GetString()!)
                .Order(StringComparer.Ordinal)
                .ToArray();
    }

    [Fact]
    public async Task MaterialTextureReferenceIsCookedAndRecordedAsDependency()
    {
        Directory.CreateDirectory(Path.Combine(Source, "textures"));
        File.WriteAllBytes(
            Path.Combine(Source, "textures", "white.png"),
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/U3sAAAAASUVORK5CYII="));
        File.WriteAllText(
            Path.Combine(Source, "paint.aiboumat"),
            """{"version":1,"template":"Aibou/Standard","textures":{"baseColor":"textures/white.png"}}""");

        Assert.Equal((2, 0), await ContentCooker.BuildAsync(Source, Output, "windows"));
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        JsonElement material = Assert.Single(
            manifest.RootElement.GetProperty("assets").EnumerateArray(),
            asset => asset.GetProperty("sourcePath").GetString() == "paint.aiboumat");
        JsonElement dependency = Assert.Single(material.GetProperty("dependencies").EnumerateArray());
        Assert.Equal("textures/white.png", dependency.GetProperty("path").GetString());
        Assert.Equal("textures/white.png", dependency.GetProperty("resolvedPath").GetString());
        Assert.False(string.IsNullOrWhiteSpace(dependency.GetProperty("objectSha256").GetString()));
    }

    private sealed class BlobCooker(int version) : IAssetCooker
    {
        public string Name => nameof(BlobCooker);
        public string AssetType => "blob";
        public int Version => version;
        public bool CanCook(string sourcePath) => sourcePath.EndsWith(".blob", StringComparison.OrdinalIgnoreCase);
        public string GetCookedRelativePath(string sourceRelativePath) => sourceRelativePath;
        public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

        public async ValueTask<AssetCookResult> CookAsync(
            AssetCookContext context,
            CancellationToken cancellationToken = default)
        {
            byte[] bytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken);
            await File.WriteAllBytesAsync(context.OutputPath, bytes, cancellationToken);
            return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, bytes.Length, bytes.Length, false, Name);
        }
    }
}
