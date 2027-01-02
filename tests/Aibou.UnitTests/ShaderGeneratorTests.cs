using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Aibou.Rendering.Shaders;
using Aibou.Rendering;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generated;
using Aibou.Shaders.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Verifies the <c>[AibouShader]</c> source generator's HLSL/WGSL output, its diagnostics, and that every migrated engine shader compiles with DXC.
/// </summary>
public sealed class ShaderGeneratorTests
{
    private const string Prelude = """
        using System;
        using Aibou.Shaders;

        namespace TestShaders;

        internal struct PSIn
        {
            [SvPosition]
            public Float4 Position;
        }

        """;

    [Fact]
    public void GeneratedModule_IndexesArtifactsWithoutBackendSpecificFields()
    {
        var futureArtifact = new GeneratedShaderArtifact((ShaderLanguage)2, "future source", "Future/Test.shader", "3.1");
        var module = new GeneratedShaderModule("Test", new[]
        {
            new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "wgsl source", "Wgsl/Test.wgsl"),
            futureArtifact,
        }, new[] { new GeneratedShaderEntry("Main", ShaderStageKind.Compute, RequiredFeatures: ShaderFeature.RayTracing) },
            ShaderFeature.Int64);

        Assert.Equal(ShaderTargets.Wgsl | (ShaderTargets)4, module.Targets);
        Assert.Equal(ShaderFeature.Int64 | ShaderFeature.RayTracing, module.RequiredFeatures);
        Assert.Equal(2, module.Artifacts.Count);
        Assert.Same(futureArtifact, module.GetArtifact((ShaderLanguage)2));
        Assert.Equal("3.1", futureArtifact.Profile);
        Assert.Null(futureArtifact.Bindings);
        Assert.False(module.TryGetArtifact(ShaderLanguage.Hlsl, out GeneratedShaderArtifact? absent));
        Assert.Null(absent);
    }

    [Fact]
    public void LogicalPaths_DeriveBackendSourcesAndModuleIncludes()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Aibou/Test")]
            internal static partial class TestModule
            {
                public static float Value() => 1.0f;
            }

            [AibouShader("Custom", LogicalPath = "Passes/Custom", Template = true)]
            internal static partial class CustomShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn input) => new Float4(TestModule.Value());
            }
            """);

        run.AssertNoDiagnostics();
        Assert.Contains("../Aibou/Test.hlsli", run.GeneratedSource("Hlsl", "CustomShader"));
        Assert.Contains("../Aibou/Test.wgsli", run.GeneratedSource("Wgsl", "CustomShader"));
    }

    [Fact]
    public void LightEvaluator_IsEntryFreeAndEmitsForBothTargets()
    {
        GeneratorRun run = Run("""
            [AibouShader("LightSurface")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class LightSurface
            {
                private static Float3 Response(Float3 color, Float3 normal) =>
                    color * ShaderMath.Max(ShaderMath.Dot(normal, normal), 0.0f);

                [LightEvaluator]
                public static Float3 EvaluateLight(
                    Float3 baseColor,
                    Float3 normal,
                    Float3 viewDir,
                    Float3 lightDir,
                    float roughness) =>
                    Response(baseColor, normal);
            }
            """);

        run.AssertNoDiagnostics();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Const("__AibouShaderManifest"));
        Assert.True(Assert.Single(contract.Surfaces).HasLightEvaluator);
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("EvaluateLight(", run.Const("Hlsl"), StringComparison.Ordinal);
        Assert.Contains("Response(", run.Const("Hlsl"), StringComparison.Ordinal);
        Assert.Contains("EvaluateLight(", run.Const("Wgsl"), StringComparison.Ordinal);
        Assert.Contains("Response(", run.Const("Wgsl"), StringComparison.Ordinal);
    }

    [Fact]
    public void LightEvaluator_ComposesWithM1AndM2Hooks()
    {
        GeneratorRun run = Run("""
            [AibouShader("CombinedSurface")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class CombinedSurface
            {
                [SurfaceEvaluator]
                public static SurfaceValues Evaluate(SurfaceValues input) => input;

                [VertexModifier(0.25f)]
                public static Float3 Displace(Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time) =>
                    position + normal * (texCoord.x + time);

                [CoverageEvaluator]
                public static float Coverage(Float2 texCoord, float alpha) => alpha * texCoord.x;

                [LightEvaluator]
                public static Float3 EvaluateLight(
                    Float3 baseColor,
                    Float3 normal,
                    Float3 viewDir,
                    Float3 lightDir,
                    float roughness) =>
                    baseColor * ShaderMath.Max(ShaderMath.Dot(normal, lightDir), 0.0f);
            }
            """);

        run.AssertNoDiagnostics();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Const("__AibouShaderManifest"));
        Assert.True(Assert.Single(contract.Surfaces).HasEvaluator);
        Assert.True(Assert.Single(contract.Surfaces).HasCoverage);
        Assert.True(Assert.Single(contract.Surfaces).HasLightEvaluator);
        foreach (string language in new[] { "Hlsl", "Wgsl" })
        {
            string source = run.Const(language);
            Assert.Contains("Evaluate(", source, StringComparison.Ordinal);
            Assert.Contains("Displace(", source, StringComparison.Ordinal);
            Assert.Contains("Coverage(", source, StringComparison.Ordinal);
            Assert.Contains("#ifdef AIBOU_LIGHT_EVALUATOR", source, StringComparison.Ordinal);
            Assert.Contains("EvaluateLight(", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SurfaceEvaluator_CanSampleCustom0InBothTargets()
    {
        GeneratorRun run = Run("""
            [AibouShader("SampledSurface")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class SampledSurface
            {
                private static Float4 ReadSample(Float2 uv) => SurfaceResources.SampleCustom0(uv);

                [SurfaceEvaluator]
                public static SurfaceValues Evaluate(SurfaceValues input)
                {
                    Float4 sampled = ReadSample(input.TexCoord);
                    SurfaceValues result = input;
                    result.BaseColor = new Float3(sampled.x, sampled.y, sampled.z);
                    return result;
                }
            }
            """);

        run.AssertNoDiagnostics();
        ShaderSurfaceDescriptor surface = Assert.Single(
            ShaderContractCodec.Deserialize(run.Const("__AibouShaderManifest")).Surfaces);
        Assert.True(surface.UsesCustom0Texture);
        Assert.Contains("AibouSampleCustom0Texture(", run.Const("Hlsl"), StringComparison.Ordinal);
        Assert.Contains("AibouSampleCustom0Texture(", run.Const("Wgsl"), StringComparison.Ordinal);
    }

    [Fact]
    public void SurfaceResources_RejectsCustom0OutsideSurfaceEvaluatorAndItsHelpers()
    {
        GeneratorRun run = Run("""
            [AibouShader("BadSample")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class BadSample
            {
                private static Float4 Sample(Float2 uv) => SurfaceResources.SampleCustom0(uv);

                [CoverageEvaluator]
                public static float Coverage(Float2 uv, float alpha) => Sample(uv).x * alpha;
            }
            """);

        run.AssertDiagnostic("AIBOU092");
    }

    [Theory]
    [InlineData("Float4", "EvaluateLight")]
    [InlineData("Float3", "Wrong")]
    public void LightEvaluator_RejectsInvalidSignatures(string result, string methodName)
    {
        Run($$"""
            [AibouShader("InvalidLight")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class InvalidLight
            {
                [LightEvaluator]
                public static {{result}} {{methodName}}(
                    Float3 baseColor,
                    Float3 normal,
                    Float3 viewDir,
                    Float3 lightDir,
                    float roughness) => default;
            }
            """).AssertDiagnostic("AIBOU092");
    }

    [Fact]
    public void SharedSourceModule_ExternalBindlessBinding_DoesNotRemoveWgslArtifact()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Aibou/Bindings")]
            internal static partial class BindingsModule
            {
                [ConstantBuffer]
                [ShaderBinding(0, 0)]
                internal static BindingConstants Constants;

                [ShaderBinding(1, 0, BindlessIndexField = "Constants.Index")]
                internal static GpuStructuredBuffer<uint> Buffer;

                internal struct BindingConstants
                {
                    public uint Index;
                    public uint Padding0;
                    public uint Padding1;
                    public uint Padding2;
                }
            }

            [ShaderModule("Aibou/Lighting/Csm")]
            internal static partial class CsmModule
            {
                internal static uint ReadFirst() => BindingsModule.Buffer[0u];
            }
            """);

        run.AssertNoDiagnostics();
        string csmSource = run.GeneratedSource("Wgsl", "CsmModule");
        Assert.Contains("Bindings.wgsli", csmSource);
        Assert.Contains("ShaderLanguage.Wgsl, Wgsl, \"Wgsl/Aibou/Lighting/Csm.wgsli\"", run.Source("CsmModule"));
    }

    [Fact]
    public void ShaderWithoutName_UsesClassNameForBackendPaths()
    {
        GeneratorRun run = Run("""
            [AibouShader]
            internal static partial class DefaultShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn input) => new Float4(1.0f);
            }
            """);
        run.AssertNoDiagnostics();
        string generated = run.Source("DefaultShader");
        Assert.Contains("Hlsl/DefaultShader.hlsl", generated);
        Assert.Contains("Wgsl/DefaultShader.wgsl", generated);
    }

    [Fact]
    public void StructsAndConstantBuffers_EmitBindingsSemanticsAndFlatIntegerVaryings()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "Basic")]
            internal static partial class BasicShader
            {
                [ConstantBuffer]
                [ShaderBinding(0, 3, Register = 2)]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS(VSIn input)
                {
                    VSOut o;
                    o.Position = ShaderMath.Mul(Cb.ViewProj, new Float4(input.Position, 1.0f));
                    o.MaterialId = input.MaterialId;
                    return o;
                }

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(VSOut input) => new Float4(Cb.Tint.xyz * (float)input.MaterialId, 1.0f);

                internal struct Constants
                {
                    public Float4x4 ViewProj;
                    public Float4 Tint;
                }

                internal struct VSIn
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;

                    [VertexInput("BLENDINDICES")]
                    public uint MaterialId;
                }

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;

                    public uint MaterialId;
                }
            }
            """);

        run.AssertNoDiagnostics();
        string hlsl = run.Const("Hlsl");
        string wgsl = run.Const("Wgsl");

        Assert.Contains("cbuffer Constants : register(b2, space0)", hlsl);
        Assert.Contains("POSITION0", hlsl);
        Assert.Contains("SV_POSITION", hlsl);
        Assert.Contains("nointerpolation", hlsl);
        Assert.Contains("mul(ViewProj, float4(input.Position, 1.0))", hlsl);
        Assert.Contains("float(input.MaterialId)", hlsl);

        Assert.Contains("@group(0) @binding(3) var<uniform> Cb : Constants;", wgsl);
        Assert.Contains("@builtin(position)", wgsl);
        Assert.Contains("@location(0) @interpolate(flat) MaterialId : u32", wgsl);
        Assert.Contains("Cb.ViewProj * vec4<f32>(input.Position, 1.0)", wgsl);
        Assert.Contains("@vertex", wgsl);
        Assert.Contains("@fragment", wgsl);
        Assert.Contains("f32(input.MaterialId)", wgsl);
    }

    [Fact]
    public void ShaderDefinesAndBindlessLowering_EmitBackendSpecificCode()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "Branchy")]
            internal static partial class BranchyShader
            {
                [ConstantBuffer]
                [ShaderBinding(0, 0, DynamicOffset = true)]
                private static DrawParams Constants;

                [ShaderBinding(1, 0, BindlessIndexField = "Constants.TextureIndex")]
                private static GpuTexture2D<Float4> Albedo;

                [ShaderBinding(1, 1, Register = 0)]
                private static GpuSampler LinearSampler;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position)
                {
                    Float4 color = Albedo.Sample(LinearSampler, new Float2(0.5f, 0.5f));
                    if (ShaderDefines.IsDefined("FANCY_MODE"))
                    {
                        color += new Float4(0.5f, 0.5f, 0.5f, 0.0f);
                    }

                    return color;
                }

                internal struct DrawParams
                {
                    public uint TextureIndex;
                    public uint Pad0;
                    public uint Pad1;
                    public uint Pad2;
                }
            }
            """);

        run.AssertNoDiagnostics();
        string hlsl = run.Const("Hlsl");
        string wgsl = run.Const("Wgsl");

        Assert.Contains("Texture2D<float4> BindlessTextures[] : register(t0, space1);", hlsl);
        Assert.Contains("BindlessTextures[NonUniformResourceIndex(TextureIndex)].Sample(LinearSampler,", hlsl);
        Assert.Contains("#ifdef FANCY_MODE", hlsl);

        Assert.Contains("@group(1) @binding(0) var Albedo : texture_2d<f32>;", wgsl);
        Assert.Contains("textureSample(Albedo, LinearSampler,", wgsl);
        Assert.DoesNotContain("BindlessTextures", wgsl);
    }

    [Fact]
    public void RayHitDefines_TurnDrawConstantsPrivateAndShareBindlessTables()
    {
        GeneratorRun run = Run("""
            [ShaderDefine("RAY_HITS")]
            [AibouShader(Name = "Hits")]
            internal static partial class HitsShader
            {
                [ConstantBuffer]
                [PrivateWhenDefined("RAY_HITS")]
                [ShaderBinding(0, 0)]
                private static DrawParams Draw;

                [ShaderBinding(1, 0, Space = 6)]
                private static GpuBindlessArray<GpuStructuredBuffer<uint>> Words;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position)
                {
                    Draw.Index = Words[ShaderMath.NonUniform(2u)][1u];
                    return new Float4(Draw.Index);
                }

                internal struct DrawParams
                {
                    public uint Index;
                    public uint Pad0;
                    public uint Pad1;
                    public uint Pad2;
                }
            }
            """);

        string hlsl = run.Const("Hlsl").Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("#ifndef RAY_HITS\n#define RAY_HITS 1\n#endif", hlsl);
        int buffer = hlsl.IndexOf("cbuffer ", StringComparison.Ordinal);
        int guard = hlsl.LastIndexOf("#ifndef RAY_HITS", buffer, StringComparison.Ordinal);
        int fallback = hlsl.IndexOf("#else", buffer, StringComparison.Ordinal);
        int privateIndex = hlsl.IndexOf("static uint Index;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < buffer && buffer < fallback && fallback < privateIndex, hlsl);
        Assert.Contains("StructuredBuffer<uint> ", hlsl);
        Assert.Contains("[] : register(t0, space6);", hlsl);
        Assert.Contains("[NonUniformResourceIndex(2u)][1u]", hlsl);
    }

    [Fact]
    public void WgslLowerings_TernarySwizzleWriteAndImplicitConversions()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "Lowerings")]
            internal static partial class LoweringShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position)
                {
                    int count = 3;
                    float scaled = count * 0.5f;
                    Float4 color = new Float4(0.0f, 0.0f, 0.0f, 1.0f);
                    color.xy = new Float2(scaled, 0.25f);
                    color.z = position.Position.x > 4.0f ? 1.0f : 0.0f;
                    return color;
                }
            }
            """);

        run.AssertNoDiagnostics();
        string hlsl = run.Const("Hlsl");
        string wgsl = run.Const("Wgsl");

        Assert.Contains("color.xy = ", hlsl);
        Assert.Contains("? 1.0", hlsl);
        Assert.Contains("select(", wgsl);
        Assert.Contains("f32(count)", wgsl);
        Assert.DoesNotContain("color.xy =", wgsl);
    }

    [Fact]
    public void MatrixMultiplyOperator_ReportsAibou030()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "BadMul")]
            internal static partial class BadMulShader
            {
                [ConstantBuffer]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position)
                {
                    Float4x4 m = Cb.A * Cb.B;
                    return m[0];
                }

                internal struct Constants
                {
                    public Float4x4 A;
                    public Float4x4 B;
                }
            }
            """, allowCompileErrors: true);

        run.AssertDiagnostic("AIBOU030");
    }

    [Fact]
    public void DynamicArrayAllocation_ReportsAibou001()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "Heap")]
            internal static partial class HeapShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position)
                {
                    int length = 4;
                    float[] values = new float[length];
                    return new Float4(values[0], 0.0f, 0.0f, 1.0f);
                }
            }
            """);

        run.AssertDiagnostic("AIBOU001");
    }

    [Fact]
    public void UlongAtomics_OmitWgslArtifactAndPreserveUnrelatedDiagnostics()
    {
        const string body = """
                [ShaderBinding(0, 0)]
                private static GpuRwStructuredBuffer<ulong> Target;

                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(64)]
                public static void MainCS([SvDispatchThreadId] UInt3 id)
                {
                    GpuInterlocked.Max(ref Target[id.x], (ulong)id.x);
                }

                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(64)]
                public static void SafeCS([SvDispatchThreadId] UInt3 id)
                {
                }
            }
            """;

        GeneratorRun run = Run("[AibouShader(Name = \"Atom\")]\ninternal static partial class AtomShader\n{\n" +
            body.Replace("GpuInterlocked.Max(ref Target[id.x], (ulong)id.x);",
                "GpuInterlocked.Max(ref Target[id.x], (ulong)id.x);\n                    Float4x4 left = default;\n                    Float4x4 right = default;\n                    Float4x4 product = left * right;",
                StringComparison.Ordinal) +
            "\n");
        run.AssertDiagnostic("AIBOU030");
        Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "AIBOU010");
        Assert.Contains("InterlockedMax", run.Const("Hlsl"));
        Assert.Null(run.TryConst("Wgsl"));
        Assert.Contains("\"6_6\"", run.Source("AtomShader"));
        string generated = run.Source("AtomShader");
        Assert.Contains(
            "GeneratedShaderEntry(\"MainCS\", (global::Aibou.Shaders.ShaderStageKind)2, 64, 1, 1, (global::Aibou.Shaders.ShaderFeature)1,",
            generated);
        Assert.Contains(
            "GeneratedShaderEntry(\"SafeCS\", (global::Aibou.Shaders.ShaderStageKind)2, 64, 1, 1, (global::Aibou.Shaders.ShaderFeature)0,",
            generated);
    }

    [Fact]
    public void ConstantBufferRules_ReportAibou020AndAibou021()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "Cb")]
            internal static partial class CbShader
            {
                [ConstantBuffer]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn position) => Cb.Color;

                internal struct Constants
                {
                    public Float4 Color;

                    [IfDefined("EXTRA")]
                    public Float4 Extra;

                    public bool Enabled;
                }
            }
            """);

        run.AssertDiagnostic("AIBOU020");
        run.AssertDiagnostic("AIBOU021");
    }

    [Fact]
    public void GeneratedRegistry_ExposesMigratedEngineShadersWithLegacyPaths()
    {
        GeneratedShaderModule ui = Assert.IsType<GeneratedShaderModule>(UiOverlayShaders.FindModule("AibouUi"));
        Assert.Equal("Aibou.UI", typeof(UiOverlayShaders).Assembly.GetName().Name);
        Assert.Equal(ShaderTargets.All, ui!.Targets);
        Assert.True(ui.TryGetArtifact(ShaderLanguage.Wgsl, out GeneratedShaderArtifact? uiWgsl));
        Assert.Null(uiWgsl.Profile);
        Assert.Equal("Wgsl/Passes/UiOverlay.wgsl", uiWgsl.LogicalPath);
        Assert.NotEmpty(uiWgsl.Source);
        Assert.NotNull(uiWgsl.Bindings);
        Assert.Contains(uiWgsl.Bindings, b => b.Kind == ShaderBindingKind.UniformBuffer);
        Assert.Contains(uiWgsl.Bindings, b => b.Kind == ShaderBindingKind.Texture2D && b.SampleType == ShaderBindingSampleType.Float);
        Assert.Contains(uiWgsl.Bindings, b => b.Kind == ShaderBindingKind.Sampler);
        var uiHlsl = Assert.Single(ui.Artifacts, a => a.LogicalPath == "Hlsl/Passes/UiOverlay.hlsl");
        Assert.Equal(ui.GetArtifact(ShaderLanguage.Hlsl)!.Source, uiHlsl.Source);
        Assert.NotEmpty(RendererShaderRequirements.Create(
            new RendererOptions().AddSprites(),
            new RendererShaderTier("test"),
            RHIShaderTarget.Hlsl6_6).BuiltInRequests.Single(request => request.Name == "AibouSpriteVS").Source);
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Passes/PostProcess.hlsl", out _));

        Assert.True(VirtualGeometryGeneratedShaderRegistry.TryGetModule("AibouVisBuffer", out GeneratedShaderModule? vis));
        Assert.Equal(ShaderTargets.Hlsl, vis!.Targets);
        Assert.False(vis.TryGetArtifact(ShaderLanguage.Wgsl, out GeneratedShaderArtifact? missing));
        Assert.Null(missing);
        Assert.Equal("6_6", vis.GetArtifact(ShaderLanguage.Hlsl)!.Profile);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Slow)]
    public void MigratedEngineShaders_AllEntriesCompileWithDxc()
    {
        string? dxc = TryResolveDxc();
        if (dxc is null)
        {
            return;
        }
        string workDir = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(workDir);

        var failures = new StringBuilder();
        int compiled = 0;
        foreach (GeneratedShaderModule module in GeneratedShaderRegistry.Modules)
        {
            if (!module.TryGetArtifact(ShaderLanguage.Hlsl, out GeneratedShaderArtifact? hlsl))
            {
                continue;
            }

            string source = Path.Combine(workDir, module.Name + ".hlsl");
            File.WriteAllText(source, hlsl.Source, Encoding.UTF8);
            foreach (GeneratedShaderEntry entry in module.Entries)
            {
                string prefix = entry.Stage switch
                {
                    ShaderStageKind.Vertex => "vs",
                    ShaderStageKind.Pixel => "ps",
                    ShaderStageKind.Compute => "cs",
                    ShaderStageKind.Mesh => "ms",
                    _ => "as",
                };
                string output = Path.Combine(workDir, module.Name + "_" + entry.Name + ".dxil");
                var psi = new ProcessStartInfo(dxc, $"-HV 2021 -T {prefix}_{hlsl.Profile} -E {entry.Name} -Fo \"{output}\" \"{source}\"")
                {
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using Process process = Process.Start(psi)!;
                string stdout = process.StandardOutput.ReadToEnd();
                string stderr = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    failures.AppendLine($"{module.Name}:{entry.Name} ({prefix}_{hlsl.Profile}) failed:").AppendLine(stderr).AppendLine(stdout);
                }
                else
                {
                    compiled++;
                }
            }
        }

        Assert.True(failures.Length == 0, failures.ToString());
        // The built-in modules remain covered as new optional post-process shaders are registered.
        Assert.True(compiled >= 26, $"Expected all built-in entries plus Bloom; compiled {compiled}.");
    }

    [Fact]
    public void OutlineTemplate_CompilesHlslAndWgsl()
    {
        var pp = new ShaderPreprocessor(new GeneratedShaderSourceProvider());
        var defines = new HashSet<string>(StringComparer.Ordinal) { "AIBOU_MORPH", "AIBOU_SKINNED", "AIBOU_ALPHA_TEST" };
        var optionalIncludes = new Dictionary<string, string> { ["AibouSurfaceModule"] = string.Empty };
        string hlsl = pp.Preprocess("Hlsl/Passes/Outline.hlsl", defines, optionalIncludes, emitLineDirectives: false);
        string wgsl = pp.Preprocess("Wgsl/Passes/Outline.wgsl",
            new HashSet<string>(defines) { "AIBOU_BACKEND_WGSL" }, optionalIncludes, emitLineDirectives: false);
        string workDir = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(workDir);
        string hlslFile = Path.Combine(workDir, "OutlineVariant.hlsl");
        string wgslFile = Path.Combine(workDir, "OutlineVariant.wgsl");
        File.WriteAllText(hlslFile, hlsl);
        File.WriteAllText(wgslFile, wgsl);
        string? dxcPath = TryResolveDxc();
        if (dxcPath is not null)
        {
            foreach (string entry in new[] { "OutlineVS", "OutlinePS" })
            {
                string stage = entry.EndsWith("VS", StringComparison.Ordinal) ? "vs" : "ps";
                using Process p = Process.Start(new ProcessStartInfo(dxcPath,
                    $"-HV 2021 -T {stage}_6_0 -E {entry} -Fo \"{Path.Combine(workDir, entry + ".dxil")}\" \"{hlslFile}\"")
                {
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                })!;
                string error = p.StandardError.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, $"Outline {entry}: {error}");
            }
        }
        string? nagaPath = TryResolveNaga();
        if (nagaPath is not null)
        {
            using Process naga = Process.Start(new ProcessStartInfo(nagaPath, $"\"{wgslFile}\"")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            string nagaError = naga.StandardError.ReadToEnd();
            naga.WaitForExit();
            Assert.True(naga.ExitCode == 0, $"Outline WGSL: {nagaError}");
        }
    }

    [Fact]
    public void MToonMorphAndTextureBindings_ValidateWithNaga()
    {
        ShaderGraph graph = BuiltInShaderGraphs.MToon();
        string surfacePath = new ShaderPassSource { LogicalPath = ShaderLibrary.GetGeneratedSurfacePath(graph.Name) }
            .ResolvePath(RHIShaderTarget.Wgsl);
        var source = new InMemoryShaderSourceProvider();
        source.SetSource(surfacePath, ShaderGraphTestEmitters.Compile(graph).Wgsl);
        var pp = new ShaderPreprocessor(new CompositeShaderSourceProvider(
            source, new GeneratedShaderSourceProvider()));
        string wgsl = pp.Preprocess("Wgsl/Passes/ForwardMain.wgsl",
            new HashSet<string> { "AIBOU_BACKEND_WGSL", "AIBOU_MORPH", "AIBOU_SKINNED", "AIBOU_SHADING_MTOON" },
            new Dictionary<string, string>
            {
                ["AibouSurface"] = surfacePath,
                ["AibouSurfaceModule"] = string.Empty
            }, emitLineDirectives: false);
        string workDir = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(workDir);
        string wgslFile = Path.Combine(workDir, "MToonMorph.wgsl");
        File.WriteAllText(wgslFile, wgsl);
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }
        using Process naga = Process.Start(new ProcessStartInfo(nagaPath, $"\"{wgslFile}\"")
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        string error = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(naga.ExitCode == 0, $"MToon morph WGSL: {error}");
    }

    [Fact]
    public void CustomLightingGraph_ForwardShader_ValidatesWithNaga()
    {
        var g = new ShaderGraphBuilder("Test/CustomNaga");
        g.Surface(albedo: new System.Numerics.Vector3(0.8f, 0.4f, 0.2f));
        g.CustomLighting(g.SurfaceBaseColor() * g.LightColor() *
            g.ShadowFactor() * g.Saturate(g.Dot(g.SurfaceNormal(), g.LightDir()))
            + g.LocalLightsPbr() + g.LocalLightsToon()
            + g.Sample("Ilm", g.Uv0()).Rgb * g.SceneDepth()
            + g.Sample("Ramp", g.Uv1()).Rgb * g.ScreenUv().X
            + g.VertexColor().Rgb,
            g.AmbientIrradiance() * g.SurfaceOcclusion());
        ShaderGraph graph = g.Build();
        string surfacePath = new ShaderPassSource { LogicalPath = ShaderLibrary.GetGeneratedSurfacePath(graph.Name) }
            .ResolvePath(RHIShaderTarget.Wgsl);
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(graph);
        const string localLightsPbrCall =
            "EvaluateLocalLights(i.WorldPos, normalize(s.Normal), v, s.BaseColor, s.Metallic, s.Roughness, i.ObjectIndex)";
        Assert.Contains(localLightsPbrCall, compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains(localLightsPbrCall, compiled.Wgsl, StringComparison.Ordinal);
        Assert.Contains(
            "EvaluateLocalLightsToon(i.WorldPos, normalize(s.Normal), s.BaseColor, Npr.x, Npr.y, i.ObjectIndex)",
            compiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains(
            "EvaluateLocalLightsToon(i.WorldPos, normalize(s.Normal), s.BaseColor, drawConst.Npr.x, drawConst.Npr.y, i.ObjectIndex)",
            compiled.Wgsl, StringComparison.Ordinal);
        ShaderGraphCompilation vulkanCompiled = ShaderGraphCompiler.Compile(
            graph, new Aibou.RHI.Vulkan.VulkanHlslGraphEmitter());
        Assert.Contains(localLightsPbrCall, vulkanCompiled.Hlsl, StringComparison.Ordinal);
        Assert.Contains(
            "EvaluateLocalLightsToon(i.WorldPos, normalize(s.Normal), s.BaseColor, Npr.x, Npr.y, i.ObjectIndex)",
            vulkanCompiled.Hlsl, StringComparison.Ordinal);
        var source = new InMemoryShaderSourceProvider();
        source.SetSource(surfacePath, compiled.Wgsl);
        var pp = new ShaderPreprocessor(new CompositeShaderSourceProvider(
            source, new GeneratedShaderSourceProvider()));
        string wgsl = pp.Preprocess("Wgsl/Passes/ForwardMain.wgsl",
            new HashSet<string> { "AIBOU_WEBGPU", "AIBOU_SHADING_CUSTOM" },
            new Dictionary<string, string>
            {
                ["AibouSurface"] = surfacePath,
                ["AibouSurfaceModule"] = string.Empty
            }, emitLineDirectives: false);
        string workDir = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(workDir);
        string path = Path.Combine(workDir, "CustomLighting.wgsl");
        File.WriteAllText(path, wgsl);
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }
        using Process naga = Process.Start(new ProcessStartInfo(nagaPath, $"\"{path}\"")
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        string error = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(naga.ExitCode == 0, $"Custom lighting WGSL: {error}");
    }

    [Fact]
    public void RetroGraph_ForwardShader_CompilesWithDxcAndNaga()
    {
        var g = new ShaderGraphBuilder("Test/RetroMip");
        g.Surface(albedo: g.SampleThreePoint(g.Texture("BaseColor"), g.AffineUv0()).Rgb);
        ShaderGraph graph = g.Build();
        ShaderGraphCompilation compiled = ShaderGraphTestEmitters.Compile(graph);
        var source = new InMemoryShaderSourceProvider();
        var surfaceSource = new ShaderPassSource { LogicalPath = ShaderLibrary.GetGeneratedSurfacePath(graph.Name) };
        source.SetSource(surfaceSource.ResolvePath(RHIShaderTarget.Hlsl6_6), compiled.Hlsl);
        source.SetSource(surfaceSource.ResolvePath(RHIShaderTarget.Wgsl), compiled.Wgsl);
        var pp = new ShaderPreprocessor(new CompositeShaderSourceProvider(source, new GeneratedShaderSourceProvider()));
        string hlsl = pp.Preprocess("Hlsl/Passes/ForwardMain.hlsl", new HashSet<string>(),
            new Dictionary<string, string>
            {
                ["AibouSurface"] = surfaceSource.ResolvePath(RHIShaderTarget.Hlsl6_6),
                ["AibouSurfaceModule"] = string.Empty
            },
            emitLineDirectives: false);
        string directory = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(directory);
        string hlslPath = Path.Combine(directory, "RetroMip.hlsl");
        File.WriteAllText(hlslPath, hlsl);
        string? dxcPath = TryResolveDxc();
        if (dxcPath is not null)
        {
            foreach ((string stage, string entry) in new[] { ("vs_6_0", "MainVS"), ("ps_6_0", "MainPS") })
            {
                string output = Path.Combine(directory, $"RetroMip.{entry}.dxil");
                using Process dxc = Process.Start(new ProcessStartInfo(dxcPath,
                    $"-HV 2021 -T {stage} -E {entry} -Fo \"{output}\" \"{hlslPath}\"")
                {
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                })!;
                string dxcError = dxc.StandardError.ReadToEnd();
                dxc.WaitForExit();
                Assert.True(dxc.ExitCode == 0, $"Retro mip {entry}: {dxcError}");
            }
        }
        string wgsl = pp.Preprocess("Wgsl/Passes/ForwardMain.wgsl", new HashSet<string> { "AIBOU_WEBGPU" },
            new Dictionary<string, string>
            {
                ["AibouSurface"] = surfaceSource.ResolvePath(RHIShaderTarget.Wgsl),
                ["AibouSurfaceModule"] = string.Empty
            },
            emitLineDirectives: false);
        string path = Path.Combine(directory, "RetroMip.wgsl");
        File.WriteAllText(path, wgsl);
        string? nagaPath = TryResolveNaga();
        if (nagaPath is not null)
        {
            using Process naga = Process.Start(new ProcessStartInfo(nagaPath, $"\"{path}\"")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            string error = naga.StandardError.ReadToEnd();
            naga.WaitForExit();
            Assert.True(naga.ExitCode == 0, $"Retro mip WGSL: {error}");
        }
    }

    [Fact]
    public void RetroModule_GeneratesThreePointAndBayerHelpersInBothLanguages()
    {
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/Retro.hlsli", out string hlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Aibou/Retro.wgsli", out string wgsl));
        Assert.Contains("SampleThreePoint", hlsl, StringComparison.Ordinal);
        Assert.Contains("SampleThreePoint", wgsl, StringComparison.Ordinal);
        Assert.Contains("ApplyOrderedBayer4x4Dither", hlsl, StringComparison.Ordinal);
        Assert.Contains("ApplyOrderedBayer4x4Dither", wgsl, StringComparison.Ordinal);
        Assert.Contains("SampleThreePointLod", hlsl, StringComparison.Ordinal);
        Assert.Contains("textureSampleLevel", wgsl, StringComparison.Ordinal);
        Assert.True(GeneratedShaderRegistry.TryGetSource("Hlsl/Aibou/VertexFactory.hlsli", out string vertexHlsl));
        Assert.True(GeneratedShaderRegistry.TryGetSource("Wgsl/Aibou/VertexFactory.wgsli", out string vertexWgsl));
        Assert.Contains("VertexSnapResolution", vertexHlsl, StringComparison.Ordinal);
        Assert.Contains("AffineTexCoord", vertexHlsl, StringComparison.Ordinal);
        Assert.Contains("interpolate(linear)", vertexWgsl, StringComparison.Ordinal);

        var source = new GeneratedShaderSourceProvider();
        var preprocessor = new ShaderPreprocessor(source);
        string flattened = preprocessor.Preprocess("Wgsl/Aibou/Retro.wgsli", new HashSet<string>(),
            emitLineDirectives: false);
        string directory = Path.Combine(AppContext.BaseDirectory, "shadergen-dxc");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "RetroModule.wgsl");
        File.WriteAllText(path, flattened);
        string? nagaPath = TryResolveNaga();
        if (nagaPath is null)
        {
            return;
        }
        using Process naga = Process.Start(new ProcessStartInfo(nagaPath, $"\"{path}\"")
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        string error = naga.StandardError.ReadToEnd();
        naga.WaitForExit();
        Assert.True(naga.ExitCode == 0, $"Retro helper WGSL: {error}");
    }

    [Fact]
    public void VertexModifier_ForwardsCustomMaterialRowsThroughFactoryAndOutline()
    {
        foreach (string language in new[] { "Hlsl", "Wgsl" })
        {
            string extension = language == "Hlsl" ? "hlsli" : "wgsli";
            Assert.True(
                GeneratedShaderRegistry.TryGetSource($"{language}/Aibou/VertexFactory.{extension}", out string factory),
                $"Missing {language} vertex factory source.");
            Assert.Contains("custom0", factory, StringComparison.Ordinal);
            Assert.Contains("custom1", factory, StringComparison.Ordinal);
            Assert.Contains("custom2", factory, StringComparison.Ordinal);
            Assert.Contains("custom3", factory, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[0]", factory, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[1]", factory, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[2]", factory, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[3]", factory, StringComparison.Ordinal);

            string passExtension = language == "Hlsl" ? "hlsl" : "wgsl";
            Assert.True(
                GeneratedShaderRegistry.TryGetSource($"{language}/Passes/Outline.{passExtension}", out string outline),
                $"Missing {language} outline source.");
            Assert.Contains("MaterialCustom[0]", outline, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[1]", outline, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[2]", outline, StringComparison.Ordinal);
            Assert.Contains("MaterialCustom[3]", outline, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OptionalPostShaders_GenerateBloomFxaaAndRetroFeedbackInBothLanguages()
    {
        foreach (string name in new[] { "AibouPost", "AibouBloom", "AibouRetroPost", "AibouFxaa" })
        {
            Assert.True(GeneratedShaderRegistry.TryGetModule(name, out GeneratedShaderModule? module));
            Assert.NotNull(module!.GetArtifact(ShaderLanguage.Wgsl));
            Assert.NotEmpty(module.GetArtifact(ShaderLanguage.Hlsl)!.Source);
        }
        Assert.True(GeneratedShaderRegistry.TryGetModule("AibouPost", out GeneratedShaderModule? post));
        Assert.DoesNotContain("SampleFxaa", post!.GetArtifact(ShaderLanguage.Hlsl)!.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("SampleFxaa", post.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.True(GeneratedShaderRegistry.TryGetModule("AibouFxaa", out GeneratedShaderModule? fxaa));
        Assert.Contains("SampleLdr", fxaa!.GetArtifact(ShaderLanguage.Hlsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("SampleLdr", fxaa.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("BloomIntensity", post.GetArtifact(ShaderLanguage.Hlsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("BloomIntensity", post.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.True(post.GetArtifact(ShaderLanguage.Hlsl)!.Source.IndexOf("LinearToSrgb(mapped)", StringComparison.Ordinal) <
            post.GetArtifact(ShaderLanguage.Hlsl)!.Source.IndexOf("ApplyOrderedBayer4x4Dither(output", StringComparison.Ordinal));
        Assert.Contains("ColorGradingTexture", post.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.True(GeneratedShaderRegistry.TryGetModule("AibouBloom", out GeneratedShaderModule? bloom));
        Assert.Contains("SoftKnee", bloom!.GetArtifact(ShaderLanguage.Hlsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("KarisWeight", bloom.GetArtifact(ShaderLanguage.Hlsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("w4", bloom.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.True(GeneratedShaderRegistry.TryGetModule("AibouRetroPost", out GeneratedShaderModule? retro));
        Assert.Contains("ApplyOrderedBayer4x4Dither", post.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyOrderedBayer4x4Dither", retro!.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
        Assert.Contains("FeedbackStrength", retro.GetArtifact(ShaderLanguage.Wgsl)!.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPerspective_And_GetDimensions_EmitValidHlslAndWgsl_VerifiedWithDxcAndNaga()
    {
        GeneratorRun run = Run("""
            [AibouShader(Name = "RetroAffineDims")]
            internal static partial class RetroAffineDimsShader
            {
                [ShaderBinding(1, 0)]
                private static GpuTexture2D<Float4> Albedo;

                [ShaderBinding(1, 1, Register = 0)]
                private static GpuSampler PointSampler;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static AffinePSIn AffineVS(VSIn input)
                {
                    AffinePSIn o;
                    o.Position = new Float4(input.Position, 1.0f);
                    o.AffineUV = input.UV;
                    return o;
                }

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 AffinePS(AffinePSIn input)
                {
                    UInt2 dims = Albedo.GetDimensions();
                    UInt2 mipDims = Albedo.GetDimensions(1);
                    Float2 texel = new Float2((float)dims.x, (float)dims.y) + new Float2((float)mipDims.x, (float)mipDims.y);
                    Float4 c = Albedo.Sample(PointSampler, input.AffineUV);
                    return c + new Float4(1.0f / texel.x, 1.0f / texel.y, 0.0f, 0.0f);
                }

                internal struct VSIn
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;

                    [VertexInput("TEXCOORD", 0)]
                    public Float2 UV;
                }

                internal struct AffinePSIn
                {
                    [SvPosition]
                    public Float4 Position;

                    [NoPerspective]
                    public Float2 AffineUV;
                }
            }
            """);

        run.AssertNoDiagnostics();
        string hlsl = run.Const("Hlsl");
        string wgsl = run.Const("Wgsl");

        Assert.Contains("noperspective float2 AffineUV : TEXCOORD0;", hlsl);
        Assert.Contains("__aibou_tex_dims_float4", hlsl);
        Assert.Contains("tex.GetDimensions(mip, w, h, levels);", hlsl);

        Assert.Contains("@location(0) @interpolate(linear) AffineUV : vec2<f32>,", wgsl);
        Assert.Contains("textureDimensions(Albedo, 0)", wgsl);
        Assert.Contains("textureDimensions(Albedo, 1)", wgsl);

        // Compile HLSL with dxc if installed
        string? dxc = TryResolveDxc();
        string workDir = Path.Combine(AppContext.BaseDirectory, "shadergen-wave2");
        Directory.CreateDirectory(workDir);
        string hlslFile = Path.Combine(workDir, "RetroAffineDims.hlsl");
        File.WriteAllText(hlslFile, hlsl);

        if (dxc is not null)
        {
            foreach ((string stage, string entry) in new[] { ("vs_6_0", "AffineVS"), ("ps_6_0", "AffinePS") })
            {
                string outFile = Path.Combine(workDir, $"RetroAffineDims.{entry}.dxil");
                var psi = new ProcessStartInfo(dxc, $"-HV 2021 -T {stage} -E {entry} -Fo \"{outFile}\" \"{hlslFile}\"")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using Process p = Process.Start(psi)!;
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, $"dxc failed for {entry}: {stderr}\n{hlsl}");
            }
        }

        // Validate WGSL with naga if installed (including IntegerUpscale and PostProcess)
        string? naga = TryResolveNaga();
        if (naga is null)
        {
            return;
        }
        string wgslFile = Path.Combine(workDir, "RetroAffineDims.wgsl");
        File.WriteAllText(wgslFile, wgsl);
        var nagaPsi = new ProcessStartInfo(naga, $"\"{wgslFile}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using Process np = Process.Start(nagaPsi)!;
        string nagaErr = np.StandardError.ReadToEnd();
        np.WaitForExit();
        Assert.True(np.ExitCode == 0, $"naga failed for RetroAffineDims.wgsl: {nagaErr}\n{wgsl}");

        // Validate built-in and optional post-process WGSL with naga.
        foreach (string modName in new[] { "AibouIntegerUpscale", "AibouSprite", "AibouSpriteUInt", "AibouPost", "EdgeOutline", "AibouBloom", "AibouRetroPost", "AibouFxaa" })
        {
            bool spriteModule = modName is "AibouSprite" or "AibouSpriteUInt";
            GeneratedShaderModule? mod;
            bool found = spriteModule
                ? SpriteGeneratedShaderRegistry.TryGetModule(modName, out mod)
                : GeneratedShaderRegistry.TryGetModule(modName, out mod);
            Assert.True(found);
            Assert.True(mod!.TryGetArtifact(ShaderLanguage.Wgsl, out GeneratedShaderArtifact? artifact));
            string modFile = Path.Combine(workDir, $"{modName}.wgsl");
            File.WriteAllText(modFile, artifact.Source);
            var modPsi = new ProcessStartInfo(naga, $"\"{modFile}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process mp = Process.Start(modPsi)!;
            string mpErr = mp.StandardError.ReadToEnd();
            mp.WaitForExit();
            Assert.True(mp.ExitCode == 0, $"naga failed for {modName}.wgsl: {mpErr}\n{artifact.Source}");
        }
    }

    [Fact]
    public void BindingsManifest_EmitsAccurateWgslGroupBindingKindSampleTypeAndVisibility()
    {
        GeneratorRun graphicsRun = Run("""
            [AibouShader(Name = "CustomManifestGraphics")]
            internal static partial class CustomManifestGraphicsShader
            {
                [ConstantBuffer]
                [ShaderBinding(0, 0, DynamicOffset = true)]
                private static Params P;

                [ShaderBinding(1, 0, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
                private static GpuTexture2D<Float4> Albedo;

                [ShaderBinding(1, 1)]
                private static GpuDepthTexture2D ShadowMap;

                [ShaderBinding(1, 2, Register = 0, SamplerType = ShaderBindingSamplerType.NonFiltering)]
                private static GpuSampler PointSampler;

                [ShaderBinding(1, 3, Register = 1)]
                private static GpuComparisonSampler ShadowSampler;

                [ShaderBinding(2, 0, Register = 2)]
                private static GpuStructuredBuffer<Float4> Palette;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static PSIn MainVS(VSIn input)
                {
                    PSIn o;
                    o.Position = new Float4(input.Position, 1.0f);
                    return o;
                }

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn input)
                {
                    Float4 c = Albedo.Sample(PointSampler, new Float2(0.5f, 0.5f));
                    float d = ShadowMap.SampleCmpLevelZero(ShadowSampler, new Float2(0.5f, 0.5f), 0.5f);
                    return c * Palette[0] * P.Tint * d;
                }

                internal struct Params
                {
                    public Float4 Tint;
                }

                internal struct VSIn
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;
                }
            }
            """);

        graphicsRun.AssertNoDiagnostics();
        string generatedGraphics = graphicsRun.Source("CustomManifestGraphicsShader");
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(0u, 0u, (global::Aibou.Shaders.ShaderBindingKind)0, (global::Aibou.Shaders.ShaderBindingSampleType)0, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)0, true)", generatedGraphics);
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(1u, 0u, (global::Aibou.Shaders.ShaderBindingKind)3, (global::Aibou.Shaders.ShaderBindingSampleType)2, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)0, false)", generatedGraphics);
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(1u, 1u, (global::Aibou.Shaders.ShaderBindingKind)4, (global::Aibou.Shaders.ShaderBindingSampleType)3, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)0, false)", generatedGraphics);
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(1u, 2u, (global::Aibou.Shaders.ShaderBindingKind)5, (global::Aibou.Shaders.ShaderBindingSampleType)0, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)2, false)", generatedGraphics);
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(1u, 3u, (global::Aibou.Shaders.ShaderBindingKind)6, (global::Aibou.Shaders.ShaderBindingSampleType)0, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)3, false)", generatedGraphics);
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(2u, 0u, (global::Aibou.Shaders.ShaderBindingKind)1, (global::Aibou.Shaders.ShaderBindingSampleType)0, (global::Aibou.Shaders.ShaderBindingVisibility)3, (global::Aibou.Shaders.ShaderBindingSamplerType)0, false)", generatedGraphics);

        // Verify built-in shaders emit exact WebGPU runtime bind-group metadata (HasDynamicOffset, NonFiltering, UnfilterableFloat).
        Assert.True(SpriteGeneratedShaderRegistry.TryGetModule("AibouSprite", out GeneratedShaderModule? spriteMod));
        Assert.Contains(spriteMod!.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 0 && b.Binding == 0 && b.Kind == ShaderBindingKind.UniformBuffer && b.HasDynamicOffset);
        Assert.Contains(spriteMod.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 1 && b.Binding == 1 && b.Kind == ShaderBindingKind.Sampler && b.SamplerType == ShaderBindingSamplerType.Filtering);
        Assert.Contains(spriteMod.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 1 && b.Binding == 2 && b.Kind == ShaderBindingKind.Sampler && b.SamplerType == ShaderBindingSamplerType.NonFiltering);
        Assert.Contains(spriteMod.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 1 && b.Binding == 4 && b.Kind == ShaderBindingKind.Sampler && b.SamplerType == ShaderBindingSamplerType.NonFiltering);

        Assert.True(Aibou.Shaders.Generated.GeneratedShaderRegistry.TryGetModule("AibouLighting", out GeneratedShaderModule? lightingMod));
        Assert.Contains(lightingMod!.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 0 && b.Binding == 0 && b.HasDynamicOffset);
        Assert.Contains(lightingMod.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 1 && b.Binding == 0 && b.SampleType == ShaderBindingSampleType.UnfilterableFloat);
        Assert.Contains(lightingMod.GetArtifact(ShaderLanguage.Wgsl)!.Bindings!, b => b.Group == 1 && b.Binding == 4 && b.SamplerType == ShaderBindingSamplerType.NonFiltering);

        GeneratorRun computeRun = Run("""
            [AibouShader(Name = "CustomManifestCompute")]
            internal static partial class CustomManifestComputeShader
            {
                [ShaderBinding(0, 0)]
                private static GpuRwStructuredBuffer<uint> OutputBuf;

                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(8, 1, 1)]
                public static void MainCS([SvDispatchThreadId] UInt3 tid)
                {
                    OutputBuf[tid.x] = tid.x;
                }
            }
            """);

        computeRun.AssertNoDiagnostics();
        string generatedCompute = computeRun.Source("CustomManifestComputeShader");
        Assert.Contains("new global::Aibou.Shaders.ShaderBindingEntry(0u, 0u, (global::Aibou.Shaders.ShaderBindingKind)2, (global::Aibou.Shaders.ShaderBindingSampleType)0, (global::Aibou.Shaders.ShaderBindingVisibility)4, (global::Aibou.Shaders.ShaderBindingSamplerType)0, false)", generatedCompute);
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

    [Fact]
    public void ParticleKernel_RequiresSlotAndFrameAndRegistersValidProgram()
    {
        const string source = """
            [Aibou.VFX.AibouVFX("Fireflies")]
            internal static partial class Fireflies
            {
                static Aibou.VFX.VFXPoint Update(Aibou.VFX.VFXPoint p, Aibou.VFX.VFXFrame frame, uint slot)
                {
                    p.Age = p.Age + frame.DeltaTime;
                    return p;
                }
            }
            """;
        var valid = Run(source, includeVFX: true);
        valid.AssertNoDiagnostics();
        Assert.Contains("VFXDispatch", valid.Const("Hlsl"));
        Assert.Contains("VFXDispatch", valid.Const("Wgsl"));
        Run(source.Replace("uint slot", "int slot", StringComparison.Ordinal), includeVFX: true)
            .AssertDiagnostic("AIBOU001");
    }

    [Fact]
    public void GridKernel_RequiresCellAndFrameAndRegistersValidProgram()
    {
        const string source = """
            [Aibou.VFX.AibouGrid("HeatGrid")]
            internal static partial class HeatGrid
            {
                static Float4 Update(Int3 cell, Aibou.VFX.VFXGridFrame frame)
                {
                    Float4 c = Read(cell.x, cell.y, cell.z);
                    Float4 adv = Sample(new Float3((float)cell.x - frame.Control0.x, (float)cell.y, (float)cell.z));
                    return ShaderMath.Lerp(c, adv, frame.DeltaTime);
                }
            }
            """;
        var valid = Run(source, includeVFX: true);
        valid.AssertNoDiagnostics();
        string hlsl = valid.Const("Hlsl");
        string wgsl = valid.Const("Wgsl");
        Assert.Contains("GridDispatch", hlsl);
        Assert.Contains("GridSource", hlsl);
        Assert.Contains("GridTarget", hlsl);
        Assert.Contains("GridDispatch", wgsl);
        Assert.Contains("GridSource", wgsl);
        Assert.Contains("GridTarget", wgsl);
        Run(source.Replace("Int3 cell", "UInt3 cell", StringComparison.Ordinal), allowCompileErrors: true, includeVFX: true)
            .AssertDiagnostic("AIBOU001");
        Run(source.Replace("[Aibou.VFX.AibouGrid(\"HeatGrid\")]", "[Aibou.VFX.AibouGrid(\"HeatGrid\"), Aibou.VFX.AibouVFX(\"Dup\")]", StringComparison.Ordinal), allowCompileErrors: true, includeVFX: true)
            .AssertDiagnostic("AIBOU001");
    }

    private static GeneratorRun Run(string shaderSource, bool allowCompileErrors = false, bool includeVFX = false)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree tree = CSharpSyntaxTree.ParseText(Prelude + shaderSource, parseOptions);

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
            .Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, typeof(Float4).Assembly.GetName().Name + ".dll")))
            .ToList();

        if (includeVFX)
        {
            references.Add(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, "Aibou.VFX.dll")));
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "ShaderGeneratorTestAssembly",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ShaderGenerator().AsSourceGenerator()], parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics);

        if (!allowCompileErrors)
        {
            Diagnostic[] errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        }

        GeneratorRunResult result = driver.GetRunResult().Results.Single();
        return new GeneratorRun(output, diagnostics, result.GeneratedSources);
    }

    private sealed record GeneratorRun(Compilation Output, ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<GeneratedSourceResult> GeneratedSources)
    {
        public void AssertNoDiagnostics() =>
            Assert.True(Diagnostics.IsEmpty, string.Join(Environment.NewLine, Diagnostics.Select(d => d.ToString())));

        public void AssertDiagnostic(string id) =>
            Assert.True(
                Diagnostics.Any(d => d.Id == id && d.Severity == DiagnosticSeverity.Error),
                $"Expected {id}; got: {string.Join(Environment.NewLine, Diagnostics.Select(d => d.ToString()))}");

        public string Source(string classHint) =>
            GeneratedSources.Single(s => s.HintName.Contains("." + classHint + ".", StringComparison.Ordinal)).SourceText.ToString();

        public string Const(string name) => TryConst(name) ?? throw new Xunit.Sdk.XunitException($"Generated constant '{name}' was not found.");

        public string GeneratedSource(string language, string typeName) =>
            TryConst(language, typeName) ?? throw new Xunit.Sdk.XunitException($"Generated shader source '{language}' on '{typeName}' was not found.");

        public string? TryConst(string name, string? typeName = null)
        {
            foreach (SyntaxTree tree in Output.SyntaxTrees)
            {
                if (!tree.FilePath.Contains("Aibou.Shaders.Generator", StringComparison.Ordinal) ||
                    tree.FilePath.Contains("Registry", StringComparison.Ordinal) ||
                    (typeName is not null && !tree.FilePath.Contains("." + typeName + ".", StringComparison.Ordinal)))
                {
                    continue;
                }

                SemanticModel model = Output.GetSemanticModel(tree);
                foreach (VariableDeclaratorSyntax declarator in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>())
                {
                    if (declarator.Identifier.Text == name && model.GetDeclaredSymbol(declarator) is IFieldSymbol { IsConst: true, ConstantValue: string value })
                    {
                        return value;
                    }
                }

                if (name is "Hlsl" or "Wgsl")
                {
                    SyntaxNode root = tree.GetRoot();
                    PropertyDeclarationSyntax? compressedProperty = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                        .FirstOrDefault(property => property.Identifier.ValueText == name + "Compressed");
                    if (compressedProperty?.ExpressionBody?.Expression is not ArrayCreationExpressionSyntax { Initializer: { } initializer })
                    {
                        continue;
                    }

                    ObjectCreationExpressionSyntax? cache = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                        .FirstOrDefault(creation =>
                            creation.Parent is EqualsValueClauseSyntax value &&
                            value.Parent is VariableDeclaratorSyntax variable &&
                            variable.Identifier.ValueText == name + "Cache");
                    InvocationExpressionSyntax? decodeCall = cache?.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .FirstOrDefault(invocation =>
                            invocation.Expression is MemberAccessExpressionSyntax access &&
                            access.Name.Identifier.ValueText == "Decode");
                    if (decodeCall is null)
                    {
                        continue;
                    }

                    byte[] compressed = initializer.Expressions
                        .Select(expression => Convert.ToByte(((LiteralExpressionSyntax)expression).Token.Value, CultureInfo.InvariantCulture))
                        .ToArray();
                    int length = Convert.ToInt32(
                        ((LiteralExpressionSyntax)decodeCall.ArgumentList.Arguments[1].Expression).Token.Value,
                        CultureInfo.InvariantCulture);
                    return GeneratedShaderSourceCodec.Decode(compressed, length);
                }
            }

            return null;
        }
    }
}
