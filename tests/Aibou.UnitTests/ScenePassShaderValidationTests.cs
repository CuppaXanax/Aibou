using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Generated;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Validates the C#-authored scene pass templates and shared modules end to end: every pass is flattened with each built-in
/// shader graph surface and representative feature permutations (exactly as <see cref="ShaderVariantCache"/> does at
/// runtime), then compiled with DXC (HLSL) and validated with naga (WGSL).
/// </summary>
public sealed class ScenePassShaderValidationTests
{
    private const ShaderFeatureFlags AllFeatures = (ShaderFeatureFlags)0x1FFu;

    private static readonly UTF8Encoding NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly (string Path, string[] Entries)[] HlslPasses =
    [
        ("Hlsl/Passes/ForwardMain.hlsl", ["vs:MainVS", "ps:MainPS"]),
        ("Hlsl/Passes/Transparent.hlsl", ["vs:MainVS", "ps:TransparentPS"]),
        ("Hlsl/Passes/ShadowCaster.hlsl", ["vs:ShadowVS", "ps:ShadowAlphaPS"]),
        ("Hlsl/Passes/RsmCaster.hlsl", ["vs:RsmVS", "ps:RsmPS"]),
        ("Hlsl/Passes/MeshletForward.hlsl", ["as:MainAS", "ms:MainMS", "ps:MainPS"]),
    ];

    private static readonly string[] WgslPasses =
    [
        "Wgsl/Passes/ForwardMain.wgsl",
        "Wgsl/Passes/Transparent.wgsl",
        "Wgsl/Passes/ShadowCaster.wgsl",
        "Wgsl/Passes/RsmCaster.wgsl",
    ];

