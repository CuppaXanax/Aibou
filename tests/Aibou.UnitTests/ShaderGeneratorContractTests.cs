using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderGeneratorContractTests
{
    [Fact]
    public void CharacterModel_UsesDeclaredIdentityAndRejectsInvalidOrDuplicateBuilders()
    {
        const string model = """
            using Aibou.Rendering.Anime;
            public static class Roster
            {
                [CharacterModel("Scout")]
                public static AnimeCharacter Build() => throw new System.Exception();
            }
            """;
        GeneratorRun run = Run(model, character: true);
        run.AssertNoErrors();
        Assert.Contains("Models/Scout.aibouchar", Assert.Single(run.GeneratedSources).SourceText.ToString());
        Run(model.Replace("Build()", "Build(int size)", StringComparison.Ordinal), character: true).AssertDiagnostic("AIBOUM001");
        Run(model + """
            public static class Other
            {
                [CharacterModel("scout")]
                public static AnimeCharacter Make() => null!;
            }
            """, character: true).AssertDiagnostic("AIBOUM002");
    }

    [Fact]
    public void FinalLighting_RequiresEvaluatorAndRoundTrips()
    {
        const string source = """
            [AibouShader("FinalLight")]
            [ShaderSurface("FinalLight", ShaderSurfaceFamily.Standard)]
            internal static partial class FinalLight
            {
                [SurfaceEvaluator]
                internal static SurfaceValues Evaluate(SurfaceValues input) => input;

                [SurfaceLighting]
                internal static Float3 Light(SurfaceValues s, LightValues l) =>
                    s.VertexColor.xyz * l.Shadow + l.LocalLights;
            }
            """;
        GeneratorRun run = Run(source);
        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.True(Assert.Single(contract.Surfaces).HasSurfaceLighting);
        Run(source.Replace("[SurfaceEvaluator]", "", StringComparison.Ordinal)).AssertDiagnostic("AIBOU092");
        Run(source.Replace("LightValues l", "SurfaceValues l", StringComparison.Ordinal)).AssertDiagnostic("AIBOU092");
    }

    [Fact]
    public void SingleGraphicsPair_EmitsTypedPassAndStageSignatures()
    {
        const string source = """
            [AibouShader("Pair", LogicalPath = "Tests/Pair")]
            internal static partial class PairShader
            {
                [ConstantBuffer]
                [ShaderBinding(0, 0)]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS(VSIn input) => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(VSOut input) => Cb.Color;

                internal struct VSIn
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;
                }

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }

                internal struct Constants
                {
                    public Float4 Color;
                }
            }
            """;
        GeneratorRun run = Run(source);
        run.AssertNoErrors();
        string generated = run.Source("PairShader");
        Assert.Contains("public static class Entries", generated);
        Assert.Contains("public static class Programs", generated);
        Assert.Contains("ShaderProgramReference Pass => Programs.Pass", generated);

        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(ShaderContractKind.Program, contract.Kind);
        Assert.Equal(2, contract.Entries.Count);
        Assert.Single(contract.Programs);
        Assert.Contains(contract.Entries.Single(entry => entry.Name == "MainVS").Signature.Outputs, field => field.Semantic == "SV_POSITION");
        Assert.Contains(contract.Entries.Single(entry => entry.Name == "MainPS").Signature.Inputs, field => field.Semantic == "TEXCOORD0");
        ShaderResourceDescriptor resource = Assert.Single(contract.Resources);
        Assert.Equal(ShaderResourceKind.ConstantBuffer, resource.Kind);
        Assert.Single(contract.Entries.Single(entry => entry.Name == "MainPS").ResourceIds);

        GeneratorRun renamed = Run(source.Replace("PairShader", "RenamedShader", StringComparison.Ordinal));
        renamed.AssertNoErrors();
        ShaderContract after = ShaderContractCodec.Deserialize(renamed.Constant("__AibouShaderManifest"));
        Assert.Equal(contract.AssetId, after.AssetId);
        Assert.Equal(contract.Programs[0].AssetId, after.Programs[0].AssetId);
        Assert.Equal(resource.AssetId, after.Resources[0].AssetId);
    }

    [Fact]
    public void RHIReferences_EmitTypedBindingsAndResourceLayoutMetadata()
    {
        GeneratorRun run = Run("""
            [AibouShader("Bindings")]
            internal static partial class BindingsShader
            {
                [ConstantBuffer, ShaderBinding(2, 4, Register = 7, Space = 3)]
                private static Constants Cb;

                [ShaderBinding(2, 5)]
                private static GpuStructuredBuffer<uint> Input;

                [ShaderBinding(2, 6)]
                private static GpuRwStructuredBuffer<uint> Output;

                [ShaderBinding(2, 7)]
                private static GpuTexture2D<Float4> Image;

                [ShaderBinding(2, 8, SamplerType = ShaderBindingSamplerType.NonFiltering)]
                private static GpuSampler Sampler;

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void MainCS()
                {
                    Output[0u] = Cb.Value + Input[0u] + (uint)Image.SampleLevel(Sampler, new Float2(0.0f, 0.0f), 0.0f).x;
                }

                internal struct Constants
                {
                    public uint Value;
                    public uint Padding0;
                    public uint Padding1;
                    public uint Padding2;
                }
            }
            """, withRHI: true);

        run.AssertNoErrors();
        string generated = run.Source("BindingsShader");
        Assert.Contains("public static class Bindings", generated);
        Assert.DoesNotContain("static Bindings()", generated);
        Assert.Contains("public static void SetCb(global::Aibou.RHI.IRHICommandList cmd, in global::ContractTests.BindingsShader.Constants value)", generated);
        Assert.Contains("Unsafe.SizeOf<global::ContractTests.BindingsShader.Constants>() != 16u", generated);
        Assert.Contains("cmd.SetShaderConstants(2u, 4u", generated);
        Assert.Contains("cmd.SetShaderBuffer(2u, 5u, (global::Aibou.RHI.RHIBindingKind)1, buffer, offsetBytes)", generated);
        Assert.Contains("cmd.SetShaderBuffer(2u, 6u, (global::Aibou.RHI.RHIBindingKind)2, buffer, offsetBytes)", generated);
        Assert.Contains("cmd.SetShaderTexture(2u, 7u, texture);", generated);
        Assert.Contains("cmd.SetShaderSampler(2u, 8u, sampler)", generated);

        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderResourceDescriptor constants = Assert.Single(contract.Resources, resource => resource.Name == "Cb");
        Assert.Equal(7u, constants.Register);
        Assert.Equal(3u, constants.Space);
        Assert.Equal(16u, constants.ByteSize);
        Assert.StartsWith("sha256:", constants.LayoutFingerprint);
        ShaderResourceDescriptor input = Assert.Single(contract.Resources, resource => resource.Name == "Input");
        Assert.Equal(5u, input.Register);
        Assert.Equal(0u, input.Space);
        ShaderResourceDescriptor image = Assert.Single(contract.Resources, resource => resource.Name == "Image");
        Assert.Equal(ShaderResourceSampleType.Float, image.SampleType);
        ShaderResourceDescriptor sampler = Assert.Single(contract.Resources, resource => resource.Name == "Sampler");
        Assert.Equal(ShaderResourceSamplerType.NonFiltering, sampler.SamplerType);
    }

    [Fact]
    public void PrivateConstantPayload_EmitsAccessibleBindingHelperWithoutInconsistentAccessibility()
    {
        GeneratorRun run = Run("""
            [AibouShader("PrivateBindings")]
            internal static partial class PrivateBindingsShader
            {
                [ConstantBuffer, ShaderBinding(0, 0)]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void MainCS()
                {
                    uint value = Cb.Value;
                }

                private struct Constants
                {
                    public uint Value;
                    public uint Padding0;
                    public uint Padding1;
                    public uint Padding2;
                }
            }
            """, withRHI: true);

        run.AssertNoErrors();
        Assert.Contains("private static void SetCb(global::Aibou.RHI.IRHICommandList cmd, in global::ContractTests.PrivateBindingsShader.Constants value)", run.Source("PrivateBindingsShader"));
    }

    [Fact]
    public void ShaderOnlyConstantArrays_PreserveLayoutMetadataWithoutInvalidCpuSetters()
    {
        GeneratorRun run = Run("""
            [AibouShader("ArrayConstants")]
            internal static partial class ArrayConstantsShader
            {
                [ConstantBuffer, ShaderBinding(0, 0)]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void MainCS()
                {
                    Float4x4 matrix = Cb.Matrices[0];
                }

                private struct Constants
                {
                    [ArrayLength(2)]
                    public GpuArray<Float4x4> Matrices;
                    public Float4 Value;
                }
            }
            """, withRHI: true);

        run.AssertNoErrors();
        ShaderResourceDescriptor constants = Assert.Single(
            ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest")).Resources);
        Assert.Equal(144u, constants.ByteSize);
        Assert.NotNull(constants.LayoutFingerprint);
        Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "AIBOU097");
        Assert.DoesNotContain("public static class Bindings", run.Source("ArrayConstantsShader"));
    }

    [Fact]
    public void OverlappingBindings_AreRejectedOnlyWhenReachableFromTheSameProgram()
    {
        Run("""
            [AibouShader("Overlap")]
            internal static partial class OverlapShader
            {
                [ShaderBinding(0, 0)]
                private static GpuStructuredBuffer<uint> First;

                [ShaderBinding(0, 0)]
                private static GpuStructuredBuffer<uint> Second;

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void FirstCS()
                {
                    uint value = First[0u];
                }

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void SecondCS()
                {
                    uint value = Second[0u];
                }
            }
            """).AssertNoErrors();

        Run("""
            [AibouShader("Overlap")]
            internal static partial class OverlapShader
            {
                [ShaderBinding(0, 0)]
                private static GpuStructuredBuffer<uint> First;

                [ShaderBinding(0, 0)]
                private static GpuStructuredBuffer<uint> Second;

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void MainCS()
                {
                    uint value = First[0u] + Second[0u];
                }
            }
            """).AssertDiagnostic("AIBOU096");
    }

    [Fact]
    public void ExplicitMultiEntryPrograms_EmitNamedProgramAndSurfaceReferencesWithoutPass()
    {
        GeneratorRun run = Run("""
            [AibouShader("Lighting", LogicalPath = "Tests/Lighting")]
            [ShaderProgram("Sky", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(SkyPS))]
            [ShaderProgram("Clouds", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(CloudPS))]
            [ShaderSurface("Atmosphere", "Sky", "Clouds")]
            internal static partial class LightingShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut FullscreenVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 SkyPS(VSOut input) => input.Color;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 CloudPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            internal static class Consumer
            {
                internal static ShaderProgramReference Sky => LightingShader.Programs.Sky;
                internal static ShaderProgramReference Clouds => LightingShader.Programs.Clouds;
                internal static ShaderSurfaceReference Surface => LightingShader.Surface;
            }
            """);

        run.AssertNoErrors();
        Assert.DoesNotContain("ShaderProgramReference Pass =>", run.Source("LightingShader"));

        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(2, contract.Programs.Count);
        Assert.Single(contract.Surfaces);
        Assert.Equal(2, contract.Surfaces[0].ProgramIds.Count);
    }

    [Fact]
    public void StandardSurface_EmitsTypedSelectivePassOverridesAndValidatesAttachmentsAndVertices()
    {
        GeneratorRun run = Run("""
            [AibouShader("Paint", LogicalPath = "Tests/Paint")]
            [ShaderProgram("Forward", ShaderProgramKind.Graphics, nameof(ForwardVS), nameof(ForwardPS))]
            [ShaderProgram("Outline", ShaderProgramKind.Graphics, nameof(OutlineVS), nameof(OutlinePS))]
            [ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.ForwardMain, "Forward")]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Outline")]
            internal static partial class PaintShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut ForwardVS(Vertex input) => default;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut OutlineVS(Vertex input) => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Targets ForwardPS(VSOut input) => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Targets OutlinePS(VSOut input) => default;

                internal struct Vertex
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;
                }

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float2 Uv;
                }

                internal struct Targets
                {
                    [SvTarget(0)] public Float4 Color;
                    [SvTarget(1)] public Float2 Motion;
                    [SvTarget(2)] public Float4 Indirect;
                    [SvTarget(3)] public Float4 NormalDepth;
                }
            }
            internal static class Consumer
            {
                internal static ShaderSurfacePassReference Outline => PaintShader.SurfacePasses.Paint_Outline;
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderSurfaceDescriptor surface = Assert.Single(contract.Surfaces);
        Assert.Equal(ShaderSurfaceFamily.Standard, surface.Family);
        Assert.Equal(
            new[] { ShaderSurfacePass.ForwardMain, ShaderSurfacePass.Outline },
            surface.Passes.Select(pass => pass.Pass).OrderBy(pass => pass).ToArray());
        Assert.All(surface.Passes, pass => Assert.Equal("Tests/Paint", pass.LogicalPath));
        Assert.Contains("public static class SurfacePasses", run.Source("PaintShader"));
        Assert.Contains("ShaderSurfacePassReference Paint_Outline", run.Source("PaintShader"));
        Assert.Equal(
            ShaderContractCodec.Serialize(contract),
            ShaderContractCodec.Serialize(ShaderContractCodec.Deserialize(ShaderContractCodec.Serialize(contract))));

        Run("""
            [AibouShader("BadSurface")]
            [ShaderProgram("Outline", ShaderProgramKind.Graphics, nameof(VS), nameof(PS))]
            [ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Outline")]
            internal static partial class BadSurfaceShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut VS(Vertex input) => default;
                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Float4 PS(VSOut input) => default;
                internal struct Vertex { [VertexInput("POSITION")] public Float3 Position; }
                internal struct VSOut { [SvPosition] public Float4 Position; }
            }
            """).AssertDiagnostic("AIBOU098");
    }

    [Fact]
    public void StandardSurface_RejectsPassWithUnsupportedVertexInput()
    {
        Run("""
            [AibouShader("BadVertexSurface")]
            [ShaderProgram("Forward", ShaderProgramKind.Graphics, nameof(ForwardVS), nameof(ForwardPS))]
            [ShaderProgram("Outline", ShaderProgramKind.Graphics, nameof(OutlineVS), nameof(OutlinePS))]
            [ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.ForwardMain, "Forward")]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Outline")]
            internal static partial class BadVertexSurfaceShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut ForwardVS(PositionVertex input) => default;
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut OutlineVS(NormalVertex input) => default;
                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Targets ForwardPS(VSOut input) => default;
                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Targets OutlinePS(VSOut input) => default;
                internal struct PositionVertex { [VertexInput("POSITION")] public Float3 Position; }
                internal struct NormalVertex { [VertexInput("CUSTOM")] public Float3 Custom; }
                internal struct VSOut { [SvPosition] public Float4 Position; public Float2 Uv; }
                internal struct Targets
                {
                    [SvTarget(0)] public Float4 Color;
                    [SvTarget(1)] public Float2 Motion;
                    [SvTarget(2)] public Float4 Indirect;
                    [SvTarget(3)] public Float4 NormalDepth;
                }
            }
            """).AssertDiagnostic("AIBOU098");
    }

    [Fact]
    public void StandardSurface_UsesGeneratedShaderNameAsDefaultPassPath()
    {
        GeneratorRun run = Run("""
            [AibouShader("PaintedOutline")]
            [ShaderProgram("Ink", ShaderProgramKind.Graphics, nameof(InkVS), nameof(InkPS))]
            [ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
            [ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Ink")]
            internal static partial class PaintedOutlineShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut InkVS(Vertex input) => default;
                [ShaderEntry(ShaderStageKind.Pixel)]
                public static Targets InkPS(VSOut input) => default;
                internal struct Vertex { [VertexInput("POSITION")] public Float3 Position; }
                internal struct VSOut { [SvPosition] public Float4 Position; }
                internal struct Targets
                {
                    [SvTarget(0)] public Float4 Color;
                    [SvTarget(1)] public Float2 Motion;
                    [SvTarget(2)] public Float4 Indirect;
                    [SvTarget(3)] public Float4 NormalDepth;
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal("PaintedOutline", contract.LogicalPath);
        Assert.Equal("PaintedOutline", Assert.Single(Assert.Single(contract.Surfaces).Passes).LogicalPath);
    }

    [Fact]
    public void MixedComputeAndGraphicsEntries_InferProgramsWithoutAmbiguity()
    {
        GeneratorRun run = Run("""
            [AibouShader("Mixed")]
            internal static partial class MixedShader
            {
                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(1, 1, 1)]
                public static void BuildCS() { }

                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(1, 1, 1)]
                public static void CullCS() { }

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(3, contract.Programs.Count);
        Assert.Contains(contract.Programs, program => program.Name == "BuildCS");
        Assert.Contains(contract.Programs, program => program.Name == "CullCS");
        Assert.Contains(contract.Programs, program => program.Name == "Pass");
    }

    [Fact]
    public void PortableAndWaveEntries_EmitIsolatedArtifactsWithPrecomputedFingerprints()
    {
        GeneratorRun run = Run("""
            [AibouShader("Tiered", LogicalPath = "Tests/Tiered")]
            internal static partial class TieredShader
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderContractEntry portable = contract.Entries.Single(entry => entry.Name == "PortableCS");
        ShaderContractEntry wave = contract.Entries.Single(entry => entry.Name == "WaveCS");
        Assert.Equal(0u, portable.RequiredFeatures);
        Assert.Equal((uint)ShaderFeature.WaveOperations, wave.RequiredFeatures);

        string generated = run.Source("TieredShader");
        Assert.Contains("Hlsl/Tests/Tiered/entries/" + portable.AssetId + ".hlsl", generated);
        Assert.Contains("Hlsl/Tests/Tiered/entries/" + wave.AssetId + ".hlsl", generated);
        Assert.Contains("Wgsl/Tests/Tiered/entries/" + portable.AssetId + ".wgsl", generated);
        Assert.DoesNotContain("Wgsl/Tests/Tiered/entries/" + wave.AssetId + ".wgsl", generated);
        Assert.Contains("sha256:", generated);
        Assert.Contains("entryIds: new string[] { \"" + portable.AssetId + "\" }", generated);
    }

    [Fact]
    public void ExplicitFallbackChains_AreStoredByStableEntryIdentity()
    {
        GeneratorRun run = Run("""
            [AibouShader("Tiered")]
            internal static partial class TieredShader
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(PortableCS)), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderContractEntry portable = contract.Entries.Single(entry => entry.Name == "PortableCS");
        ShaderContractEntry wave = contract.Entries.Single(entry => entry.Name == "WaveCS");
        Assert.Equal(portable.AssetId, wave.FallbackEntryId);
        Assert.DoesNotContain("WaveActiveCountBits", run.GeneratedSource($"__AibouShaderEntryHlsl_{Guid.Parse(portable.AssetId):N}"));
        Assert.Contains("WaveActiveCountBits", run.GeneratedSource($"__AibouShaderEntryHlsl_{Guid.Parse(wave.AssetId):N}"));
    }

    [Fact]
    public void MissingFallbackEntry_ReportsDiagnostic()
    {
        Run("""
            [AibouShader("MissingFallback")]
            internal static partial class MissingFallbackShader
            {
                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = "MissingCS"), NumThreads(1)]
                public static void MainCS() { }
            }
            """).AssertDiagnostic("AIBOU095");
    }

    [Fact]
    public void CyclicOrMoreRestrictiveFallback_ReportsDiagnostic()
    {
        Run("""
            [AibouShader("InvalidFallback")]
            internal static partial class InvalidFallbackShader
            {
                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(WaveCS)), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(PortableCS)), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """).AssertDiagnostic("AIBOU095");
    }

    [Fact]
    public void EntryArtifactSelection_UsesExplicitFallbackAtCapabilityAndLanguageBoundaries()
    {
        const string contractId = "d1000000-0000-0000-0000-000000000001";
        const string portableId = "d1000000-0000-0000-0000-000000000002";
        const string waveId = "d1000000-0000-0000-0000-000000000003";
        var portable = new ShaderContractEntry(
            portableId,
            "Portable",
            ShaderContractStage.Compute,
            new ShaderStageSignature(),
            threadGroupSizeX: 1,
            threadGroupSizeY: 1,
            threadGroupSizeZ: 1);
        var wave = new ShaderContractEntry(
            waveId,
            "Wave",
            ShaderContractStage.Compute,
            new ShaderStageSignature(),
            requiredFeatures: (uint)ShaderFeature.WaveOperations,
            threadGroupSizeX: 1,
            threadGroupSizeY: 1,
            threadGroupSizeZ: 1,
            fallbackEntryId: portableId);
        var contract = new ShaderContract(
            contractId,
            "Tiered",
            ShaderContractKind.Program,
            entries: new[] { portable, wave });
        var module = new GeneratedShaderModule(
            "Tiered",
            new[]
            {
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "aggregate", "all.hlsl", entryIds: new[] { portableId, waveId }),
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "portable", "portable.hlsl", fingerprint: "sha256:" + new string('a', 64), entryIds: new[] { portableId }),
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "wave", "wave.hlsl", fingerprint: "sha256:" + new string('b', 64), entryIds: new[] { waveId }),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "portable-wgsl", "portable.wgsl", entryIds: new[] { portableId }),
            },
            new[]
            {
                new GeneratedShaderEntry("Portable", ShaderStageKind.Compute, 1, 1, 1, AssetId: portableId),
                new GeneratedShaderEntry("Wave", ShaderStageKind.Compute, 1, 1, 1, ShaderFeature.WaveOperations, waveId, portableId),
            },
            ShaderFeature.None,
            contract);
        var reference = new ShaderEntryReference(Guid.Parse(contractId), Guid.Parse(waveId), ShaderStageKind.Compute);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Hlsl, reference, ShaderFeature.None, out GeneratedShaderEntry? lowTier, out GeneratedShaderArtifact? lowArtifact));
        Assert.Equal("Portable", lowTier.Name);
        Assert.Equal("portable.hlsl", lowArtifact.LogicalPath);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Hlsl, reference, ShaderFeature.WaveOperations, out GeneratedShaderEntry? highTier, out GeneratedShaderArtifact? highArtifact));
        Assert.Equal("Wave", highTier.Name);
        Assert.Equal("wave.hlsl", highArtifact.LogicalPath);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Wgsl, reference, ShaderFeature.WaveOperations, out GeneratedShaderEntry? wgslEntry, out GeneratedShaderArtifact? wgslArtifact));
        Assert.Equal("Portable", wgslEntry.Name);
        Assert.Equal("portable.wgsl", wgslArtifact.LogicalPath);
        Assert.True(module.TrySelectArtifact(ShaderLanguage.Wgsl, reference, ShaderFeature.None, out GeneratedShaderEntry? lowTierWgslEntry, out _));
        Assert.Equal("Portable", lowTierWgslEntry.Name);
        Assert.False(module.TrySelectArtifact(
            ShaderLanguage.Hlsl,
            new ShaderEntryReference(Guid.Parse(contractId), Guid.Parse(waveId), ShaderStageKind.Pixel),
            ShaderFeature.WaveOperations,
            out _,
            out _));

        var aggregateOnlyModule = new GeneratedShaderModule(
            "Tiered",
            new[] { new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "aggregate", "all.hlsl", entryIds: new[] { portableId, waveId }) },
            module.Entries,
            ShaderFeature.None,
            contract);
        Assert.False(aggregateOnlyModule.TrySelectArtifact(
            ShaderLanguage.Hlsl,
            reference,
            ShaderFeature.WaveOperations,
            out _,
            out _));
    }

    [Fact]
    public void ComputeEntryCannotBeUsedAsAGraphicsProgram()
    {
        Run("""
            [AibouShader("WrongStage")]
            [ShaderProgram("Draw", ShaderProgramKind.Graphics, nameof(Simulate))]
            internal static partial class Simulation
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void Simulate() { }
            }
            """).AssertDiagnostic("AIBOU092");
    }

    [Fact]
    public void DuplicateExplicitAssetIdsFailEvenWhenNamesDiffer()
    {
        Run("""
            [AibouShader("One"), ShaderAssetId("83479eaa-b4a0-480f-9e4b-18845977fe48")]
            internal static partial class First
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void FirstCS() { }
            }
            [AibouShader("Two"), ShaderAssetId("83479eaa-b4a0-480f-9e4b-18845977fe48")]
            internal static partial class Second
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void SecondCS() { }
            }
            """).AssertDiagnostic("AIBOU091");
    }

    [Fact]
    public void MultiplePossibleGraphicsPairs_ReportAmbiguousComposition()
    {
        GeneratorRun run = Run("""
            [AibouShader("Ambiguous")]
            internal static partial class AmbiguousShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 FirstPS(VSOut input) => input.Color;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 SecondPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertDiagnostic("AIBOU093");
    }

    [Fact]
    public void MismatchedStageOutputType_ReportsInterfaceDiagnostic()
    {
        GeneratorRun run = Run("""
            [AibouShader("BadInterface")]
            internal static partial class BadInterfaceShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float3 Color;
                }

                internal struct PSIn
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertDiagnostic("AIBOU094");
    }

    [Fact]
    public void TemplateAndSourceModule_EmitSeparateContractKindsAndDependencies()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Tests/Helpers")]
            internal static partial class HelpersModule
            {
                public static float Value() => 1.0f;
            }

            [ShaderModule]
            internal static partial class InlineLibrary
            {
                public static float Add(float left, float right) => left + right;
            }

            [AibouShader("Template", LogicalPath = "Tests/Template", Template = true)]
            [ShaderInclude("AibouSurface", IsSystem = true)]
            internal static partial class TemplateShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS() => new Float4(HelpersModule.Value());
            }
            """);

        run.AssertNoErrors();
        ShaderContract template = ShaderContractCodec.Deserialize(run.ConstantFor("TemplateShader", "__AibouShaderManifest"));
        ShaderContract include = ShaderContractCodec.Deserialize(run.ConstantFor("HelpersModule", "__AibouShaderManifest"));
        ShaderContract library = ShaderContractCodec.Deserialize(run.ConstantFor("InlineLibrary", "__AibouShaderManifest"));
        Assert.Equal(ShaderContractKind.Template, template.Kind);
        Assert.Equal(ShaderContractKind.Include, include.Kind);
        Assert.Equal(ShaderContractKind.Library, library.Kind);
        Assert.Contains(template.Dependencies, dependency => dependency.Kind == ShaderDependencyKind.Module && dependency.AssetId == include.AssetId);
        Assert.Contains(template.Dependencies, dependency => dependency.Kind == ShaderDependencyKind.SystemInclude && dependency.IsSystem);
    }

    [Fact]
    public void TemplateSurfaceModuleInclude_PrecedesShaderModulesAndSurfaceInclude()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Tests/Helpers")]
            internal static partial class Helpers
            {
                internal static float Value() => 1.0f;
            }

            [AibouShader("Pass", Template = true)]
            [ShaderInclude("AibouSurfaceModule", IsSystem = true)]
            [ShaderInclude("AibouSurfaceModule", IsSystem = true)]
            [ShaderInclude("AibouSurface", IsSystem = true)]
            internal static partial class Pass
            {
                [ShaderExtern("Displace", "Displace")]
                private static Float3 Displace(Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time) => default;

                [ShaderExtern("Coverage", "Coverage")]
                private static float Coverage(Float2 texCoord, float alpha) => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS()
                {
                    Float3 displaced = Displace(default, default, default, default, 0.0f);
                    float coverage = Coverage(default, 1.0f);
                    return new Float4(displaced + new Float3(Helpers.Value()), coverage);
                }
            }
            """);

        run.AssertNoErrors();
        string source = run.GeneratedSource("Hlsl", "Pass");
        int moduleHook = source.IndexOf("#include <AibouSurfaceModule>", StringComparison.Ordinal);
        int shaderModule = source.IndexOf("#include \"Tests/Helpers.hlsli\"", StringComparison.Ordinal);
        int surfaceHook = source.IndexOf("#include <AibouSurface>", StringComparison.Ordinal);
        Assert.True(moduleHook >= 0 && moduleHook < shaderModule);
        Assert.True(shaderModule < surfaceHook);
        Assert.Equal(1, source.Split("#include <AibouSurfaceModule>", StringSplitOptions.None).Length - 1);
        Assert.Contains("Displace(", source);
        Assert.Contains("Coverage(", source);
        Assert.DoesNotContain("Float3 Displace(", source);
        Assert.DoesNotContain("float Coverage(", source);
    }

    [Fact]
    public void TemplateBindingsModuleInclude_PrecedesSurfaceModuleForBothTargets()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Aibou/Bindings")]
            internal static partial class Bindings
            {
                internal static float Value() => 1.0f;
            }

            [AibouShader("Pass", Template = true)]
            [ShaderInclude("AibouSurfaceModule", IsSystem = true)]
            internal static partial class Pass
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS() => new Float4(Bindings.Value(), 0.0f, 0.0f, 1.0f);
            }
            """);

        run.AssertNoErrors();
        foreach ((string language, string bindingsFile) in new[]
        {
            ("Hlsl", "Aibou/Bindings.hlsli"),
            ("Wgsl", "Aibou/Bindings.wgsli")
        })
        {
            string source = run.GeneratedSource(language, "Pass");
            int bindingsInclude = source.IndexOf(bindingsFile, StringComparison.Ordinal);
            int surfaceModuleInclude = source.IndexOf("#include <AibouSurfaceModule>", StringComparison.Ordinal);
            Assert.True(bindingsInclude >= 0 && bindingsInclude < surfaceModuleInclude, $"{language} must include Bindings before AibouSurfaceModule.");
            Assert.Equal(1, source.Split(bindingsFile, StringSplitOptions.None).Length - 1);
            Assert.Equal(1, source.Split("#include <AibouSurfaceModule>", StringSplitOptions.None).Length - 1);
        }
    }

    [Fact]
    public void Evaluator_EmitsCallableFunctionsAndTracksHelperChangesWithoutGpuEntries()
    {
        const string source = """
            [ShaderModule]
            internal static class Brush
            {
                internal static float Grain(Float2 uv) => uv.x * 0.35f;
            }

            [AibouShader("Glaze")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            internal static partial class Glaze
            {
                [SurfaceEvaluator]
                public static SurfaceValues Evaluate(SurfaceValues input)
                {
                    SurfaceValues result = input;
                    result.Roughness = Brush.Grain(input.TexCoord);
                    return result;
                }
            }
            """;
        GeneratorRun run = Run(source);
        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.ConstantFor("Glaze", "__AibouShaderManifest"));
        Assert.True(Assert.Single(contract.Surfaces).HasEvaluator);
        Assert.Empty(contract.Entries);
        Assert.Empty(contract.Programs);
        GeneratorRun changed = Run(source.Replace("0.35f", "0.75f", StringComparison.Ordinal));
        changed.AssertNoErrors();
        foreach (string language in new[] { "Hlsl", "Wgsl" })
        {
            string code = run.GeneratedSource(language, "Glaze");
            Assert.Contains("Evaluate(", code);
            Assert.Contains("Grain(", code);
            Assert.Contains("struct SurfaceValues", code);
            Assert.NotEqual(code, changed.GeneratedSource(language, "Glaze"));
        }
    }

    [Fact]
    public void SurfaceFunctions_CombineIntoOneEntryFreeModuleAndSerializeContract()
    {
        GeneratorRun run = Run("""
            [AibouShader("MovingGlaze")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class MovingGlaze
            {
                [SurfaceEvaluator]
                public static SurfaceValues Evaluate(SurfaceValues input) => input;

                [VertexModifier(0.35f)]
                public static Float3 Displace(Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time) =>
                    normal * (texCoord.x + time);

                [CoverageEvaluator]
                public static float Coverage(Float2 texCoord, float alpha) => alpha * texCoord.x;
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.ConstantFor("MovingGlaze", "__AibouShaderManifest"));
        ShaderSurfaceDescriptor surface = Assert.Single(contract.Surfaces);
        Assert.True(surface.HasEvaluator);
        Assert.Equal(0.35f, surface.MaxDisplacement);
        Assert.True(surface.HasCoverage);
        Assert.Empty(contract.Entries);
        Assert.Empty(contract.Programs);
        Assert.Equal(5, contract.SchemaVersion);
        string serialized = ShaderContractCodec.Serialize(contract);
        Assert.Contains("\"maxDisplacement\":0.35", serialized);
        Assert.Contains("\"hasCoverage\":true", serialized);
        string generated = run.Source("MovingGlaze");
        Assert.Contains("GeneratedShaderArtifact(global::Aibou.Shaders.ShaderLanguage.Hlsl, Hlsl", generated);
        Assert.Contains("GeneratedShaderArtifact(global::Aibou.Shaders.ShaderLanguage.Wgsl, Wgsl", generated);
        Assert.DoesNotContain("entryIds: new string[]", generated);

        foreach (string language in new[] { "Hlsl", "Wgsl" })
        {
            string source = run.GeneratedSource(language, "MovingGlaze");
            Assert.Contains("#ifdef AIBOU_SURFACE_EVALUATOR", source);
            Assert.Contains("Evaluate(", source);
            Assert.Contains("Displace(", source);
            Assert.Contains("Coverage(", source);
            string modifierDeclaration = language == "Hlsl" ? "float3 Displace(" : "fn Displace(";
            Assert.Equal(1, source.Split(modifierDeclaration, StringSplitOptions.None).Length - 1);
            Assert.Equal(1, source.Split("Coverage(", StringSplitOptions.None).Length - 1);
            Assert.Contains("AibouDisplace(", source);
            Assert.Contains("return Displace(restPosition, position, normal, texCoord, time);", source);
            string adapterDeclaration = language == "Hlsl"
                ? "float3 AibouDisplace(float3 restPosition, float3 position, float3 normal, float2 texCoord, float time, float4 custom0, float4 custom1, float4 custom2, float4 custom3)"
                : "fn AibouDisplace(restPosition: vec3<f32>, position: vec3<f32>, normal: vec3<f32>, texCoord: vec2<f32>, time: f32, custom0: vec4<f32>, custom1: vec4<f32>, custom2: vec4<f32>, custom3: vec4<f32>) -> vec3<f32>";
            Assert.Contains(adapterDeclaration, source);
        }
    }

    [Fact]
    public void VertexModifier_AcceptsCustomMaterialRowsAndAdaptsLegacySignatures()
    {
        GeneratorRun run = Run("""
            [AibouShader("CustomDisplacement")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class CustomDisplacement
            {
                [VertexModifier(0.35f)]
                public static Float3 Displace(
                    Float3 restPosition,
                    Float3 position,
                    Float3 normal,
                    Float2 texCoord,
                    float time,
                    Float4 custom0,
                    Float4 custom1,
                    Float4 custom2,
                    Float4 custom3) =>
                    normal * (custom0.x + custom1.y + custom2.z + custom3.w + time);
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.ConstantFor("CustomDisplacement", "__AibouShaderManifest"));
        Assert.Equal(0.35f, Assert.Single(contract.Surfaces).MaxDisplacement);
        foreach (string language in new[] { "Hlsl", "Wgsl" })
        {
            string source = run.GeneratedSource(language, "CustomDisplacement");
            Assert.Contains("AibouDisplace(", source, StringComparison.Ordinal);
            Assert.Contains("custom0", source, StringComparison.Ordinal);
            Assert.Contains("custom3", source, StringComparison.Ordinal);
            Assert.Contains(
                "return Displace(restPosition, position, normal, texCoord, time, custom0, custom1, custom2, custom3);",
                source,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SurfaceParameters_EmitTypedSettersAndVersionedContract()
    {
        GeneratorRun run = Run("""
            [AibouShader("TypedSurface")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard, LayoutVersion = 3)]
            [SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
            [SurfaceParameter("FinishRoughness", 1, 0.45f)]
            internal static partial class TypedSurface
            {
                [SurfaceEvaluator]
                public static SurfaceValues Evaluate(SurfaceValues input)
                {
                    input.BaseColor = new Float3(input.Custom0.x, input.Custom0.y, input.Custom0.z);
                    input.Roughness = input.Custom1.x;
                    return input;
                }
            }
            """, withSurfaceHelpers: true);

        run.AssertNoErrors();
        ShaderSurfaceDescriptor surface = Assert.Single(
            ShaderContractCodec.Deserialize(run.ConstantFor("TypedSurface", "__AibouShaderManifest")).Surfaces);
        Assert.Equal(3, surface.LayoutVersion);
        Assert.Collection(
            surface.Parameters.OrderBy(parameter => parameter.Row),
            tint =>
            {
                Assert.Equal("Tint", tint.Name);
                Assert.Equal(0, tint.Row);
                Assert.True(tint.IsVector);
                Assert.Equal(1.0f, tint.W);
            },
            roughness =>
            {
                Assert.Equal("FinishRoughness", roughness.Name);
                Assert.Equal(1, roughness.Row);
                Assert.False(roughness.IsVector);
                Assert.Equal(0.45f, roughness.X);
            });

        string generated = run.Source("TypedSurface");
        Assert.Contains("public static bool SetTint(global::Aibou.Rendering.RenderScene scene, uint instanceId, global::System.Numerics.Vector4 value)", generated);
        Assert.Contains("public static bool ClearTint(global::Aibou.Rendering.RenderScene scene, uint instanceId)", generated);
        Assert.Contains("public static bool SetFinishRoughness(global::Aibou.Rendering.RenderScene scene, uint instanceId, float value)", generated);
        Assert.Contains("public static void SetTint(global::Aibou.Content.Assets.AibouMaterial material, global::System.Numerics.Vector4 value)", generated);
        Assert.Contains("if (material.ShaderSurfaceLayoutVersion != 3)", generated);
        Assert.Contains("Migrate the material and set ShaderSurfaceLayoutVersion when creating it, or recook its content.", generated);
        Assert.DoesNotContain("material.ShaderSurfaceLayoutVersion = 3;", generated);
        Assert.Contains("public static global::Aibou.Shaders.GeneratedShaderModule CreateModule()", generated);
        Assert.Contains("Module { get; } = CreateModule();", generated);
        Assert.Contains("private static global::Aibou.Shaders.GeneratedShaderModule CreateModuleCore(", generated);
        Assert.Contains("=> CreateModuleCore(global::Aibou.Shaders.Contracts.ShaderContractCodec.Deserialize(__AibouShaderManifest));", generated);

        GeneratorRun withoutRenderer = Run("""
            [AibouShader("TypedSurface")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            [SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
            internal static partial class TypedSurface
            {
                [SurfaceEvaluator]
                static SurfaceValues Evaluate(SurfaceValues input) => input;
            }
            """);
        withoutRenderer.AssertNoErrors();
        string standaloneGenerated = withoutRenderer.Source("TypedSurface");
        Assert.DoesNotContain("Aibou.Rendering.RenderScene", standaloneGenerated);
        Assert.DoesNotContain("Aibou.Content.Assets.AibouMaterial", standaloneGenerated);
    }

    [Theory]
    [InlineData("[SurfaceParameter(\"Tint\", 0, 1f)] [SurfaceParameter(\"tint\", 1, 2f)]")]
    [InlineData("[SurfaceParameter(\"Tint\", 0, 1f)] [SurfaceParameter(\"FinishRoughness\", 0, 0.5f)]")]
    [InlineData("[SurfaceParameter(\"Tint\", 4, 1f)]")]
    public void SurfaceParameters_RejectDuplicateNamesRowsAndOutOfBoundsRows(string parameters)
    {
        Run($$"""
            [AibouShader("InvalidParameters")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            {{parameters}}
            internal static partial class InvalidParameters
            {
                [SurfaceEvaluator]
                static SurfaceValues Evaluate(SurfaceValues input) => input;
            }
            """).AssertDiagnostic("AIBOU098");
    }

    [Fact]
    public void SurfaceParameters_RejectNonPositiveLayoutVersion()
    {
        Run("""
            [AibouShader("InvalidLayoutVersion")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard, LayoutVersion = 0)]
            [SurfaceParameter("Tint", 0, 1f)]
            internal static partial class InvalidLayoutVersion
            {
                [SurfaceEvaluator]
                static SurfaceValues Evaluate(SurfaceValues input) => input;
            }
            """).AssertDiagnostic("AIBOU098");
    }

    [Fact]
    public void SurfaceParameters_RejectBuiltInMaterialNames()
    {
        GeneratorRun run = Run("""
            [AibouShader("ReservedParameter")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            [SurfaceParameter("Roughness", 1, 0.45f)]
            internal static partial class ReservedParameter
            {
                [SurfaceEvaluator]
                static SurfaceValues Evaluate(SurfaceValues input) => input;
            }
            """);

        run.AssertDiagnostic("AIBOU098");
        Diagnostic diagnostic = Assert.Single(run.Diagnostics.Where(value => value.Id == "AIBOU098"));
        Assert.Contains("Roughness", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("FinishRoughness", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void SurfaceParameters_RejectNonStandardSurfaceAndComputeEntries()
    {
        Run("""
            [AibouShader("NonStandard")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Unlit)]
            [SurfaceParameter("Tint", 0, 1f)]
            internal static partial class NonStandard
            {
                [SurfaceEvaluator]
                static SurfaceValues Evaluate(SurfaceValues input) => input;
            }
            """).AssertDiagnostic("AIBOU098");

        Run("""
            [AibouShader("ComputeSurface")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            [SurfaceParameter("Tint", 0, 1f)]
            internal static partial class ComputeSurface
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                static void MainCS() { }
            }
            """).AssertDiagnostic("AIBOU098");
    }

    [Theory]
    [InlineData("[VertexModifier(0.0f)] static Float3 Displace(Float3 r, Float3 p, Float3 n, Float2 uv, float t) => default;")]
    [InlineData("[VertexModifier(0.35f)] static Float3 Wrong(Float3 r, Float3 p, Float3 n, Float2 uv, float t) => default;")]
    [InlineData("[VertexModifier(0.35f)] static Float3 Displace(Float3 r, Float3 p, Float3 n, Float2 uv, float t, Float4 c0, Float4 c1, Float4 c2, Float3 c3) => default;")]
    [InlineData("[CoverageEvaluator] static Float3 Coverage(Float2 uv, float alpha) => default;")]
    [InlineData("[CoverageEvaluator] static float Coverage([SvVertexId] uint vertexId, float alpha) => default;")]
    public void SurfaceFunctions_RejectInvalidSignaturesLimitsAndStages(string method)
    {
        Run($$"""
            [AibouShader("InvalidSurfaceFunction")]
            [ShaderSurface("Surface", ShaderSurfaceFamily.Standard)]
            internal static partial class InvalidSurfaceFunction
            {
                {{method}}
            }
            """).AssertDiagnostic("AIBOU092");
    }

    [Theory]
    [InlineData("Standard", "float", "")]
    [InlineData("Unlit", "SurfaceValues", "")]
    [InlineData("Standard", "SurfaceValues", "[ShaderEntry(ShaderStageKind.Pixel)] static Float4 PS() => default;")]
    public void Evaluator_RejectsIncompatibleProviders(string family, string result, string extra)
    {
        Run($$"""
            [AibouShader("Bad")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.{{family}})]
            internal static partial class Bad
            {
                [SurfaceEvaluator] static {{result}} Evaluate(SurfaceValues i) => default;
                {{extra}}
            }
            """).AssertDiagnostic("AIBOU092");
    }

    [Fact]
    public void Evaluator_RejectsAmbiguousProviders()
    {
        Run("""
            [AibouShader("Ambiguous")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            internal static partial class Ambiguous
            {
                [SurfaceEvaluator] static SurfaceValues Evaluate(SurfaceValues i) => i;
                [SurfaceEvaluator] static SurfaceValues Other(SurfaceValues i) => i;
            }
            """).AssertDiagnostic("AIBOU093");
    }

    [Theory]
    [InlineData("[ShaderBinding(0, 0)] private static GpuTexture2D<Float4> Image;")]
    [InlineData("[NumThreads(1)]")]
    public void Evaluator_RejectsBindingsAndStageOnlyDeclarations(string declaration)
    {
        string field = declaration.StartsWith("[ShaderBinding", StringComparison.Ordinal) ? declaration : string.Empty;
        string attribute = field.Length == 0 ? declaration : string.Empty;
        Run($$"""
            [AibouShader("Restricted")]
            [ShaderSurface("Finish", ShaderSurfaceFamily.Standard)]
            internal static partial class Restricted
            {
                {{field}}
                {{attribute}}
                [SurfaceEvaluator] static SurfaceValues Evaluate(SurfaceValues i) => i;
            }
            """).AssertDiagnostic("AIBOU092");
    }

    private static GeneratorRun Run(string source, bool withRHI = false, bool withSurfaceHelpers = false, bool character = false)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree tree = CSharpSyntaxTree.ParseText("using Aibou.Shaders;\nusing Aibou.Shaders.Contracts;\nnamespace ContractTests;\n" + source, parseOptions);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
                           Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll")
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, typeof(Float4).Assembly.GetName().Name + ".dll")))
            .ToList();
        void AddReference(string name)
        {
            string path = Path.Combine(AppContext.BaseDirectory, name);
            if (!references.Any(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase)))
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        if (character)
        {
            AddReference("Aibou.Rendering.Anime.dll");
        }
        if (withRHI)
        {
            AddReference("Aibou.RHI.dll");
            AddReference("Aibou.Core.dll");
        }
        if (withSurfaceHelpers)
        {
            AddReference("Aibou.Content.dll");
            AddReference("Aibou.Rendering.dll");
            AddReference("Aibou.RHI.dll");
            AddReference("Aibou.Core.dll");
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "ShaderGeneratorContractTestAssembly",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [character ? new CharacterModelGenerator().AsSourceGenerator() : new ShaderGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics);
        return new GeneratorRun(output, diagnostics, driver.GetRunResult().Results.Single().GeneratedSources);
    }

    private sealed record GeneratorRun(
        Compilation Output,
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<GeneratedSourceResult> GeneratedSources)
    {
        public void AssertNoErrors()
        {
            Diagnostic[] errors = Output.GetDiagnostics()
                .Concat(Diagnostics)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Distinct()
                .ToArray();
            Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        }

        public void AssertDiagnostic(string id) =>
            Assert.Contains(Diagnostics, diagnostic => diagnostic.Id == id && diagnostic.Severity == DiagnosticSeverity.Error);

        public string Source(string typeName) =>
            GeneratedSources.Single(result => result.HintName.Contains("." + typeName + ".", StringComparison.Ordinal)).SourceText.ToString();

        public string Constant(string name) => ConstantFor(null, name);

        public string GeneratedSource(string name, string? typeName = null)
        {
            foreach (SyntaxTree tree in Output.SyntaxTrees)
            {
                if (!tree.FilePath.Contains("Aibou.Shaders.Generator", StringComparison.Ordinal) ||
                    tree.FilePath.Contains("Registry", StringComparison.Ordinal) ||
                    (typeName is not null && !tree.FilePath.Contains("." + typeName + ".", StringComparison.Ordinal)))
                {
                    continue;
                }

                SyntaxNode root = tree.GetRoot();
                PropertyDeclarationSyntax? sourceProperty = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .FirstOrDefault(property => property.Identifier.ValueText == name);
                PropertyDeclarationSyntax? compressedProperty = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .FirstOrDefault(property => property.Identifier.ValueText == name + "Compressed");
                if (sourceProperty is null ||
                    compressedProperty?.ExpressionBody?.Expression is not ArrayCreationExpressionSyntax { Initializer: { } initializer })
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
                int uncompressedLength = Convert.ToInt32(
                    ((LiteralExpressionSyntax)decodeCall.ArgumentList.Arguments[1].Expression).Token.Value,
                    CultureInfo.InvariantCulture);
                return GeneratedShaderSourceCodec.Decode(compressed, uncompressedLength);
            }

            throw new InvalidOperationException($"Generated shader source '{name}' was not found.");
        }

        public string ConstantFor(string? typeName, string name)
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
                    if (declarator.Identifier.Text == name &&
                        model.GetDeclaredSymbol(declarator) is IFieldSymbol { IsConst: true, ConstantValue: string value })
                    {
                        return value;
                    }
                }
            }

            throw new InvalidOperationException($"Generated constant '{name}' was not found.");
        }
    }
}
