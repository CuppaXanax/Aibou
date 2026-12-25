using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Samples.Materials;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class MaterialSurfaceM3E2ETests
{
    [Fact]
    public void ClayTextureAndPerInstanceOverrides_UseOneSharedStandardProgram()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(options =>
        {
            // Select the SH path; the no-SH gradient is an unscaled constant fallback.
            options.EnableSky = true;
        });
        host.Start();

        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(ClayMaterialShader.Surface, ClayMaterialShader.Module);

        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero);
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 0.5f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        const int textureSize = 8;
        byte[] texels = new byte[textureSize * textureSize * 4];
        for (int y = 0; y < textureSize; y++)
        {
            for (int x = 0; x < textureSize; x++)
            {
                int offset = (y * textureSize + x) * 4;
                texels[offset] = x < textureSize / 2 ? (byte)255 : (byte)0;
                texels[offset + 1] = 0;
                texels[offset + 2] = x < textureSize / 2 ? (byte)0 : (byte)255;
                texels[offset + 3] = 255;
            }
        }

        AssetHandle<AibouTexture> detailTexture = content.RegisterTexture(new AibouTexture
        {
            Width = textureSize,
            Height = textureSize,
            RgbaPixels = texels,
            IsSrgb = false
        });
        var clay = new AibouMaterial
        {
            Name = "M3Clay",
            ShaderSurfaceContractId = ClayMaterialShader.Surface.ContractAssetId,
            ShaderSurfaceId = ClayMaterialShader.Surface.SurfaceId
        };
        clay.SetVector(MaterialParameterNames.BaseColor, Vector4.One);
        clay.SetVector(MaterialParameterNames.Custom0, new Vector4(1f, 1f, 1f, 0f));
        clay.SetScalar(MaterialParameterNames.Custom1, 1f);
        clay.SetScalar(MaterialParameterNames.Custom2, 0.5f);
        clay.SetTexture(MaterialParameterNames.Custom0, detailTexture);
        AssetHandle<AibouMaterial> clayHandle = content.RegisterMaterial(clay);
        AssetHandle<AibouMesh> quad = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 2.4f));

        uint textureProbeId = renderer.Scene.AddInstance(quad, clayHandle, Matrix4x4.Identity);
        host.RunFrames(3);
        byte[] textured = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        int warmedPipelineMisses = renderer.ShaderLibrary!.Pipelines.MissCount;
        var leftProbe = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(-0.6f, 0f, 0f), width, height);
        var rightProbe = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(0.6f, 0f, 0f), width, height);
        var leftTexture = MaterialShaderE2ETests.Pixel(textured, width, leftProbe.X, leftProbe.Y);
        var rightTexture = MaterialShaderE2ETests.Pixel(textured, width, rightProbe.X, rightProbe.Y);
        Assert.True(leftTexture.R > leftTexture.B + 20,
            $"The left triplanar texture probe should read red, got {leftTexture}.");
        Assert.True(rightTexture.B > rightTexture.R + 20,
            $"The right triplanar texture probe should read blue, got {rightTexture}.");
        renderer.Scene.RemoveInstance(textureProbeId);

        uint leftId = renderer.Scene.AddInstance(
            quad, clayHandle, Matrix4x4.CreateTranslation(-0.8f, 0f, 0f));
        uint rightId = renderer.Scene.AddInstance(
            quad, clayHandle, Matrix4x4.CreateTranslation(0.8f, 0f, 0f));
        Assert.True(renderer.Scene.SetMaterialCustomVector(
            leftId, MaterialParameterNames.Custom0, new Vector4(1f, 0.04f, 0.04f, 1f)));
        Assert.True(renderer.Scene.SetMaterialCustomVector(
            rightId, MaterialParameterNames.Custom0, new Vector4(0.04f, 0.04f, 1f, 1f)));
        host.RunFrames(3);

        Assert.Equal(warmedPipelineMisses, renderer.ShaderLibrary.Pipelines.MissCount);
        byte[] overridden = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out height);
        var leftCenter = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(-0.8f, 0f, 0f), width, height);
        var rightCenter = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(0.8f, 0f, 0f), width, height);
        var leftTint = MaterialShaderE2ETests.Pixel(overridden, width, leftCenter.X, leftCenter.Y);
        var rightTint = MaterialShaderE2ETests.Pixel(overridden, width, rightCenter.X, rightCenter.Y);
        Assert.True(leftTint.R > leftTint.B + 25, $"Left instance should use its red override: {leftTint}.");
        Assert.True(rightTint.B > rightTint.R + 25, $"Right instance should use its blue override: {rightTint}.");

        Assert.True(renderer.Scene.ClearMaterialCustomOverride(leftId, MaterialParameterNames.Custom0));
        host.RunFrames(2);
        byte[] cleared = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out height);
        var clearedLeft = MaterialShaderE2ETests.Pixel(cleared, width, leftCenter.X, leftCenter.Y);
        Assert.InRange(Math.Abs(clearedLeft.R - clearedLeft.B), 0, 20);
        Assert.Equal(warmedPipelineMisses, renderer.ShaderLibrary.Pipelines.MissCount);
    }

    [Fact]
    public void ClayAndEnamelRespondToDirectionalAndLocalLights_KeepIndirectAndReceiveShadows()
    {
        using IAibouHost host = MaterialShaderE2ETests.CreateWarpHost(options =>
        {
            options.EnableSky = true;
        });
        host.Start();

        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.Materials!.RegisterSurface(ClayMaterialShader.Surface, ClayMaterialShader.Module);
        renderer.Materials.RegisterSurface(EnamelMaterialShader.Surface, EnamelMaterialShader.Module);

        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(
            new Vector3(0.7f, 0f, 5f), new Vector3(0.7f, 0f, 0f));
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 2f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var clay = new AibouMaterial
        {
            Name = "M3ClayLighting",
            ShaderSurfaceContractId = ClayMaterialShader.Surface.ContractAssetId,
            ShaderSurfaceId = ClayMaterialShader.Surface.SurfaceId
        };
        clay.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.82f, 0.68f, 0.52f, 1f));
        clay.SetVector(MaterialParameterNames.Custom0, new Vector4(1f, 1f, 1f, 0f));
        clay.SetScalar(MaterialParameterNames.Custom1, 0f);
        var enamel = new AibouMaterial
        {
            Name = "M3Enamel",
            ShaderSurfaceContractId = EnamelMaterialShader.Surface.ContractAssetId,
            ShaderSurfaceId = EnamelMaterialShader.Surface.SurfaceId
        };
        enamel.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.78f, 0.42f, 0.2f, 1f));
        enamel.SetVector(MaterialParameterNames.Custom0, new Vector4(1f, 1f, 1f, 0f));

        AssetHandle<AibouMaterial> clayHandle = content.RegisterMaterial(clay);
        AssetHandle<AibouMaterial> enamelHandle = content.RegisterMaterial(enamel);
        AssetHandle<AibouMesh> clayMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 2.4f));
        AssetHandle<AibouMesh> enamelMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(1.2f, 1.4f));
        uint clayInstance = renderer.Scene.AddInstance(clayMesh, clayHandle, Matrix4x4.Identity);
        uint enamelInstance = renderer.Scene.AddInstance(
            enamelMesh, enamelHandle, Matrix4x4.CreateTranslation(2f, 0f, 0f));

        var clayCenter = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, Vector3.Zero, MaterialShaderE2ETests.Size, MaterialShaderE2ETests.Size);
        var enamelCenter = MaterialShaderE2ETests.ProjectWorldToPixel(
            renderer.Scene.Camera, new Vector3(2f, 0f, 0f),
            MaterialShaderE2ETests.Size, MaterialShaderE2ETests.Size);
        (byte R, byte G, byte B, byte A) SampleAt(byte[] rgba, (int X, int Y) pixel) =>
            MaterialShaderE2ETests.Pixel(rgba, MaterialShaderE2ETests.Size, pixel.X, pixel.Y);
        float ClayLuma(byte[] rgba) => MaterialShaderE2ETests.Luma(SampleAt(rgba, clayCenter));
        float EnamelLuma(byte[] rgba) => MaterialShaderE2ETests.Luma(SampleAt(rgba, enamelCenter));

        host.RunFrames(3);
        byte[] directional = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        renderer.Scene.SunLight.Direction = Vector3.UnitZ;
        host.RunFrames(2);
        byte[] awayFromDirectional = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.True(ClayLuma(directional) > ClayLuma(awayFromDirectional) + 8f,
            "Clay must respond to a moved directional light.");
        Assert.True(EnamelLuma(directional) > EnamelLuma(awayFromDirectional) + 8f,
            "Enamel must respond to a moved directional light.");

        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.PointLights[0] = PointLight.Create(
            new Vector3(0f, 0f, 1.5f), 5f, Vector3.One, 10f);
        renderer.Scene.PointLightCount = 1;
        host.RunFrames(2);
        byte[] localNearClay = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        renderer.Scene.PointLights[0] = PointLight.Create(
            new Vector3(2f, 0f, 1.5f), 5f, Vector3.One, 10f);
        host.RunFrames(2);
        byte[] localNearEnamel = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.True(ClayLuma(localNearClay) > ClayLuma(localNearEnamel) + 5f,
            "Moving a local light away from Clay must reduce its response.");
        Assert.True(EnamelLuma(localNearEnamel) > EnamelLuma(localNearClay) + 5f,
            "Moving a local light toward Enamel must increase its response.");

        renderer.Scene.PointLightCount = 0;
        renderer.Scene.SunLight.Direction = Vector3.UnitZ;
        // Keep the sky SH bake energized while the +Z receiver faces away from direct sunlight.
        renderer.Scene.SunLight.Intensity = 2f;
        renderer.Scene.Sky.SkyIntensity = 1f;
        renderer.Scene.Sky.IblIntensity = 1f;
        host.RunFrames(2);
        byte[] indirectOnly = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        host.RunFrames(2);
        byte[] noIndirect = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
        Assert.True(ClayLuma(indirectOnly) > ClayLuma(noIndirect) + 5f,
            "Clay must retain renderer-owned indirect lighting when direct lights are absent.");
        Assert.True(EnamelLuma(indirectOnly) > EnamelLuma(noIndirect) + 5f,
            "Enamel must retain renderer-owned indirect lighting when direct lights are absent.");

        renderer.Scene.SunLight.Intensity = 2f;
        renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-1f, 0f, -1f));
        renderer.Scene.SunLight.CastsShadows = true;
        renderer.Scene.RemoveInstance(clayInstance);
        renderer.Scene.RemoveInstance(enamelInstance);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        AssetHandle<AibouMaterial> blockerMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = "M3ShadowBlocker",
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        AssetHandle<AibouMesh> blockerMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.22f, 0.22f));
        void AssertShadowed(AssetHandle<AibouMaterial> receiverMaterial)
        {
            uint receiver = renderer.Scene.AddInstance(clayMesh, receiverMaterial, Matrix4x4.Identity);
            host.RunFrames(3);
            byte[] clearFrame = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
            var probe = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera, new Vector3(-0.55f, 0.55f, 0f), width, height);
            float clearLuma = MaterialShaderE2ETests.Luma(
                MaterialShaderE2ETests.Pixel(clearFrame, width, probe.X, probe.Y));

            uint blocker = renderer.Scene.AddInstance(
                blockerMesh, blockerMaterial, Matrix4x4.CreateTranslation(0.25f, 0.55f, 0.8f));
            host.RunFrames(3);
            byte[] shadowedFrame = MaterialShaderE2ETests.ReadBackbuffer(host, out _, out _);
            float shadowedLuma = MaterialShaderE2ETests.Luma(
                MaterialShaderE2ETests.Pixel(shadowedFrame, width, probe.X, probe.Y));
            renderer.Scene.RemoveInstance(blocker);
            renderer.Scene.RemoveInstance(receiver);
            Assert.True(shadowedLuma < clearLuma - 5f,
                $"The engine shadow factor must attenuate the direct response: clear={clearLuma:F1}, shadow={shadowedLuma:F1}.");
        }

        AssertShadowed(clayHandle);
        AssertShadowed(enamelHandle);
    }
}
