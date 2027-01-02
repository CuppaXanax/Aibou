using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Xml.Linq;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Levels;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using Aibou.Runtime;
using Aibou.Shaders;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Enforces the exact <c>src/</c> assembly dependency allow-list, transitive layering invariants, and compiled metadata boundaries.
/// </summary>
public sealed class AssemblyLayeringGuardrailTests
{
    [Fact]
    public void ShaderToy_IsolatesUnstableRendererAndPlatformHeads()
    {
        string tools = Path.Combine(FindRepoRoot(), "tools");
        string toy = Path.Combine(tools, "Aibou.ShaderToy");
        Check(Path.Combine(tools, "Aibou.Avalonia.Rhi"), "Aibou.Avalonia.Rhi", true,
            "Aibou.Drawing.Gpu", "Avalonia", "Avalonia.HarfBuzz", "HarfBuzzSharp", "StbImageSharp");
        Check(Path.Combine(toy, "Compiler"), "Aibou.ShaderToy.Compiler", false,
            "Aibou.Shaders.Generator", "Aibou.Shaders", "Microsoft.CodeAnalysis.CSharp");
        Check(Path.Combine(toy, "Shared"), "Aibou.ShaderToy", false,
            "Aibou.Avalonia.Rhi", "Aibou.ShaderToy.Compiler", "Avalonia.Fonts.Inter", "Avalonia.Themes.Fluent",
            "Avalonia.AvaloniaEdit", "Murml.Fonts.JetBrainsMono");
        Check(Path.Combine(toy, "Windows"), "Aibou.ShaderToy.Windows", false,
            "Aibou.ShaderToy", "Aibou.RHI.D3D12", "Aibou.RHI.Vulkan", "Avalonia.Win32", "Microsoft.CodeAnalysis.CSharp.Features");
        Check(Path.Combine(toy, "Linux"), "Aibou.ShaderToy.Linux", false,
            "Aibou.ShaderToy", "Aibou.RHI.Vulkan", "Avalonia.X11", "Avalonia.FreeDesktop.AtSpi", "Avalonia.FreeDesktop",
            "HarfBuzzSharp.NativeAssets.Linux", "Microsoft.CodeAnalysis.CSharp.Features");
        Check(Path.Combine(toy, "Bake"), "Aibou.ShaderToy.Bake", false, "Aibou.ShaderToy");
        var web = Check(Path.Combine(toy, "Web"), "Aibou.ShaderToy.Web", false,
            "Aibou.ShaderToy", "Aibou.ShaderToy.Bake", "Aibou.RHI.WebGpu", "Avalonia.Browser", "HarfBuzzSharp.NativeAssets.WebAssembly");
        var bake = web.Descendants("ProjectReference").Single(item =>
            item.Attribute("Include")!.Value.EndsWith("Aibou.ShaderToy.Bake.csproj", StringComparison.Ordinal));
        Assert.Equal("false", bake.Attribute("ReferenceOutputAssembly")?.Value);
        Assert.Equal("all", bake.Attribute("PrivateAssets")?.Value);

        static XDocument Check(string folder, string name, bool unstable, params string[] expected)
        {
            string path = Path.Combine(folder, name + ".csproj");
            var project = XDocument.Load(path);
            var references = SampleDependencies(path);
            references.UnionWith(project.Descendants("Reference").Select(item => item.Attribute("Include")!.Value));
            Assert.Equal(expected.Order(StringComparer.Ordinal), references.Order(StringComparer.Ordinal));
            Assert.Equal(unstable, project.Descendants("AvaloniaAccessUnstablePrivateApis").Any(item => item.Value == "true"));
            return project;
        }
    }

