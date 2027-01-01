using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using PackagedSdkReplay.Library;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderSurfaceCompositionTests
{
    [Fact]
    public void AnimeSurface_LinksAndCompilesOnBothTargets()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "anime-validation");
        Directory.CreateDirectory(directory);
        string hlsl = FlattenLinkedSurfacePass(AnimeSurface.Surface, AnimeSurface.Module, ShaderPassId.ForwardMain, false);
        string wgsl = FlattenLinkedSurfacePass(AnimeSurface.Surface, AnimeSurface.Module, ShaderPassId.ForwardMain, true);
        ValidateLinkedHlslWithDxc(hlsl, directory, "Anime");
        ValidateLinkedWgslWithNaga(wgsl, directory, "Anime");
    }

    [Fact]
    public void FinalLighting_LinksAfterEvaluatedMaterialOnBothTargets()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "final-lighting-validation");
        Directory.CreateDirectory(directory);
        foreach (ShaderPassId pass in new[] { ShaderPassId.ForwardMain, ShaderPassId.Transparent })
        {
            string hlsl = FlattenLinkedSurfacePass(FinalLightingShader.Surface, FinalLightingShader.Module, pass, false);
            string wgsl = FlattenLinkedSurfacePass(FinalLightingShader.Surface, FinalLightingShader.Module, pass, true);
            foreach (string source in new[] { hlsl, wgsl })
            {
                Assert.Equal(2, Count(source, "EvaluateSurfaceLighting("));
                Assert.Contains("authored.WorldPosition = i.WorldPos", source);
                Assert.Contains("authored.TexCoord1 = i.TexCoord1", source);
                Assert.Contains("authored.VertexColor = i.VertexColor", source);
                Assert.Contains("return Light(authored, lights)", source);
            }
            ValidateLinkedHlslWithDxc(hlsl, directory, pass.ToString());
            ValidateLinkedWgslWithNaga(wgsl, directory, pass.ToString());
        }
    }

    [Fact]
    public void VisibilityRemapSupportIsClearedWhenForwardVertexPassIsOverridden()
    {
        var shader = new ShaderAsset(1, "Game/Custom", ShaderFeatureFlags.None, ShadingModelId.Pbr);
        BuiltInMaterialShaderPassFactory.ApplyTo(shader);

        Assert.True(shader.UsesVisibilityRemapVertexFactory);

        shader.AssignPass(ShaderPassId.ForwardMain, new ShaderPassSource
        {
            LogicalPath = "Game/CustomForward"
        });

        Assert.False(shader.UsesVisibilityRemapVertexFactory);
    }

    [Fact]
    public void SurfaceHooks_ExposeBoundsAndRegisterOneModuleForLiveAndCookedTargets()
    {
        Guid contractId = Guid.Parse("7a1bde49-1a9c-4f78-9b11-1196772532b7");
        Guid surfaceId = Guid.Parse("aa8a5039-8f04-4e77-9c2c-b3142ac88d78");
        (GeneratedShaderModule module, ShaderSurfaceReference surface) = CreateHookModule(contractId, surfaceId);

        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset shader = catalog.RegisterSurface(surface, module);
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var library = new ShaderLibrary(device, new UnusedShaderCompiler(), graphEmitter: new WgslGraphEmitter());
        ShaderAsset live = new MaterialRegistry(library).RegisterSurface(surface, module).Shader;

        Assert.True(shader.UsesVisibilityRemapVertexFactory);
        Assert.True(live.UsesVisibilityRemapVertexFactory);
        Assert.Equal(0.35f, shader.MaxDisplacement);
        Assert.True(shader.HasCoverage);
        Assert.Equal(shader.SurfaceModulePath, live.SurfaceModulePath);
        Assert.Equal($"Generated/SurfaceModule_{contractId:N}_{surfaceId:N}", shader.SurfaceModulePath);
        Assert.True(library.InMemorySources.TryReadSource(
            ShaderLibrary.ResolveSurfacePath(live.SurfaceModulePath!, wgsl: true),
            out string liveWgsl));
        Assert.Equal("fn Displace(p: vec3<f32>) -> vec3<f32> { return p; }\n", liveWgsl);
        Assert.True(catalog.SourceProvider.TryReadSource(
            ShaderLibrary.ResolveSurfacePath(shader.SurfaceModulePath!, wgsl: false),
            out string hlsl));
        Assert.True(catalog.SourceProvider.TryReadSource(
            ShaderLibrary.ResolveSurfacePath(shader.SurfaceModulePath!, wgsl: true),
            out string wgsl));
        Assert.Equal("float3 Displace(float3 p) { return p; }\n", hlsl);
        Assert.Equal("fn Displace(p: vec3<f32>) -> vec3<f32> { return p; }\n", wgsl);
    }

    [Fact]
    public void GeneratedCombinedSurface_EmitsEachHookOnceAndValidatesBothTargets()
    {
        string hlsl = FlattenSurfaceHooks(wgsl: false, out ShaderAsset hlslShader);
        AssertSurfaceFunctionsOnce(hlsl, wgsl: false);
        Assert.Contains("Evaluate(authored)", hlslShader.GraphCompilation!.Hlsl, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfaceValues Evaluate(", hlslShader.GraphCompilation.Hlsl, StringComparison.Ordinal);

        string wgsl = FlattenSurfaceHooks(wgsl: true, out ShaderAsset wgslShader);
        AssertSurfaceFunctionsOnce(wgsl, wgsl: true);
        Assert.Contains("Evaluate(authored)", wgslShader.GraphCompilation!.Wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("fn Evaluate(", wgslShader.GraphCompilation.Wgsl, StringComparison.Ordinal);

        string outputDirectory = Path.Combine(AppContext.BaseDirectory, "surface-hooks-validation");
        Directory.CreateDirectory(outputDirectory);
        ValidateHlslWithDxc(hlsl, outputDirectory);
        ValidateWgslWithNaga(wgsl, outputDirectory);
    }

    [Fact]
    public void SurfaceHooks_RejectMeshletForwardBeforePreprocessing()
    {
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset shader = catalog.RegisterSurface(SurfaceHooksShader.Surface, SurfaceHooksShader.Module);
        HashSet<string> defines = new(StringComparer.Ordinal);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(() =>
            ShaderProgramLinker.AddSurfaceHookDefines(
                shader,
                ShaderPassId.MeshletForward,
                RHIShaderTarget.Wgsl,
                defines));

        Assert.Contains("MeshletForward", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveAndCookedEvaluators_UseStableIdentityAndFingerprintArtifactEdits()
    {
        Guid contractId = Guid.Parse("7a1bde49-1a9c-4f78-9b11-1196772532b7");
        Guid surfaceId = Guid.Parse("aa8a5039-8f04-4e77-9c2c-b3142ac88d78");
        (GeneratedShaderModule module, ShaderSurfaceReference surface) =
            CreateEvaluatorModule(contractId, surfaceId, "helper revision one");

        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var library = new ShaderLibrary(device, new UnusedShaderCompiler(), graphEmitter: new WgslGraphEmitter());
        var registry = new MaterialRegistry(library);
        ShaderAsset live = registry.RegisterSurface(surface, module).Shader;
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset cooked = catalog.RegisterSurface(surface, module);

        Assert.Equal(live.SurfacePath, cooked.SurfacePath);
        Assert.Equal($"Generated/Evaluator_{contractId:N}_{surfaceId:N}", live.SurfacePath);
        Assert.Contains("#define AIBOU_SURFACE_EVALUATOR", live.GraphCompilation!.Wgsl, StringComparison.Ordinal);
        Assert.Contains("#undef AIBOU_SURFACE_EVALUATOR", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("helper revision one", live.GraphCompilation!.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.RestPosition = i.RestPosition;", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.ObjectPosition = i.ObjectPosition;", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.RestNormal = i.RestNormal;", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom0 = objectData[i.ObjectIndex].MaterialCustom[0];", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom1 = objectData[i.ObjectIndex].MaterialCustom[1];", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom2 = objectData[i.ObjectIndex].MaterialCustom[2];", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom3 = objectData[i.ObjectIndex].MaterialCustom[3];", live.GraphCompilation.Wgsl, StringComparison.Ordinal);
        Assert.Equal(live.GraphCompilation.Wgsl, cooked.GraphCompilation!.Wgsl);

        BuiltInMaterialShaderCatalog hlslCatalog =
            BuiltInMaterialShaderCatalog.Create(ShaderGraphTestEmitters.CreateHlslEmitter());
        ShaderAsset hlsl = hlslCatalog.RegisterSurface(surface, module);
        Assert.Contains("authored.RestPosition = i.RestPosition;", hlsl.GraphCompilation!.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.ObjectPosition = i.ObjectPosition;", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.RestNormal = i.RestNormal;", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom0 = objectData[i.ObjectIndex].MaterialCustom[0];", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom1 = objectData[i.ObjectIndex].MaterialCustom[1];", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom2 = objectData[i.ObjectIndex].MaterialCustom[2];", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("authored.Custom3 = objectData[i.ObjectIndex].MaterialCustom[3];", hlsl.GraphCompilation.Hlsl, StringComparison.Ordinal);

        (GeneratedShaderModule editedModule, _) = CreateEvaluatorModule(contractId, surfaceId, "helper revision two");
        InvalidOperationException duplicateConflict = Assert.Throws<InvalidOperationException>(
            () => catalog.RegisterSurface(surface, editedModule));
        Assert.Contains("conflicts with an existing source", duplicateConflict.Message, StringComparison.Ordinal);
        ShaderAsset edited = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter()).RegisterSurface(surface, editedModule);

        Assert.Equal(live.SurfacePath, edited.SurfacePath);
        Assert.NotEqual(Fingerprint(live.GraphCompilation.Wgsl), Fingerprint(edited.GraphCompilation!.Wgsl));

        Guid otherContractId = Guid.Parse("b45e7c8c-bff5-47f3-9b31-b02bab41d429");
        (GeneratedShaderModule otherModule, ShaderSurfaceReference otherSurface) =
            CreateEvaluatorModule(otherContractId, surfaceId, "helper revision one");
        ShaderAsset other = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter()).RegisterSurface(otherSurface, otherModule);
        Assert.NotEqual(live.SurfacePath, other.SurfacePath);
    }

    [Fact]
    public void EvaluatorRegistration_RejectsMissingArtifactsAndConflictingGeneratedSources()
    {
        Guid contractId = Guid.Parse("7a1bde49-1a9c-4f78-9b11-1196772532b7");
        Guid surfaceId = Guid.Parse("aa8a5039-8f04-4e77-9c2c-b3142ac88d78");
        (GeneratedShaderModule fullModule, ShaderSurfaceReference surface) =
            CreateEvaluatorModule(contractId, surfaceId, "helper revision one");
        GeneratedShaderModule hlslOnly = new(
            fullModule.Name,
            [fullModule.GetArtifact(ShaderLanguage.Hlsl)!],
            fullModule.Entries,
            fullModule.RequiredFeatures,
            fullModule.Contract);

        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var library = new ShaderLibrary(device, new UnusedShaderCompiler(), graphEmitter: new WgslGraphEmitter());
        var registry = new MaterialRegistry(library);

        InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() => registry.RegisterSurface(surface, hlslOnly));
        Assert.Contains("no Wgsl evaluator artifact", missing.Message, StringComparison.Ordinal);
        Assert.Null(library.FindByName("CompositionTests/Finish"));

        string path = ShaderSourcePathResolver.Resolve(
            $"Generated/Evaluator_{contractId:N}_{surfaceId:N}.surface",
            RHIShaderTarget.Wgsl);
        library.InMemorySources.SetSource(path, "existing source");
        InvalidOperationException conflict = Assert.Throws<InvalidOperationException>(() => registry.RegisterSurface(surface, fullModule));
        Assert.Contains("conflicts with an existing source", conflict.Message, StringComparison.Ordinal);
        Assert.Null(library.FindByName("CompositionTests/Finish"));
        Assert.True(library.InMemorySources.TryReadSource(path, out string preserved));
        Assert.Equal("existing source", preserved);
    }

    [Fact]
    public void GeneratedGlazeEvaluator_ForwardMainWgslValidatesWithNaga()
    {
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }

        RHIShaderTarget target = RHIShaderTarget.Wgsl;
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        ShaderAsset shader = catalog.RegisterSurface(GlazeShader.Surface, GlazeShader.Module);
        string surfacePath = new ShaderPassSource { LogicalPath = $"{shader.SurfacePath}.surface" }.ResolvePath(target);
        var preprocessor = new ShaderPreprocessor(catalog.SourceProvider);
        HashSet<string> defines = ShaderVariantCache.BuildDefineSet(
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr),
            target);
        string wgsl = preprocessor.Preprocess(
            "Wgsl/Passes/ForwardMain.wgsl",
            defines,
            new Dictionary<string, string>
            {
                ["AibouSurface"] = surfacePath,
                ["AibouSurfaceModule"] = string.Empty
            },
            emitLineDirectives: false);

        Assert.Contains("Evaluate(authored)", wgsl, StringComparison.Ordinal);
        Assert.Contains("fn Tint(", wgsl, StringComparison.Ordinal);
        Assert.Contains("@fragment", wgsl, StringComparison.Ordinal);
        Assert.Contains("fn MainPS(", wgsl, StringComparison.Ordinal);
        Assert.Contains("result.BaseColor", wgsl, StringComparison.Ordinal);
        Assert.Contains("result.Normal", wgsl, StringComparison.Ordinal);
        Assert.Contains("result.Roughness", wgsl, StringComparison.Ordinal);

        string directory = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(directory);
        string wgslPath = Path.Combine(directory, "GlazeEvaluatorForwardMain.wgsl");
        File.WriteAllText(wgslPath, wgsl, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var startInfo = new ProcessStartInfo(nagaPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(wgslPath);
        using Process naga = Process.Start(startInfo)!;
        string standardOutput = naga.StandardOutput.ReadToEnd();
        string standardError = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(naga.ExitCode == 0, $"Generated Glaze ForwardMain WGSL failed Naga:{Environment.NewLine}{standardOutput}{standardError}");
    }

    [Fact]
    public void M3GlazeLightEvaluator_LinkedForwardAndTransparentPassesValidateAndPreserveFallback()
    {
        string outputDirectory = Path.Combine(AppContext.BaseDirectory, "m3-glaze-linked-validation");
        Directory.CreateDirectory(outputDirectory);

        foreach ((ShaderPassId passId, string passName) in new[]
        {
            (ShaderPassId.ForwardMain, "ForwardMain"),
            (ShaderPassId.Transparent, "Transparent")
        })
        {
            string hlsl = FlattenLinkedSurfacePass(
                M3GlazeShader.Surface,
                M3GlazeShader.Module,
                passId,
                wgsl: false);
            string wgsl = FlattenLinkedSurfacePass(
                M3GlazeShader.Surface,
                M3GlazeShader.Module,
                passId,
                wgsl: true);
            AssertLightEvaluatorLinkedOnce(hlsl, wgsl: false);
            AssertLightEvaluatorLinkedOnce(wgsl, wgsl: true);

            AssertStockPbrFallbackLinked(passId, wgsl: false);
            AssertStockPbrFallbackLinked(passId, wgsl: true);

            ValidateLinkedHlslWithDxc(hlsl, outputDirectory, passName);
            ValidateLinkedWgslWithNaga(wgsl, outputDirectory, passName);
        }
    }

    private static string FlattenLinkedSurfacePass(
        ShaderSurfaceReference surface,
        GeneratedShaderModule module,
        ShaderPassId passId,
        bool wgsl)
    {
        IShaderGraphEmitter emitter = wgsl ? new WgslGraphEmitter() : ShaderGraphTestEmitters.CreateHlslEmitter();
        RHIShaderTarget target = wgsl ? RHIShaderTarget.Wgsl : RHIShaderTarget.Hlsl6_6;
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        ShaderAsset shader = catalog.RegisterSurface(surface, module);
        ShaderPassSource pass = Assert.IsType<ShaderPassSource>(shader.GetPass(passId));
        HashSet<string> defines = ShaderVariantCache.BuildDefineSet(
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr),
            target);
        ShaderProgramLinker.AddSurfaceHookDefines(shader, passId, target, defines);
        return new ShaderPreprocessor(catalog.SourceProvider).Preprocess(
            pass.ResolvePath(target),
            defines,
            ShaderProgramLinker.ResolveSurfaceIncludes(shader, target, passId),
            emitLineDirectives: false);
    }

    private static void AssertLightEvaluatorLinkedOnce(string source, bool wgsl)
    {
        Assert.Equal(1, Count(source, wgsl ? "fn Evaluate(" : "SurfaceValues Evaluate("));
        Assert.Equal(1, Count(source, wgsl ? "fn EvaluateLight(" : "float3 EvaluateLight("));
        Assert.True(
            Count(source, "EvaluateLight(") >= 2,
            "The generated light evaluator must be defined once and invoked by at least one lighting path.");
        Assert.Contains("SampleCustom0", source, StringComparison.Ordinal);
    }

    private static void AssertStockPbrFallbackLinked(ShaderPassId passId, bool wgsl)
    {
        IShaderGraphEmitter emitter = wgsl ? new WgslGraphEmitter() : ShaderGraphTestEmitters.CreateHlslEmitter();
        RHIShaderTarget target = wgsl ? RHIShaderTarget.Wgsl : RHIShaderTarget.Hlsl6_6;
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        ShaderAsset shader = Assert.Single(catalog.Shaders, asset => asset.Name == ShaderLibrary.StandardTemplateName);
        Assert.Null(shader.SurfaceModulePath);

        ShaderPassSource pass = Assert.IsType<ShaderPassSource>(shader.GetPass(passId));
        HashSet<string> defines = ShaderVariantCache.BuildDefineSet(
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr),
            target);
        IReadOnlyDictionary<string, string> includes =
            ShaderProgramLinker.ResolveSurfaceIncludes(shader, target, passId);
        Assert.Equal(string.Empty, includes["AibouSurfaceModule"]);
        Assert.DoesNotContain("AIBOU_LIGHT_EVALUATOR", defines);
        string source = new ShaderPreprocessor(catalog.SourceProvider).Preprocess(
            pass.ResolvePath(target),
            defines,
            includes,
            emitLineDirectives: false);
        Assert.Contains("ShadePbrSurface(", source, StringComparison.Ordinal);
        Assert.Contains("EvaluateBrdf(", source, StringComparison.Ordinal);
    }

    private static void ValidateLinkedHlslWithDxc(string source, string outputDirectory, string passName)
    {
        string? dxcPath = TryResolveDxc();
        if (dxcPath is null)
        {
            return;
        }

        string file = Path.Combine(outputDirectory, $"M3Glaze{passName}.hlsl");
        File.WriteAllText(file, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string pixelEntry = passName == "Transparent" ? "TransparentPS" : "MainPS";
        foreach ((string entry, string stage) in new[] { ("MainVS", "vs_6_0"), (pixelEntry, "ps_6_0") })
        {
            ProcessStartInfo startInfo = new(dxcPath)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-HV");
            startInfo.ArgumentList.Add("2021");
            startInfo.ArgumentList.Add("-T");
            startInfo.ArgumentList.Add(stage);
            startInfo.ArgumentList.Add("-E");
            startInfo.ArgumentList.Add(entry);
            startInfo.ArgumentList.Add("-Fo");
            startInfo.ArgumentList.Add(Path.Combine(outputDirectory, $"M3Glaze{passName}.{entry}.dxil"));
            startInfo.ArgumentList.Add(file);
            using Process dxc = Process.Start(startInfo)!;
            string standardOutput = dxc.StandardOutput.ReadToEnd();
            string standardError = dxc.StandardError.ReadToEnd();
            dxc.WaitForExit();
            Assert.True(
                dxc.ExitCode == 0,
                $"Linked M3 Glaze {passName} HLSL {entry} failed DXC:{Environment.NewLine}{standardOutput}{standardError}");
        }
    }

    private static void ValidateLinkedWgslWithNaga(string source, string outputDirectory, string passName)
    {
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }

        string file = Path.Combine(outputDirectory, $"M3Glaze{passName}.wgsl");
        File.WriteAllText(file, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ProcessStartInfo startInfo = new(nagaPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(file);
        using Process naga = Process.Start(startInfo)!;
        string standardOutput = naga.StandardOutput.ReadToEnd();
        string standardError = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(
            naga.ExitCode == 0,
            $"Linked M3 Glaze {passName} WGSL failed Naga:{Environment.NewLine}{standardOutput}{standardError}");
    }

    private static string? TryResolveNaga()
    {
        string executable = OperatingSystem.IsWindows() ? "naga.exe" : "naga";
        string cargo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", executable);
        if (File.Exists(cargo))
        {
            return cargo;
        }

        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (!string.IsNullOrWhiteSpace(directory))
            {
                string candidate = Path.Combine(directory, executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static (GeneratedShaderModule Module, ShaderSurfaceReference Surface) CreateEvaluatorModule(
        Guid contractId,
        Guid surfaceId,
        string evaluatorArtifact)
    {
        var contract = new ShaderContract(
            contractId.ToString("D"),
            "CompositionTests",
            ShaderContractKind.Template,
            surfaces:
            [
                new ShaderSurfaceDescriptor(
                    surfaceId.ToString("D"),
                    "Finish",
                    [],
                    family: ShaderSurfaceFamily.Standard,
                    passes: [],
                    hasEvaluator: true)
            ]);
        var module = new GeneratedShaderModule(
            contract.Name,
            [
                new GeneratedShaderArtifact(
                    ShaderLanguage.Hlsl,
                    $"generated HLSL {evaluatorArtifact}",
                    "Generated/HlslEvaluator.hlsl",
                    fingerprint: Fingerprint("HLSL " + evaluatorArtifact)),
                new GeneratedShaderArtifact(
                    ShaderLanguage.Wgsl,
                    $"generated WGSL {evaluatorArtifact}",
                    "Generated/WgslEvaluator.wgsl",
                    fingerprint: Fingerprint("WGSL " + evaluatorArtifact))
            ],
            [],
            ShaderFeature.None,
            contract);
        return (module, new ShaderSurfaceReference(contractId, surfaceId));
    }

    private static (GeneratedShaderModule Module, ShaderSurfaceReference Surface) CreateHookModule(
        Guid contractId,
        Guid surfaceId)
    {
        var contract = new ShaderContract(
            contractId.ToString("D"),
            "CompositionTests",
            ShaderContractKind.Template,
            surfaces:
            [
                new ShaderSurfaceDescriptor(
                    surfaceId.ToString("D"),
                    "Hooked",
                    [],
                    family: ShaderSurfaceFamily.Standard,
                    passes: [],
                    hasEvaluator: false,
                    maxDisplacement: 0.35f,
                    hasCoverage: true)
            ]);
        var module = new GeneratedShaderModule(
            contract.Name,
            [
                new GeneratedShaderArtifact(
                    ShaderLanguage.Hlsl,
                    "float3 Displace(float3 p) { return p; }\n",
                    "Generated/HlslHooks.hlsl",
                    fingerprint: Fingerprint("HLSL hooks")),
                new GeneratedShaderArtifact(
                    ShaderLanguage.Wgsl,
                    "fn Displace(p: vec3<f32>) -> vec3<f32> { return p; }\n",
                    "Generated/WgslHooks.wgsl",
                    fingerprint: Fingerprint("WGSL hooks"))
            ],
            [],
            ShaderFeature.None,
            contract);
        return (module, new ShaderSurfaceReference(contractId, surfaceId));
    }

    private static string FlattenSurfaceHooks(bool wgsl, out ShaderAsset shader)
    {
        IShaderGraphEmitter emitter = wgsl ? new WgslGraphEmitter() : ShaderGraphTestEmitters.CreateHlslEmitter();
        RHIShaderTarget target = wgsl ? RHIShaderTarget.Wgsl : RHIShaderTarget.Hlsl6_6;
        BuiltInMaterialShaderCatalog catalog = BuiltInMaterialShaderCatalog.Create(emitter);
        shader = catalog.RegisterSurface(SurfaceHooksShader.Surface, SurfaceHooksShader.Module);
        ShaderPassSource pass = shader.GetPass(ShaderPassId.ForwardMain)!;
        HashSet<string> defines = ShaderVariantCache.BuildDefineSet(
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr),
            target);
        ShaderProgramLinker.AddSurfaceHookDefines(shader, ShaderPassId.ForwardMain, target, defines);
        return new ShaderPreprocessor(catalog.SourceProvider).Preprocess(
            pass.ResolvePath(target),
            defines,
            ShaderProgramLinker.ResolveSurfaceIncludes(shader, target, ShaderPassId.ForwardMain),
            emitLineDirectives: false);
    }

    private static void AssertSurfaceFunctionsOnce(string source, bool wgsl)
    {
        Assert.Equal(1, Count(source, wgsl ? "fn Evaluate(" : "SurfaceValues Evaluate("));
        Assert.Equal(1, Count(source, wgsl ? "fn Displace(" : "float3 Displace("));
        Assert.Equal(1, Count(source, wgsl ? "fn Coverage(" : "float Coverage("));
    }

    private static void ValidateWgslWithNaga(string source, string outputDirectory)
    {
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }

        string file = Path.Combine(outputDirectory, "SurfaceHooks.wgsl");
        File.WriteAllText(file, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ProcessStartInfo startInfo = new(nagaPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(file);
        using Process naga = Process.Start(startInfo)!;
        string standardOutput = naga.StandardOutput.ReadToEnd();
        string standardError = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(
            naga.ExitCode == 0,
            $"Combined surface WGSL failed Naga:{Environment.NewLine}{standardOutput}{standardError}");
    }

    private static void ValidateHlslWithDxc(string source, string outputDirectory)
    {
        string? dxcPath = TryResolveDxc();
        if (dxcPath is null)
        {
            return;
        }

        string file = Path.Combine(outputDirectory, "SurfaceHooks.hlsl");
        File.WriteAllText(file, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach ((string entry, string stage) in new[] { ("MainVS", "vs_6_0"), ("MainPS", "ps_6_0") })
        {
            ProcessStartInfo startInfo = new(dxcPath)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-HV");
            startInfo.ArgumentList.Add("2021");
            startInfo.ArgumentList.Add("-T");
            startInfo.ArgumentList.Add(stage);
            startInfo.ArgumentList.Add("-E");
            startInfo.ArgumentList.Add(entry);
            startInfo.ArgumentList.Add("-Fo");
            startInfo.ArgumentList.Add(Path.Combine(outputDirectory, $"SurfaceHooks.{entry}.dxil"));
            startInfo.ArgumentList.Add(file);
            using Process dxc = Process.Start(startInfo)!;
            string standardOutput = dxc.StandardOutput.ReadToEnd();
            string standardError = dxc.StandardError.ReadToEnd();
            dxc.WaitForExit();
            Assert.True(
                dxc.ExitCode == 0,
                $"Combined surface HLSL {entry} failed DXC:{Environment.NewLine}{standardOutput}{standardError}");
        }
    }

    private static string? TryResolveDxc()
    {
        string executable = OperatingSystem.IsWindows() ? "dxc.exe" : "dxc";
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (!string.IsNullOrWhiteSpace(directory))
            {
                string candidate = Path.Combine(directory, executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static int Count(string source, string value)
    {
        int count = 0;
        int offset = 0;
        while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }

        return count;
    }

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed class UnusedShaderCompiler : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) =>
            throw new InvalidOperationException("Shader compilation is not expected in a surface composition test.");
    }
}
