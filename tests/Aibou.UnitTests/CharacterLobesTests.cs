using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CharacterLobesTests
{
    private static readonly Float3 White = new(1.0f);
    private static readonly Float3 Black = new(0.0f);

    [Fact]
    public void SkinResponse_WrapsTerminatorAndAddsBackScatter()
    {
        Float3 normal = new(0.0f, 0.0f, 1.0f);
        Float3 view = normal;

        Float3 wrapped = CharacterLobes.SkinResponse(
            normal, view, new Float3(1.0f, 0.0f, 0.0f), White, Black, 0.5f, 0.0f, 1.0f);
        AssertVector(new Float3(1.0f / 3.0f), wrapped);

        Float3 backlit = CharacterLobes.SkinResponse(
            normal, view, -normal, Black, White, 0.5f, 0.75f, 1.0f);
        AssertVector(new Float3(0.5f), backlit);

        Float3 shadowed = CharacterLobes.SkinResponse(
            normal, view, normal, White, White, 0.5f, 1.0f, 0.0f);
        AssertVector(Black, shadowed);
    }

    [Fact]
    public void EyeResponse_ProducesCornealHighlightAndRoughnessBroadensIt()
    {
        Float3 normal = new(0.0f, 0.0f, 1.0f);
        Float3 light = new(0.6f, 0.0f, 0.8f);
        Float3 view = normal;

        Float3 smooth = CharacterLobes.EyeResponse(normal, view, light, Black, White, 0.0f);
        Float3 rough = CharacterLobes.EyeResponse(normal, view, light, Black, White, 1.0f);

        Assert.True(smooth.x > 0.0f);
        Assert.True(rough.x > smooth.x);
        Assert.InRange(rough.x, 0.0f, 1.0f);
    }

    [Fact]
    public void HairResponse_FollowsStrandDirectionAndRoughnessBroadensHighlight()
    {
        Float3 normal = new(0.0f, 0.0f, 1.0f);
        Float3 tangent = new(1.0f, 0.0f, 0.0f);
        float hZ = MathF.Sqrt(1.0f - 0.22f * 0.22f);
        Float3 onStrandLobe = new(0.22f, 0.0f, hZ);
        Float3 offStrandLobe = new(0.9f, 0.0f, MathF.Sqrt(1.0f - 0.9f * 0.9f));

        Float3 sharpPeak = CharacterLobes.HairResponse(
            normal, tangent, onStrandLobe, onStrandLobe, Black, White, 0.0f);
        Float3 sharpAway = CharacterLobes.HairResponse(
            normal, tangent, offStrandLobe, offStrandLobe, Black, White, 0.0f);
        Float3 roughAway = CharacterLobes.HairResponse(
            normal, tangent, offStrandLobe, offStrandLobe, Black, White, 1.0f);

        Assert.True(sharpPeak.x > sharpAway.x);
        Assert.True(roughAway.x > sharpAway.x);
        Assert.InRange(sharpPeak.x, 0.0f, 2.0f);
    }

    [Fact]
    public void StylizedRamp_InterpolatesBetweenColorsAndClampsItsEnds()
    {
        Float3 shadow = new(0.1f, 0.2f, 0.3f);
        Float3 light = new(0.9f, 0.8f, 0.7f);

        AssertVector(shadow, CharacterLobes.StylizedRamp(-1.0f, 0.0f, 0.2f, shadow, light));
        AssertVector(new Float3(0.5f), CharacterLobes.StylizedRamp(0.0f, 0.0f, 0.2f, shadow, light));
        AssertVector(light, CharacterLobes.StylizedRamp(1.0f, 0.0f, 0.2f, shadow, light));
    }

    [Fact]
    public void OutlineCoverage_PeaksAtSilhouetteAndFadesAcrossItsSoftEdge()
    {
        Float3 normal = new(0.0f, 0.0f, 1.0f);

        Assert.Equal(1.0f, CharacterLobes.OutlineCoverage(normal, new Float3(1.0f, 0.0f, 0.0f), 0.2f, 0.1f), 5);
        Assert.Equal(0.5f, CharacterLobes.OutlineCoverage(
            normal, new Float3(MathF.Sqrt(1.0f - 0.2f * 0.2f), 0.0f, 0.2f), 0.2f, 0.1f), 5);
        Assert.Equal(0.0f, CharacterLobes.OutlineCoverage(normal, normal, 0.2f, 0.1f), 5);
    }

    private static void AssertVector(Float3 expected, Float3 actual)
    {
        Assert.InRange(MathF.Abs(actual.x - expected.x), 0.0f, 1e-5f);
        Assert.InRange(MathF.Abs(actual.y - expected.y), 0.0f, 1e-5f);
        Assert.InRange(MathF.Abs(actual.z - expected.z), 0.0f, 1e-5f);
    }
}
