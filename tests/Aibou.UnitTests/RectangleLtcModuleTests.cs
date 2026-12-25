using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RectangleLtcModuleTests
{
    private const float Pi = 3.14159265f;

    [Fact]
    public void CosinePolygonIntegral_MatchesIndependentAreaIntegrationAcrossHorizon()
    {
        Float3 worldPos = new(0.0f, 0.0f, 0.0f);
        Float3 center = new(0.0f, 0.0f, 2.0f);
        Float3 tangent = new(1.0f, 0.0f, 0.0f);
        Float3 bitangent = new(0.0f, 1.0f, 0.0f);
        Float3 normal = Normalize(new Float3(0.0f, 0.8f, -0.6f));
        float width = 5.0f;
        float height = 4.0f;
        Float3 halfWidth = tangent * (width * 0.5f);
        Float3 halfHeight = bitangent * (height * 0.5f);
        Float3 d0 = Normalize(center - halfWidth - halfHeight - worldPos);
        Float3 d1 = Normalize(center + halfWidth - halfHeight - worldPos);
        Float3 d2 = Normalize(center + halfWidth + halfHeight - worldPos);
        Float3 d3 = Normalize(center - halfWidth + halfHeight - worldPos);

        float analytic = RectangleLtcModule.EvaluateCosinePolygon(d0, d1, d2, d3, normal);
        float numeric = IntegrateRectangleCosine(worldPos, center, tangent, bitangent, width, height, normal, 400);

        Assert.InRange(analytic, 0.0f, Pi);
        Assert.InRange(MathF.Abs(analytic - numeric), 0.0f, 0.00008f);
    }

    [Fact]
    public void EvaluateRectangleLtc_UsesPatchSolidAngleAndNitsWithoutInverseSquareFalloff()
    {
        BindingsModule.LocalLightData light = CreateLight(type: 6.0f, width: 2.0f, height: 2.0f);
        Float3 baseColor = new(0.8f, 0.4f, 0.2f);
        Float3 normal = new(0.0f, 0.0f, 1.0f);
        Float3 center = light.PositionAndRange.xyz;
        Float3 halfWidth = new(1.0f, 0.0f, 0.0f);
        Float3 halfHeight = new(0.0f, 1.0f, 0.0f);
        Float3 d0 = Normalize(center - halfWidth - halfHeight);
        Float3 d1 = Normalize(center + halfWidth - halfHeight);
        Float3 d2 = Normalize(center + halfWidth + halfHeight);
        Float3 d3 = Normalize(center - halfWidth + halfHeight);
        float integral = RectangleLtcModule.EvaluateCosinePolygon(d0, d1, d2, d3, normal);
        Float3 expected = new Float3(0.808f, 0.424f * 0.5f, 0.232f * 0.25f) *
            (integral / Pi * light.ColorAndIntensity.w / (light.Controls.y * light.Controls.z));

        Float3 result = RectangleLtcModule.EvaluateRectangleLtc(
            light, new Float3(0.0f), normal, normal, baseColor, 0.0f, 1.0f);

        AssertNear(result, expected, 0.00002f);
    }

    [Fact]
    public void EvaluateRectangleLtc_IsInvariantToRectangleSubdivision()
    {
        BindingsModule.LocalLightData whole = CreateLight(type: 6.0f, width: 4.0f, height: 2.0f);
        BindingsModule.LocalLightData left = CreateLight(type: 6.0f, width: 2.0f, height: 2.0f, centerX: -1.0f);
        BindingsModule.LocalLightData right = CreateLight(type: 6.0f, width: 2.0f, height: 2.0f, centerX: 1.0f);
        Float3 n = new(0.0f, 0.0f, 1.0f);

        Float3 wholeResult = RectangleLtcModule.EvaluateRectangleLtc(
            whole, new Float3(0.0f), n, n, new Float3(0.7f, 0.4f, 0.2f), 0.15f, 0.45f);
        Float3 subdividedResult =
            RectangleLtcModule.EvaluateRectangleLtc(
                left, new Float3(0.0f), n, n, new Float3(0.7f, 0.4f, 0.2f), 0.15f, 0.45f) +
            RectangleLtcModule.EvaluateRectangleLtc(
                right, new Float3(0.0f), n, n, new Float3(0.7f, 0.4f, 0.2f), 0.15f, 0.45f);

        AssertNear(subdividedResult, wholeResult, 0.00003f);
    }

    [Fact]
    public void EvaluateRectangleLtc_ClipsOneSidedBackFaceAndHandlesDegeneratePatch()
    {
        Float3 worldPos = new(0.0f, 0.0f, 0.0f);
        Float3 n = new(0.0f, 0.0f, 1.0f);
        BindingsModule.LocalLightData oneSided = CreateLight(type: 6.0f);
        BindingsModule.LocalLightData twoSided = CreateLight(type: 7.0f);
        BindingsModule.LocalLightData degenerate = CreateLight(type: 7.0f);
        degenerate.Controls.y = 0.0f;

        Assert.Equal(new Float3(0.0f), RectangleLtcModule.EvaluateRectangleLtc(
            oneSided, new Float3(0.0f, 0.0f, 4.0f), -n, n, new Float3(0.5f), 0.0f, 0.5f));
        Assert.True(Length(RectangleLtcModule.EvaluateRectangleLtc(
            twoSided, new Float3(0.0f, 0.0f, 4.0f), -n, -n, new Float3(0.5f), 0.0f, 0.5f)) > 0.0f);
        Assert.Equal(new Float3(0.0f), RectangleLtcModule.EvaluateRectangleLtc(
            degenerate, worldPos, n, n, new Float3(0.5f), 0.0f, 0.5f));
    }

    private static float IntegrateRectangleCosine(
        Float3 worldPos,
        Float3 center,
        Float3 tangent,
        Float3 bitangent,
        float width,
        float height,
        Float3 normal,
        int samplesPerAxis)
    {
        Float3 emitterNormal = new(0.0f, 0.0f, -1.0f);
        float cellArea = width * height / (samplesPerAxis * samplesPerAxis);
        float integral = 0.0f;
        for (int y = 0; y < samplesPerAxis; y++)
        {
            for (int x = 0; x < samplesPerAxis; x++)
            {
                float u = ((x + 0.5f) / samplesPerAxis - 0.5f) * width;
                float v = ((y + 0.5f) / samplesPerAxis - 0.5f) * height;
                Float3 toLight = center + tangent * u + bitangent * v - worldPos;
                float distanceSquared = Dot(toLight, toLight);
                Float3 direction = toLight * Rsqrt(distanceSquared);
                float receiverCosine = Max(Dot(normal, direction), 0.0f);
                float emitterCosine = Max(Dot(emitterNormal, -direction), 0.0f);
                integral += receiverCosine * emitterCosine / distanceSquared * cellArea;
            }
        }

        return integral;
    }

    private static BindingsModule.LocalLightData CreateLight(
        float type,
        float width = 2.0f,
        float height = 2.0f,
        float centerX = 0.0f)
    {
        return new BindingsModule.LocalLightData
        {
            PositionAndRange = new Float4(centerX, 0.0f, 3.0f, 10.0f),
            ColorAndIntensity = new Float4(1.0f, 0.5f, 0.25f, 100.0f * width * height),
            DirectionAndType = new Float4(0.0f, 0.0f, -1.0f, type),
            SpotAngles = new Float4(1.0f, 0.0f, 0.0f, 0.0f),
            Controls = new Float4(0.0f, width, height, 0.0f)
        };
    }

    private static void AssertNear(Float3 actual, Float3 expected, float tolerance)
    {
        Assert.InRange(MathF.Abs(actual.x - expected.x), 0.0f, tolerance);
        Assert.InRange(MathF.Abs(actual.y - expected.y), 0.0f, tolerance);
        Assert.InRange(MathF.Abs(actual.z - expected.z), 0.0f, tolerance);
    }
}
