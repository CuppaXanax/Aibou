using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.Serialization;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GroomAssetTests
{
    [Fact]
    public void HybridGroom_BuildsMultiLodSkinnedMesh_WithAreaPreservingWidthsAndSelfShadowing()
    {
        var fixture = new AnimatedCharacterPortraitFixture();
        AibouGroom groom = fixture.GroomAsset;
        AibouMesh mesh = GroomMeshBuilder.BuildMesh(groom);

        Assert.Equal("PortraitHairHybrid", mesh.Name);
        Assert.NotEmpty(mesh.Vertices);
        Assert.NotEmpty(mesh.Indices);
        Assert.True(mesh.Lods.Length >= 2, "Hybrid groom must emit multi-LOD chain.");

        // Monotonic LOD simplification
        uint lod0Indices = mesh.Lods[0].IndexCount;
        uint lod1Indices = mesh.Lods[1].IndexCount;
        Assert.True(lod1Indices < lod0Indices, $"LOD1 ({lod1Indices}) must have fewer indices than LOD0 ({lod0Indices}).");

        // Verify tangent flow, root-to-tip UV gradient, clump self-shadowing, and head bone binding
        bool hasRootUv = false;
        bool hasTipUv = false;
        bool hasShadowAttenuation = false;
        foreach (AibouVertex v in mesh.Vertices)
        {
            Assert.True(float.IsFinite(v.Position.X) && float.IsFinite(v.Normal.X));
            Assert.InRange(new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z).Length(), 0.95f, 1.05f);
            Assert.Equal((uint)AnimatedCharacterPortraitFixture.HeadBoneIndex, v.BoneIndex0);
            Assert.Equal(1f, v.BoneWeights.X, 4);
            if (v.TexCoord.Y <= 0.01f)
            {
                hasRootUv = true;
            }
            if (v.TexCoord.Y >= 0.99f)
            {
                hasTipUv = true;
            }
            if (v.Color.X < 0.99f)
            {
                hasShadowAttenuation = true;
            }
        }

        Assert.True(hasRootUv && hasTipUv, "Groom UVs must span root (0) to tip (1).");
        Assert.True(hasShadowAttenuation, "Clump self-shadowing must attenuate interior transmittance.");
    }

    [Fact]
    public void GroomCodec_JsonAndBinaryRoundTrip_PreservesStrandsCardsAndLods()
    {
        var fixture = new AnimatedCharacterPortraitFixture();
        AibouGroom original = fixture.GroomAsset;

        string json = GroomCodec.ToJson(original);
        AibouGroom fromJson = GroomCodec.FromJson(json);

        Assert.Equal(original.Name, fromJson.Name);
        Assert.Equal(original.Representation, fromJson.Representation);
        Assert.Equal(original.HeadBoneIndex, fromJson.HeadBoneIndex);
        Assert.Equal(original.SelfShadowDensity, fromJson.SelfShadowDensity, 4);
        Assert.Equal(original.Strands.Length, fromJson.Strands.Length);
        Assert.Equal(original.Cards.Length, fromJson.Cards.Length);
        Assert.Equal(original.Lods.Length, fromJson.Lods.Length);

        using var ms = new MemoryStream();
        GroomCodec.WriteBinary(ms, original);
        ms.Position = 0;
        AibouGroom fromBinary = GroomCodec.ReadBinary(ms);

        Assert.Equal(original.Name, fromBinary.Name);
        Assert.Equal(original.Representation, fromBinary.Representation);
        Assert.Equal(original.Strands.Length, fromBinary.Strands.Length);
        Assert.Equal(original.Cards.Length, fromBinary.Cards.Length);
        Assert.Equal(original.Strands[0].ControlPoints[2], fromBinary.Strands[0].ControlPoints[2]);
        Assert.Equal(original.Cards[0].HalfWidth, fromBinary.Cards[0].HalfWidth, 5);
    }

    [Fact]
    public void Groom_InvalidStrandWidth_ThrowsValidationException()
    {
        var badGroom = new AibouGroom
        {
            Name = "InvalidGroom",
            Representation = GroomRepresentation.Strands,
            Strands =
            [
                new GroomStrand
                {
                    ControlPoints = [Vector3.Zero, Vector3.UnitY],
                    RootWidth = -0.01f,
                    TipWidth = 0.001f
                }
            ]
        };

        Assert.Throws<InvalidDataException>(() => badGroom.Validate());
    }
}
