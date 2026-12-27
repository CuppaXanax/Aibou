using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Audio;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Generator;
using Aibou.Content.Importers;
using Aibou.Core.Memory;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.UnitTests.Generated;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed partial class ContentGeneratorTests
{
    [Fact]
    public void GeneratedApis_CompileTogetherAndRenamedAssetsBreakConsumers()
    {
        const string consumer = """
            using Aibou.Rendering.Materials;
            namespace Game;
            [AibouMaterialContract("Water")]
            public partial class Water
            {
                [MaterialScalar("Tide")] public float Tide { get; }
                public static async System.Threading.Tasks.Task Play(Aibou.Content.IContentManager content,
                    Aibou.Input.InputManager input, MaterialInstance instance)
                {
                    Actions.RegisterAll(input);
                    var loaded = await Assets.LoadAllAsync(content);
                    if (loaded.TryGet(Assets.Models.SeedSan, out var model) && input.WasPressed(Actions.Jump))
                        Bind(instance).SetTide(1f);
                }
            }
            """;
        const string manifest = """
            {"namespace":"Game","className":"Assets","assets":[
                {"name":"SeedSan","kind":"Model","uri":"mem://snow/雪\".glb"}]}
            """;
        var file = new ConfigFile("a.aibou-content.json", manifest);
        var map = new ConfigFile("a.aibou-input.json", """
            {"namespace":"Game","className":"Actions","actions":[{"name":"Jump","kind":"Digital"}]}
            """);
        var compilation = Compile(consumer);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ContentManifestGenerator().AsSourceGenerator(), new InputMapGenerator().AsSourceGenerator(),
                new MaterialParametersGenerator().AsSourceGenerator()],
            [file, map, new ConfigFile("unrelated.json", "invalid")]);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var result, out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(result.GetDiagnostics(), d => d.Severity >= DiagnosticSeverity.Warning);

        var renamed = new ConfigFile(file.Path, manifest.Replace("SeedSan", "Sapling"));
        driver.ReplaceAdditionalText(file, renamed).RunGeneratorsAndUpdateCompilation(compilation, out result, out diagnostics);
        Assert.Empty(diagnostics);
        Assert.Contains(result.GetDiagnostics(), d => d.Id == "CS0117" && d.GetMessage().Contains("SeedSan"));
    }

    [Fact]
    public void MaterialContract_RejectsIncompatibleDeclarationAtCompileTime()
    {
        var compilation = Compile("""
            using Aibou.Rendering.Materials;
            [AibouMaterialContract("Ocean")]
            public partial class Broken
            {
                [MaterialVector("Pearl")] public float Pearl { get; }
            }
            """);
        var driver = CSharpGeneratorDriver.Create(new MaterialParametersGenerator().AsSourceGenerator());
        var error = Assert.Single(driver.RunGenerators(compilation).GetRunResult().Diagnostics);
        Assert.Equal("AIBOUCFG004", error.Id);
        Assert.Contains("Pearl", error.GetMessage());
    }

    private static CSharpCompilation Compile(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        return CSharpCompilation.Create("Game", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Theory]
    [InlineData("Missing", "missing")]
    [InlineData("A", "cycle")]
    [InlineData("B", "cycle")]
    public void Manifest_RejectsMissingAndCyclicDependencies(string dependency, string reason)
    {
        var file = new ConfigFile("bad.aibou-content.json", $$"""
            {"namespace":"Game","className":"Assets","assets":[
                {"name":"A","kind":"Model","uri":"a","dependsOn":["{{dependency}}"]},
                {"name":"B","kind":"Mesh","uri":"b","dependsOn":["A"]}]}
            """);
        AssertDiagnostic(new ContentManifestGenerator(), file, "AIBOUCFG001", reason);
    }

    [Fact]
    public void InputMap_RejectsDuplicateActionAcrossKinds()
    {
        var file = new ConfigFile("bad.aibou-input.json", """
            {"namespace":"Game","className":"Actions","actions":[
                {"name":"Jump","kind":"Digital"},{"name":"Jump","kind":"Axis1D"}]}
            """);
        AssertDiagnostic(new InputMapGenerator(), file, "AIBOUCFG002", "Jump");
    }

    [Theory]
    [InlineData("{", "")]
    [InlineData("""{"namespace":"Game","className":"class","assets":[]}""", "identifier")]
    [InlineData("""{"namespace":"Game","className":"Assets","assets":{}}""", "array")]
    public void MalformedConfiguration_ReportsFileDiagnostic(string json, string message) =>
        AssertDiagnostic(new ContentManifestGenerator(), new ConfigFile("bad.aibou-content.json", json), "AIBOUCFG003", message);

    private static void AssertDiagnostic(IIncrementalGenerator generator, ConfigFile file, string id, string message)
    {
        var driver = CSharpGeneratorDriver.Create([generator.AsSourceGenerator()], [file]);
        var result = driver.RunGenerators(CSharpCompilation.Create("Game")).GetRunResult();
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(file.Path, diagnostic.Location.GetLineSpan().Path);
        Assert.Contains(message, diagnostic.GetMessage());
        Assert.Empty(result.GeneratedTrees);
    }

    private sealed class ConfigFile(string path, string json) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(json);
    }

    [Fact]
    public async Task Manifest_LoadsDependenciesFirstAndLooksUpTypedAssetsWithoutAllocations()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var provider = new TestAssets(content);
        content.RegisterProvider(provider);
        Assets.AssetDescriptor<AibouModel> model = Assets.Models.SeedSan;
        Assert.Equal(6, Assets.All.Length);
        Assert.Equal(Assets.Models.SeedSanUri, model.Uri);
        Assert.Equal<Assets.Asset>(Assets.Materials.Paint, Assets.GetDependencies(model)[0]);
        Assert.Equal(["Paint", "Waltz"], Assets.GetDependencies(model).ToArray().Select(a => a.Name));
        Assert.Equal(["Brick", "Ocean"], Assets.GetDependencies(Assets.Materials.Paint).ToArray().Select(a => a.Name));
        Assert.True(Assets.GetDependencies(Assets.Textures.Brick).IsEmpty);
        Assert.False(default(Assets.Loaded).TryGet(model, out _));
        var loaded = await Assets.LoadAllAsync(content, provider);
        Assert.Equal([Assets.Textures.BrickUri, Assets.Shaders.OceanUri, Assets.Audio.WaltzUri,
            Assets.Materials.PaintUri, Assets.Models.SeedSanUri, Assets.Meshes.BodyUri], provider.Reads);
        Assert.True(loaded.TryGet(model, out var seed));
        Assert.True(loaded.TryGet(Assets.Meshes.Body, out var body));
        Assert.True(content.TryGetMesh(seed!.Meshes[0], out var mesh));
        Assert.Same(mesh, body);
        Assert.True(loaded.TryGet(Assets.Materials.Paint, out var paint));
        Assert.NotNull(paint);
        Assert.True(loaded.TryGet(Assets.Textures.Brick, out var brick));
        Assert.Equal(1u, brick!.Width);
        Assert.True(loaded.TryGet(Assets.Audio.Waltz, out var sound));
        Assert.Equal(new SoundHandle(42), sound);
        Assert.True(loaded.TryGet(Assets.Shaders.Ocean, out var shader));
        Assert.Equal(Assets.Shaders.OceanUri, shader!.Name);
        loaded = await Assets.LoadAllAsync(content, provider, reuse: loaded);
        long requests = content.LoadRequestCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;
        for (int i = 0; i < 10_000; i++)
        {
            loaded = await Assets.LoadAllAsync(content, provider, reuse: loaded);
            if (loaded.TryGet(model, out _))
            {
                count += Assets.GetDependencies(model).Length;
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(20_000, count);
        Assert.Equal(0, allocated);
        Assert.Equal(requests, content.LoadRequestCount);
        Assert.Equal(6, provider.Reads.Count);
        using var other = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var otherProvider = new TestAssets(other);
        other.RegisterProvider(otherProvider);
        var fresh = await Assets.LoadAllAsync(other, otherProvider, reuse: loaded);
        Assert.True(fresh.TryGet(model, out var otherSeed));
        Assert.NotSame(seed, otherSeed);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Assets.LoadAllAsync(content, provider, cancelled.Token, loaded));
    }

    private sealed class TestAssets(IContentManager content) : IContentProvider, Assets.IExternalLoader
    {
        public List<string> Reads { get; } = [];
        public string Name => nameof(TestAssets);
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.Ordinal);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            Reads.Add(uri);
            byte[] data = uri switch
            {
                Assets.Models.SeedSanUri => SampleAssetGenerator.GeneratePbrGltf2Glb(),
                Assets.Materials.PaintUri => """{"version":1,"template":"Aibou/Standard"}"""u8.ToArray(),
                Assets.Textures.BrickUri => Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="),
                _ => throw new ArgumentException(uri)
            };
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }

        public ValueTask<SoundHandle> LoadAudioAsync(Assets.AssetDescriptor<SoundHandle> asset, CancellationToken cancellationToken)
        {
            Reads.Add(asset.Uri);
            return new(new SoundHandle(42));
        }

        public ValueTask<ShaderAsset> LoadShaderAsync(Assets.AssetDescriptor<ShaderAsset> asset, CancellationToken cancellationToken)
        {
            Reads.Add(asset.Uri);
            return new(new ShaderAsset(1, asset.Uri, ShaderFeatureFlags.None, ShadingModelId.Unlit));
        }

        public async ValueTask<AssetHandle<AibouMesh>> LoadMeshAsync(Assets.AssetDescriptor<AibouMesh> asset, CancellationToken cancellationToken)
        {
            Reads.Add(asset.Uri);
            var handle = await content.LoadModelAsync(Assets.Models.SeedSanUri, cancellationToken);
            Assert.True(content.TryGetModel(handle, out var model));
            return model!.Meshes[0];
        }
    }

    [Fact]
    public void InputMap_RegistersRealIdsAndEvaluatesDefaultBindings()
    {
        var input = new InputManager();
        var other = input.CreateActionMap("Existing").AddButton("Menu");
        var map = GameActions.RegisterAll(input);
        Assert.Equal(map.Name, input.ActiveContextName);
        Assert.NotEqual(other, GameActions.Jump);
        Assert.True(input.TryGetActionId("Jump", out var jump));
        Assert.Equal(jump, GameActions.Jump);
        Assert.Empty(input.GetBindings(GameActions.Toss));
        Assert.Equal(InputBinding.FromGamepadLeftStick(0.25f, 1), input.GetBindings(GameActions.Move)[1]);
        var state = new SimulatedInputState();
        state.PressKey(KeyCode.Space);
        state.PressKey(KeyCode.W);
        state.PressKey(KeyCode.Q);
        input.Update(state, 1f / 60f);
        Assert.True(input.WasPressed(GameActions.Jump));
        Assert.Equal(Vector2.UnitY, input.GetAxis2D(GameActions.Move));
        Assert.Equal(-1, input.GetAxis1D(GameActions.Zoom));
        Assert.Throws<InvalidOperationException>(() => GameActions.RegisterAll(input));
        Assert.Equal(5, input.ActionCount);
    }

    [AibouMaterialContract("Game/Ocean")]
    private readonly partial struct Ocean
    {
        [MaterialScalar("Tide")] public float Tide { get; }
        [MaterialVector("Pearl")] public Vector4 Pearl { get; }
        [MaterialTexture("BaseColor")] public RHITextureHandle BaseColor { get; }
    }

    [AibouMaterialContract("Game/Ocean")]
    private sealed partial class Surface
    {
        [MaterialVector("rimColor")] public Vector4 Highlight { get; }
        [MaterialScalar("roughness")] public float Roughness { get; }
    }

    [AibouMaterialContract("Game/Ocean")]
    private sealed partial class WrongKind
    {
        [MaterialScalar("baseColor")] public float Scalar { get; }
    }

    [Fact]
    public void MaterialContract_BindsGraphParametersAndSetsValuesWithoutAllocations()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var library = new ShaderLibrary(device, new PrecompiledWgslShaderCompiler(),
            includeBuiltInShaders: false, graphEmitter: new WgslGraphEmitter());
        var graph = new ShaderGraphBuilder("Game/Ocean");
        var speed = graph.Param("Tide", 1f);
        var color = graph.Param("Pearl", Vector4.One);
        graph.Surface(albedo: graph.Sample("BaseColor", graph.Uv0() * speed).Rgb * color.Rgb);
        var template = new MaterialTemplate("Game/Ocean", library.RegisterShaderGraph(graph.Build()), ShadingModelId.Pbr);
        var instance = new MaterialInstance(template);
        AllocationGate.AssertZeroAllocation(() => Ocean.Bind(instance));
        var binding = Ocean.Bind(instance);
        var texture = new RHITextureHandle(123);
        binding.SetTide(1);
        binding.SetPearl(Vector4.Zero);
        binding.SetBaseColor(texture, 10);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            binding.SetTide(i);
            binding.SetPearl(new Vector4(i, 2, 3, 4));
            binding.SetBaseColor(texture, (uint)i);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(30_003u, instance.Version);
        Assert.True(template.TryGetParameterId("Tide", out var tide));
        Assert.True(template.TryGetParameterId("Pearl", out var pearl));
        Span<float> data = MemoryMarshal.Cast<MaterialCustomArray, float>(MemoryMarshal.CreateSpan(ref instance.CustomData, 1));
        Assert.Equal(9999f, data[tide.Index]);
        Assert.Equal(new Vector4(9999, 2, 3, 4), instance.CustomData[pearl.Index]);
        Assert.Equal(texture, instance.BaseColorTexture);
        Assert.Equal(9999u, instance.Params.BaseTex);
    }

    [Fact]
    public void MaterialContract_ChecksTemplateNamesMissingParametersAndWrongKindsAtBindTime()
    {
        var shader = new ShaderAsset(1, "Base", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        var instance = new MaterialInstance(new MaterialTemplate("Game/Ocean", shader, ShadingModelId.Unlit));
        var binding = Surface.Bind(instance);
        binding.SetHighlight(Vector4.One);
        binding.SetRoughness(0.25f);
        Assert.Equal(2u, instance.Version);
        var missing = Assert.Throws<InvalidOperationException>(() => Ocean.Bind(instance));
        Assert.Contains("Game/Ocean", missing.Message);
        Assert.Contains("Tide", missing.Message);
        Assert.Contains("baseColor", Assert.Throws<InvalidOperationException>(() => WrongKind.Bind(instance)).Message);
        var other = new MaterialInstance(new MaterialTemplate("Other", shader, ShadingModelId.Unlit));
        Assert.Contains("Other", Assert.Throws<InvalidOperationException>(() => Surface.Bind(other)).Message);
    }
}
