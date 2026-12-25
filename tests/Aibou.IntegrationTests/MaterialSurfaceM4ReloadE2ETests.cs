using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MaterialSurfaceM4ReloadE2ETests
{
    private const uint Size = 128;

    [Fact]
    public void RegisteredStandardSurfaceReload_IsTransactionalAndPreservesGeneratedTintState()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();

        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var materials = renderer.Materials!;
        materials.RegisterSurface(M4ReloadTintV1Shader.Surface, M4ReloadTintV1Shader.Module);

        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 4f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "M4ReloadTint",
            ShaderSurfaceContractId = M4ReloadTintV1Shader.Surface.ContractAssetId,
            ShaderSurfaceId = M4ReloadTintV1Shader.Surface.SurfaceId,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        AssetHandle<AibouMesh> quad = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.9f, 1.2f));
        uint defaultId = renderer.Scene.AddInstance(
            quad, material, Matrix4x4.CreateTranslation(-0.65f, 0f, 0f));
        uint overrideId = renderer.Scene.AddInstance(
            quad, material, Matrix4x4.CreateTranslation(0.65f, 0f, 0f));
        Assert.True(M4ReloadTintV1Shader.Parameters.SetTint(
            renderer.Scene, overrideId, new Vector4(1f, 0.05f, 0.05f, 1f)));

        (int X, int Y) leftProbe = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(-0.65f, 0f, 0f), Size, Size);
        (int X, int Y) rightProbe = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(0.65f, 0f, 0f), Size, Size);

        byte[] Draw()
        {
            host.RunFrames(3);
            return MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        }

        (byte R, byte G, byte B, byte A) Pixel(byte[] frame, (int X, int Y) probe) =>
            MaterialShaderE2ETests.Pixel(frame, Size, probe.X, probe.Y);

        byte[] beforeReload = Draw();
        var beforeDefault = Pixel(beforeReload, leftProbe);
        var beforeOverride = Pixel(beforeReload, rightProbe);
        Assert.True(beforeOverride.R > beforeOverride.G + 20 &&
                    beforeOverride.R > beforeOverride.B + 20,
            $"The generated Tint override should be visible before reload, got {beforeOverride}.");

        Assert.True(materials.TryReloadSurface(
            M4ReloadTintV1Shader.Surface,
            RebindSurface(
                M4ReloadTintV2Shader.Module,
                M4ReloadTintV1Shader.Module,
                M4ReloadTintV1Shader.Surface),
            out IReadOnlyList<string> reloadErrors), string.Join(Environment.NewLine, reloadErrors));
        Assert.Empty(reloadErrors);

        byte[] afterReload = Draw();
        var afterDefault = Pixel(afterReload, leftProbe);
        var afterOverride = Pixel(afterReload, rightProbe);
        Assert.True(MaterialShaderE2ETests.Luma(afterDefault) <
                    MaterialShaderE2ETests.Luma(beforeDefault) - 10f,
            $"The changed generated helper should change live pixels: before={beforeDefault}, after={afterDefault}.");
        Assert.True(afterOverride.R > afterOverride.G + 12 &&
                    afterOverride.R > afterOverride.B + 12,
            $"The generated per-instance Tint override should survive reload, got {afterOverride}.");

        Assert.True(M4ReloadTintV1Shader.Parameters.ClearTint(renderer.Scene, overrideId));
        byte[] clearedFrame = Draw();
        var clearedOverride = Pixel(clearedFrame, rightProbe);
        Assert.True(MaterialShaderE2ETests.Luma(afterDefault) > 20f,
            $"The declared white Tint default should remain present after reload, got {afterDefault}.");
        Assert.InRange(Math.Abs(clearedOverride.R - afterDefault.R), 0, 3);
        Assert.InRange(Math.Abs(clearedOverride.G - afterDefault.G), 0, 3);
        Assert.InRange(Math.Abs(clearedOverride.B - afterDefault.B), 0, 3);

        Assert.False(materials.TryReloadSurface(
            M4ReloadTintV1Shader.Surface,
            RebindSurface(
                M4ReloadTintIncompatibleLayoutShader.Module,
                M4ReloadTintV1Shader.Module,
                M4ReloadTintV1Shader.Surface),
            out IReadOnlyList<string> layoutErrors));
        Assert.NotEmpty(layoutErrors);
        byte[] afterLayoutFailure = Draw();
        AssertPixelsNear(clearedFrame, afterLayoutFailure, leftProbe, rightProbe);

        Assert.False(materials.TryReloadSurface(
            M4ReloadTintV1Shader.Surface,
            RebindSurface(
                M4ReloadTintV2Shader.Module,
                M4ReloadTintV1Shader.Module,
                M4ReloadTintV1Shader.Surface,
                omitHlslArtifact: true),
            out IReadOnlyList<string> shaderErrors));
        Assert.NotEmpty(shaderErrors);
        byte[] afterShaderFailure = Draw();
        AssertPixelsNear(clearedFrame, afterShaderFailure, leftProbe, rightProbe);

        Assert.True(renderer.Scene.RemoveInstance(defaultId));
        Assert.True(renderer.Scene.RemoveInstance(overrideId));
    }

    private static GeneratedShaderModule RebindSurface(
        GeneratedShaderModule generated,
        GeneratedShaderModule stableModule,
        ShaderSurfaceReference stableSurface,
        bool omitHlslArtifact = false)
    {
        ShaderContract source = generated.Contract!;
        ShaderContract stable = stableModule.Contract!;
        ShaderSurfaceDescriptor descriptor = Assert.Single(source.Surfaces);
        ShaderSurfaceDescriptor stableDescriptor = Assert.Single(stable.Surfaces);
        var reboundDescriptor = new ShaderSurfaceDescriptor(
            stableSurface.SurfaceId.ToString("D"),
            stableDescriptor.Name,
            stableDescriptor.ProgramIds,
            stableDescriptor.Family,
            stableDescriptor.Passes,
            descriptor.HasEvaluator,
            descriptor.MaxDisplacement,
            descriptor.HasCoverage,
            descriptor.HasLightEvaluator,
            descriptor.LayoutVersion,
            descriptor.Parameters);
        var reboundContract = new ShaderContract(
            stable.AssetId,
            stable.Name,
            stable.Kind,
            stable.Entries,
            stable.Resources,
            stable.Dependencies,
            stable.VariantDomains,
            stable.Programs,
            [reboundDescriptor],
            stable.LogicalPath,
            stable.Compatibility,
            stable.SchemaVersion,
            stable.RequiredFeatures);
        IReadOnlyList<GeneratedShaderArtifact> artifacts = generated.Artifacts
            .Where(artifact => !omitHlslArtifact || artifact.Language != ShaderLanguage.Hlsl)
            .Select(artifact =>
            {
                GeneratedShaderArtifact? stableArtifact = stableModule.GetArtifact(artifact.Language);
                return new GeneratedShaderArtifact(
                    artifact.Language,
                    artifact.Source,
                    stableArtifact?.LogicalPath ?? stable.LogicalPath ?? artifact.LogicalPath,
                    artifact.Profile,
                    artifact.Bindings,
                    artifact.Fingerprint,
                    stableArtifact?.EntryIds ?? artifact.EntryIds);
            })
            .ToArray();
        return new GeneratedShaderModule(
            stableModule.Name,
            artifacts,
            stableModule.Entries,
            stableModule.RequiredFeatures,
            reboundContract);
    }

    private static void AssertPixelsNear(
        byte[] expectedFrame,
        byte[] actualFrame,
        (int X, int Y) firstProbe,
        (int X, int Y) secondProbe)
    {
        AssertPixelNear(
            MaterialShaderE2ETests.Pixel(expectedFrame, Size, firstProbe.X, firstProbe.Y),
            MaterialShaderE2ETests.Pixel(actualFrame, Size, firstProbe.X, firstProbe.Y));
        AssertPixelNear(
            MaterialShaderE2ETests.Pixel(expectedFrame, Size, secondProbe.X, secondProbe.Y),
            MaterialShaderE2ETests.Pixel(actualFrame, Size, secondProbe.X, secondProbe.Y));
    }

    private static void AssertPixelNear(
        (byte R, byte G, byte B, byte A) expected,
        (byte R, byte G, byte B, byte A) actual)
    {
        Assert.InRange(Math.Abs(expected.R - actual.R), 0, 2);
        Assert.InRange(Math.Abs(expected.G - actual.G), 0, 2);
        Assert.InRange(Math.Abs(expected.B - actual.B), 0, 2);
    }
}