    [Fact]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The test intentionally inspects compiled assembly types; test assemblies are not trimmed.")]
    public void RenderingContainsNoBackendGraphEmitters_AndAttributesExposeNoBackendPaths()
    {
        Assert.DoesNotContain(typeof(ShaderLibrary).Assembly.GetTypes(), type =>
            type.Name.Contains("Hlsl", StringComparison.OrdinalIgnoreCase) && type.Name.Contains("Emitter", StringComparison.OrdinalIgnoreCase) ||
            type.Name.Contains("Wgsl", StringComparison.OrdinalIgnoreCase) && type.Name.Contains("Emitter", StringComparison.OrdinalIgnoreCase));
        Assert.Null(typeof(AibouShaderAttribute).GetProperty("HlslPath"));
        Assert.Null(typeof(AibouShaderAttribute).GetProperty("WgslPath"));
        Assert.Null(typeof(ShaderModuleAttribute).GetProperty("HlslPath"));
        Assert.Null(typeof(ShaderModuleAttribute).GetProperty("WgslPath"));
        Assert.Null(typeof(ShaderPassSource).GetProperty("HlslPath"));
        Assert.Null(typeof(ShaderPassSource).GetProperty("WgslPath"));
        Assert.Null(typeof(ShaderPassSource).GetProperty("SupportsWgsl"));
        Assert.NotNull(typeof(ShaderPassSource).GetProperty("LogicalPath"));
        Assert.NotNull(typeof(ShaderPassSource).GetProperty("RequiredFeatures"));
        Assert.Null(typeof(ShaderAsset).GetProperty("SurfaceHlslPath"));
        Assert.Null(typeof(ShaderAsset).GetProperty("SurfaceWgslPath"));
        Assert.Null(typeof(ShaderAsset).GetProperty("LegacyHlslOverride"));
        Assert.NotNull(typeof(ShaderAsset).GetProperty("SurfacePath"));
        Assert.Null(typeof(ShaderLibrary).GetMethod("RegisterSurfaceShader"));
        Assert.DoesNotContain(typeof(ShaderAsset).GetConstructors().SelectMany(c => c.GetParameters()),
            parameter => parameter.Name == "surfacePath");
    }

