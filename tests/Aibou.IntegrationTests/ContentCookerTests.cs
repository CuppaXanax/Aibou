using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using PackagedSdkReplay.Library;
using Aibou.Audio;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Compression;
using Aibou.Content.Cooking;
using Aibou.Content.Importers;
using Aibou.Content.Materials;
using Aibou.Content.Pak;
using Aibou.Content.Serialization;
using Aibou.Cooker;
using Aibou.Drawing.Gpu;
using Aibou.Levels;
using Aibou.Levels.Prefabs;
using Aibou.Levels.Streaming;
using Aibou.Rendering;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class ContentCookerTests : IDisposable
{
    private readonly string _root = Path.Combine(Environment.CurrentDirectory, $"cook-{Guid.NewGuid():N}");
    private string Source => Path.Combine(_root, "Content");
    private string Output => Path.Combine(_root, "build");
    private string Package => Path.Combine(Output, "package");
    private string Pak => Path.Combine(Package, "shared.pak");

    public static AnimeCharacter TriangleCharacter() => new(
        new AibouMesh
        {
            Name = "Triangle", Indices = [0, 1, 2], Lods = [new() { IndexCount = 3 }],
            Vertices = [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY)],
            MorphTargets = [new() { Name = "Lift", PositionDeltas = [default, default, Vector3.UnitY] }]
        },
        new AibouSkeleton
        {
            HeadBoneIndex = 1, Joints = [new() { Name = "Hips" }, new() { Name = "Head", ParentIndex = 0 }]
        },
        new AibouTexture { Width = 1, Height = 1, RgbaPixels = [0, 1, 2, 3] },
        Vector4.UnitX, Vector3.UnitY, Vector3.UnitZ)
    {
        Springs = [new() { JointIndex = 0, Stiffness = 13, BoneLength = 1 }]
    };

    private static AibouVertex Vertex(Vector3 p) => new() { Position = p, Normal = Vector3.UnitZ, BoneWeights = Vector4.UnitX };

    public static AnimeCharacter BrokenCharacter() => throw new InvalidOperationException("Missing collar");

    [Fact]
    public async Task CharacterBuilder_CachesByFingerprintAndNamesFailures()
    {
        Task<CookBuildResult> Cook(byte revision, string method) => ContentCooker.BuildWithDiagnosticsAsync(
            Source, Output, "windows", new AssetCookingPipeline().Register(new CharacterCooker(
                Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll"), "Test",
                $"{typeof(ContentCookerTests).FullName}:{method}", [revision], Output, CookJobs.Serial)));
        await Cook(1, nameof(TriangleCharacter));
        byte[] initial = File.ReadAllBytes(Pak);
        Assert.Equal(1, (await Cook(1, nameof(BrokenCharacter))).Reused);
        Assert.Equal(1, (await Cook(2, nameof(TriangleCharacter))).Cooked);
        Assert.Equal(initial, File.ReadAllBytes(Pak));
        using (var packages = new MultiPakContentProvider(Package, PakCompressionCodecs.CreateRegistry()))
        {
            var model = await new CharacterAsset("Models/Test.aibouchar").LoadAsync(packages);
            Assert.Equal(3u, Assert.Single(model.Mesh.Lods).IndexCount);
            Assert.Equal("Lift", Assert.Single(model.Mesh.MorphTargets).Name);
            Assert.Equal(13f, Assert.Single(model.Springs).Stiffness);
            Assert.Equal(1, model.Skeleton.HeadBoneIndex);
            Assert.Equal(TriangleCharacter().Atlas.RgbaPixels, model.Atlas.RgbaPixels);
            Assert.Equal(Vector3.UnitZ, model.ClothShade);
        }
        AssetCookException error = await Assert.ThrowsAsync<AssetCookException>(() => Cook(3, nameof(BrokenCharacter)));
        Assert.Contains("Test", error.Message);
        Assert.Contains("Missing collar", error.Message);
    }

    [Fact]
    public async Task CharacterExport_ReimportsSkinMorphAndAvatarBindings()
    {
        CharacterExport.Write(TriangleCharacter(), new CharacterModelAttribute("Test")
        {
            Glb = true, Vrm = true, Author = "Studio", License = "https://example.org/license"
        }, Output);
        foreach (string suffix in new[] { ".glb", ".vrm" })
        {
            string path = Path.Combine(Output, "Test" + suffix);
            using var file = File.OpenRead(path);
            IAssetImporter importer = suffix == ".glb" ? new GltfAssetImporter() : new VrmAssetImporter();
            var imported = await importer.ImportModelAsync(path, file);
            Assert.Equal(2, imported.Skeleton!.Joints.Length);
            Assert.Single(Assert.Single(imported.Meshes).MorphTargets);
            if (suffix == ".vrm")
            {
                Assert.Equal("Studio", Assert.Single(imported.Avatar.Metadata.Authors));
                Assert.Equal("Lift", Assert.Single(imported.Avatar.Expressions).Name);
                Assert.Single(imported.Avatar.Springs);
                Assert.Equal("hips", imported.Skeleton.Joints[0].HumanoidBoneName, ignoreCase: true);
            }
        }
    }

    // Packaging tests cook the desktop layout without the default shader archive, which needs DXC.
    private static AssetCookingPipeline PackagingPipeline() =>
        new AssetCookingPipeline().Register(new LevelCooker()).Register(new CopyCooker("audio", ".wav"));

    // Format tests exercise target-specific cookers without the default shader archive, which needs DXC.
    private static AssetCookingPipeline FormatPipeline() =>
        new AssetCookingPipeline().Register(new TextureCooker()).Register(new ModelCooker()).Register(new AudioCooker());

    private static Dictionary<string, byte[]> PackageSnapshot(string directory) =>
        PackageFiles(directory).ToDictionary(file => file, file => File.ReadAllBytes(Path.Combine(directory, file)));

    private static AibouPakArchive OpenSingleBundle(string packageDirectory)
    {
        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(packageDirectory, "manifest.json")));
        return AibouPakArchive.OpenFile(Path.Combine(packageDirectory, Assert.Single(manifest.Packages).FileName), PakCompressionCodecs.CreateRegistry());
    }

    private static string[] PackageFiles(string directory) =>
        Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file))
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public async Task ShaderArchiveCooker_PropagatesCancellationWithoutReportingConfigurationFailure()
    {
        using var cancellation = new CancellationTokenSource();
        string source = Path.Combine(Source, "Canceled.aiboushaders");
        await File.WriteAllTextAsync(source, "{}");
        var context = new AssetCookContext(source, "Canceled.aiboushaders", Path.Combine(Output, "canceled.bin"),
            ShaderArchiveCooker.ArchivePath, "windows");
        var cooker = new ShaderArchiveCooker(null, graphicsBackends: ["D3D12"]);
        cancellation.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cooker.CookAsync(context, cancellation.Token).AsTask());
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(File.Exists(context.OutputPath));
    }

    [Fact]
    public void ShaderArchiveCooker_DeferredProfileIncludesGBufferAndLighting()
    {
        var config = ShaderArchiveCooker.ParseConfiguration(
            """{"renderer":{"strategy":"Deferred","useDefault3DPasses":true}}"""u8.ToArray());
        var requirements = Aibou.Rendering.RendererShaderRequirements.Create(config.Renderer.ToRendererOptions(),
            new Aibou.Rendering.RendererShaderTier("desktop", shaderModel66: true), RHIShaderTarget.Hlsl6_6);
        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "DeferredPS");
        Assert.Contains(requirements.MaterialPasses, pass => pass.TargetLayoutId == PipelineVariantCache.TargetLayoutGBuffer);
    }

    [Fact]
    public void ShaderArchiveCooker_DepthPrePassIncludesVisibilityShaders()
    {
        const string profile = """{"renderer":{"enableDepthPrePass":true,"useDefault3DPasses":true}}""";
        ShaderCookConfiguration configuration = ShaderArchiveCooker.ParseConfiguration(
            System.Text.Encoding.UTF8.GetBytes(profile));

        var requests = Aibou.Rendering.Shaders.RendererBuiltInShaderRequests.ForRenderer(
            configuration.Renderer.ToRendererOptions(), new Aibou.Rendering.RendererShaderTier("desktop", shaderModel66: true),
            Aibou.RHI.RHIShaderTarget.Hlsl6_6).ToArray();
        Assert.Contains(requests, request => request.EntryPoint == "BuildHiZCS");
        Assert.Contains(requests, request => request.EntryPoint == "CullDrawsCS");
    }

    [Fact]
    public void ShaderArchiveCooker_SpriteFeatureAddsItsShaderRequests()
    {
        ShaderCookConfiguration configuration = ShaderArchiveCooker.ParseConfiguration(
            """{"renderer":{"enableSprites":true}}"""u8.ToArray());
        var requirements = Aibou.Rendering.RendererShaderRequirements.Create(
            configuration.Renderer.ToRendererOptions(),
            new Aibou.Rendering.RendererShaderTier("desktop"),
            Aibou.RHI.RHIShaderTarget.Hlsl6_6);

        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "SpriteVS");
        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "SpritePS");
        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "SpriteUIntPS");
    }

    [Fact]
    public void ShaderArchiveCooker_VirtualGeometryFeatureAddsItsShaderRequests()
    {
        ShaderCookConfiguration configuration = ShaderArchiveCooker.ParseConfiguration(
            """{"renderer":{"enableVirtualGeometry":true}}"""u8.ToArray());
        var requirements = Aibou.Rendering.RendererShaderRequirements.Create(
            configuration.Renderer.ToRendererOptions(),
            new Aibou.Rendering.RendererShaderTier("desktop"),
            Aibou.RHI.RHIShaderTarget.Hlsl6_6);

        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "ClearVisCS");
        Assert.Contains(requirements.BuiltInRequests, request => request.EntryPoint == "DagCullCS");
        Assert.Contains(requirements.BuiltInRequests, request => request.Name == "PagedVisibilityShadePS");
    }

    [Fact]
    public async Task ShaderArchiveCooker_SmaaProfileCompilesAllMorphologicalStagesIntoArchive()
    {
        string sourcePath = Path.Combine(Source, "Smaa.aiboushaders");
        string outputPath = Path.Combine(Output, "Shaders", "smaa.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        await File.WriteAllTextAsync(sourcePath,
            """{"renderer":{"useDefault3DPasses":true,"msaaSampleCount":4,"enableSmaa":true,"enableSky":false,"enableSsao":false,"enableProbeGi":false}}""");
        var compiler = new RecordingShaderCompiler("dxil");
        var cooker = new ShaderArchiveCooker(null, graphicsBackends: ["D3D12"],
            compilerFactory: _ => compiler);

        await cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "Smaa.aiboushaders",
            outputPath,
            ShaderArchiveCooker.ArchivePath,
            "windows"));

        Assert.Contains(compiler.Requests, request => request.EntryPoint == "EdgePS");
        Assert.Contains(compiler.Requests, request => request.EntryPoint == "BlendPS");
        Assert.Contains(compiler.Requests, request => request.EntryPoint == "NeighborhoodPS");
        ShaderVariantArchive archive = ShaderVariantArchive.Open("dxil", await File.ReadAllBytesAsync(outputPath));
        Assert.NotEmpty(archive.VariantIdentities);
        Assert.Equal("true", archive.Metadata.RendererOptions["useSmaaPass"]);
        Assert.Equal("4", archive.Metadata.RendererOptions["msaaSampleCount"]);
    }

    private static async Task<(int ExitCode, string Error)> VerifyPackageWithCliAsync(string packageDirectory)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Aibou.Cooker.dll"));
        startInfo.ArgumentList.Add("verify-package");
        startInfo.ArgumentList.Add("--package");
        startInfo.ArgumentList.Add(packageDirectory);
        using Process process = Process.Start(startInfo)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await error);
    }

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

        Assert.Equal((5, 0), await ContentCooker.BuildAsync(Source, Output, "web"));
        string firstPak = File.ReadAllText(Path.Combine(Output, "cook-manifest.json"));
        string packageManifestPath = Path.Combine(Package, "manifest.json");
        DateTime packageTimestamp = File.GetLastWriteTimeUtc(packageManifestPath);
        Assert.Equal((0, 5), await ContentCooker.BuildAsync(Source, Output, "web"));
        Assert.Equal(packageTimestamp, File.GetLastWriteTimeUtc(packageManifestPath));

        using JsonDocument cookManifest = JsonDocument.Parse(firstPak);
        JsonElement assets = cookManifest.RootElement.GetProperty("assets");
        Assert.Contains(assets.EnumerateArray(), asset =>
            asset.GetProperty("sourcePath").GetString() == "Aibou.Default.aiboushaders" &&
            asset.GetProperty("path").GetString() == "Shaders/shaders.bin");
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            string hash = asset.GetProperty("objectSha256").GetString()!;
            string objectPath = Path.Combine(Output, "objects", hash + ".object");
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(objectPath))));
        }

        string sourceHash = File.ReadAllText(level);
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "Two" }));
        Assert.NotEqual(sourceHash, File.ReadAllText(level));
        Assert.Equal((1, 4), await ContentCooker.BuildAsync(Source, Output, "web"));
        string clean = Path.Combine(_root, "clean");
        await ContentCooker.BuildAsync(Source, clean, "web");
        string[] packageFiles = PackageFiles(Package);
        Assert.Equal(packageFiles, PackageFiles(Path.Combine(clean, "package")));
        foreach (string file in packageFiles)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(clean, "package", file)), File.ReadAllBytes(Path.Combine(Package, file)));
        }

        PakContentManifest packageManifest = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        string bundle = Assert.Single(packageManifest.Packages).FileName;
        using var archive = AibouPakArchive.OpenFile(Path.Combine(Package, bundle), PakCompressionCodecs.CreateRegistry());
        Assert.Equal("Two", LevelLoader.Deserialize(archive.ReadBytes("Levels/start.aiboulvl")).Name);
        Assert.Equal("Hero", PrefabSerializer.Deserialize(archive.ReadBytes("hero.aibouprefab")).Name);
        ShaderVariantArchive shaders = ShaderVariantArchive.Open("wgsl", archive.ReadBytes("Shaders/shaders.bin"));
        Assert.NotEmpty(shaders.VariantIdentities);
        Wav16PcmData cookedAudio = OpusOggDecoder.Decode(archive.ReadBytes("tone.opus"));
        Assert.Equal(48000, cookedAudio.SampleRate);
        Assert.Equal(1, cookedAudio.Channels);
        using var cookedModel = new MemoryStream(archive.ReadBytes("ball.aiboubin"), writable: false);
        Assert.NotEmpty(AibouBinaryCodec.ReadModelPackage(cookedModel).Meshes);
    }

    [Fact]
    public void ShaderArchiveCooker_NormalizesAndTracksGraphicsBackendDeclarations()
    {
        ShaderArchiveCooker d3d12 = new(null, graphicsBackends: ["D3D12"]);
        ShaderArchiveCooker vulkan = new(null, graphicsBackends: ["Vulkan"]);
        ShaderArchiveCooker dualBackend = new(null, graphicsBackends: ["Vulkan", "D3D12"]);

        Assert.Equal(15, dualBackend.Version);
        Assert.NotEqual(d3d12.GetToolIdentity(), vulkan.GetToolIdentity());
        Assert.NotEqual(d3d12.GetToolIdentity(), dualBackend.GetToolIdentity());
        Assert.Throws<ArgumentException>(() =>
            new ShaderArchiveCooker(null, graphicsBackends: ["D3D12", "d3d12"]));
        Assert.Throws<ArgumentException>(() =>
            new ShaderArchiveCooker(null, graphicsBackends: ["D3D12", "Unknown"]));
        Assert.Throws<ArgumentException>(() =>
            new ShaderArchiveCooker(null, graphicsBackends: ["D3D12", ""]));
    }

    [Fact]
    public void ShaderArchiveCooker_AreaOnlyProfileRequestsLocalShadowPassAndRecordsBudget()
    {
        const string json = """
            {
              "renderer": {
                "useDefault3DPasses": true,
                "maxShadowedSpotLights": 0,
                "maxShadowedPointLights": 0,
                "maxShadowedAreaLights": 1,
                "localShadowSlotBudget": 24
              }
            }
            """;
        ShaderCookConfiguration configuration = ShaderArchiveCooker.ParseConfiguration(
            System.Text.Encoding.UTF8.GetBytes(json));
        RendererOptions options = configuration.Renderer.ToRendererOptions();
        RendererPassPlan plan = RendererPassPlan.Create(
            options,
            new RendererShaderTier("desktop"),
            compilerAvailable: true,
            RHIShaderTarget.Hlsl6_6);
        IReadOnlyDictionary<string, string> cookedOptions = RendererShaderConfiguration.GetCookRelevantOptions(options);

        Assert.Equal(0, options.MaxShadowedSpotLights);
        Assert.Equal(0, options.MaxShadowedPointLights);
        Assert.Equal(1, options.MaxShadowedAreaLights);
        Assert.Equal(24, options.LocalShadowSlotBudget);
        Assert.True(plan.Contains(RendererPassPlan.RendererPassFlags.LocalShadow));
        Assert.Equal("1", cookedOptions["maxShadowedAreaLights"]);
        Assert.Equal("24", cookedOptions["localShadowSlotBudget"]);
    }

    [Fact]
    public void ShaderGraphAssetCooker_PackagesJsonGraphAtStableAssetPath()
    {
        ShaderGraphAssetCooker cooker = new();

        Assert.True(cooker.CanCook("Graphs/Painted.aibougraph"));
        Assert.True(cooker.CanCook("Graphs/Painted.aibougraph.json"));
        Assert.Equal("Graphs/Painted.aibougraph", cooker.GetCookedRelativePath("Graphs/Painted.aibougraph.json"));
        Assert.Equal("Graphs/Painted.aibougraph", cooker.GetCookedRelativePath("Graphs/Painted.aibougraph"));
    }

    [Fact]
    public async Task MaterialPreflight_AllowsUnresolvedGraphIdsUntilAggregateValidation()
    {
        byte[] bytes = """{ "version": 1, "template": "game:ceramic" }"""u8.ToArray();

        await AssetValidation.ValidateAsync("Materials/Ceramic.aiboumat", bytes);
    }

    [Fact]
    public async Task BakedGiAssets_ValidateAndRejectCorruptedPayloads()
    {
        var lightmap = new Aibou.Rendering.Baking.BakedLightmap(
            2,
            2,
            [Vector3.One, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ],
            [1, 1, 0, 1]);
        byte[] lmBytes;
        using (var ms = new MemoryStream())
        {
            lightmap.Write(ms);
            lmBytes = ms.ToArray();
        }

        await AssetValidation.ValidateAsync("Lighting/Apartment.aiblm", lmBytes);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => AssetValidation.ValidateAsync("Lighting/Truncated.aiblm", lmBytes[..^3]));

        var volumeDesc = new Aibou.Rendering.Lighting.IrradianceVolumeDesc
        {
            Min = Vector3.Zero,
            Max = new Vector3(2f, 2f, 2f),
            Spacing = 2f
        };
        (int dimX, int dimY, int dimZ) = Aibou.Rendering.Lighting.IrradianceVolumeLayout.ComputeDimensions(in volumeDesc);
        var probes = new Aibou.Rendering.Baking.BakedProbeVolume(
            volumeDesc,
            dimX,
            dimY,
            dimZ,
            new Vector4[dimX * dimY * dimZ * 3]);
        byte[] pvBytes;
        using (var ms = new MemoryStream())
        {
            probes.Write(ms);
            pvBytes = ms.ToArray();
        }

        await AssetValidation.ValidateAsync("Lighting/Apartment.aibpv", pvBytes);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => AssetValidation.ValidateAsync("Lighting/Truncated.aibpv", pvBytes[..^5]));
    }

    [Fact]
    public async Task ShaderArchiveCooker_RequiresNagaForWebGpuCooking()
    {
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var cooker = new ShaderArchiveCooker(
            null,
            graphicsBackends: ["WebGPU"],
            nagaExecutable: Path.Combine(_root, "missing-naga.exe"));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await cooker.CookAsync(new AssetCookContext(
                Path.Combine(Source, "unused"),
                "Aibou.Default.aiboushaders",
                outputPath,
                "Shaders/shaders.bin",
                "web")));

        Assert.Contains("WGSL cooking requires the Naga semantic validator", error.Message);
    }

    [Fact]
    public async Task ShaderArchiveCooker_BundlesEveryDeclaredBackendArchive()
    {
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        HashSet<string> compiledFormats = new(StringComparer.Ordinal);
        var cooker = new ShaderArchiveCooker(
            null,
            graphicsBackends: ["D3D12", "Vulkan"],
            compilerFactory: format =>
            {
                compiledFormats.Add(format);
                return new TestShaderCompiler(format);
            });

        await cooker.CookAsync(new AssetCookContext(
            Path.Combine(Source, "unused"),
            "Aibou.Default.aiboushaders",
            outputPath,
            "Shaders/shaders.bin",
            "windows"));

        byte[] bundle = File.ReadAllBytes(outputPath);
        Assert.Equal(["dxil", "spirv"], compiledFormats.Order(StringComparer.Ordinal));
        Assert.NotEmpty(ShaderVariantArchive.Open("dxil", bundle).VariantIdentities);
        Assert.NotEmpty(ShaderVariantArchive.Open("spirv", bundle).VariantIdentities);
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Open("wgsl", bundle));
    }

    [Fact]
    public async Task ShaderArchiveCooker_RejectsBackendDeclarationsUnsupportedByTarget()
    {
        IOException error = await Assert.ThrowsAnyAsync<IOException>(() =>
            ContentCooker.BuildWithDiagnosticsAsync(
                Source,
                Output,
                "windows",
                graphicsBackends: ["WebGPU"]));

        Assert.Contains("Graphics backend(s) WebGPU are not supported for the 'windows' cook target", error.Message);
        Assert.False(File.Exists(Path.Combine(Package, "manifest.json")));
    }

    [Fact]
    public async Task PackageValidation_RequiresManifestListedWebBundleFiles()
    {
        await ContentCooker.BuildAsync(Source, Output, "web");
        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        PakContentPackage package = Assert.Single(manifest.Packages);
        Assert.StartsWith("bundles/", package.FileName, StringComparison.Ordinal);
        ContentCooker.VerifyPackageOutput(Package);
        Assert.Equal(0, (await VerifyPackageWithCliAsync(Package)).ExitCode);

        File.Delete(Path.Combine(Package, package.FileName.Replace('/', Path.DirectorySeparatorChar)));
        FileNotFoundException error = Assert.Throws<FileNotFoundException>(() =>
            ContentCooker.VerifyPackageOutput(Package));
        Assert.Contains(package.FileName, error.Message);
        (int exitCode, string cliError) = await VerifyPackageWithCliAsync(Package);
        Assert.NotEqual(0, exitCode);
        Assert.Contains(package.FileName, cliError);
    }

    private sealed class TestShaderCompiler(string format) : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) =>
            new(System.Text.Encoding.UTF8.GetBytes($"{format}:{request.EntryPoint}"), format, FromCache: false);
    }

    private sealed class RecordingShaderCompiler(string format) : IShaderCompiler
    {
        public List<ShaderCompileRequest> Requests { get; } = [];

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            Requests.Add(request);
            return new(System.Text.Encoding.UTF8.GetBytes($"{format}:{request.EntryPoint}"), format, FromCache: false);
        }
    }

    [Fact]
    public async Task ModelCooker_PreservesExtendedSkinningThroughNormalRebuildAndPackageRead()
    {
        string sourcePath = Path.Combine(Source, "weighted.glb");
        string outputPath = Path.Combine(Output, "weighted.aiboubin");
        File.WriteAllBytes(sourcePath, CreateUnsignedShortSkinGlb());

        var cooker = new ModelCooker();
        Assert.Equal(3, cooker.Version);
        AssetCookResult result = await cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "weighted.glb",
            outputPath,
            "weighted.aiboubin",
            "windows"));

        Assert.Equal(3, Assert.Single(result.SkinningDiagnostics!).ReducedVertexCount);
        using var cooked = File.OpenRead(outputPath);
        AibouModelPackage package = AibouBinaryCodec.ReadModelPackage(cooked);
        AibouMesh mesh = Assert.Single(package.Meshes);
        Assert.NotNull(package.Skeleton);
        Assert.Equal(257, package.Skeleton!.Joints.Length);
        Assert.Equal(mesh.Vertices.Length, mesh.SkinInfluenceRanges.Length);
        Assert.Equal(mesh.Vertices.Length, mesh.SmoothedNormals.Length);
        Assert.Contains(mesh.SkinInfluences, influence => influence.BoneIndex == 256);
        Assert.Equal(256, mesh.HeadBoneIndex);
    }

    [Fact]
    public async Task SkinningLimitChangesInvalidateCookedModelsAndPreserveNinthWeight()
    {
        File.WriteAllBytes(Path.Combine(Source, "weighted.glb"), CreateUnsignedShortSkinGlb());
        var reduced = await ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "web");
        Assert.Single(reduced.SkinningDiagnostics);
        var options = new GltfSkinningOptions { MaximumInfluences = int.MaxValue };
        var full = await ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "web", skinning: options);
        Assert.Equal(1, full.Cooked);
        Assert.Empty(full.SkinningDiagnostics);
        var cached = await ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "web", skinning: options);
        Assert.Equal(0, cached.Cooked);
        using var stream = new MemoryStream(ReadCookedObjects(Output)["weighted.aiboubin"]);
        var mesh = Assert.Single(AibouBinaryCodec.ReadModelPackage(stream).Meshes);
        Assert.Equal(3, mesh.SkinInfluenceRanges.Length);
        foreach (var range in mesh.SkinInfluenceRanges)
        {
            Assert.Equal(5u, range.Count);
            var ninth = mesh.SkinInfluences[range.Offset + 4];
            Assert.Equal(7u, ninth.BoneIndex);
            Assert.Equal(0.01f / 1.08f, ninth.Weight, 6);
        }
    }

    [Fact]
    public async Task ContentCooker_ReportsSkinningReductionsOnCookAndCacheHit()
    {
        File.WriteAllBytes(Path.Combine(Source, "weighted.glb"), CreateUnsignedShortSkinGlb());

        CookBuildResult first = await ContentCooker.BuildWithDiagnosticsAsync(
            Source,
            Output,
            "windows",
            FormatPipeline());
        CookSkinningDiagnostic diagnostic = Assert.Single(first.SkinningDiagnostics);
        Assert.Equal("weighted.glb", diagnostic.SourcePath);
        Assert.Equal(3, diagnostic.Diagnostic.ReducedVertexCount);

        CookBuildResult cached = await ContentCooker.BuildWithDiagnosticsAsync(
            Source,
            Output,
            "windows",
            FormatPipeline());
        Assert.Equal(1, cached.Reused);
        Assert.Equal(first.SkinningDiagnostics, cached.SkinningDiagnostics);
    }

    [Fact]
    public async Task ModelCooker_LodRebuildPreservesSourceHeadBoneIndex()
    {
        string sourcePath = Path.Combine(Source, "mock.glb");
        string outputPath = Path.Combine(Output, "mock.aiboubin");
        File.WriteAllBytes(sourcePath, []);
        var sourcePackage = new AibouModelPackage
        {
            Name = "head-index",
            Skeleton = new AibouSkeleton { Joints = Enumerable.Range(0, 6).Select(_ => new SkeletonJoint()).ToArray() }
        };
        sourcePackage.Meshes.Add(new AibouMesh
        {
            Name = "mesh",
            HeadBoneIndex = 5,
            Vertices =
            [
                new AibouVertex { Position = Vector3.Zero, Normal = Vector3.UnitZ },
                new AibouVertex { Position = Vector3.UnitX, Normal = Vector3.UnitZ },
                new AibouVertex { Position = Vector3.UnitY, Normal = Vector3.UnitZ }
            ],
            Indices = [0, 1, 2]
        });
        var cooker = new ModelCooker(new PackageImporter(sourcePackage));

        await cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "mock.glb",
            outputPath,
            "mock.aiboubin",
            "windows"));

        using var cooked = File.OpenRead(outputPath);
        AibouMesh rebuilt = Assert.Single(AibouBinaryCodec.ReadModelPackage(cooked).Meshes);
        Assert.Equal(5, rebuilt.HeadBoneIndex);
        Assert.NotEmpty(rebuilt.Lods);
    }

    [Fact]
    public void ImporterRejectsLimitsBelowTheInlineStreamWidth()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new GltfAssetImporter(null, new GltfSkinningOptions { MaximumInfluences = 3 }));
    }

    [Theory]
    [InlineData("return Base();", "float Unused() { return Base() * 2.0; }", true)]
    [InlineData("return Base() * 2.0;", "", false)]
    [InlineData("return Other();", "float Other() { return 2.0; }", false)]
    [InlineData("return Base() * SCALE;", "", false)]
    [InlineData("return Base();", "struct Extra { float Value; };", false)]
    public void ReachableHlslCompiler_SharesShadersThatDifferOnlyInUnreachableFunctions(string body, string extra, bool shared)
    {
        var inner = new RecordingCompiler();
        var compiler = new ReachableHlslCompiler(inner);

        compiler.Compile(CreateHlslRequest("return Base();", string.Empty, "1"));
        compiler.Compile(CreateHlslRequest(body, extra, "2"));

        Assert.Equal(shared ? 1 : 2, inner.Requests.Count);
    }

    [Theory]
    [InlineData("#if SCALE > 1\nfloat Extra() { return 1.0; }\n#endif")]
    [InlineData("#define TWICE(x) x x")]
    [InlineData("#define EMPTY\nfloat Extra() EMPTY { return 1.0; }")]
    [InlineData("/* { */")]
    [InlineData("float RayQueryOutput;")]
    public void ReachableHlslCompiler_CompilesSourceItCannotReduceAsWritten(string extra)
    {
        var inner = new RecordingCompiler();
        ShaderCompileRequest request = CreateHlslRequest("return Base();", extra, "1");

        new ReachableHlslCompiler(inner).Compile(request);

        Assert.Same(request, Assert.Single(inner.Requests));
    }

    [Fact]
    public void ReachableHlslCompiler_AppliesNamedConditionalsAndReportsErrorsFromTheFullSource()
    {
        ShaderCompileRequest request = CreateHlslRequest(
            "return Base();",
            "#ifdef SCALE\nfloat Kept;\n#endif\n#ifndef SCALE\nfloat Dropped;\n#endif",
            "1");
        var inner = new RecordingCompiler(fails: true);

        Assert.Throws<InvalidOperationException>(() => new ReachableHlslCompiler(inner).Compile(request));

        Assert.Equal(2, inner.Requests.Count);
        Assert.Contains("Kept", inner.Requests[0].Source, StringComparison.Ordinal);
        Assert.DoesNotContain("Dropped", inner.Requests[0].Source, StringComparison.Ordinal);
        Assert.Same(request, inner.Requests[1]);
    }

    private static ShaderCompileRequest CreateHlslRequest(string body, string extra, string scale) => new(
        "Test",
        "#line 1 \"Test.hlsl\"\n" +
        "cbuffer Constants : register(b0)\n{\n    float4 Tint;\n}\n" +
        "static const float Weights[2] = { 1.0, 2.0 };\n" +
        "float Base() { return Weights[0]; } // comment\n" +
        extra + "\n" +
        "float4 Main() : SV_Target\n{\n    " + body + "\n}\n",
        "Main",
        ShaderStage.Pixel,
        new Dictionary<string, string> { ["SCALE"] = scale });

    private sealed class RecordingCompiler(bool fails = false) : IShaderCompiler
    {
        public List<ShaderCompileRequest> Requests { get; } = [];

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            Requests.Add(request);
            return fails
                ? throw new InvalidOperationException("Broken shader.")
                : new ShaderCompileResult([1], "key", FromCache: false);
        }
    }

    [Theory]
    [InlineData("0", 2)]
    [InlineData("many", 2)]
    [InlineData("2", 0)]
    public async Task CookerCli_TakesAJobCount(string jobs, int expectedExitCode)
    {
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in (string[])[Path.Combine(AppContext.BaseDirectory, "Aibou.Cooker.dll"), "cook", "--source", Source, "--output", Output, "--target", "web", "-j", jobs])
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await stdout;
        Assert.True(expectedExitCode == process.ExitCode, await stderr);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void CookJobs_RunsNestedWorkAndThrowsTheEarliestFailure(int count)
    {
        var jobs = new CookJobs(count);
        int completed = 0;
        jobs.For(20, _ => jobs.For(20, _ => Interlocked.Increment(ref completed)));
        Assert.Equal(400, completed);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => jobs.For(200, i =>
        {
            if (i is 5 or 6 or 7)
            {
                Thread.Sleep(i == 5 ? 100 : 0);
                throw new InvalidOperationException($"{i}");
            }
        }));
        Assert.Equal("5", error.Message);
    }

    [Theory]
    [InlineData(64, 32)]
    [InlineData(37, 18)]
    [InlineData(3, 70)]
    public void TextureCooker_SharedBlocksMatchEncodingTheWholeImage(int width, int height)
    {
        var random = new Random(7);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool flat = x < width / 2;
                for (int channel = 0; channel < 4; channel++)
                {
                    pixels[(y * width + x) * 4 + channel] = flat ? (byte)(60 * channel + 70) : (byte)random.Next(256);
                }
            }
        }

        foreach (CompressionFormat format in (CompressionFormat[])[CompressionFormat.Bc7, CompressionFormat.Bc5, CompressionFormat.Bc4])
        {
            var encoder = new BcEncoder(format);
            encoder.Options.IsParallel = false;
            encoder.OutputOptions.GenerateMipMaps = true;
            encoder.OutputOptions.Quality = CompressionQuality.BestQuality;
            encoder.InputOptions.Bc4Component = ColorComponent.R;
            encoder.InputOptions.Bc5Component1 = ColorComponent.R;
            encoder.InputOptions.Bc5Component2 = ColorComponent.G;
            Assert.Equal(
                encoder.EncodeToRawBytes(pixels, width, height, PixelFormat.Rgba32),
                TextureCooker.EncodeLevels(pixels, width, height, format, new CookJobs(4)));
        }
    }

    [Fact]
    public async Task ParallelCookMatchesSerialCookIncludingShaders()
    {
        File.WriteAllBytes(Path.Combine(Source, "model.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        string serial = Path.Combine(_root, "serial");
        string parallel = Path.Combine(_root, "parallel");
        await ContentCooker.BuildWithDiagnosticsAsync(Source, serial, "web", jobCount: 1);
        await ContentCooker.BuildWithDiagnosticsAsync(Source, parallel, "web", jobCount: 8);

        Dictionary<string, byte[]> expected = PackageSnapshot(Path.Combine(serial, "package"));
        Dictionary<string, byte[]> actual = PackageSnapshot(Path.Combine(parallel, "package"));
        Assert.Equal(expected.Keys, actual.Keys);
        Assert.All(expected, file => Assert.True(file.Value.AsSpan().SequenceEqual(actual[file.Key]), file.Key));
        Assert.Equal(
            File.ReadAllText(Path.Combine(serial, "cook-manifest.json")),
            File.ReadAllText(Path.Combine(parallel, "cook-manifest.json")));
    }

    [Fact]
    public async Task ParallelCookReportsTheFirstBrokenAsset()
    {
        File.WriteAllBytes(Path.Combine(Source, "a.png"), new byte[200_000]);
        File.WriteAllBytes(Path.Combine(Source, "b.png"), [1]);
        File.WriteAllBytes(Path.Combine(Source, "c.png"), [1]);
        AssetCookException error = await Assert.ThrowsAsync<AssetCookException>(() =>
            ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "web", jobCount: 8));
        Assert.Equal("a.png", error.Diagnostic.SourcePath);
    }

    [Theory]
    [InlineData(null, 8)]
    [InlineData("all", 9)]
    [InlineData("6", 6)]
    [InlineData("3", 0)]
    [InlineData("-1", 0)]
    [InlineData("abc", 0)]
    [InlineData("", 0)]
    public async Task CookerCli_ValidatesLimitsAndReportsSkinInfluenceReductionWarnings(string? limit, int retained)
    {
        File.WriteAllBytes(Path.Combine(Source, "weighted.glb"), CreateUnsignedShortSkinGlb());
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        string cookerAssemblyPath = Path.Combine(
            AppContext.BaseDirectory,
            $"{typeof(ContentCooker).Assembly.GetName().Name}.dll");
        startInfo.ArgumentList.Add(cookerAssemblyPath);
        startInfo.ArgumentList.Add("cook");
        startInfo.ArgumentList.Add("--source");
        startInfo.ArgumentList.Add(Source);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(Output);
        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add("web");
        if (limit is not null)
        {
            startInfo.ArgumentList.Add("--max-influences");
            if (limit.Length > 0)
            {
                startInfo.ArgumentList.Add(limit);
            }
        }

        using var process = Process.Start(startInfo)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string errorOutput = await stderr;
        if (retained == 0)
        {
            Assert.Equal(2, process.ExitCode);
            Assert.Contains("Usage: Aibou.Cooker", errorOutput);
            return;
        }
        Assert.Equal(0, process.ExitCode);
        Assert.Contains("reused for web.", await stdout);
        using var stream = new MemoryStream(ReadCookedObjects(Output)["weighted.aiboubin"]);
        var mesh = Assert.Single(AibouBinaryCodec.ReadModelPackage(stream).Meshes);
        Assert.All(mesh.SkinInfluenceRanges, range => Assert.Equal((uint)(retained - 4), range.Count));
        if (retained == 9)
        {
            Assert.DoesNotContain("AIBOU2001", errorOutput);
            return;
        }
        Assert.Contains("warning AIBOU2001", errorOutput);
        Assert.Contains("reduced skin influences on 3 vertices", errorOutput);
        Assert.Contains("maximum discarded weight", errorOutput);
    }

    private sealed class PackageImporter(AibouModelPackage package) : IAssetImporter
    {
        public string Name => "TestImporter";
        public bool CanImport(string uri) => uri.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
        public Task<AibouModelPackage> ImportModelAsync(
            string uri,
            Stream stream,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(package);
    }

    private static byte[] CreateUnsignedShortSkinGlb()
    {
        using var binary = new MemoryStream();
        using var writer = new BinaryWriter(binary, System.Text.Encoding.UTF8, leaveOpen: true);
        var bufferViews = new JsonArray();
        var accessors = new JsonArray();

        int AddFloatAccessor(float[] values, int count, string type)
        {
            int view = AddView(() =>
            {
                foreach (float value in values)
                {
                    writer.Write(value);
                }
            });
            accessors.Add((JsonNode)new JsonObject
            {
                ["bufferView"] = view,
                ["componentType"] = 5126,
                ["count"] = count,
                ["type"] = type
            });
            return accessors.Count - 1;
        }

        int AddUShortAccessor(ushort[] values, int count, string type)
        {
            int view = AddView(() =>
            {
                foreach (ushort value in values)
                {
                    writer.Write(value);
                }
            });
            accessors.Add((JsonNode)new JsonObject
            {
                ["bufferView"] = view,
                ["componentType"] = 5123,
                ["count"] = count,
                ["type"] = type
            });
            return accessors.Count - 1;
        }

        int AddView(Action write)
        {
            while ((binary.Position & 3) != 0)
            {
                writer.Write((byte)0);
            }
            int offset = checked((int)binary.Position);
            write();
            int length = checked((int)binary.Position - offset);
            bufferViews.Add((JsonNode)new JsonObject
            {
                ["buffer"] = 0,
                ["byteOffset"] = offset,
                ["byteLength"] = length
            });
            return bufferViews.Count - 1;
        }

        int positions = AddFloatAccessor([0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f], 3, "VEC3");
        int joints0 = AddUShortAccessor([0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3], 3, "VEC4");
        int weights0 = AddFloatAccessor(
            [.2f, .2f, .2f, .2f, .2f, .2f, .2f, .2f, .2f, .2f, .2f, .2f],
            3,
            "VEC4");
        int joints1 = AddUShortAccessor([256, 4, 5, 6, 256, 4, 5, 6, 256, 4, 5, 6], 3, "VEC4");
        int weights1 = AddFloatAccessor(
            [.15f, .04f, .04f, .04f, .15f, .04f, .04f, .04f, .15f, .04f, .04f, .04f],
            3,
            "VEC4");
        int joints2 = AddUShortAccessor([7, 0, 0, 0, 7, 0, 0, 0, 7, 0, 0, 0], 3, "VEC4");
        int weights2 = AddFloatAccessor([.01f, 0f, 0f, 0f, .01f, 0f, 0f, 0f, .01f, 0f, 0f, 0f], 3, "VEC4");
        int indices = AddUShortAccessor([0, 1, 2], 3, "SCALAR");
        writer.Flush();

        var nodes = new JsonArray();
        var sceneNodes = new JsonArray();
        var skinJoints = new JsonArray();
        for (int i = 0; i < 257; i++)
        {
            nodes.Add((JsonNode)new JsonObject { ["name"] = i == 256 ? "head" : $"joint{i}" });
            sceneNodes.Add((JsonNode)JsonValue.Create(i)!);
            skinJoints.Add((JsonNode)JsonValue.Create(i)!);
        }
        nodes.Add((JsonNode)new JsonObject { ["name"] = "mesh", ["mesh"] = 0, ["skin"] = 0 });
        sceneNodes.Add((JsonNode)JsonValue.Create(257)!);

        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = binary.Length }),
            ["bufferViews"] = bufferViews,
            ["accessors"] = accessors,
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["name"] = "Weighted",
                ["primitives"] = new JsonArray(new JsonObject
                {
                    ["attributes"] = new JsonObject
                    {
                        ["POSITION"] = positions,
                        ["JOINTS_0"] = joints0,
                        ["WEIGHTS_0"] = weights0,
                        ["JOINTS_1"] = joints1,
                        ["WEIGHTS_1"] = weights1,
                        ["JOINTS_2"] = joints2,
                        ["WEIGHTS_2"] = weights2
                    },
                    ["indices"] = indices
                })
            }),
            ["nodes"] = nodes,
            ["skins"] = new JsonArray(new JsonObject { ["joints"] = skinJoints }),
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = sceneNodes }),
            ["scene"] = 0
        };
        byte[] json = System.Text.Encoding.UTF8.GetBytes(root.ToJsonString());
        int paddedJsonLength = (json.Length + 3) & ~3;
        int paddedBinaryLength = (checked((int)binary.Length) + 3) & ~3;
        using var glb = new MemoryStream();
        using (var glbWriter = new BinaryWriter(glb, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            glbWriter.Write(0x46546C67u);
            glbWriter.Write(2u);
            glbWriter.Write(checked((uint)(12 + 8 + paddedJsonLength + 8 + paddedBinaryLength)));
            glbWriter.Write((uint)paddedJsonLength);
            glbWriter.Write(0x4E4F534Au);
            glbWriter.Write(json);
            for (int i = json.Length; i < paddedJsonLength; i++)
            {
                glbWriter.Write((byte)' ');
            }
            glbWriter.Write((uint)paddedBinaryLength);
            glbWriter.Write(0x004E4942u);
            binary.Position = 0;
            binary.CopyTo(glb);
            for (int i = checked((int)binary.Length); i < paddedBinaryLength; i++)
            {
                glbWriter.Write((byte)0);
            }
        }
        return glb.ToArray();
    }

    [Fact]
    public async Task ContentCooker_PreservesAssetCookerCancellation()
    {
        File.WriteAllBytes(Path.Combine(Source, "data.blob"), [9, 8, 7]);
        using var cancellation = new CancellationTokenSource();
        var pipeline = new AssetCookingPipeline().Register(new BlobCooker(1, cancellation));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ContentCooker.BuildAsync(Source, Output, "windows", pipeline, "Release"));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task TargetAndConfigurationArePartOfIncrementalCookKey()
    {
        File.WriteAllBytes(Path.Combine(Source, "data.blob"), [9, 8, 7]);
        AssetCookingPipeline pipeline = new AssetCookingPipeline().Register(new BlobCooker(1));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "windows", pipeline, "Release"));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "web", pipeline, "Release"));
        Assert.Equal((0, 1), await ContentCooker.BuildAsync(Source, Output, "web", pipeline, "Release"));
        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, "web", pipeline, "Debug"));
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

        Assert.Equal((1, 0), await ContentCooker.BuildAsync(Source, Output, target, FormatPipeline()));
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
        await ContentCooker.BuildAsync(Source, firstOutput, "windows", FormatPipeline());
        await ContentCooker.BuildAsync(Source, secondOutput, "windows", FormatPipeline());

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
        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        string bundlePath = Path.Combine(Package, manifest.Packages[0].FileName.Replace('/', Path.DirectorySeparatorChar));
        using var archive = AibouPakArchive.OpenFile(bundlePath);
        Assert.True(archive.TryGetEntry("tone.opus", out PakEntry entry));
        Assert.Equal(PakCodec.None, entry.Codec);
        Wav16PcmData audio = OpusOggDecoder.Decode(archive.ReadBytes("tone.opus"));
        Assert.Equal(48000, audio.SampleRate);
        Assert.Equal(1, audio.Channels);
        Assert.True(File.Exists(bundlePath + ".br"));
        Assert.True(File.Exists(bundlePath + ".gz"));
    }

    [Fact]
    public async Task PackagePruningRetainsListedWebBundlesAndDeletesStaleVariants()
    {
        File.WriteAllBytes(Path.Combine(Source, "tone.wav"), Wav16PcmDecoder.CreateSilentWav());
        await ContentCooker.BuildAsync(Source, Output, "web");
        PakContentManifest first = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        string oldBundle = Path.Combine(Package, first.Packages.Single().FileName.Replace('/', Path.DirectorySeparatorChar));

        File.WriteAllBytes(Path.Combine(Source, "second.wav"), Wav16PcmDecoder.CreateSilentWav(sampleFrames: 512));
        await ContentCooker.BuildAsync(Source, Output, "web");
        PakContentManifest current = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        string currentBundle = Path.Combine(Package, current.Packages.Single().FileName.Replace('/', Path.DirectorySeparatorChar));

        Assert.True(File.Exists(Path.Combine(Package, "manifest.json")));
        Assert.True(File.Exists(currentBundle));
        Assert.True(File.Exists(currentBundle + ".br"));
        Assert.True(File.Exists(currentBundle + ".gz"));
        Assert.False(File.Exists(oldBundle));
        Assert.False(File.Exists(oldBundle + ".br"));
        Assert.False(File.Exists(oldBundle + ".gz"));
    }

    [Fact]
    public async Task DesktopPackagingPartitionsStreamedLevelsFromSharedContent()
    {
        Directory.CreateDirectory(Path.Combine(Source, "Levels"));
        File.WriteAllText(
            Path.Combine(Source, "Levels", "one.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument { Name = "One" }));
        File.WriteAllText(
            Path.Combine(Source, "Levels", "two.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument { Name = "Two" }));
        File.WriteAllBytes(Path.Combine(Source, "shared.wav"), Wav16PcmDecoder.CreateSilentWav());
        var streaming = new LevelStreamingManifest
        {
            Cells =
            [
                new LevelCellDescriptor { Coord = new LevelCellCoord(0, 0), LevelUri = "Levels/one.aiboulvl" },
                new LevelCellDescriptor { Coord = new LevelCellCoord(1, 0), LevelUri = "Levels/two.aiboulvl" }
            ]
        };
        File.WriteAllBytes(
            Path.Combine(Source, "world" + LevelStreamingManifest.ManifestExtension),
            LevelStreamingManifest.SerializeJsonUtf8(streaming));

        await ContentCooker.BuildAsync(Source, Output, "windows", PackagingPipeline());

        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        Assert.Equal(3, manifest.Packages.Length);
        Assert.Contains(manifest.Assets, asset => asset.Path == "shared.wav" && asset.PackageFile == "shared.pak");
        Assert.Contains(manifest.Assets, asset => asset.Path == "world" + LevelStreamingManifest.ManifestExtension);
        Assert.Equal(2, manifest.Levels.Length);
        Assert.All(manifest.Levels, level => Assert.Equal(2, level.PackageFiles.Length));
        using (var provider = new MultiPakContentProvider(Package, PakCompressionCodecs.CreateRegistry()))
        {
            Assert.True(provider.CanHandle("pak://world" + LevelStreamingManifest.ManifestExtension));
            await provider.PrefetchLevelAsync(manifest.Levels[0].LevelUri);
            provider.ReleaseLevel(manifest.Levels[0].LevelUri);
        }

        string sharedPak = Path.Combine(Package, "shared.pak");
        string unchangedLevelPak = Path.Combine(Package, manifest.Levels.Single(level => level.LevelUri == "Levels/two.aiboulvl").PackageFiles.Single(file => file != "shared.pak"));
        byte[] sharedBefore = File.ReadAllBytes(sharedPak);
        byte[] unchangedLevelBefore = File.ReadAllBytes(unchangedLevelPak);
        File.WriteAllText(
            Path.Combine(Source, "Levels", "one.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument { Name = "One changed" }));

        await ContentCooker.BuildAsync(Source, Output, "windows", PackagingPipeline());

        Assert.Equal(sharedBefore, File.ReadAllBytes(sharedPak));
        Assert.Equal(unchangedLevelBefore, File.ReadAllBytes(unchangedLevelPak));
    }

    [Fact]
    public async Task WebPackagingCompressesOnlyBundlesWhoseContentsChanged()
    {
        Directory.CreateDirectory(Path.Combine(Source, "Levels"));
        string level = Path.Combine(Source, "Levels", "one.aiboulvl.json");
        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "One" }));
        File.WriteAllBytes(Path.Combine(Source, "shared.wav"), Wav16PcmDecoder.CreateSilentWav());
        File.WriteAllBytes(
            Path.Combine(Source, "world" + LevelStreamingManifest.ManifestExtension),
            LevelStreamingManifest.SerializeJsonUtf8(new LevelStreamingManifest
            {
                Cells = [new LevelCellDescriptor { LevelUri = "Levels/one.aiboulvl" }]
            }));
        await ContentCooker.BuildAsync(Source, Output, "web", PackagingPipeline());
        PakContentManifest first = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        string shared = first.Assets.Single(asset => asset.Path == "shared.wav").PackageFile;
        string changed = first.Packages.Single(package => package.FileName != shared).FileName;
        File.WriteAllText(Path.Combine(Package, shared + ".br"), "already compressed");

        File.WriteAllText(level, LevelLoader.SerializeJson(new LevelDocument { Name = "One changed" }));
        await ContentCooker.BuildAsync(Source, Output, "web", PackagingPipeline());

        PakContentManifest second = PakContentManifest.Deserialize(File.ReadAllBytes(Path.Combine(Package, "manifest.json")));
        Assert.Equal("already compressed", File.ReadAllText(Path.Combine(Package, shared + ".br")));
        string replacement = second.Packages.Single(package => package.FileName != shared).FileName;
        Assert.NotEqual(changed, replacement);
        Assert.True(File.Exists(Path.Combine(Package, replacement + ".br")));
        Assert.True(File.Exists(Path.Combine(Package, replacement + ".gz")));
        Assert.False(File.Exists(Path.Combine(Package, changed)));
    }

    [Fact]
    public void WgslSemanticShaderCompiler_ReportsTheFirstInvalidShaderAndDoesNotRememberIt()
    {
        string marker = Guid.NewGuid().ToString("N");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var compiler = new WgslSemanticShaderCompiler();
            InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            {
                compiler.Compile(Request("Valid", "return vec4f(1.0);"));
                compiler.Compile(Request("FirstInvalid", "return missing;"));
                compiler.Compile(Request("SecondInvalid", "return alsoMissing;"));
            });
            compiler.SavePassed();
            Assert.Contains("FirstInvalid", error.Message);
        }

        ShaderCompileRequest Request(string name, string body) => new(
            name,
            $"// {marker} {name}\n@fragment fn PS() -> @location(0) vec4f {{ {body} }}",
            "PS",
            ShaderStage.Pixel,
            TargetProfile: "wgsl");
    }

    [Fact]
    public async Task StreamingManifestCookerTracksLevelDependenciesAndReportsMissingLevelLocation()
    {
        Directory.CreateDirectory(Path.Combine(Source, "levels"));
        File.WriteAllText(
            Path.Combine(Source, "levels", "start.aiboulvl.json"),
            LevelLoader.SerializeJson(new LevelDocument { Name = "Start" }));
        string manifestPath = Path.Combine(Source, "world" + LevelStreamingManifest.ManifestExtension);
        File.WriteAllBytes(
            manifestPath,
            LevelStreamingManifest.SerializeJsonUtf8(new LevelStreamingManifest
            {
                Cells = [new LevelCellDescriptor { LevelUri = "levels/start.aiboulvl" }]
            }));

        await ContentCooker.BuildAsync(Source, Output, "windows", PackagingPipeline());
        using JsonDocument cookManifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        JsonElement streamingAsset = Assert.Single(
            cookManifest.RootElement.GetProperty("assets").EnumerateArray(),
            asset => asset.GetProperty("sourcePath").GetString() == "world" + LevelStreamingManifest.ManifestExtension);
        JsonElement dependency = Assert.Single(streamingAsset.GetProperty("dependencies").EnumerateArray());
        Assert.Equal("levels/start.aiboulvl", dependency.GetProperty("path").GetString());
        Assert.Equal("levels/start.aiboulvl.json", dependency.GetProperty("resolvedPath").GetString());
        Assert.False(string.IsNullOrWhiteSpace(dependency.GetProperty("objectSha256").GetString()));

        File.WriteAllBytes(
            manifestPath,
            LevelStreamingManifest.SerializeJsonUtf8(new LevelStreamingManifest
            {
                Cells = [new LevelCellDescriptor { LevelUri = "levels/missing.aiboulvl" }]
            }));
        IOException error = await Assert.ThrowsAnyAsync<IOException>(
            () => ContentCooker.BuildAsync(Source, Output, "windows", PackagingPipeline()));
        Assert.Contains("error AIBOU1001", error.Message);
        Assert.Contains("world" + LevelStreamingManifest.ManifestExtension + "(", error.Message);
        Assert.Contains("levels/missing.aiboulvl", error.Message);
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
        IOException missing = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
        Assert.Contains("level.aiboulvl.json", missing.Message);
        Assert.Contains("models/missing.glb", missing.Message);

        File.Delete(Path.Combine(Source, "level.aiboulvl.json"));
        File.WriteAllBytes(Path.Combine(Source, "other.glb"), SampleAssetGenerator.GeneratePbrGltf2Glb());
        File.WriteAllText(
            Path.Combine(Source, "material.aiboumat"),
            """{"version":1,"template":"Aibou/Standard","textures":{"baseColor":"other.glb"}}""");
        IOException wrongType = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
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

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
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

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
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
        await ContentCooker.BuildAsync(Source, Output, "web");
        Assert.Equal(3, Directory.GetFiles(Path.Combine(Output, "objects"), "*.object").Length);

        File.Delete(removed);
        await ContentCooker.BuildAsync(Source, Output, "web");
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Output, "objects"), "*.object").Length);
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
        await ContentCooker.BuildAsync(Source, Output, "web");
        Dictionary<string, byte[]> original = PackageSnapshot(Package);
        File.WriteAllText(Path.Combine(Source, file), "invalid");
        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
        Assert.Contains(file, error.Message);
        Assert.Equal(original, PackageSnapshot(Package));
    }

    [Fact]
    public async Task RejectsOverlappingOutputAndUnownedPak()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ContentCooker.BuildAsync(Source, Path.Combine(Source, "build"), "web"));
        Directory.CreateDirectory(Package);
        File.WriteAllText(Pak, "user data");
        await Assert.ThrowsAnyAsync<IOException>(() => ContentCooker.BuildAsync(Source, Output, "web"));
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
        Assert.Equal((2, 0), await ContentCooker.BuildAsync(Source, Output, "web"));
        Assert.Equal((0, 2), await ContentCooker.BuildAsync(Source, Output, "web"));

        Activity[] roots = activities.Where(activity => activity.OperationName == "Aibou.ContentCook").ToArray();
        Activity[] assets = activities.Where(activity => activity.OperationName == "Aibou.ContentCook.Asset").ToArray();
        Assert.Equal(2, roots.Length);
        Assert.Equal(4, assets.Length);
        Activity toneFirst = Assert.Single(assets, activity =>
            activity.GetTagItem("aibou.cooker.source")?.ToString() == "tone.wav" &&
            Equals(activity.GetTagItem("aibou.cooker.cache_hit"), false));
        Activity toneSecond = Assert.Single(assets, activity =>
            activity.GetTagItem("aibou.cooker.source")?.ToString() == "tone.wav" &&
            Equals(activity.GetTagItem("aibou.cooker.cache_hit"), true));
        Assert.Equal(2, roots[0].GetTagItem("aibou.cooker.assets_cooked"));
        Assert.Equal(2, roots[1].GetTagItem("aibou.cooker.assets_reused"));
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

        await ContentCooker.BuildAsync(Source, Output, "web");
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
        Directory.CreateDirectory(Path.Combine(Source, "Shaders"));
        File.WriteAllBytes(
            Path.Combine(Source, "textures", "white.png"),
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/U3sAAAAASUVORK5CYII="));
        File.WriteAllText(Path.Combine(Source, "Shaders", "compile.aiboushaders"), "{}");
        File.WriteAllText(
            Path.Combine(Source, "paint.aiboumat"),
            """{"version":1,"template":"Aibou/Standard","textures":{"baseColor":"textures/white.png"}}""");

        Assert.Equal((3, 0), await ContentCooker.BuildAsync(Source, Output, "web"));
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Output, "cook-manifest.json")));
        JsonElement material = Assert.Single(
            manifest.RootElement.GetProperty("assets").EnumerateArray(),
            asset => asset.GetProperty("sourcePath").GetString() == "paint.aiboumat");
        JsonElement dependency = Assert.Single(material.GetProperty("dependencies").EnumerateArray());
        Assert.Equal("textures/white.png", dependency.GetProperty("path").GetString());
        Assert.Equal("textures/white.png", dependency.GetProperty("resolvedPath").GetString());
        Assert.False(string.IsNullOrWhiteSpace(dependency.GetProperty("objectSha256").GetString()));
        JsonElement shaderArchive = Assert.Single(
            manifest.RootElement.GetProperty("assets").EnumerateArray(),
            asset => asset.GetProperty("sourcePath").GetString() == "Shaders/compile.aiboushaders");
        JsonElement materialDependency = Assert.Single(shaderArchive.GetProperty("dependencies").EnumerateArray());
        Assert.Equal("../paint.aiboumat", materialDependency.GetProperty("path").GetString());
        Assert.Equal("paint.aiboumat", materialDependency.GetProperty("resolvedPath").GetString());
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Gpu)]
    public async Task ShaderArchive_ReplaysCustomOutlineAndGraphFromPackageWithoutCompiler()
    {
        var builder = new ShaderGraphBuilder("Game/Ceramic");
        builder.Surface(albedo: builder.Param("Tint", new Vector3(0.1f, 0.4f, 0.7f)));
        var graph = ShaderGraphAsset.Create("game:ceramic", builder.Build());
        await File.WriteAllTextAsync(Path.Combine(Source, "Ceramic.aibougraph"), ShaderGraphAssetCodec.Serialize(graph));
        await File.WriteAllTextAsync(Path.Combine(Source, "Ceramic.aiboumat"), """{"template":"game:ceramic","alphaCutoff":0.4}""");
        var surface = PaintedOutlineShader.Surface;
        await File.WriteAllTextAsync(Path.Combine(Source, "Glaze.aiboumat"), $$$"""
            {"surface":{"contractId":"{{{GlazeShader.Surface.ContractAssetId:D}}}","surfaceId":"{{{GlazeShader.Surface.SurfaceId:D}}}"}}
            """);
        await File.WriteAllTextAsync(Path.Combine(Source, "Paint.aiboumat"), $$$"""
            {"surface":{"contractId":"{{{surface.ContractAssetId:D}}}","surfaceId":"{{{surface.SurfaceId:D}}}"}}
            """);
        await File.WriteAllTextAsync(Path.Combine(Source, "Shaders.aiboushaders"),
            """{"renderer":{"useDefault3DPasses":true,"enableProbeGi":false}}""");
        string? dxc = Environment.GetEnvironmentVariable("AIBOU_DXC_PATH") ??
            (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator)
                .Select(directory => Path.Combine(directory, "dxc.exe")).FirstOrDefault(File.Exists);
        await ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "windows", dxcPath: dxc,
            shaderAssemblies: [Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll")], graphicsBackends: ["D3D12"]);

        using var package = OpenSingleBundle(Package);
        var replay = ShaderGraphRuntime.Load(System.Text.Encoding.UTF8.GetString(package.ReadBytes("Ceramic.aibougraph")));
        Assert.Equal(graph.Graph.ContentHash, replay.Graph.ContentHash);
        var archive = ShaderVariantArchive.Open("dxil", package.ReadBytes("Shaders/shaders.bin"));
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            AdapterPreference = RHIAdapterPreference.Software, InitialWidth = 16, InitialHeight = 16
        });
        var library = new ShaderLibrary(device, archive, graphEmitter: new HlslGraphEmitter());
        var materials = new MaterialRegistry(library);
        var runtimeOnly = Assert.Throws<ShaderGraphAssetException>(() => library.RegisterShaderGraph(replay.Graph));
        Assert.Equal("AIBOU_GRAPH_RUNTIME_ONLY", runtimeOnly.Code);
        var ceramic = materials.RegisterGraph(replay);
        var paint = materials.RegisterSurface(surface, PaintedOutlineShader.Module);
        var glaze = materials.RegisterSurface(GlazeShader.Surface, GlazeShader.Module);
        Assert.Equal("InkPS", paint.Shader.GetPass(ShaderPassId.Outline)!.PixelEntryPoint);
        Assert.NotEqual("InkPS", ceramic.Shader.GetPass(ShaderPassId.Outline)!.PixelEntryPoint);
        try
        {
            foreach (var (file, template, handle) in new[] { ("Paint", paint, 1u), ("Ceramic", ceramic, 2u), ("Glaze", glaze, 3u) })
            {
                var dto = JsonSerializer.Deserialize(package.ReadBytes(file + ".aiboumat"), MaterialJsonContext.Default.MaterialAssetDto)!;
                var material = MaterialAssetValidator.ToMaterial(dto, file);
                var instance = materials.Resolve(new AssetHandle<AibouMaterial>(handle), material);
                Assert.Same(template, instance.Template);
                var mapping = MaterialShaderMapping.FromTemplate(material, template);
                foreach (var (pass, layout) in new[]
                {
                    (ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain),
                    (ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster),
                    (ShaderPassId.Outline, PipelineVariantCache.TargetLayoutOutline)
                })
                {
                    var features = pass == ShaderPassId.Outline ? mapping.Features & ShaderFeatureFlags.AlphaTest : mapping.Features;
                    var permutation = ShaderPermutationKey.Normalize(features | ShaderFeatureFlags.Skinned | ShaderFeatureFlags.Morph,
                        mapping.ShadingModel, template.Shader.SupportedFeatures, pass);
                    var key = new PipelineVariantKey(template.Shader.Id, pass, layout, mapping.State, permutation);
                    Assert.Equal(library.Pipelines.Get(key), library.Pipelines.Get(key));
                }
            }
            Assert.Equal(9, library.Pipelines.CreatedCount);
            var cutout = new AibouMaterial { AlphaCutoff = 0.4f };
            var switched = MaterialShaderMapping.FromTemplate(cutout, paint);
            var shadow = ShaderPermutationKey.Normalize(switched.Features | ShaderFeatureFlags.Skinned,
                switched.ShadingModel, paint.Shader.SupportedFeatures, ShaderPassId.ShadowCaster);
            Assert.True(shadow.FeatureFlags.HasFlag(ShaderFeatureFlags.AlphaTest));
            Assert.True(library.Pipelines.Get(new PipelineVariantKey(paint.Shader.Id, ShaderPassId.ShadowCaster,
                PipelineVariantCache.TargetLayoutShadowCaster, switched.State, shadow)).IsValid);
        }
        finally
        {
            library.Pipelines.Clear();
        }
    }

    [Fact]
    public async Task ShaderArchive_UnsupportedGameEntryFailsCookInsteadOfDroppingIt()
    {
        string game = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        IOException error = await Assert.ThrowsAnyAsync<IOException>(() =>
            ContentCooker.BuildWithDiagnosticsAsync(Source, Output, "web", shaderAssemblies: [game]));
        Assert.Contains("DesktopOnlyCook.MainCS", error.Message, StringComparison.Ordinal);
        Assert.Contains("WaveOperations", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Package, "manifest.json")));
    }

    [Fact]
    public async Task ShaderArchiveCooker_RejectsExplicitMeshletSurfaceHookRequest()
    {
        string sourcePath = Path.Combine(Source, "Shaders.aiboushaders");
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        File.WriteAllText(sourcePath, """
            {
              "renderer": { "useDefault3DPasses": true, "enableProbeGi": false },
              "extraPipelineVariants": [
                { "material": "WaveCutout.aiboumat", "pass": "MeshletForward", "targetLayoutId": 0 }
              ]
            }
            """);
        byte[] material = System.Text.Encoding.UTF8.GetBytes($$"""
            {"surface":{"contractId":"{{WaveCutoutShader.Surface.ContractAssetId:D}}","surfaceId":"{{WaveCutoutShader.Surface.SurfaceId:D}}"},"alphaCutoff":0.5}
            """);
        AssetCookAggregateInput input = new(
            "WaveCutout.aiboumat",
            "WaveCutout.aiboumat",
            "material",
            material,
            ReadOnlyMemory<byte>.Empty);
        ShaderArchiveCooker cooker = new(
            null,
            shaderAssemblies: [assembly],
            graphicsBackends: ["D3D12"],
            compilerFactory: format => new TestShaderCompiler(format));

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "Shaders.aiboushaders",
            outputPath,
            ShaderArchiveCooker.ArchivePath,
            "windows",
            aggregateInputs: [input])).AsTask());

        Assert.Contains("MeshletForward pass does not support them", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(outputPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShaderArchiveCooker_RejectsExplicitLightEvaluatorMeshletRequest(bool combined)
    {
        string sourcePath = Path.Combine(Source, "Shaders.aiboushaders");
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        string materialPath = combined ? "CombinedLightEvaluator.aiboumat" : "LightEvaluator.aiboumat";
        ShaderSurfaceReference surface = combined
            ? CombinedLightEvaluatorCookShader.Surface
            : LightEvaluatorCookShader.Surface;
        File.WriteAllText(sourcePath, $$"""
            {
              "renderer": { "useDefault3DPasses": true, "enableProbeGi": false },
              "extraPipelineVariants": [
                { "material": "{{materialPath}}", "pass": "MeshletForward", "targetLayoutId": 0 }
              ]
            }
            """);
        byte[] material = System.Text.Encoding.UTF8.GetBytes(
            $$$"""{"surface":{"contractId":"{{{surface.ContractAssetId:D}}}","surfaceId":"{{{surface.SurfaceId:D}}}"}}""");
        AssetCookAggregateInput input = new(
            materialPath,
            materialPath,
            "material",
            material,
            ReadOnlyMemory<byte>.Empty);
        ShaderArchiveCooker cooker = new(
            null,
            shaderAssemblies: [assembly],
            graphicsBackends: ["D3D12"],
            compilerFactory: format => new TestShaderCompiler(format));

        IOException error = await Assert.ThrowsAnyAsync<IOException>(() => cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "Shaders.aiboushaders",
            outputPath,
            ShaderArchiveCooker.ArchivePath,
            "windows",
            aggregateInputs: [input])).AsTask());

        Assert.Contains("MeshletForward pass does not support", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(outputPath));
    }

    [Fact]
    public async Task ShaderArchiveCooker_DefaultDesktopTiersSkipUnsupportedMeshletsOnly()
    {
        string sourcePath = Path.Combine(Source, "Shaders.aiboushaders");
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(sourcePath, """{"renderer":{"useDefault3DPasses":true,"enableProbeGi":false}}""");

        static AssetCookAggregateInput MaterialInput(string path, string json) => new(
            path,
            path,
            "material",
            System.Text.Encoding.UTF8.GetBytes(json),
            ReadOnlyMemory<byte>.Empty);

        AssetCookAggregateInput standard = MaterialInput("Standard.aiboumat", """{"template":"Aibou/Standard"}""");
        AssetCookAggregateInput glaze = MaterialInput(
            "Glaze.aiboumat",
            $$$"""{"surface":{"contractId":"{{{GlazeShader.Surface.ContractAssetId:D}}}","surfaceId":"{{{GlazeShader.Surface.SurfaceId:D}}}"}}""");
        AssetCookAggregateInput wave = MaterialInput(
            "WaveCutout.aiboumat",
            $$$"""{"surface":{"contractId":"{{{WaveCutoutShader.Surface.ContractAssetId:D}}}","surfaceId":"{{{WaveCutoutShader.Surface.SurfaceId:D}}}"},"alphaCutoff":0.5}""");
        AssetCookAggregateInput light = MaterialInput(
            "LightEvaluator.aiboumat",
            $$$"""{"surface":{"contractId":"{{{LightEvaluatorCookShader.Surface.ContractAssetId:D}}}","surfaceId":"{{{LightEvaluatorCookShader.Surface.SurfaceId:D}}}"}}""");
        AssetCookAggregateInput combined = MaterialInput(
            "CombinedLightEvaluator.aiboumat",
            $$$"""{"surface":{"contractId":"{{{CombinedLightEvaluatorCookShader.Surface.ContractAssetId:D}}}","surfaceId":"{{{CombinedLightEvaluatorCookShader.Surface.SurfaceId:D}}}"}}""");
        Dictionary<string, RecordingShaderCompiler> compilers = new(StringComparer.Ordinal);
        ShaderArchiveCooker cooker = new(
            null,
            shaderAssemblies: [assembly],
            graphicsBackends: ["D3D12", "Vulkan"],
            compilerFactory: format => compilers[format] = new RecordingShaderCompiler(format));

        await cooker.CookAsync(new AssetCookContext(
            sourcePath,
            "Shaders.aiboushaders",
            outputPath,
            ShaderArchiveCooker.ArchivePath,
            "windows",
            aggregateInputs: [standard, glaze, wave, light, combined]));

        byte[] bytes = File.ReadAllBytes(outputPath);
        string glazeShaderName = $"{GlazeShader.Module.Contract!.Name}/{Assert.Single(GlazeShader.Module.Contract.Surfaces).Name}"
            .Replace('/', '_');
        string waveShaderName = $"{WaveCutoutShader.Module.Contract!.Name}/{Assert.Single(WaveCutoutShader.Module.Contract.Surfaces).Name}"
            .Replace('/', '_');
        string lightShaderName = $"{LightEvaluatorCookShader.Module.Contract!.Name}/{Assert.Single(LightEvaluatorCookShader.Module.Contract.Surfaces).Name}"
            .Replace('/', '_');
        string combinedShaderName = $"{CombinedLightEvaluatorCookShader.Module.Contract!.Name}/{Assert.Single(CombinedLightEvaluatorCookShader.Module.Contract.Surfaces).Name}"
            .Replace('/', '_');
        Assert.True(Assert.Single(LightEvaluatorCookShader.Module.Contract.Surfaces).HasLightEvaluator);
        Assert.True(Assert.Single(CombinedLightEvaluatorCookShader.Module.Contract.Surfaces).HasLightEvaluator);
        foreach (string format in new[] { "dxil", "spirv" })
        {
            Assert.NotEmpty(ShaderVariantArchive.Open(format, bytes).VariantIdentities);
            ShaderCompileRequest[] requests = compilers[format].Requests.ToArray();
            Assert.Contains(requests, request => request.Name.StartsWith("Aibou_Standard_MeshletForward_", StringComparison.Ordinal));
            Assert.Contains(requests, request => request.Name.StartsWith($"{glazeShaderName}_ForwardMain_", StringComparison.Ordinal));
            Assert.Contains(requests, request => request.Name.StartsWith($"{waveShaderName}_ForwardMain_", StringComparison.Ordinal));
            Assert.Contains(requests, request => request.Name.StartsWith($"{lightShaderName}_ForwardMain_", StringComparison.Ordinal));
            Assert.Contains(requests, request => request.Name.StartsWith($"{combinedShaderName}_ForwardMain_", StringComparison.Ordinal));
            Assert.DoesNotContain(requests, request => request.Name.StartsWith($"{glazeShaderName}_MeshletForward_", StringComparison.Ordinal));
            Assert.DoesNotContain(requests, request => request.Name.StartsWith($"{waveShaderName}_MeshletForward_", StringComparison.Ordinal));
            Assert.DoesNotContain(requests, request => request.Name.StartsWith($"{lightShaderName}_MeshletForward_", StringComparison.Ordinal));
            Assert.DoesNotContain(requests, request => request.Name.StartsWith($"{combinedShaderName}_MeshletForward_", StringComparison.Ordinal));

            ShaderCompileRequest[] lightForwardRequests =
                requests.Where(request => request.Name.StartsWith($"{lightShaderName}_ForwardMain_Pixel_", StringComparison.Ordinal))
                .ToArray();
            ShaderCompileRequest[] combinedForwardRequests =
                requests.Where(request => request.Name.StartsWith($"{combinedShaderName}_ForwardMain_Pixel_", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(lightForwardRequests);
            Assert.NotEmpty(combinedForwardRequests);
            Assert.All(lightForwardRequests, lightForward =>
            {
                Assert.Contains("AIBOU_LIGHT_EVALUATOR", lightForward.Defines!.Keys);
                Assert.Equal(2, lightForward.Source.Split("EvaluateLight(", StringSplitOptions.None).Length - 1);
            });
            Assert.All(combinedForwardRequests, combinedForward =>
            {
                Assert.Contains("AIBOU_LIGHT_EVALUATOR", combinedForward.Defines!.Keys);
                Assert.Contains("AIBOU_SURFACE_EVALUATOR", combinedForward.Defines.Keys);
                Assert.Contains("AIBOU_COVERAGE", combinedForward.Defines.Keys);
                Assert.Contains("AIBOU_VERTEX_MODIFIER", combinedForward.Defines.Keys);
                Assert.Equal(2, combinedForward.Source.Split("EvaluateLight(", StringSplitOptions.None).Length - 1);
            });
        }
    }

    [Fact]
    public async Task ShaderArchive_DiscoversEveryLibraryEntryAndInvalidatesReusedContent()
    {
        await ContentCooker.BuildAsync(Source, Output, "web");
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.Drawing.Gpu.dll");
        GameShaderManifest manifest = new([assembly]);
        ShaderContract fillContract = Assert.Single(manifest.Contracts.Values, contract =>
            contract.Name == DrawingShaders.Fill.Name);
        Assert.Equal(ShaderContractKind.Program, fillContract.Kind);
        Assert.True(ShaderContractCodec.TryParseStableId(fillContract.AssetId, out _));
        Assert.Contains(manifest.Modules.Keys, name => name == DrawingShaders.Fill.Name);
        uint requiredFeatures = fillContract.RequiredFeatures |
            fillContract.Programs.Aggregate(0u, static (features, program) => features | program.RequiredFeatures) |
            fillContract.Entries.Aggregate(0u, static (features, entry) => features | entry.RequiredFeatures);
        Assert.Equal((ShaderFeature)requiredFeatures, manifest.Modules[DrawingShaders.Fill.Name].RequiredFeatures);
        Assert.NotEqual(manifest.Identity, new GameShaderManifest([]).Identity);

        CookBuildResult added = await ContentCooker.BuildWithDiagnosticsAsync(
            Source, Output, "web", shaderAssemblies: [assembly]);
        Assert.Equal(1, added.Cooked);
        using (AibouPakArchive package = OpenSingleBundle(Package))
        {
            var archive = ShaderVariantArchive.Open("wgsl", package.ReadBytes("Shaders/shaders.bin"));
            foreach (var entry in DrawingShaders.Fill.Entries)
            {
                ShaderCompileRequest request = DrawingShaders.Fill.CreateShaderCompileRequest(
                    RHIShaderTarget.Wgsl, EntryReference(DrawingShaders.Fill, entry));
                Assert.NotEmpty(archive.Compile(request).Bytecode);
            }
        }

        CookBuildResult unchanged = await ContentCooker.BuildWithDiagnosticsAsync(
            Source, Output, "web", shaderAssemblies: [assembly]);
        Assert.Equal(0, unchanged.Cooked);
        await ContentCooker.BuildAsync(Source, Output, "web");
        using AibouPakArchive removed = OpenSingleBundle(Package);
        var stripped = ShaderVariantArchive.Open("wgsl", removed.ReadBytes("Shaders/shaders.bin"));
        foreach (var entry in DrawingShaders.Fill.Entries)
        {
            var request = DrawingShaders.Fill.CreateShaderCompileRequest(
                RHIShaderTarget.Wgsl, EntryReference(DrawingShaders.Fill, entry));
            Assert.Throws<InvalidOperationException>(() => stripped.Compile(request));
        }
    }

    [Fact]
    public async Task ShaderArchive_ReplaysLibraryAndGameComputeKernelsWithoutLiveCompilation()
    {
        string sourcePath = Path.Combine(Source, "Shaders.aiboushaders");
        string outputPath = Path.Combine(Output, "Shaders", "shaders.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(sourcePath, """{"renderer":{"useDefault3DPasses":false}}""");
        var cooker = new ShaderArchiveCooker(null,
            shaderAssemblies:
            [
                Path.Combine(AppContext.BaseDirectory, "Aibou.VFX.dll"),
                Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll")
            ],
            graphicsBackends: ["D3D12", "Vulkan"],
            compilerFactory: static format => new RecordingShaderCompiler(format));
        await cooker.CookAsync(new AssetCookContext(sourcePath, "Shaders.aiboushaders",
            outputPath, ShaderArchiveCooker.ArchivePath, "windows"));

        byte[] bytes = await File.ReadAllBytesAsync(outputPath);
        GeneratedShaderModule[] modules =
        [
            VFX.VFXShaders.VortexKernel.Module, SparkBirth.Kernel.Module,
            VFX.VFXShaders.GridDiffusionKernel.Module, GridAdvect.Kernel.Module
        ];
        foreach (string format in new[] { "dxil", "spirv" })
        {
            var archive = ShaderVariantArchive.Open(format, bytes);
            foreach (var module in modules)
            {
                var entry = Assert.Single(module.Entries);
                var request = module.CreateShaderCompileRequest(RHIShaderTarget.Hlsl6_6, EntryReference(module, entry));
                Assert.Equal($"{format}:{entry.Name}", System.Text.Encoding.UTF8.GetString(archive.Compile(request).Bytecode));
            }
        }
    }

    private static ShaderEntryReference EntryReference(GeneratedShaderModule module, GeneratedShaderEntry entry) =>
        new(Guid.Parse(module.Contract!.AssetId), Guid.Parse(entry.AssetId), entry.Stage);

    [Fact]
    public void ShaderSetCooker_OrdersBindingsBeforeSurfaceEvaluatorModuleOnBothTargets()
    {
        foreach ((GeneratedShaderModule Module, ShaderSurfaceReference Surface, bool HasLightEvaluator) fixture in new[]
        {
            (SurfaceHooksCookShader.Module, SurfaceHooksCookShader.Surface, false),
            (SurfaceLightingCookShader.Module, SurfaceLightingCookShader.Surface, false),
            (CombinedLightEvaluatorCookShader.Module, CombinedLightEvaluatorCookShader.Surface, true)
        })
        {
            foreach (bool wgsl in new[] { false, true })
            {
                ShaderCompileRequest[] requests = CompileSurfacePixels(fixture.Module, fixture.Surface, wgsl);
                Assert.NotEmpty(requests);
                foreach (ShaderCompileRequest request in requests)
                {
                    int evaluatorIndex = request.Source.IndexOf("Evaluate(", StringComparison.Ordinal);
                    int bindingsIndex = evaluatorIndex > 0
                        ? request.Source.LastIndexOf(
                            "AibouSampleCustom0Texture(",
                            evaluatorIndex - 1,
                            StringComparison.Ordinal)
                        : -1;
                    Assert.True(
                        bindingsIndex >= 0 && evaluatorIndex > bindingsIndex,
                        $"{(wgsl ? "WGSL" : "HLSL")} must define AibouSampleCustom0Texture before the generated surface evaluator in '{request.Name}'.");
                    if (!wgsl && fixture.HasLightEvaluator)
                    {
                        Assert.Contains("AIBOU_LIGHT_EVALUATOR", request.Defines!.Keys);
                    }
                    if (fixture.Surface == SurfaceLightingCookShader.Surface)
                    {
                        Assert.Contains("return Light(authored, lights)", request.Source);
                    }
                }
            }
        }

        static ShaderCompileRequest[] CompileSurfacePixels(
            GeneratedShaderModule module,
            ShaderSurfaceReference surface,
            bool wgsl)
        {
            IShaderGraphEmitter emitter = wgsl ? new WgslGraphEmitter() : new HlslGraphEmitter();
            RHIShaderTarget target = wgsl ? RHIShaderTarget.Wgsl : RHIShaderTarget.Hlsl6_6;
            BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
            ShaderAsset shader = catalog.RegisterSurface(surface, module);
            MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(
                new AibouMaterial(),
                new MaterialTemplate(shader.Name, shader, shader.DefaultShadingModel));
            ShaderSet set = ShaderSet.ForRenderer(
                catalog.Shaders,
                [new ShaderSetMaterial("Surface", shader, mapping.Features, mapping.ShadingModel, mapping.State)],
                new RendererOptions { UseDefault3DPasses = true, EnableProbeGi = false },
                [new RendererShaderTier(wgsl ? "webgpu" : "desktop", shaderModel66: !wgsl)],
                target,
                sourceOverrides: catalog.SourceProvider,
                sourceFallback: catalog.SourceProvider,
                graphEmitter: emitter);
            RecordingShaderCompiler compiler = new(wgsl ? "wgsl" : "dxil");
            _ = ShaderSetCooker.Cook(
                set,
                wgsl ? "wgsl" : "dxil",
                target,
                catalog.SourceProvider,
                compiler);
            string prefix = $"{shader.Name.Replace('/', '_')}_ForwardMain_Pixel_";
            return compiler.Requests
                .Where(request => request.Name.StartsWith(prefix, StringComparison.Ordinal))
                .ToArray();
        }
    }

    [Fact]
    public void GameShaderManifest_DiscoversTemplateAndIncludeContracts()
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        AppContext.SetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed", null);
        GameShaderManifest manifest = new([assembly]);

        ShaderContract template = Assert.Single(
            manifest.Contracts.Values,
            contract => contract.Name == "DiscoveryTemplate");
        Assert.Equal(ShaderContractKind.Template, template.Kind);
        Assert.True(ShaderContractCodec.TryParseStableId(template.AssetId, out _));
        Assert.DoesNotContain(manifest.Modules.Keys, name => name == template.Name);

        ShaderContract include = Assert.Single(
            manifest.Contracts.Values,
            contract => contract.LogicalPath == "Discovery/LibraryInclude");
        Assert.Equal(ShaderContractKind.Include, include.Kind);
        Assert.True(ShaderContractCodec.TryParseStableId(include.AssetId, out _));
        Assert.DoesNotContain(manifest.Modules.Keys, name => name == include.Name);

        ShaderContract library = Assert.Single(
            manifest.Contracts.Values,
            contract => contract.Name == "DiscoveryInlineLibrary");
        Assert.Equal(ShaderContractKind.Library, library.Kind);
        Assert.True(ShaderContractCodec.TryParseStableId(library.AssetId, out _));
        Assert.DoesNotContain(manifest.Modules.Keys, name => name == library.Name);
        Assert.Null(AppContext.GetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed"));
    }

    [Fact]
    public void GameShaderManifest_IgnoresCodeThatDoesNotChangeItsShadersWithoutExecutingIt()
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        string dependency = Path.Combine(_root, "ReferencedShaderLibrary.dll");
        File.Copy(assembly, dependency);
        AppContext.SetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed", null);
        GameShaderManifest original = new([dependency]);
        Assert.Null(AppContext.GetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed"));
        string originalToolIdentity = new ShaderArchiveCooker(null, shaderAssemblies: [dependency]).GetToolIdentity();
        DateTime timestamp = File.GetLastWriteTimeUtc(dependency);

        using (FileStream stream = new(dependency, FileMode.Append, FileAccess.Write, FileShare.None))
        {
            stream.WriteByte(0xA5);
        }
        File.SetLastWriteTimeUtc(dependency, timestamp);

        GameShaderManifest changed = new([dependency]);

        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(dependency));
        Assert.Equal(original.Identity, changed.Identity);
        Assert.Equal(originalToolIdentity, new ShaderArchiveCooker(null, shaderAssemblies: [dependency]).GetToolIdentity());
        Assert.Null(AppContext.GetData("Aibou.Cooker.DiscoveryInlineLibrary.Executed"));
    }

    [Fact]
    public void ShaderSurfaceCookValidation_RejectsStaleLayoutsAndInvalidTypedResources()
    {
        ShaderContract contract = CookerTypedSurfaceShader.Module.Contract!;
        ShaderSurfaceDescriptor surface = Assert.Single(contract.Surfaces);
        MaterialAssetSurfaceDto Reference(int layoutVersion = 1) => new()
        {
            ContractId = contract.AssetId,
            SurfaceId = surface.AssetId,
            LayoutVersion = layoutVersion
        };
        Assert.True(surface.UsesCustom0Texture);

        string surfaceContract = ShaderContractCodec.Serialize(contract);
        string reservedParameterContract = surfaceContract
            .Replace("\"finishRoughness\"", "\"roughness\"", StringComparison.Ordinal);
        InvalidDataException reservedParameter = Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor(
                reservedParameterContract,
                "CookerTypedSurfaceShader",
                "Aibou.IntegrationTests"));
        Assert.Contains("roughness", reservedParameter.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reserved by the built-in material layout", reservedParameter.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("distinct name", reservedParameter.Message, StringComparison.OrdinalIgnoreCase);
        string invalidRowContract = surfaceContract.Replace("\"row\":0", "\"row\":4", StringComparison.Ordinal);
        InvalidDataException invalidRow = Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor(
                invalidRowContract,
                "CookerTypedSurfaceShader",
                "Aibou.IntegrationTests"));
        Assert.Contains("row", invalidRow.Message, StringComparison.OrdinalIgnoreCase);

        MaterialAssetDto valid = new()
        {
            Surface = Reference(),
            Scalars = new Dictionary<string, float> { ["finishRoughness"] = 0.5f },
            Vectors = new Dictionary<string, float[]> { ["tint"] = [0.1f, 0.2f, 0.3f, 1f] },
            Textures = new Dictionary<string, string> { ["custom0"] = "textures/finish.ktx2" }
        };
        ShaderArchiveCooker.ValidateSurfaceMaterial("Materials/Finish.aiboumat", valid, surface);

        InvalidDataException stale = Assert.Throws<InvalidDataException>(() =>
            ShaderArchiveCooker.ValidateSurfaceMaterial(
                "Materials/Finish.aiboumat",
                new MaterialAssetDto { Surface = Reference(layoutVersion: 2) },
                surface));
        Assert.Contains("surface.layoutVersion is 2", stale.Message, StringComparison.Ordinal);
        Assert.Contains("recook and republish", stale.Message, StringComparison.Ordinal);

        InvalidDataException wrongType = Assert.Throws<InvalidDataException>(() =>
            ShaderArchiveCooker.ValidateSurfaceMaterial(
                "Materials/Finish.aiboumat",
                new MaterialAssetDto
                {
                    Surface = Reference(),
                    Vectors = new Dictionary<string, float[]> { ["finishRoughness"] = [0.5f, 0f, 0f, 0f] }
                },
                surface));
        Assert.Contains("vectors.finishRoughness", wrongType.Message, StringComparison.Ordinal);
        Assert.Contains("scalar", wrongType.Message, StringComparison.Ordinal);

        InvalidDataException unsupportedResource = Assert.Throws<InvalidDataException>(() =>
            ShaderArchiveCooker.ValidateSurfaceMaterial(
                "Materials/Finish.aiboumat",
                new MaterialAssetDto
                {
                    Surface = Reference(),
                    Textures = new Dictionary<string, string> { ["custom1"] = "textures/other.ktx2" }
                },
                surface));
        Assert.Contains("unsupported texture resource 'custom1'", unsupportedResource.Message, StringComparison.Ordinal);

        ShaderSurfaceDescriptor noCustomTextureSurface = Assert.Single(GlazeShader.Module.Contract!.Surfaces);
        Assert.False(noCustomTextureSurface.UsesCustom0Texture);
        InvalidDataException undeclaredCustom0 = Assert.Throws<InvalidDataException>(() =>
            ShaderArchiveCooker.ValidateSurfaceMaterial(
                "Materials/Glaze.aiboumat",
                new MaterialAssetDto
                {
                    Surface = new MaterialAssetSurfaceDto
                    {
                        ContractId = GlazeShader.Surface.ContractAssetId.ToString("D"),
                        SurfaceId = GlazeShader.Surface.SurfaceId.ToString("D")
                    },
                    Textures = new Dictionary<string, string> { ["custom0"] = "textures/unused.ktx2" }
                },
                noCustomTextureSurface));
        Assert.Contains("custom0", undeclaredCustom0.Message, StringComparison.Ordinal);
        Assert.Contains("Supported renderer resources", undeclaredCustom0.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PackagedShaderArchive_MissingProfileVariantExplainsHowToRecook()
    {
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("wgsl", new TestShaderCompiler("wgsl"));
        _ = capture.Resolve("profile:Materials/Glaze.aiboumat:Custom:Game/Glaze", () =>
            new ShaderCompileRequest("Captured", "opaque compiler input", "Captured", ShaderStage.Pixel));
        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", capture.ToArray());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            packaged.Resolve("profile:Materials/Glaze.aiboumat:Custom:Game/Enamel", () =>
                throw new InvalidOperationException("Packaged lookup must not prepare missing shader source.")));

        Assert.Contains("profile:Materials/Glaze.aiboumat:Custom:Game/Enamel", error.Message, StringComparison.Ordinal);
        Assert.Contains("Shaders.aiboushaders", error.Message, StringComparison.Ordinal);
        Assert.Contains("runtime profile switch", error.Message, StringComparison.Ordinal);
        Assert.Contains("recook and republish", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GameShaderManifest_DiscoversEvaluatorSurfaceWithoutProgramEntries()
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        GameShaderManifest manifest = new([assembly]);

        Assert.True(manifest.TryResolveSurface(GlazeShader.Surface, out var contract, out var surface, out var module));
        Assert.NotNull(contract);
        Assert.NotNull(surface);
        Assert.NotNull(module);
        Assert.Equal(ShaderContractKind.Template, contract.Kind);
        Assert.Empty(contract.Entries);
        Assert.Empty(contract.Programs);
        Assert.True(surface.HasEvaluator);
        Assert.Equal(GlazeShader.Module.Name, module.Name);
    }

    [Fact]
    public void GameShaderManifest_DiscoversEntryFreeDisplacementAndCoverageSurface()
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "Aibou.IntegrationTests.dll");
        GameShaderManifest manifest = new([assembly]);

        Assert.True(manifest.TryResolveSurface(WaveCutoutShader.Surface, out var contract, out var surface, out var module));
        Assert.NotNull(contract);
        Assert.NotNull(surface);
        Assert.NotNull(module);
        Assert.Equal(ShaderContractKind.Template, contract.Kind);
        Assert.Empty(contract.Entries);
        Assert.Empty(contract.Programs);
        Assert.Equal(0.35f, surface.MaxDisplacement);
        Assert.True(surface.HasCoverage);
        Assert.False(surface.HasEvaluator);
        Assert.Empty(module.Entries);
        Assert.NotNull(module.GetArtifact(ShaderLanguage.Hlsl));
        Assert.NotNull(module.GetArtifact(ShaderLanguage.Wgsl));
    }

    [Fact]
    public void ShaderSetCooker_ArchivesAndReplaysEveryEntryFreeSurfacePassVariant()
    {
        WgslGraphEmitter emitter = new();
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        ShaderAsset shader = catalog.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        AibouMaterial material = new() { AlphaCutoff = 0.5f };
        MaterialTemplate template = new(shader.Name, shader, shader.DefaultShadingModel);
        MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(material, template);
        Assert.True(mapping.Features.HasFlag(ShaderFeatureFlags.AlphaTest));
        ShaderSetMaterial shaderMaterial = new(
            "WaveCutout",
            shader,
            mapping.Features,
            mapping.ShadingModel,
            mapping.State);
        RendererOptions options = new() { UseDefault3DPasses = true, EnableProbeGi = false };
        RendererShaderTier[] tiers = [new RendererShaderTier("webgpu")];
        ShaderSet set = ShaderSet.ForRenderer(
            catalog.Shaders,
            [shaderMaterial],
            options,
            tiers,
            RHIShaderTarget.Wgsl,
            sourceOverrides: catalog.SourceProvider,
            sourceFallback: catalog.SourceProvider,
            graphEmitter: emitter);
        RecordingShaderCompiler compiler = new("wgsl");
        byte[] bytes = ShaderSetCooker.Cook(
            set,
            "wgsl",
            RHIShaderTarget.Wgsl,
            catalog.SourceProvider,
            compiler);
        ShaderVariantArchive archive = ShaderVariantArchive.Open("wgsl", bytes);
        ShaderVariantPlanEntry[] surfaceVariants = set.PlanPipelineVariants().Entries
            .Where(entry => entry.Key.ShaderId == shader.Id)
            .ToArray();

        Assert.NotEmpty(surfaceVariants);
        Assert.Contains(surfaceVariants, entry => entry.Key.Pass == ShaderPassId.ForwardMain);
        Assert.Contains(surfaceVariants, entry =>
            entry.Key.Pass == ShaderPassId.ShadowCaster &&
            entry.Key.Permutation.FeatureFlags.HasFlag(ShaderFeatureFlags.AlphaTest));
        Assert.Contains(surfaceVariants, entry =>
            entry.Key.Pass == ShaderPassId.Outline &&
            entry.Key.Permutation.FeatureFlags.HasFlag(ShaderFeatureFlags.AlphaTest));
        Assert.Contains(archive.VariantIdentities, identity => identity.StartsWith("program:v1:", StringComparison.Ordinal));
        string moduleSource = WaveCutoutShader.Module.GetArtifact(ShaderLanguage.Wgsl)!.Source;
        string displacementMarker = moduleSource.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .First(line => line.Contains("Displace", StringComparison.Ordinal))
            .Trim();
        string coverageMarker = moduleSource.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .First(line => line.Contains("Coverage", StringComparison.Ordinal))
            .Trim();
        foreach (ShaderVariantPlanEntry variant in surfaceVariants)
        {
            foreach (ShaderStageRequest stage in variant.Stages)
            {
                string requestName =
                    $"{shader.Name.Replace('/', '_')}_{variant.Key.Pass}_{stage.Stage}_{variant.Key.Permutation.Features:X}_{variant.Key.Permutation.ShadingModel}";
                ShaderCompileRequest request = Assert.Single(compiler.Requests, request => request.Name == requestName);
                Assert.NotNull(request.ProgramKey);
                Assert.Contains(displacementMarker, request.Source, StringComparison.Ordinal);
                Assert.Contains(coverageMarker, request.Source, StringComparison.Ordinal);
            }
        }
        string[] programIdentities = compiler.Requests
            .Where(request => request.Name.StartsWith($"{shader.Name.Replace('/', '_')}_", StringComparison.Ordinal))
            .Select(request => request.ProgramKey?.Identity ?? throw new InvalidOperationException(
                $"Surface compile request '{request.Name}' has no stable program key."))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(programIdentities);

        GeneratedShaderModule changedModule = new(
            WaveCutoutShader.Module.Name,
            WaveCutoutShader.Module.Artifacts.Select(artifact => new GeneratedShaderArtifact(
                artifact.Language,
                artifact.Language == ShaderLanguage.Wgsl
                    ? artifact.Source + "\n// changed surface module fingerprint"
                    : artifact.Source,
                artifact.LogicalPath,
                artifact.Profile,
                artifact.Bindings,
                artifact.Fingerprint,
                artifact.EntryIds)).ToArray(),
            WaveCutoutShader.Module.Entries,
            WaveCutoutShader.Module.RequiredFeatures,
            WaveCutoutShader.Module.Contract);
        BuiltInMaterialShaderCatalog changedCatalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset changedShader = changedCatalog.RegisterSurface(WaveCutoutShader.Surface, changedModule);
        MaterialShaderMapping changedMapping = MaterialShaderMapping.FromTemplate(
            material,
            new MaterialTemplate(changedShader.Name, changedShader, changedShader.DefaultShadingModel));
        ShaderSet changedSet = ShaderSet.ForRenderer(
            changedCatalog.Shaders,
            [new ShaderSetMaterial(
                "WaveCutout",
                changedShader,
                changedMapping.Features,
                changedMapping.ShadingModel,
                changedMapping.State)],
            options,
            tiers,
            RHIShaderTarget.Wgsl,
            sourceOverrides: changedCatalog.SourceProvider,
            sourceFallback: changedCatalog.SourceProvider,
            graphEmitter: new WgslGraphEmitter());
        RecordingShaderCompiler changedCompiler = new("wgsl");
        _ = ShaderSetCooker.Cook(
            changedSet,
            "wgsl",
            RHIShaderTarget.Wgsl,
            changedCatalog.SourceProvider,
            changedCompiler);
        string[] changedProgramIdentities = changedCompiler.Requests
            .Where(request => request.Name.StartsWith($"{changedShader.Name.Replace('/', '_')}_", StringComparison.Ordinal))
            .Select(request => request.ProgramKey?.Identity ?? throw new InvalidOperationException(
                $"Surface compile request '{request.Name}' has no stable program key."))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEqual(string.Join('\n', programIdentities), string.Join('\n', changedProgramIdentities));

        ShaderContract originalContract = WaveCutoutShader.Module.Contract!;
        ShaderSurfaceDescriptor originalSurface = Assert.Single(originalContract.Surfaces);
        string otherContractId = Guid.NewGuid().ToString("D");
        string otherSurfaceId = Guid.NewGuid().ToString("D");
        ShaderContract otherIdentityContract = new(
            otherContractId,
            originalContract.Name,
            originalContract.Kind,
            originalContract.Entries,
            originalContract.Resources,
            originalContract.Dependencies,
            originalContract.VariantDomains,
            originalContract.Programs,
            [
                new ShaderSurfaceDescriptor(
                    otherSurfaceId,
                    originalSurface.Name,
                    originalSurface.ProgramIds,
                    originalSurface.Family,
                    originalSurface.Passes,
                    originalSurface.HasEvaluator,
                    originalSurface.MaxDisplacement,
                    originalSurface.HasCoverage)
            ],
            originalContract.LogicalPath,
            originalContract.Compatibility,
            originalContract.SchemaVersion,
            originalContract.RequiredFeatures);
        GeneratedShaderModule otherIdentityModule = new(
            WaveCutoutShader.Module.Name,
            WaveCutoutShader.Module.Artifacts,
            WaveCutoutShader.Module.Entries,
            WaveCutoutShader.Module.RequiredFeatures,
            otherIdentityContract);
        ShaderSurfaceReference otherSurfaceReference = new(
            Guid.Parse(otherContractId),
            Guid.Parse(otherSurfaceId));
        BuiltInMaterialShaderCatalog identityCatalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset identityShader = identityCatalog.RegisterSurface(otherSurfaceReference, otherIdentityModule);
        MaterialShaderMapping identityMapping = MaterialShaderMapping.FromTemplate(
            material,
            new MaterialTemplate(identityShader.Name, identityShader, identityShader.DefaultShadingModel));
        ShaderSet identitySet = ShaderSet.ForRenderer(
            identityCatalog.Shaders,
            [new ShaderSetMaterial(
                "WaveCutout",
                identityShader,
                identityMapping.Features,
                identityMapping.ShadingModel,
                identityMapping.State)],
            options,
            tiers,
            RHIShaderTarget.Wgsl,
            sourceOverrides: identityCatalog.SourceProvider,
            sourceFallback: identityCatalog.SourceProvider,
            graphEmitter: new WgslGraphEmitter());
        RecordingShaderCompiler identityCompiler = new("wgsl");
        _ = ShaderSetCooker.Cook(
            identitySet,
            "wgsl",
            RHIShaderTarget.Wgsl,
            identityCatalog.SourceProvider,
            identityCompiler);
        string[] otherProgramIdentities = identityCompiler.Requests
            .Where(request => request.Name.StartsWith($"{identityShader.Name.Replace('/', '_')}_", StringComparison.Ordinal))
            .Select(request => request.ProgramKey?.Identity ?? throw new InvalidOperationException(
                $"Surface compile request '{request.Name}' has no stable program key."))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEqual(string.Join('\n', programIdentities), string.Join('\n', otherProgramIdentities));

        BuiltInMaterialShaderCatalog replayCatalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset replayShader = replayCatalog.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        Assert.Equal(shader.Id, replayShader.Id);
        ShaderVariantCache replay = new(
            archive,
            new ShaderPreprocessor(replayCatalog.SourceProvider),
            replayCatalog.SourceProvider,
            id => replayCatalog.Shaders.FirstOrDefault(asset => asset.Id == id),
            RHIShaderTarget.Wgsl);
        foreach (ShaderVariantPlanEntry variant in surfaceVariants)
        {
            foreach (ShaderStageRequest stage in variant.Stages)
            {
                _ = replay.GetOrCompile(new ShaderVariantKey(
                    replayShader.Id,
                    variant.Key.Pass,
                    stage.Stage,
                    variant.Key.Permutation));
            }
        }
    }

    [Fact]
    public void ShaderSetCooker_RejectsUnsupportedMeshletSurfaceHooks()
    {
        HlslGraphEmitter emitter = new();
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        ShaderAsset shader = catalog.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        AibouMaterial material = new() { AlphaCutoff = 0.5f };
        MaterialShaderMapping mapping = MaterialShaderMapping.FromTemplate(
            material,
            new MaterialTemplate(shader.Name, shader, shader.DefaultShadingModel));
        ShaderPermutationKey permutation = ShaderPermutationKey.Normalize(
            mapping.Features,
            mapping.ShadingModel,
            shader.SupportedFeatures,
            ShaderPassId.MeshletForward);
        ShaderSetExtraPipelineVariant explicitMeshlet = new(
            new PipelineVariantKey(
                shader.Id,
                ShaderPassId.MeshletForward,
                PipelineVariantCache.TargetLayoutForwardMain,
                mapping.State,
                permutation),
            ShaderCapabilityFlags.MeshShaders);
        ShaderSet set = ShaderSet.ForRenderer(
            catalog.Shaders,
            [new ShaderSetMaterial(
                "WaveCutout",
                shader,
                mapping.Features,
                mapping.ShadingModel,
                mapping.State)],
            new RendererOptions { UseDefault3DPasses = true },
            [new RendererShaderTier("meshlet", meshShaders: true, shaderModel66: true)],
            RHIShaderTarget.Hlsl6_6,
            sourceOverrides: catalog.SourceProvider,
            sourceFallback: catalog.SourceProvider,
            graphEmitter: emitter,
            extraPipelines: [explicitMeshlet]);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            ShaderSetCooker.Cook(
                set,
                "dxil",
                RHIShaderTarget.Hlsl6_6,
                catalog.SourceProvider,
                new TestShaderCompiler("dxil")));

        Assert.Contains("MeshletForward pass does not support them", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GameShaderManifest_RejectsMissingMalformedAndIncompatibleContracts()
    {
        Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor(null, "Missing", "Fixture"));
        Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor("{bad", "Malformed", "Fixture"));

        string incompatible = ShaderContractCodec.Serialize(new ShaderContract(
            "00000000-0000-0000-0000-000000000001",
            "FutureReader",
            ShaderContractKind.Library,
            compatibility: new ShaderCompatibility(
                minimumReaderVersion: ShaderContract.CurrentSchemaVersion + 1,
                maximumReaderVersion: ShaderContract.CurrentSchemaVersion + 1)));
        Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor(incompatible, "FutureReader", "Fixture"));

        string unbounded = ShaderContractCodec.Serialize(new ShaderContract(
            "00000000-0000-0000-0000-000000000001", "Dynamic", ShaderContractKind.Program,
            variantDomains: [new("00000000-0000-0000-0000-000000000002", "Detail", ShaderVariantDomainKind.User, isFinite: false)]));
        var error = Assert.Throws<InvalidDataException>(() =>
            GameShaderManifest.ParseContractDescriptor(unbounded, "Dynamic", "Fixture"));
        Assert.Contains("unbounded shader variant domain 'Detail'", error.Message);
    }

    [Fact]
    public async Task ShaderArchive_IsByteIdenticalAcrossDifferentContentRoots()
    {
        string firstSource = Path.Combine(_root, "first", "Content");
        string secondSource = Path.Combine(_root, "second", "Content");
        string firstOutput = Path.Combine(_root, "first", "build");
        string secondOutput = Path.Combine(_root, "second", "build");
        foreach (string source in new[] { firstSource, secondSource })
        {
            Directory.CreateDirectory(Path.Combine(source, "Materials"));
            File.WriteAllText(
                Path.Combine(source, "Materials", "Player.aiboumat"),
                """{"version":1,"template":"Aibou/Standard"}""");
            File.WriteAllText(
                Path.Combine(source, "Shaders.aiboushaders"),
                """
                {
                  "renderer": { "useDefault3DPasses": false },
                  "tiers": [{ "name": "webgpu" }],
                  "extraGeneratedShaderEntries": [
                    { "module": "AibouUi", "entryPoint": "UiVS", "requestName": "CustomUiVertex" }
                  ],
                  "extraRequests": [
                    { "logicalPath": "Passes/UiOverlay", "entryPoint": "UiPS", "stage": "Pixel", "name": "CustomUiPixel" }
                  ],
                  "extraPipelineVariants": [
                    { "material": "Materials/Player.aiboumat", "pass": "ForwardMain", "targetLayoutId": 0 }
                  ]
                }
                """);
        }

        await ContentCooker.BuildAsync(firstSource, firstOutput, "web");
        await ContentCooker.BuildAsync(secondSource, secondOutput, "web");
        using AibouPakArchive firstArchive = OpenSingleBundle(Path.Combine(firstOutput, "package"));
        using AibouPakArchive secondArchive = OpenSingleBundle(Path.Combine(secondOutput, "package"));

        ShaderVariantArchive shaders = ShaderVariantArchive.Open("wgsl", firstArchive.ReadBytes("Shaders/shaders.bin"));
        foreach (var request in UiOverlayShaders.Requests(RHIShaderTarget.Wgsl))
        {
            Assert.NotEmpty(shaders.Compile(request).Bytecode);
        }
        Assert.Equal(
            firstArchive.ReadBytes("Shaders/shaders.bin"),
            secondArchive.ReadBytes("Shaders/shaders.bin"));
    }

    [Fact]
    public async Task ShaderConfiguration_RejectsQualitySetsThatOmitDefaultDraws()
    {
        File.WriteAllText(Path.Combine(Source, "Shaders.aiboushaders"),
            """{"qualities":[{"name":"high","features":["NormalMap"]}]}""");
        IOException error = await Assert.ThrowsAnyAsync<IOException>(
            () => ContentCooker.BuildAsync(Source, Output, "web"));
        Assert.Contains("base quality", error.Message);
    }

    [Fact]
    public async Task ShaderConfiguration_ReportsUnknownRendererOptionsWithSourceLocation()
    {
        File.WriteAllText(
            Path.Combine(Source, "Shaders.aiboushaders"),
            """{"renderer":{"useDefault3DPasses":false,"unknownOption":true}}""");

        IOException error = await Assert.ThrowsAnyAsync<IOException>(
            () => ContentCooker.BuildAsync(Source, Output, "web"));

        Assert.Contains(@"Shaders.aiboushaders(1,", error.Message);
        Assert.Contains("unknownOption", error.Message);
    }

    private sealed class CopyCooker(string assetType, string extension) : IAssetCooker
    {
        public string Name => nameof(CopyCooker) + "." + assetType;
        public string AssetType => assetType;
        public int Version => 1;
        public bool CanCook(string sourcePath) => sourcePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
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

    private sealed class BlobCooker(int version, CancellationTokenSource? cancellation = null) : IAssetCooker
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
            if (cancellation is not null)
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }
            byte[] bytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken);
            await File.WriteAllBytesAsync(context.OutputPath, bytes, cancellationToken);
            return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, bytes.Length, bytes.Length, false, Name);
        }
    }
}