    private static readonly ShaderFeatureFlags[] Permutations =
    [
        ShaderFeatureFlags.None,
        ShaderFeatureFlags.AlphaTest | ShaderFeatureFlags.DoubleSided,
        ShaderFeatureFlags.Morph | ShaderFeatureFlags.NormalMap,
        AllFeatures,
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WaterOptics_ForwardPipelineCompilesOffline(bool spirv)
    {
        string dxc = TryResolveDxc() ?? throw Xunit.Sdk.SkipException.ForSkip("DXC is unavailable.");
        var preprocessor = CreatePreprocessor(BuiltInShaderGraphs.StandardPbr(), false, out var includes);
        var defines = ShaderVariantCache.BuildDefineSet(
            new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr), RhiShaderTarget.Hlsl6_6);
        string source = preprocessor.Preprocess("Hlsl/Passes/ForwardMain.hlsl", defines, includes, emitLineDirectives: false);
        Assert.Contains("WaterHeight(", source, StringComparison.Ordinal);
        Assert.Contains("WaterPath(", source, StringComparison.Ordinal);
        string file = Path.Combine(AppContext.BaseDirectory, $"water-{Guid.NewGuid():N}.hlsl");
        string target = spirv ? "-spirv -fspv-target-env=vulkan1.3 -fvk-use-dx-layout" : "";
        try
        {
            File.WriteAllText(file, source, NoBom);
            foreach ((string stage, string entry) in new[] { ("vs", "MainVS"), ("ps", "MainPS") })
            {
                var result = Run(dxc, $"-HV 2021 {target} -T {stage}_6_6 -E {entry} -Fo \"{file}.bin\" \"{file}\"");
                Assert.True(result.ExitCode == 0, result.Log);
            }
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".bin");
        }
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Slow)]
    public void ScenePassTemplates_AllGraphsAndPermutations_CompileWithDxc()
    {
        string? dxc = TryResolveDxc();
        if (dxc is null)
        {
            return;
        }

        string workDir = Path.Combine(AppContext.BaseDirectory, "scenepass-dxc");
        Directory.CreateDirectory(workDir);

        var jobs = new List<(string File, string Profile, string Entry, string Label)>();
        foreach ((ShaderGraph graph, ShadingModelId model) in BuiltInGraphs())
        {
            ShaderPreprocessor preprocessor = CreatePreprocessor(graph, wgsl: false, out Dictionary<string, string> virtualIncludes);
            foreach (ShaderFeatureFlags features in Permutations)
            {
                HashSet<string> defines = ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(features, model), RhiShaderTarget.Hlsl6_6);
                foreach ((string path, string[] entries) in HlslPasses)
                {
                    string flattened = preprocessor.Preprocess(path, defines, virtualIncludes, emitLineDirectives: false);
                    string label = $"{graph.Name}:{Path.GetFileNameWithoutExtension(path)}:{features}";
                    string file = Path.Combine(workDir, $"{Sanitize(label)}.hlsl");
                    File.WriteAllText(file, flattened, NoBom);
                    foreach (string entry in entries)
                    {
                        string stage = entry[..2];
                        string model65 = stage is "as" or "ms" ? "6_5" : "6_0";
                        jobs.Add((file, $"{stage}_{model65}", entry[3..], label));
                    }
                }
            }
        }

        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4) }, job =>
        {
            string output = Path.ChangeExtension(job.File, null) + "_" + job.Entry + ".dxil";
            (int exitCode, string log) = Run(dxc, $"-HV 2021 -T {job.Profile} -E {job.Entry} -Fo \"{output}\" \"{job.File}\"");
            if (exitCode != 0)
            {
                failures.Add($"{job.Label}:{job.Entry} ({job.Profile}) failed:{Environment.NewLine}{log}");
            }
        });

        Assert.True(failures.IsEmpty, string.Join(Environment.NewLine, failures));
        // 3 graphs x 4 permutations x (2 + 2 + 2 + 2 + 3) entries.
        Assert.Equal(132, jobs.Count);
    }

    [Fact]
    public void ScenePassTemplatesAndGeneratedModules_AllWgsl_ValidateWithNaga()
    {
        string? naga = TryResolveNaga();
        if (naga is null)
        {
            // naga is an optional developer tool; the WGSL is validated wherever it is installed.
            return;
        }

        string workDir = Path.Combine(AppContext.BaseDirectory, "scenepass-naga");
        Directory.CreateDirectory(workDir);

        var files = new List<string>();
        foreach ((ShaderGraph graph, ShadingModelId model) in BuiltInGraphs())
        {
            ShaderPreprocessor preprocessor = CreatePreprocessor(graph, wgsl: true, out Dictionary<string, string> virtualIncludes);
            foreach (ShaderFeatureFlags features in Permutations)
            {
                HashSet<string> defines = ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(features, model), RhiShaderTarget.Wgsl);
                foreach (string path in WgslPasses)
                {
                    string flattened = preprocessor.Preprocess(path, defines, virtualIncludes, emitLineDirectives: false);
                    string file = Path.Combine(workDir, Sanitize($"{graph.Name}:{Path.GetFileNameWithoutExtension(path)}:{features}") + ".wgsl");
                    File.WriteAllText(file, flattened, NoBom);
                    files.Add(file);
                }
            }
        }

        foreach (GeneratedShaderModule module in GeneratedShaderRegistry.Modules)
        {
            if (module.GetArtifact(ShaderLanguage.Wgsl)?.Source is { Length: > 0 } wgsl)
            {
                string file = Path.Combine(workDir, module.Name + ".wgsl");
                File.WriteAllText(file, wgsl, NoBom);
                files.Add(file);
            }
        }

        foreach ((string name, string wgsl) in new[]
        {
            ("BuiltInMainScene", ShaderGraphTestEmitters.WgslSources.MainScene),
            ("BuiltInShadowCaster", ShaderGraphTestEmitters.WgslSources.ShadowCaster),
            ("BuiltInRsmCaster", ShaderGraphTestEmitters.WgslSources.RsmCaster),
        })
        {
            string file = Path.Combine(workDir, name + ".wgsl");
            File.WriteAllText(file, wgsl, NoBom);
            files.Add(file);
        }

        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(files, file =>
        {
            (int exitCode, string log) = Run(naga, $"\"{file}\"");
            if (exitCode != 0)
            {
                failures.Add($"{Path.GetFileName(file)} failed:{Environment.NewLine}{log}");
            }
        });

        Assert.True(failures.IsEmpty, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void NebulaOrbAndPedestal_EmitValidNagaCheckedWgsl_AndRegisterInWebGpuShaderLibrary()
    {
        string? naga = TryResolveNaga();
        if (naga is null)
        {
            return;
        }

        var orb = BuildNebulaOrbGraph();
        var pedestal = BuildPedestalGraph();

        // Verify both register and compile cleanly via WebGPU ShaderLibrary + PrecompiledWgslShaderCompiler
        var bridge = new Aibou.Rhi.WebGpu.NullWebGpuBridge { PreferredCanvasFormat = Aibou.Rhi.RhiFormat.R8G8B8A8_UNorm };
        using var device = new Aibou.Rhi.WebGpu.WebGpuRhiDevice(new Aibou.Rhi.WebGpu.WebGpuRhiOptions
        {
            InitialWidth = 128,
            InitialHeight = 128,
            Bridge = bridge
        });
        var shaderLibrary = new ShaderLibrary(
            device,
            new Aibou.Rhi.WebGpu.PrecompiledWgslShaderCompiler(),
            graphEmitter: new Aibou.Rhi.WebGpu.WgslGraphEmitter());
        var orbAsset = shaderLibrary.RegisterShaderGraph(orb, ShadingModelId.Pbr);
        var pedAsset = shaderLibrary.RegisterShaderGraph(pedestal, ShadingModelId.Pbr);
        Assert.NotNull(orbAsset);
        Assert.NotNull(pedAsset);

        // Validate the full flattened ForwardMain WGSL for both graphs using Naga
        string tempDir = Path.Combine(AppContext.BaseDirectory, "naga-graph-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            HashSet<string> defines = ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr), RhiShaderTarget.Wgsl);
            foreach (ShaderGraph graph in new[] { orb, pedestal })
            {
                ShaderPreprocessor preprocessor = CreatePreprocessor(graph, wgsl: true, out Dictionary<string, string> virtualIncludes);
                string flattened = preprocessor.Preprocess("Wgsl/Passes/ForwardMain.wgsl", defines, virtualIncludes, emitLineDirectives: false);
                string file = Path.Combine(tempDir, Sanitize(graph.Name) + ".wgsl");
                File.WriteAllText(file, flattened, NoBom);
                (int exitCode, string log) = Run(naga, $"\"{file}\"");
                Assert.True(exitCode == 0, $"{graph.Name} WGSL failed Naga validation:{Environment.NewLine}{log}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static ShaderGraph BuildNebulaOrbGraph()
    {
        var g = new ShaderGraphBuilder("Custom/NebulaOrb");
        Expr<float> time = g.Param("SimTime", 0f);
        Expr<float> preset = g.Param("Preset", 0f);
        Expr<System.Numerics.Vector2> position = g.WorldPos().Xz;
        Expr<float> radius = g.Length(position);
        Expr<float> pulse = 0.5f + 0.5f * g.Sin(time * 1.7f + radius * 5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(radius - 1.1f) * -8f);
        Expr<System.Numerics.Vector3> nebula = g.Lerp<System.Numerics.Vector3>(new System.Numerics.Vector3(0.18f, 0.04f, 0.62f), new System.Numerics.Vector3(0.02f, 0.72f, 1.1f), pulse);
        Expr<System.Numerics.Vector3> soap = g.Lerp<System.Numerics.Vector3>(new System.Numerics.Vector3(0.72f, 0.82f, 1.05f), new System.Numerics.Vector3(0.12f, 0.78f, 0.82f), pulse);
        Expr<System.Numerics.Vector3> portal = g.Lerp<System.Numerics.Vector3>(new System.Numerics.Vector3(0.04f, 0.72f, 1.25f), new System.Numerics.Vector3(1.3f, 0.3f, 0.04f), pulse);
        Expr<System.Numerics.Vector3> geode = g.Lerp<System.Numerics.Vector3>(new System.Numerics.Vector3(0.18f, 0.025f, 0.01f), new System.Numerics.Vector3(1.5f, 0.52f, 0.05f), pulse);
        Expr<System.Numerics.Vector3> color = g.Lerp(nebula, soap, g.Saturate(preset));
        color = g.Lerp(color, portal, g.Saturate(preset - 1f));
        color = g.Lerp(color, geode, g.Saturate(preset - 2f));
        Expr<System.Numerics.Vector3> emissive = color * (0.25f + ring * 1.2f);
        g.Surface(albedo: color, metallic: 0.78f, roughness: 0.12f, emissive: emissive);
        return g.Build();
    }

    private static ShaderGraph BuildPedestalGraph()
    {
        var g = new ShaderGraphBuilder("Custom/Pedestal");
        Expr<float> t = g.Param("SimTime", 0f);
        Expr<System.Numerics.Vector2> p = g.WorldPos().Xz;
        Expr<float> r = g.Length(p);

        Expr<System.Numerics.Vector2> grid = g.Abs(g.Frac(p * 0.5f - 0.5f) - 0.5f) / g.Param("LineWidth", 0.04f);
        Expr<float> lineMask = 1f - g.Saturate(g.Min(grid.X, grid.Y));
        Expr<float> pulse = 0.75f + 0.25f * g.Sin(t * 2.5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(r - 2.15f) * -8f) * pulse;
        Expr<float> ring2 = g.Pow(2.7182817f, g.Abs(r - 3.6f) * -10f) * 0.35f;

        Expr<System.Numerics.Vector3> albedo = g.Lerp(g.Param("TileColor", new System.Numerics.Vector3(0.06f, 0.07f, 0.095f)), new System.Numerics.Vector3(0.14f, 0.17f, 0.22f), lineMask * 0.35f);
        Expr<System.Numerics.Vector3> emissive = g.Param("InnerRingColor", new System.Numerics.Vector3(0.12f, 0.65f, 1.25f)) * ring
            + g.Param("OuterRingColor", new System.Numerics.Vector3(0.75f, 0.22f, 0.95f)) * ring2;

        g.Surface(albedo: albedo, metallic: 0.65f, roughness: g.Lerp<float>(0.18f, 0.42f, lineMask), emissive: emissive);
        return g.Build();
    }

    private static IEnumerable<(ShaderGraph Graph, ShadingModelId Model)> BuiltInGraphs()
    {
        yield return (BuiltInShaderGraphs.StandardPbr(), ShadingModelId.Pbr);
        yield return (BuiltInShaderGraphs.MToon(), ShadingModelId.MToon);
        yield return (BuiltInShaderGraphs.Unlit(), ShadingModelId.Unlit);
    }

    private static ShaderPreprocessor CreatePreprocessor(ShaderGraph graph, bool wgsl, out Dictionary<string, string> virtualIncludes)
    {
        ShaderGraphCompilation compilation = ShaderGraphTestEmitters.Compile(graph);
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(graph.Name, wgsl);
        var surfaces = new InMemoryShaderSourceProvider();
        surfaces.SetSource(surfacePath, wgsl ? compilation.Wgsl : compilation.Hlsl);
        virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath,
            ["AibouSurfaceModule"] = string.Empty
        };
        return new ShaderPreprocessor(new CompositeShaderSourceProvider(surfaces, new GeneratedShaderSourceProvider()));
    }

    private static string Sanitize(string label)
    {
        var sb = new StringBuilder(label.Length);
        foreach (char c in label)
        {
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        return sb.ToString();
    }

    private static (int ExitCode, string Log) Run(string tool, string arguments)
    {
        var psi = new ProcessStartInfo(tool, arguments)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using Process process = Process.Start(psi)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stderr + stdout.Result);
    }

    private static string? TryResolveDxc()
    {
        string exe = OperatingSystem.IsWindows() ? "dxc.exe" : "dxc";
        string? vulkanSdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrEmpty(vulkanSdk))
        {
            foreach (string binDir in new[] { "Bin", "bin" })
            {
                string candidate = Path.Combine(vulkanSdk, binDir, exe);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }
            string candidate = Path.Combine(dir, exe);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? TryResolveNaga()
    {
        string exe = OperatingSystem.IsWindows() ? "naga.exe" : "naga";
        string cargo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", exe);
        if (File.Exists(cargo))
        {
            return cargo;
        }

        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (dir.Length > 0 && File.Exists(Path.Combine(dir, exe)))
            {
                return Path.Combine(dir, exe);
            }
        }

        return null;
    }
}