    private static readonly Dictionary<string, string[]> AllowedDependencies = new(StringComparer.Ordinal)
    {
        ["Aibou.Core"] = [],
        ["Aibou.ComponentModel"] = [],
        ["Aibou.GameApplication"] = ["Aibou.Core"],
        ["Aibou.Extensions.Hosting"] = ["Aibou.GameApplication", "Microsoft.AspNetCore.App"],
        ["Aibou.Content"] = ["Aibou.ComponentModel", "Aibou.Core", "StbImageSharp"],
        ["Aibou.Content.Compression"] = ["Aibou.Content", "NativeCompressions"],
        ["Aibou.Runtime"] = ["Aibou.Core"],
        ["Aibou.RHI"] = ["Aibou.Core"],
        ["Aibou.RHI.D3D12"] = ["Aibou.Core", "Aibou.RHI", "TerraFX.Interop.Windows"],
        ["Aibou.RHI.Vulkan"] = ["Aibou.Core", "Aibou.RHI"],
        ["Aibou.RHI.WebGpu"] = ["Aibou.Core", "Aibou.RHI"],
        ["Aibou.Rendering"] = ["Aibou.Content", "Aibou.Core", "Aibou.Platform", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator", "Aibou.Surfaces"],
        ["Aibou.Rendering.Sprites"] = ["Aibou.Content", "Aibou.Core", "Aibou.Rendering", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator"],
        ["Aibou.Rendering.VirtualGeometry"] = ["Aibou.Content", "Aibou.Core", "Aibou.Rendering", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator"],
        ["Aibou.Rendering.PathTracing"] = ["Aibou.Content", "Aibou.Core", "Aibou.Rendering", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator"],
        ["Aibou.Rendering.Anime"] = ["Aibou.Animation", "Aibou.Content", "Aibou.Rendering", "Aibou.Shaders", "Aibou.Shaders.Generator"],
        ["Aibou.Rendering.Outdoors"] = ["Aibou.Content", "Aibou.Core", "Aibou.Rendering"],
        ["Aibou.Drawing"] = ["Aibou.Core"],
        ["Aibou.Drawing.Fonts"] = ["Aibou.Content", "Aibou.Drawing"],
        ["Aibou.Drawing.Gpu"] = ["Aibou.Core", "Aibou.Drawing", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator", "Aibou.Surfaces"],
        ["Aibou.Drawing.Software"] = ["Aibou.Core", "Aibou.Drawing", "Aibou.Surfaces"],
        ["Aibou.Shaders"] = [],
        ["Aibou.VFX"] = ["Aibou.Animation", "Aibou.Core", "Aibou.Rendering", "Aibou.RHI", "Aibou.Shaders", "Aibou.Shaders.Generator"],
        ["Aibou.Animation"] = ["Aibou.Content", "Aibou.Core"],
        ["Aibou.Animation.Vector"] = ["Aibou.Animation", "Aibou.Drawing"],
        ["Aibou.Animation.Vector.Preview"] = ["Aibou.Animation.Vector", "Aibou.Cinematics.Movie", "Aibou.Drawing.Software"],
        ["Aibou.Animation.MotionCapture.Core"] = ["Aibou.Core"],
        ["Aibou.Animation.MotionCapture"] = ["Aibou.Animation.MotionCapture.Core", "Aibou.Animation"],
        ["Aibou.Animation.Rigging"] = ["Aibou.Animation", "Aibou.Content", "Aibou.Core"],
        ["Aibou.World"] = ["Aibou.Core"],
        ["Aibou.World.Networking"] = ["Aibou.Core", "Aibou.Networking", "Aibou.World"],
        ["Aibou.World.Rendering"] = ["Aibou.Animation", "Aibou.Content", "Aibou.Core", "Aibou.Rendering", "Aibou.Rendering.Sprites", "Aibou.World"],
        ["Aibou.Physics"] = ["Aibou.Core", "Aibou.World"],
        ["Aibou.Navigation"] = ["Aibou.Core", "Aibou.World"],
        ["Aibou.Levels"] = ["Aibou.Content", "Aibou.Core", "Aibou.World", "MemoryPack"],
        ["Aibou.Levels.Physics"] = ["Aibou.Content", "Aibou.Core", "Aibou.Levels", "Aibou.Physics", "Aibou.World"],
        ["Aibou.Levels.Rendering"] = ["Aibou.Content", "Aibou.Core", "Aibou.Levels", "Aibou.World", "Aibou.World.Rendering"],
        // Common audio owns the managed Opus decoder so desktop and browser devices share one runtime path without native codec bindings.
        ["Aibou.Audio"] = ["Aibou.Core", "Concentus", "Concentus.Oggfile"],
        ["Aibou.Media"] = ["Aibou.Core"],
        ["Aibou.Modeling"] = ["Aibou.Content"],
        ["Aibou.Modeling.HardSurface"] = ["Aibou.Modeling"],
        ["Aibou.Modeling.Anime"] = ["Aibou.Modeling.HardSurface", "Aibou.Rendering.Anime"],
        ["Aibou.Modeling.Studio"] = ["Aibou.GameTest.Rendering", "Aibou.Modeling", "Aibou.Modeling.Anime", "Aibou.Rendering.Anime", "Aibou.Shaders"],
        ["Aibou.Cinematics.Movie"] = ["Aibou.Audio", "Aibou.Core"],
        ["Aibou.Cinematics.Vector.Movie"] = ["Aibou.Animation.Vector", "Aibou.Drawing.Software", "Aibou.Cinematics.Movie", "Aibou.Plugin.FFmpeg"],
        ["Aibou.Cinematics"] = ["Aibou.Animation"],
        ["Aibou.Plugin.FFmpeg"] = ["Aibou.Media"],
        ["Aibou.Compositing"] = ["Aibou.Drawing", "Aibou.Drawing.Gpu", "Aibou.RHI", "Aibou.Surfaces", "Aibou.Media"],
        ["Aibou.Audio.WebAudio"] = ["Aibou.Audio", "Aibou.Core"],
        ["Aibou.Audio.XAudio2"] = ["Aibou.Audio", "Aibou.Core"],
        ["Aibou.Audio.Sdl3"] = ["Aibou.Audio", "Aibou.Core"],
        ["Aibou.Networking"] = ["Aibou.Core"],
        ["Aibou.Networking.Web"] = ["Aibou.Networking"],
        ["Aibou.Networking.Lockstep"] = ["Aibou.Core", "Aibou.Networking"],
        ["Aibou.Networking.Physics"] = ["Aibou.Core", "Aibou.Networking", "Aibou.Physics", "Aibou.World", "Aibou.World.Networking"],
        ["Aibou.Networking.Sharding"] = ["Aibou.Core", "Aibou.Networking"],
        ["Aibou.Input"] = ["Aibou.Core", "Aibou.Platform"],
        ["Aibou.Platform"] = ["Aibou.Core"],
        ["Aibou.Platform.Web"] = ["Aibou.Core", "Aibou.Platform"],
        ["Aibou.Platform.Windows"] = ["Aibou.Core", "Aibou.Input", "Aibou.Platform"],
        ["Aibou.Platform.Linux"] = ["Aibou.Core", "Aibou.Input", "Aibou.Platform"],
        ["Aibou.Plugin.Avalonia"] = ["Aibou.Core", "Aibou.Input", "Aibou.Platform", "Aibou.Surfaces", "Avalonia", "Avalonia.Headless", "Avalonia.Skia", "Avalonia.Themes.Fluent", "R3"],
        ["Aibou.Plugin.Box2D"] = ["Aibou.Core", "Aibou.Physics", "Aibou.World", "Box2D.NET"],
        ["Aibou.Plugin.DotRecast"] = ["Aibou.Core", "Aibou.Navigation", "DotRecast.Detour", "DotRecast.Detour.Crowd", "DotRecast.Recast"],
        ["Aibou.Plugin.Jolt"] = ["Aibou.Core", "Aibou.Physics", "Aibou.World"],
        ["Aibou.Plugin.LibDataChannel"] = ["Aibou.Networking"],
        ["Aibou.Plugin.HarfBuzz"] = ["Aibou.Drawing", "HarfBuzzSharp", "HarfBuzzSharp.NativeAssets.Linux", "HarfBuzzSharp.NativeAssets.MacOS", "HarfBuzzSharp.NativeAssets.WebAssembly", "HarfBuzzSharp.NativeAssets.Win32", "RecursiveAI.OneFont"],
        ["Aibou.Plugin.FreeType"] = ["Aibou.Drawing", "FreeTypeSharp"],
        ["Aibou.Surfaces"] = ["Aibou.Core", "Aibou.Drawing", "Aibou.Input", "Aibou.Platform"],
        ["Aibou.UI"] = ["Aibou.Core", "Aibou.Input", "Aibou.Platform", "Aibou.Rendering", "Aibou.Rendering.Sprites", "Aibou.Shaders.Generator", "Aibou.Surfaces", "R3"],
        ["Aibou.Development"] = ["Aibou.Content", "Aibou.Core"],
        ["Aibou.GameTest"] = ["Aibou.Core", "Aibou.Input", "Aibou.Platform"],
        ["Aibou.GameTest.Rendering"] = ["Aibou.Core", "Aibou.GameTest", "Aibou.Rendering", "Aibou.RHI"],
        ["Aibou.GameTest.World"] = ["Aibou.Content", "Aibou.Core", "Aibou.GameTest", "Aibou.Input", "Aibou.Levels", "Aibou.Networking", "Aibou.Platform", "Aibou.World", "Aibou.World.Networking"],
    };

    [Fact]
    public void SrcProjects_DirectDependencies_MatchExactAllowList()
    {
        string repoRoot = FindRepoRoot();
        (Dictionary<string, HashSet<string>> graph, _) = ParseSrcGraph(repoRoot);

        foreach (string project in graph.Keys)
        {
            Assert.True(
                AllowedDependencies.ContainsKey(project),
                $"Project '{project}' under src/ has no entry in AllowedDependencies. Add a deliberate layering entry.");
        }

        foreach (var (project, expectedArray) in AllowedDependencies)
        {
            Assert.True(graph.ContainsKey(project), $"AllowedDependencies entry '{project}' was not found under src/.");

            var expected = new HashSet<string>(expectedArray, StringComparer.Ordinal);
            HashSet<string> actual = graph[project];
            Assert.True(
                expected.SetEquals(actual),
                $"Direct dependencies for '{project}' drifted. Expected: [{string.Join(", ", expected.OrderBy(x => x))}], Actual: [{string.Join(", ", actual.OrderBy(x => x))}]");
        }
    }

    [Fact]
    public void TransitiveClosures_EnforceLayeringInvariants()
    {
        string repoRoot = FindRepoRoot();
        (Dictionary<string, HashSet<string>> graph, Dictionary<string, string> categories) = ParseSrcGraph(repoRoot);

        HashSet<string> worldClosure = ComputeClosure(graph, "Aibou.World");
        Assert.Subset(new HashSet<string>(["Aibou.Core"], StringComparer.Ordinal), worldClosure);
        Assert.DoesNotContain("Aibou.Networking", worldClosure);

        HashSet<string> runtimeClosure = ComputeClosure(graph, "Aibou.Runtime");
        Assert.Subset(new HashSet<string>(["Aibou.Core"], StringComparer.Ordinal), runtimeClosure);
        Assert.DoesNotContain("Aibou.Networking", runtimeClosure);

        HashSet<string> networkingClosure = ComputeClosure(graph, "Aibou.Networking");
        Assert.DoesNotContain("Aibou.World", networkingClosure);
        Assert.DoesNotContain("Aibou.Rendering", networkingClosure);
        Assert.DoesNotContain("Aibou.RHI", networkingClosure);
        Assert.DoesNotContain("Aibou.Physics", networkingClosure);
        Assert.DoesNotContain("Aibou.Platform", networkingClosure);
        Assert.DoesNotContain("Aibou.Audio", networkingClosure);
        Assert.DoesNotContain("Aibou.Levels", networkingClosure);
        Assert.DoesNotContain("Aibou.Animation", networkingClosure);

        HashSet<string> physicsClosure = ComputeClosure(graph, "Aibou.Physics");
        Assert.DoesNotContain("Aibou.Rendering", physicsClosure);
        Assert.DoesNotContain("Aibou.RHI", physicsClosure);
        Assert.DoesNotContain("Aibou.Animation", physicsClosure);
        Assert.DoesNotContain("Aibou.Levels", physicsClosure);

        HashSet<string> levelsClosure = ComputeClosure(graph, "Aibou.Levels");
        Assert.DoesNotContain("Aibou.Physics", levelsClosure);
        Assert.DoesNotContain("Aibou.Rendering", levelsClosure);
        Assert.DoesNotContain("Aibou.RHI", levelsClosure);
        Assert.DoesNotContain("Aibou.Animation", levelsClosure);

        HashSet<string> gameTestClosure = ComputeClosure(graph, "Aibou.GameTest");
        Assert.DoesNotContain("Aibou.World", gameTestClosure);
        Assert.DoesNotContain("Aibou.Levels", gameTestClosure);
        Assert.DoesNotContain("Aibou.Networking", gameTestClosure);
        Assert.DoesNotContain("Aibou.Rendering", gameTestClosure);

        HashSet<string> surfacesClosure = ComputeClosure(graph, "Aibou.Surfaces");
        Assert.DoesNotContain("Aibou.World", surfacesClosure);
        Assert.DoesNotContain("Aibou.Rendering", surfacesClosure);
        Assert.DoesNotContain("Aibou.RHI", surfacesClosure);

        HashSet<string> uiClosure = ComputeClosure(graph, "Aibou.UI");
        Assert.DoesNotContain("Aibou.World", uiClosure);
        Assert.Contains("Aibou.Rendering", uiClosure);
        Assert.Contains("Aibou.RHI", uiClosure);
        Assert.DoesNotContain("Aibou.UI", ComputeClosure(graph, "Aibou.Rendering"));

        string[] production = ["Aibou.Media", "Aibou.Compositing", "Aibou.Plugin.FFmpeg", "Aibou.Cinematics.Movie",
            "Aibou.Cinematics", "Aibou.Animation.Vector", "Aibou.Animation.Vector.Preview", "Aibou.Cinematics.Vector.Movie",
            "Aibou.Animation.MotionCapture.Core", "Aibou.Animation.MotionCapture"];
        foreach (string name in production)
        {
            var closure = ComputeClosure(graph, name);
            Assert.DoesNotContain("Aibou.World", closure);
            Assert.DoesNotContain("Aibou.Rendering", closure);
            Assert.DoesNotContain("Aibou.RHI.D3D12", closure);
            Assert.DoesNotContain("Aibou.RHI.WebGpu", closure);
            if (name != "Aibou.Cinematics.Vector.Movie")
            {
                Assert.DoesNotContain("Aibou.Plugin.FFmpeg", closure);
            }
            if (name != "Aibou.Compositing")
            {
                Assert.DoesNotContain("Aibou.RHI", closure);
            }
        }

        string[] forbiddenCategoriesForCoreAndGraphics = ["production", "animation", "world", "audio", "net", "plugins", "platforms", "dev", "ui"];
        string[] forbiddenCategoriesForRendering = ["animation", "world", "audio", "net", "plugins", "dev"];
        // Games ship this assembly; modelling code stays in the cooker.
        string[] forbiddenCategoriesForAnime = ["production", "world", "audio", "net", "plugins", "dev"];
        string[] forbiddenCategoriesForVFX = ["world", "audio", "net", "plugins", "platforms", "dev", "ui"];
        string[] forbiddenCategoriesForDrawingSurfaceAdapters = ["animation", "world", "audio", "net", "plugins", "dev"];
        foreach (var (project, category) in categories)
        {
            if (category is not ("core" or "graphics"))
            {
                continue;
            }

            string[] forbidden = project switch
            {
                "Aibou.Rendering" or "Aibou.Rendering.Outdoors" or "Aibou.Rendering.Sprites" or "Aibou.Rendering.VirtualGeometry" or "Aibou.Rendering.PathTracing" => forbiddenCategoriesForRendering,
                "Aibou.Rendering.Anime" => forbiddenCategoriesForAnime,
                "Aibou.VFX" => forbiddenCategoriesForVFX,
                "Aibou.Drawing.Gpu" or "Aibou.Drawing.Software" => forbiddenCategoriesForDrawingSurfaceAdapters,
                _ => forbiddenCategoriesForCoreAndGraphics,
            };
            HashSet<string> closure = ComputeClosure(graph, project);
            foreach (string dep in closure)
            {
                if (project == "Aibou.VFX" && ComputeClosure(graph, "Aibou.Rendering").Contains(dep))
                {
                    Assert.NotEqual("Aibou.UI", dep);
                    continue;
                }
                if (categories.TryGetValue(dep, out string? depCategory))
                {
                    Assert.DoesNotContain(depCategory, forbidden);
                }
            }
        }

        // No runtime/shipping library under src/ may ever reference the dev-only Aibou.Development assembly.
        foreach (string project in graph.Keys)
        {
            if (string.Equals(project, "Aibou.Development", StringComparison.Ordinal))
            {
                continue;
            }

            HashSet<string> closure = ComputeClosure(graph, project);
            Assert.DoesNotContain("Aibou.Development", closure);
        }

        string sharedSamplesCsproj = Path.Combine(repoRoot, "samples", "Aibou.Samples.Shared", "Aibou.Samples.Shared.csproj");
        if (File.Exists(sharedSamplesCsproj))
        {
            graph["Aibou.Samples.Shared"] = SampleDependencies(sharedSamplesCsproj);
            HashSet<string> sharedClosure = ComputeClosure(graph, "Aibou.Samples.Shared");
            Assert.DoesNotContain("Aibou.RHI.D3D12", sharedClosure);
            Assert.DoesNotContain("Aibou.Platform.Windows", sharedClosure);
            Assert.DoesNotContain("Aibou.RHI.WebGpu", sharedClosure);
            Assert.DoesNotContain("Aibou.Platform.Web", sharedClosure);
            Assert.DoesNotContain("Aibou.Development", sharedClosure);
        }

        string webDemoCsproj = Path.Combine(repoRoot, "samples", "Aibou.Samples.WebDemo", "Aibou.Samples.WebDemo.csproj");
        if (File.Exists(webDemoCsproj))
        {
            graph["Aibou.Samples.WebDemo"] = SampleDependencies(webDemoCsproj);
            HashSet<string> webDemoClosure = ComputeClosure(graph, "Aibou.Samples.WebDemo");
            Assert.Contains("Aibou.Rendering", webDemoClosure);
            Assert.DoesNotContain("Aibou.RHI.D3D12", webDemoClosure);
            Assert.DoesNotContain("Aibou.Platform.Windows", webDemoClosure);
            Assert.DoesNotContain("Aibou.Development", webDemoClosure);

            // The shader DSL must stay free of renderer dependencies.
            Assert.Empty(ComputeClosure(graph, "Aibou.Shaders"));
        }
    }

    [Fact]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The test intentionally inspects compiled assembly references; test assemblies are not trimmed.")]
    public void CompiledAssemblyMetadata_EnforcesWorldRuntimeAndLevelsIsolation()
    {
        string[] worldRefs = typeof(EntityWorld).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.Rendering", worldRefs);
        Assert.DoesNotContain("Aibou.Content", worldRefs);
        Assert.DoesNotContain("Aibou.Animation", worldRefs);

        string[] runtimeRefs = typeof(RuntimeHostExtensions).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.Rendering", runtimeRefs);
        Assert.DoesNotContain("Aibou.RHI", runtimeRefs);
        Assert.DoesNotContain("Aibou.Platform", runtimeRefs);

        string[] levelsRefs = typeof(LevelLoader).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.Physics", levelsRefs);
        Assert.DoesNotContain("Aibou.Rendering", levelsRefs);
    }

    [Fact]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The test intentionally inspects compiled assembly references; test assemblies are not trimmed.")]
    public void ShaderAssemblies_EnforceContractRendererAndBackendLayers()
    {
        string repoRoot = FindRepoRoot();
        (Dictionary<string, HashSet<string>> graph, _) = ParseSrcGraph(repoRoot);

        HashSet<string> contracts = ComputeClosure(graph, "Aibou.Shaders");
        Assert.DoesNotContain("Aibou.Rendering", contracts);
        Assert.DoesNotContain("Aibou.RHI", contracts);

        HashSet<string> rhi = ComputeClosure(graph, "Aibou.RHI");
        Assert.DoesNotContain("Aibou.Rendering", rhi);
        Assert.DoesNotContain("Aibou.RHI.D3D12", rhi);
        Assert.DoesNotContain("Aibou.RHI.Vulkan", rhi);
        Assert.DoesNotContain("Aibou.RHI.WebGpu", rhi);

        HashSet<string> rendering = ComputeClosure(graph, "Aibou.Rendering");
        Assert.Contains("Aibou.RHI", rendering);
        Assert.Contains("Aibou.Shaders", rendering);
        Assert.DoesNotContain("Aibou.RHI.D3D12", rendering);
        Assert.DoesNotContain("Aibou.RHI.Vulkan", rendering);
        Assert.DoesNotContain("Aibou.RHI.WebGpu", rendering);

        foreach (string backend in new[] { "Aibou.RHI.D3D12", "Aibou.RHI.Vulkan", "Aibou.RHI.WebGpu" })
        {
            HashSet<string> backendClosure = ComputeClosure(graph, backend);
            Assert.Contains("Aibou.RHI", backendClosure);
            Assert.DoesNotContain("Aibou.Rendering", backendClosure);
        }

        string[] shaderRefs = typeof(GeneratedShaderModule).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.Rendering", shaderRefs);
        Assert.DoesNotContain("Aibou.RHI", shaderRefs);

        string[] rhiRefs = typeof(IRHIDevice).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.Rendering", rhiRefs);

        string[] renderingRefs = typeof(ShaderLibrary).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain("Aibou.RHI.D3D12", renderingRefs);
        Assert.DoesNotContain("Aibou.RHI.Vulkan", renderingRefs);
        Assert.DoesNotContain("Aibou.RHI.WebGpu", renderingRefs);

        Type dxcCompiler = typeof(Aibou.RHI.D3D12.DxcShaderCompiler);
        Type spirvCompiler = typeof(Aibou.RHI.Vulkan.SpirvDxcShaderCompiler);
        Type wgslCompiler = typeof(Aibou.RHI.WebGpu.PrecompiledWgslShaderCompiler);
        Assert.True(typeof(IShaderCompiler).IsAssignableFrom(dxcCompiler));
        Assert.True(typeof(IShaderCompiler).IsAssignableFrom(spirvCompiler));
        Assert.True(typeof(IShaderCompiler).IsAssignableFrom(wgslCompiler));
    }

    [Fact]
    public async Task LevelLoader_ThrowsLoudly_WhenEntityFieldsLackRegisteredFeatures()
    {
        using IAibouHost host = AibouHostBuilder.Create().AddWorld().Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var loader = new LevelLoader(Array.Empty<IContentProvider>());

        var modelDoc = new LevelDocument
        {
            Name = "ModelOnly",
            Entities = [new LevelEntityDesc { Id = "m1", Model = "models/cube.glb" }]
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.LoadDocumentAsync(world, modelDoc));

        var collider3DDoc = new LevelDocument
        {
            Name = "Collider3DOnly",
            Entities = [new LevelEntityDesc { Id = "c3", Collider = new LevelColliderDesc { Kind = "box" } }]
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.LoadDocumentAsync(world, collider3DDoc));

        var collider2DDoc = new LevelDocument
        {
            Name = "Collider2DOnly",
            Entities = [new LevelEntityDesc { Id = "c2", Collider2D = new LevelCollider2DDesc { Kind = "box" } }]
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => loader.LoadDocumentAsync(world, collider2DDoc));

        // Entity with both Model and Collider must still throw if only physics features are registered
        var physicsOnlyLoader = new LevelLoader(Array.Empty<IContentProvider>()).AddPhysicsFeatures();
        var bothDoc = new LevelDocument
        {
            Name = "BothFields",
            Entities = [new LevelEntityDesc { Id = "b1", Model = "models/cube.glb", Collider = new LevelColliderDesc { Kind = "box" } }]
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => physicsOnlyLoader.LoadDocumentAsync(world, bothDoc));
    }

    [Fact]
    public void BuiltInShaders_ReadFromEmbeddedFiles_AndAllowHostOverrides()
    {
        Assert.False(string.IsNullOrWhiteSpace(BuiltInShaders.LightingHlsl));
        Assert.False(string.IsNullOrWhiteSpace(BuiltInShaders.PostProcessHlsl));
        Assert.False(string.IsNullOrWhiteSpace(UiOverlayShaders.Requests(RHIShaderTarget.Hlsl6_6)[0].Source));
        Assert.False(string.IsNullOrWhiteSpace(RendererShaderRequirements.Create(
            new RendererOptions().AddSprites(),
            new RendererShaderTier("test"),
            RHIShaderTarget.Hlsl6_6).BuiltInRequests.Single(request => request.Name == "AibouSpriteVS").Source));

        var overrides = new InMemoryShaderSourceProvider();
        const string postProcessPath = "Wgsl/Passes/PostProcess.wgsl";
        overrides.SetSource(postProcessPath, "// custom post override");

        using IAibouHost host = AibouHostBuilder.Create()
            .AddSingleton<IRHIDevice>(_ => new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() }))
            .AddSingleton<IShaderCompiler>(_ => new PrecompiledWgslShaderCompiler())
            .AddSingleton<IShaderGraphEmitter>(_ => new WgslGraphEmitter())
            .AddShaderSourceOverrides(overrides)
            .AddRenderGraph()
            .Build();
        host.Start();

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        Assert.NotNull(renderer.ShaderLibrary);
        Assert.True(renderer.ShaderLibrary!.SourceProvider.TryReadSource(postProcessPath, out string resolved));
        Assert.Equal("// custom post override", resolved);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Aibou.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new InvalidOperationException("Could not locate repository root containing Aibou.slnx.");
    }

    private static (Dictionary<string, HashSet<string>> Graph, Dictionary<string, string> Categories) ParseSrcGraph(string repoRoot)
    {
        string srcRoot = Path.Combine(repoRoot, "src");
        var graph = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var categories = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (string csproj in Directory.EnumerateFiles(srcRoot, "*.csproj", SearchOption.AllDirectories))
        {
            string projectName = Path.GetFileNameWithoutExtension(csproj);
            graph[projectName] = new HashSet<string>(StringComparer.Ordinal);

            string rel = Path.GetRelativePath(srcRoot, csproj);
            string category = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            categories[projectName] = category;
        }

        foreach (string edge in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Aibou.dependencies")))
        {
            string[] pair = edge.Split('|');
            graph[pair[0]].Add(pair[1]);
        }

        return (graph, categories);
    }

    private static HashSet<string> SampleDependencies(string path) =>
        XDocument.Load(path).Descendants()
            .Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference" && e.Attribute("Include") is not null)
            .Select(e => e.Name.LocalName == "ProjectReference"
                ? Path.GetFileNameWithoutExtension(e.Attribute("Include")!.Value.Replace('\\', '/'))
                : e.Attribute("Include")!.Value)
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> ComputeClosure(Dictionary<string, HashSet<string>> graph, string start)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        if (graph.TryGetValue(start, out HashSet<string>? direct))
        {
            foreach (string d in direct)
            {
                if (visited.Add(d))
                {
                    queue.Enqueue(d);
                }
            }
        }

        while (queue.Count > 0)
        {
            string cur = queue.Dequeue();
            if (!graph.TryGetValue(cur, out HashSet<string>? next))
            {
                continue;
            }

            foreach (string d in next)
            {
                if (visited.Add(d))
                {
                    queue.Enqueue(d);
                }
            }
        }

        return visited;
    }
}
