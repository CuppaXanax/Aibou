using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI.Materials;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MaterialSurfaceLayoutTests
{
    [Fact]
    public void SurfaceTemplate_InitializesDeclaredCustomRowsWithoutSharingInstanceOverrides()
    {
        Guid surfaceId = Guid.NewGuid();
        Guid contractId = Guid.NewGuid();
        var descriptor = new ShaderSurfaceDescriptor(
            surfaceId.ToString("D"),
            "Paint",
            programIds: null,
            family: ShaderSurfaceFamily.Standard,
            passes: null,
            hasEvaluator: false,
            maxDisplacement: 0,
            hasCoverage: false,
            hasLightEvaluator: false,
            layoutVersion: 3,
            parameters:
            [
                new ShaderSurfaceParameterDescriptor("Tint", 0, true, 0.2f, 0.4f, 0.6f, 1f),
                new ShaderSurfaceParameterDescriptor("FinishRoughness", 1, false, 0.75f, 0f, 0f, 0f)
            ]);
        var shader = new ShaderAsset(1, "Game/Paint", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        var template = MaterialTemplate.From(
            new ShaderSurfaceReference(contractId, surfaceId),
            new SurfaceResolver(shader, descriptor));

        Assert.Equal(3, template.SurfaceLayoutVersion);
        Assert.True(template.TryGetParameterId("Tint", out MaterialParamId tint));
        Assert.Equal(MaterialParamKind.CustomVector, tint.Kind);
        Assert.True(template.TryGetParameterId("FinishRoughness", out MaterialParamId roughness));
        Assert.Equal(MaterialParamKind.CustomScalar, roughness.Kind);
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), template.DefaultCustomData[0]);
        Assert.Equal(new Vector4(0.75f, 0f, 0f, 0f), template.DefaultCustomData[1]);

        var first = new MaterialInstance(template);
        first.SetColor(tint, new Vector4(1f, 0f, 0f, 1f));
        first.SetScalar(roughness, 0.1f);
        var second = new MaterialInstance(template);

        Assert.Equal(new Vector4(1f, 0f, 0f, 1f), first.CustomData[0]);
        Assert.Equal(0.1f, first.CustomData[1].X);
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.6f, 1f), second.CustomData[0]);
        Assert.Equal(new Vector4(0.75f, 0f, 0f, 0f), second.CustomData[1]);
    }

    [Fact]
    public void SurfaceTemplate_RejectsBuiltInParameterNameCollisions()
    {
        Guid surfaceId = Guid.NewGuid();
        Guid contractId = Guid.NewGuid();
        var descriptor = new ShaderSurfaceDescriptor(
            surfaceId.ToString("D"),
            "Paint",
            programIds: null,
            family: ShaderSurfaceFamily.Standard,
            passes: null,
            hasEvaluator: false,
            maxDisplacement: 0,
            hasCoverage: false,
            hasLightEvaluator: false,
            layoutVersion: 1,
            parameters: [new ShaderSurfaceParameterDescriptor("roughness", 0, false, 0.5f, 0f, 0f, 0f)]);
        var shader = new ShaderAsset(1, "Game/Paint", ShaderFeatureFlags.None, ShadingModelId.Unlit);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            MaterialTemplate.From(
                new ShaderSurfaceReference(contractId, surfaceId),
                new SurfaceResolver(shader, descriptor)));

        Assert.Contains("surface-specific name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MaterialSurfaceLayoutVersion_RoundTripsAndLegacyDefaultsToOne()
    {
        MaterialAssetDto legacyDto = JsonSerializer.Deserialize(
            """{"version":1,"surface":{"contractId":"7a1bde49-1a9c-4f78-9b11-1196772532b7","surfaceId":"aa8a5039-8f04-4e77-9c2c-b3142ac88d78"}}""",
            MaterialJsonContext.Default.MaterialAssetDto)!;
        MaterialAssetValidator.Validate(legacyDto);
        Assert.Equal(1, MaterialAssetValidator.ToMaterial(legacyDto, "Legacy").ShaderSurfaceLayoutVersion);

        MaterialAssetDto currentDto = JsonSerializer.Deserialize(
            """{"version":1,"surface":{"contractId":"7a1bde49-1a9c-4f78-9b11-1196772532b7","surfaceId":"aa8a5039-8f04-4e77-9c2c-b3142ac88d78","layoutVersion":5}}""",
            MaterialJsonContext.Default.MaterialAssetDto)!;
        MaterialAssetValidator.Validate(currentDto);
        AibouMaterial authored = MaterialAssetValidator.ToMaterial(currentDto, "Current");
        Assert.Equal(5, authored.ShaderSurfaceLayoutVersion);
        using (JsonDocument serialized = JsonDocument.Parse(
                   JsonSerializer.Serialize(currentDto, MaterialJsonContext.Default.MaterialAssetDto)))
        {
            Assert.Equal(
                5,
                serialized.RootElement.GetProperty("surface").GetProperty("layoutVersion").GetInt32());
        }
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(JsonSerializer.Deserialize(
            """{"version":1,"surface":{"contractId":"7a1bde49-1a9c-4f78-9b11-1196772532b7","surfaceId":"aa8a5039-8f04-4e77-9c2c-b3142ac88d78","layoutVersion":0}}""",
            MaterialJsonContext.Default.MaterialAssetDto)!));

        using var stream = new MemoryStream();
        AibouBinaryCodec.WriteMaterial(stream, authored);
        stream.Position = 0;
        AibouMaterial binaryCopy = AibouBinaryCodec.ReadMaterial(stream);
        Assert.Equal(5, binaryCopy.ShaderSurfaceLayoutVersion);
    }

    [Fact]
    public void BinaryMaterial_ReadsV3SurfaceIdsWithDefaultLayoutVersion()
    {
        Guid contractId = Guid.NewGuid();
        Guid surfaceId = Guid.NewGuid();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x55424941u);
            writer.Write((ushort)3);
            writer.Write((byte)3);
            writer.Write("LegacySurface");
            writer.Write((int)MaterialShadingModel.Custom);
            writer.Write(false);
            writer.Write(true);
            writer.Write(contractId.ToByteArray());
            writer.Write(surfaceId.ToByteArray());
            writer.Write((int)MaterialBlendMode.Opaque);
            writer.Write(false);
            writer.Write(false);
            writer.Write(0f);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
        }

        stream.Position = 0;
        AibouMaterial legacy = AibouBinaryCodec.ReadMaterial(stream);

        Assert.Equal(contractId, legacy.ShaderSurfaceContractId);
        Assert.Equal(surfaceId, legacy.ShaderSurfaceId);
        Assert.Equal(1, legacy.ShaderSurfaceLayoutVersion);
    }

    [Fact]
    public void BinaryMaterial_RejectsNonpositiveSurfaceLayoutVersion()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x55424941u);
            writer.Write((ushort)4);
            writer.Write((byte)3);
            writer.Write("InvalidLayout");
            writer.Write((int)MaterialShadingModel.Custom);
            writer.Write(false);
            writer.Write(false);
            writer.Write(0);
            writer.Write((int)MaterialBlendMode.Opaque);
            writer.Write(false);
            writer.Write(false);
            writer.Write(0f);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
        }

        stream.Position = 0;
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => AibouBinaryCodec.ReadMaterial(stream));
        Assert.Contains("surface.layoutVersion", error.Message, StringComparison.Ordinal);
    }

    private sealed class SurfaceResolver(ShaderAsset shader, ShaderSurfaceDescriptor descriptor) : IShaderSurfaceResolver
    {
        public ShaderAsset ResolveSurface(ShaderSurfaceReference surface) => shader;
        public ShaderSurfaceDescriptor ResolveSurfaceDescriptor(ShaderSurfaceReference surface) => descriptor;
    }
}
