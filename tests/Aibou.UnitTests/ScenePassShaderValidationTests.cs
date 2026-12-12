using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Aibou.Rendering.Shaders;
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

    [Fact]
    public void ScenePassTemplates_AllGraphsAndPermutations_CompileWithDxc()
    {
        string dxc = ResolveTool("dxc", Path.Combine(Environment.GetEnvironmentVariable("VULKAN_SDK") ?? string.Empty, "Bin"));
        string workDir = Path.Combine(AppContext.BaseDirectory, "scenepass-dxc");
        Directory.CreateDirectory(workDir);

        var jobs = new List<(string File, string Profile, string Entry, string Label)>();
        foreach ((ShaderGraph graph, ShadingModelId model) in BuiltInGraphs())
        {
            ShaderPreprocessor preprocessor = CreatePreprocessor(graph, wgsl: false, out Dictionary<string, string> virtualIncludes);
            foreach (ShaderFeatureFlags features in Permutations)
            {
                HashSet<string> defines = ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(features, model), isWebGpu: false);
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
        Parallel.ForEach(jobs, job =>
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
                HashSet<string> defines = ShaderVariantCache.BuildDefineSet(new ShaderPermutationKey(features, model), isWebGpu: true);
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
            ("BuiltInMainScene", BuiltInShaders.MainSceneWgsl),
            ("BuiltInShadowCaster", BuiltInShaders.ShadowCasterWgsl),
            ("BuiltInRsmCaster", BuiltInShaders.RsmCasterWgsl),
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
        virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal) { ["AibouSurface"] = surfacePath };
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

    private static string ResolveTool(string name, string preferredDirectory)
    {
        string exe = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string candidate = Path.Combine(preferredDirectory, exe);
        return File.Exists(candidate) ? candidate : exe;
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
