using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Materials;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalMaterialTests
{
    private static readonly Float3 N = new(0f, 0f, 1f);
    private static readonly Float3 T = new(1f, 0f, 0f);

    [Fact]
    public void LayeredAsset_RoundTripsThroughRegistryLiveEditsAndObjectUpload()
    {
        var asset = new AibouMaterial { Name = "Varnished silk" };
        PhysicalMaterialProfile profile = PhysicalMaterialProfile.Default with
        {
            Coat = 0.4f, CoatRoughness = 0.27f, CoatIor = 1.65f, Anisotropy = -0.72f,
            Rotation = 0.2f, Sheen = 0.65f, SheenColor = new Vector3(0.9f, 0.2f, 0.3f),
            Transmission = 0.18f, Absorption = new Vector3(1f, 4f, 8f), Iridescence = 0.7f, FilmIor = 1.3f
        };
        profile.ApplyTo(asset, 0.75f);
        asset.SetScalar(MaterialParameterNames.PrincipledFilmNm, 715f);
        var dto = new MaterialAssetDto
        {
            Name = asset.Name, Template = "Aibou/Standard", Scalars = asset.Scalars,
            Vectors = asset.Vectors.ToDictionary(k => k.Key, k => new[] { k.Value.X, k.Value.Y, k.Value.Z, k.Value.W })
        };
        MaterialAssetValidator.Validate(dto);
        AibouMaterial restored = MaterialAssetValidator.ToMaterial(dto, "Fallback");
        Assert.Equal(profile, PhysicalMaterialProfile.FromMaterial(restored));
        var mask = new AssetHandle<AibouTexture>(7);
        restored.SetTexture(MaterialParameterNames.Custom0, mask);
        using var device = new MaterialShaderTests.CountingFakeRHIDevice();
        var registry = new MaterialRegistry(new ShaderLibrary(device, new MaterialShaderTests.FakeShaderCompiler(),
            graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter()));
        var instance = registry.Resolve(new AssetHandle<AibouMaterial>(1), restored);
        Assert.Equal(mask, instance.GetAssetTexture(MaterialTextureSlot.Custom0));
        Assert.Equal(CharacterSurfaceKind.Layered, instance.PrincipledMode);
        Assert.Equal(profile, instance.PhysicalProfile);
        Assert.Equal(715f, instance.BuildTransportDescriptor().FilmNm);
        ulong before = instance.Version;
        instance.PhysicalProfile = profile with { Rotation = float.NaN, Transmission = 5f };
        Assert.Equal(before + 1, instance.Version);
        ObjectExtraBlock block = default;
        FrameObjectUploader.PackCharacterPbrObjectData(ref block, instance, default);
        Assert.Equal(new Vector4(0f, 1f, 0.7f, 0.65f), block.DepthRimParams);
        Assert.Equal(new Vector4(0.4f, 0.27f, 1.65f, -0.72f), block.ToonSubsurfaceParams);
        Assert.Equal(new Vector4(profile.Absorption, 1.3f), block.ToonSubsurfaceColor);
        Assert.Equal(new Vector4(profile.SheenColor, 0.55f), block.FaceLightDirection);
        dto.Scalars[MaterialParameterNames.PhysicalAnisotropy] = 1.1f;
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(dto));
        dto.Scalars[MaterialParameterNames.PhysicalAnisotropy] = 0f;
        dto.Vectors[MaterialParameterNames.PhysicalAbsorption][1] = -0.1f;
        Assert.Throws<InvalidDataException>(() => MaterialAssetValidator.Validate(dto));
    }

    [Fact]
    public void MaskChannelsAndRotation_ControlIndependentResponses()
    {
        Float3 light = new(0.6f, 0f, 0.8f);
        Float3 substrate = new(0.2f);
        Float3 Shade(Float4 mask, float rotation = 0f, float anisotropy = 0f) =>
            PrincipledLobes.LayeredResponse(N, T, N, light, new Float3(0.7f), 0.25f, 0.38f,
                new Float4(1f, 1f, 490f, -11f), new Float4(1f, 2f, 3f, 1.7f),
                new Float4(0.8f, 0.3f, 1.6f, anisotropy), new Float4(rotation, 0.7f, 1f, 0.9f),
                new Float4(1f, 0.2f, 0.1f, 0.6f), mask, substrate);
        Assert.Equal(substrate, Shade(default));
        Assert.True(Shade(new Float4(1f, 0f, 0f, 0f)).x < substrate.x);
        Assert.True(Shade(new Float4(0f, 1f, 0f, 0f)).x < substrate.x);
        Assert.True(Shade(new Float4(0f, 0f, 1f, 0f)).x < substrate.x);
        Float3 film = Shade(new Float4(0f, 0f, 0f, 1f));
        Assert.True(MathF.Abs(film.x - film.z) > 0.001f);
        Float3 along = Shade(default, 0f, 0.9f);
        Float3 across = Shade(default, MathF.PI / 2f, 0.9f);
        Assert.True(along.x > across.x + 0.01f);
        Assert.Equal(across.x, Shade(default, 0f, -0.9f).x, 5);
    }

    [Fact]
    public void PackedReference_TransmitsWithBeerLambertAndMatchesSamplingPdf()
    {
        var asset = new AibouMaterial { Name = "Amber" };
        var sheet = PhysicalMaterialProfile.Default with
        {
            Transmission = 1f, Absorption = new Vector3(0f, 1f, 2f)
        };
        sheet.ApplyTo(asset);
        asset.SetScalar(MaterialParameterNames.PrincipledThickness, 0.5f);
        var material = new PathMaterial(1, Vector3.One) { CharacterSurface = CharacterSurfaceTransportDescriptor.FromMaterial(asset) };
        Float4 packed = PathTrianglePacking.PackCharacterData(material.CharacterSurface);
        Float3 white = new(1f);
        Float3 outgoing = CharacterPathBsdf.Sample(N, N, white, material, 0.5f, 0.36f, 0.3f);
        Assert.Equal(-0.8f, outgoing.z, 5);
        Float4 value = CharacterPathBsdf.Evaluate(N, N, outgoing, white, material);
        Assert.Equal(0.75f * 0.8f / MathF.PI, value.w, 5);
        Assert.InRange(value.y / value.x, 0.59f, 0.62f);
        Assert.InRange(value.z / value.x, 0.35f, 0.38f);
        Float4 reflected = PathBsdf.EvaluateCharacter(N, N, N, white, 0f, 0.5f, packed);
        Assert.Equal(0.25f * PathBsdf.Evaluate(N, N, N, white, 0f, 0.5f).w, reflected.w, 5);
        Assert.True(reflected.x > 0f);
    }

    [Fact]
    public void StandardForward_CompilesLayeredShaderOffline()
    {
        using var device = new MaterialShaderTests.CountingFakeRHIDevice();
        string cache = Path.Combine(AppContext.BaseDirectory, "physical-material-shaders");
        try
        {
            void Compile(IShaderCompiler compiler)
            {
                var library = new ShaderLibrary(device, compiler, graphEmitter: ShaderGraphTestEmitters.CreateHlslEmitter());
                ShaderAsset asset = library.FindByName(ShaderLibrary.StandardTemplateName)!;
                var key = new ShaderVariantKey(asset.Id, ShaderPassId.ForwardMain, ShaderStage.Pixel, default);
                Assert.NotEmpty(library.VariantCache.GetOrCompile(key));
            }
            if (OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                Compile(new DxcShaderCompiler(cacheDirectory: Path.Combine(cache, "dxil")));
            }
            Compile(new SpirvDxcShaderCompiler(cacheDirectory: Path.Combine(cache, "spirv")));
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }
}