[AibouShader("M4ReloadTintV1")]
[ShaderSurface("M4ReloadTint", ShaderSurfaceFamily.Standard)]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
internal static partial class M4ReloadTintV1Shader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = ApplyTint(input.BaseColor, input.Custom0);
        return output;
    }

    private static Float3 ApplyTint(Float3 color, Float4 tint) =>
        color * new Float3(tint.x, tint.y, tint.z);
}
[AibouShader("M4ReloadTintV2")]
[ShaderSurface("M4ReloadTint", ShaderSurfaceFamily.Standard)]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
internal static partial class M4ReloadTintV2Shader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = ApplyTint(input.BaseColor, input.Custom0);
        return output;
    }

    private static Float3 ApplyTint(Float3 color, Float4 tint) =>
        color * new Float3(tint.x, tint.y, tint.z) * 0.5f;
}

[AibouShader("M4ReloadTintIncompatibleLayout")]
[ShaderSurface("M4ReloadTint", ShaderSurfaceFamily.Standard, LayoutVersion = 2)]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
internal static partial class M4ReloadTintIncompatibleLayoutShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = ApplyTint(input.BaseColor, input.Custom0);
        return output;
    }

    private static Float3 ApplyTint(Float3 color, Float4 tint) =>
        color * new Float3(tint.x, tint.y, tint.z);
}
