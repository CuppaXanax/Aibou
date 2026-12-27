using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Rendering.Shaders.Passes;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ClusteredLightingTests
{
    [Fact]
    public void SimplePointVariant_RequiresAllLightsToBeSimple()
    {
        var point = new LocalLightGpuData { ColorAndIntensity = Vector4.One, SpotAngles = -Vector4.UnitZ };
        Assert.True(FrameObjectUploader.HasOnlySimplePoints([point, point]));
        foreach (var special in new[]
        {
            point with { DirectionAndType = Vector4.UnitW },
            point with { DirectionAndType = Vector4.UnitW * 2f },
            point with { SpotAngles = Vector4.Zero },
            point with { Controls = Vector4.UnitX },
            point with { Controls = Vector4.UnitZ },
            point with { ColorAndIntensity = -Vector4.One }
        })
        {
            Assert.False(FrameObjectUploader.HasOnlySimplePoints([point, special, point]));
            Assert.False(FrameObjectUploader.HasOnlySimplePoints([special, point]));
            Assert.False(FrameObjectUploader.HasOnlySimplePoints([point, special]));
        }
    }

    [Fact]
    public void ClusterMath_SliceBoundaries_AndMonotonicity()
    {
        ClusterMath.ComputeZParams(0.1f, 500f, 200f, out float near, out float far, out float scale, out float bias);
        Assert.Equal(0.1f, near, 5);
        Assert.Equal(200f, far, 5);

        Assert.Equal(0u, ClusterMath.ComputeSlice(0.01f, near, scale, bias));
        Assert.Equal(0u, ClusterMath.ComputeSlice(near, near, scale, bias));
        Assert.Equal(ClusterMath.GridZ - 1u, ClusterMath.ComputeSlice(far, near, scale, bias));
        Assert.Equal(ClusterMath.GridZ - 1u, ClusterMath.ComputeSlice(999f, near, scale, bias));

        uint prevSlice = 0;
        for (int i = 0; i <= 1000; i++)
        {
            float t = i / 1000f;
            float z = near * MathF.Pow(far / near, t);
            uint slice = ClusterMath.ComputeSlice(z, near, scale, bias);
            Assert.InRange(slice, 0u, ClusterMath.GridZ - 1u);
            Assert.True(slice >= prevSlice, $"Slice decreased at z={z}: {slice} < {prevSlice}");
            prevSlice = slice;
        }

        for (uint tz = 0; tz < ClusterMath.GridZ; tz++)
        {
            ClusterMath.ComputeSliceBounds(tz, near, far, out float sNear, out float sFar);
            Assert.True(sFar > sNear);
            float mid = MathF.Sqrt(sNear * sFar);
            Assert.Equal(tz, ClusterMath.ComputeSlice(mid, near, scale, bias));
        }

        Assert.Equal(3456u, ClusterMath.TotalClusters);
        Assert.Equal(2u, ClusterMath.PackedLightIndicesPerWord);
        Assert.Equal(512u, ClusterMath.PackedLightIndexWordsPerCluster);
        Assert.Equal(7_077_888UL, ClusterMath.PackedClusterLightIndexBufferBytes);
        Assert.Equal(0u, ClusterMath.FlattenIndex(0, 0, 0));
        Assert.Equal(3455u, ClusterMath.FlattenIndex(15, 8, 23));
    }

    [Fact]
    public void PackedClusterLightIndices_GeneratedHlslAndWgslExposeVariableLengthRead()
    {
        foreach (ShaderLanguage language in new[] { ShaderLanguage.Hlsl, ShaderLanguage.Wgsl })
        {
            GeneratedShaderArtifact cull = Assert.IsType<GeneratedShaderArtifact>(
                ClusterCullShader.Module.GetArtifact(language));
            GeneratedShaderArtifact lighting = Assert.IsType<GeneratedShaderArtifact>(
                LocalLightsModule.Module.GetArtifact(language));

            Assert.Contains("ClusterLightIndicesUav", cull.Source, StringComparison.Ordinal);
            Assert.Contains("ReadPackedLightIndex", lighting.Source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void StructLayouts_MatchClusteredLightingSpec()
    {
        Assert.Equal(768, Unsafe.SizeOf<LightingConstantBlock>());
        Assert.Equal(80, Unsafe.SizeOf<LocalLightGpuData>());
        Assert.Equal(96, Unsafe.SizeOf<LocalShadowGpuData>());
        Assert.Equal(688, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterZParams)));
        Assert.Equal(704, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterDims)));
        Assert.Equal(720, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.ClusterBuffers)));
        Assert.Equal(736, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.LocalShadowParams)));
        Assert.Equal(752, (int)Marshal.OffsetOf<LightingConstantBlock>(nameof(LightingConstantBlock.LocalShadowTex)));
        Assert.Equal(1024, RenderScene.MaxLocalLights);
    }

    [Fact]
    public void LightingFrameBuilder_Packs1024Lights_PointsFirstThenSpots()
    {
        var scene = new RenderScene();
        scene.Camera.Position = new Vector3(0f, 0f, 5f);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.UpdateMatrices(0, enableJitter: false);

        for (int i = 0; i < 600; i++)
        {
            scene.PointLights[scene.PointLightCount++] = new PointLight
            {
                Position = new Vector3(i, 0f, 0f),
                Color = Vector3.UnitX,
                Intensity = 1f,
                Range = 5f
            };
        }

        for (int i = 0; i < 600; i++)
        {
            scene.SpotLights[scene.SpotLightCount++] = new SpotLight
            {
                Position = new Vector3(0f, i, 0f),
                Direction = -Vector3.UnitY,
                Color = Vector3.UnitY,
                Intensity = 2f,
                Range = 10f,
                InnerCosAngle = 0.9f,
                OuterCosAngle = 0.7f
            };
        }

        var builder = new LightingFrameBuilder();
        var options = new RendererOptions();
        LightingConstantBlock block = default;
        Assert.Throws<InvalidOperationException>(scene.ValidateFrameCapacities);
        Assert.Throws<InvalidOperationException>(() => builder.Build(scene, options, ref block));
        scene.SpotLightCount = RenderScene.MaxLocalLights - scene.PointLightCount;
        scene.ValidateFrameCapacities();
        builder.Build(scene, options, ref block);

        Assert.Equal(1024, builder.LocalLightCount);
        Assert.Equal(1024u, block.ClusterDims.W);

        // First 600 entries are point lights (DirectionAndType.W == 0)
        Assert.Equal(0f, builder.LocalLightStaging[0].DirectionAndType.W);
        Assert.Equal(599f, builder.LocalLightStaging[599].PositionAndRange.X);
        Assert.Equal(0f, builder.LocalLightStaging[599].DirectionAndType.W);

        // Next 424 entries are spot lights (DirectionAndType.W == 1).
        Assert.Equal(1f, builder.LocalLightStaging[600].DirectionAndType.W);
        Assert.Equal(0f, builder.LocalLightStaging[600].PositionAndRange.Y);
        Assert.Equal(1f, builder.LocalLightStaging[1023].DirectionAndType.W);
        Assert.Equal(423f, builder.LocalLightStaging[1023].PositionAndRange.Y);
    }

    [Fact]
    public void LightingFrameBuilder_SelectsTopNShadowedSpots_Deterministically()
    {
        var scene = new RenderScene();
        scene.Camera.Position = new Vector3(0f, 0f, 10f);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.NearPlane = 0.1f;
        scene.Camera.FarPlane = 100f;
        scene.Camera.UpdateMatrices(0, enableJitter: false);

        // Spot 0: CastShadows=false (must be ignored)
        scene.SpotLights[scene.SpotLightCount++] = new SpotLight
        {
            Position = new Vector3(0f, 0f, 5f),
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 100f,
            Range = 20f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.7f,
            CastShadows = false
        };

        // Spot 1: Behind camera / out of frustum (must be ignored)
        scene.SpotLights[scene.SpotLightCount++] = new SpotLight
        {
            Position = new Vector3(0f, 0f, 50f),
            Direction = Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 100f,
            Range = 5f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.7f,
            CastShadows = true
        };

        // Spot 2 & Spot 3: Identical score -> tie-broken by index (Spot 2 before Spot 3)
        scene.SpotLights[scene.SpotLightCount++] = new SpotLight
        {
            Position = new Vector3(-1f, 0f, 0f),
            Direction = -Vector3.UnitY,
            Color = Vector3.One,
            Intensity = 10f,
            Range = 10f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.7f,
            CastShadows = true,
            ShadowBias = 0.002f
        };
        scene.SpotLights[scene.SpotLightCount++] = new SpotLight
        {
            Position = new Vector3(1f, 0f, 0f),
            Direction = -Vector3.UnitY,
            Color = Vector3.One,
            Intensity = 10f,
            Range = 10f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.7f,
            CastShadows = true,
            ShadowBias = 0.003f
        };

        // Spot 4: Highest score -> must win slot 0
        scene.SpotLights[scene.SpotLightCount++] = new SpotLight
        {
            Position = new Vector3(0f, 0f, 2f),
            Direction = -Vector3.UnitY,
            Color = Vector3.One,
            Intensity = 50f,
            Range = 15f,
            InnerCosAngle = 0.9f,
            OuterCosAngle = 0.7f,
            CastShadows = true
        };

        var builder = new LightingFrameBuilder();
        var options = new RendererOptions { MaxShadowedSpotLights = 2 };
        LightingConstantBlock block = default;
        builder.Build(scene, options, ref block);

        Assert.Equal(2, builder.ActiveLocalShadowCount);
        Assert.Equal(2f, block.LocalShadowParams.W);
        Assert.Equal(-1f, builder.LocalLightStaging[0].SpotAngles.Z);
        Assert.Equal(-1f, builder.LocalLightStaging[1].SpotAngles.Z);
        Assert.Equal(1f, builder.LocalLightStaging[2].SpotAngles.Z); // tie-break winner gets slot 1
        Assert.Equal(-1f, builder.LocalLightStaging[3].SpotAngles.Z); // displaced by cap=2
        Assert.Equal(0f, builder.LocalLightStaging[4].SpotAngles.Z); // highest score gets slot 0
        Assert.Equal(0.002f, builder.LocalLightStaging[2].SpotAngles.W);

        // Verify 4x4 atlas tile rect for slot 0 and slot 1
        Assert.Equal(new Vector4(0f, 0f, 0.25f, 0.25f), builder.LocalShadowStaging[0].AtlasRect);
        Assert.Equal(new Vector4(0.25f, 0f, 0.25f, 0.25f), builder.LocalShadowStaging[1].AtlasRect);

        // Verify linear depth & world-unit bias parameters and atlas size normalization
        Assert.True(builder.LocalShadowStaging[0].DepthParams.X > 0f);
        Assert.Equal(15f, builder.LocalShadowStaging[0].DepthParams.Y, 5);
        Assert.True(builder.LocalShadowStaging[0].DepthParams.Z > 0f);
        Assert.Equal(0.005f, builder.LocalShadowStaging[0].DepthParams.W, 5);
        Assert.Equal(0.002f, builder.LocalShadowStaging[1].DepthParams.W, 5);
        Assert.Equal(64u, ClusterMath.NormalizeLocalShadowAtlasSize(12u));
        Assert.Equal(500u, ClusterMath.NormalizeLocalShadowAtlasSize(503u));
    }
}
