using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PrincipledLobesTests
{
    private const float Pi = 3.14159265f;

    [Theory]
    [InlineData(0.2f)]
    [InlineData(0.5f)]
    [InlineData(0.9f)]
    public void IsotropicMetalMatchesReferenceBsdf(float roughness)
    {
        Float3 n = new(0, 0, 1);
        Float3 t = new(1, 0, 0);
        Float3 v = Normalize(new Float3(0.4f, 0.2f, 1));
        Float3 f0 = new(0.9f, 0.55f, 0.24f);
        for (int i = -8; i <= 8; i++)
        {
            Float3 l = Normalize(new Float3(i * 0.15f, -0.1f, 1));
            Float3 reference = PathBsdf.Evaluate(n, v, l, f0, 1, roughness).xyz * Dot(n, l);
            Float3 actual = PrincipledLobes.EvaluateAnisotropicGgx(n, t, Cross(n, t), v, l, f0, roughness, 0);
            AssertVectorNear(reference, actual, 0.0002f * MathF.Max(1, reference.x));
        }
    }

    [Theory]
    [InlineData(0.0f, 0.1f)]
    [InlineData(0.0f, 0.6f)]
    [InlineData(0.5f, 0.3f)]
    [InlineData(1.0f, 1.0f)]
    public void DiffuseGgx_IntegratedReflectanceDoesNotExceedIncidentEnergy(float metallic, float roughness)
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = Normalize(new Float3(0.37f, 0.0f, 0.929f));
        Float3 color = new(0.9f, 0.75f, 0.6f);
        double reflectance = IntegrateHemisphere(l =>
            PrincipledLobes.EvaluateDiffuseGgx(n, v, l, color, metallic, roughness).x);

        Assert.InRange(reflectance, 0.0, 1.05);
    }

    [Fact]
    public void CoatAndFabric_AreFiniteAndEnergyBounded()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = Normalize(new Float3(0.2f, 0.0f, 0.98f));
        Float3 l = Normalize(new Float3(-0.25f, 0.35f, 0.902f));
        double coat = IntegrateHemisphere(direction =>
            PrincipledLobes.EvaluateCoat(n, v, direction, 1.0f, 0.25f, 1.5f).x);
        double fabric = IntegrateHemisphere(direction =>
            PrincipledLobes.EvaluateFabric(n, v, direction, new Float3(0.8f, 0.6f, 0.4f), 0.35f, 0.6f).x);
        Float3 coatForward = PrincipledLobes.EvaluateCoat(n, v, l, 0.8f, 0.35f, 1.5f);
        Float3 coatReverse = PrincipledLobes.EvaluateCoat(n, l, v, 0.8f, 0.35f, 1.5f);
        Float3 fabricForward = PrincipledLobes.EvaluateFabric(n, v, l, new Float3(0.8f), 0.5f, 0.6f);
        Float3 fabricReverse = PrincipledLobes.EvaluateFabric(n, l, v, new Float3(0.8f), 0.5f, 0.6f);

        Assert.InRange(coat, 0.0, 0.2);
        Assert.InRange(fabric, 0.0, 1.0);
        AssertVectorNear(coatForward / Dot(n, l), coatReverse / Dot(n, v), 0.0001f);
        AssertVectorNear(fabricForward / Dot(n, l), fabricReverse / Dot(n, v), 0.0001f);
        AssertFinite(PrincipledLobes.EvaluateCoat(n, v, n, 1.0f, 0.0f, 1.5f));
        AssertFinite(PrincipledLobes.EvaluateFabric(n, v, n, new Float3(1.0f), 1.0f, 0.0f));
    }

    [Theory]
    [InlineData(-0.9f)]
    [InlineData(0.0f)]
    [InlineData(0.9f)]
    public void AnisotropicGgx_IsReciprocalAndFinite(float anisotropy)
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 tangent = new(1.0f, 0.0f, 0.0f);
        Float3 bitangent = new(0.0f, 1.0f, 0.0f);
        Float3 v = Normalize(new Float3(0.35f, 0.1f, 0.931f));
        Float3 l = Normalize(new Float3(-0.15f, 0.45f, 0.88f));

        Float3 forward = PrincipledLobes.EvaluateAnisotropicGgx(
            n, tangent, bitangent, v, l, new Float3(0.04f, 0.08f, 0.2f), 0.45f, anisotropy);
        Float3 reverse = PrincipledLobes.EvaluateAnisotropicGgx(
            n, tangent, bitangent, l, v, new Float3(0.04f, 0.08f, 0.2f), 0.45f, anisotropy);

        AssertVectorNear(forward / Dot(n, l), reverse / Dot(n, v), 0.0001f);
        AssertFinite(forward);
    }

    [Fact]
    public void Transmission_IsReciprocalAndIntegratesToItsTransmittance()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = Normalize(new Float3(0.2f, 0.0f, 0.98f));
        Float3 transmittance = new(0.8f, 0.5f, 0.2f);
        Float3 l = Normalize(new Float3(0.3f, 0.1f, -0.95f));
        Float3 forward = PrincipledLobes.EvaluateTransmission(n, v, l, transmittance);
        Float3 reverse = PrincipledLobes.EvaluateTransmission(n, l, v, transmittance);
        double integrated = IntegrateHemisphere(direction =>
            PrincipledLobes.EvaluateTransmission(n, n, direction, transmittance).x,
            belowSurface: true);

        AssertVectorNear(forward / Abs(Dot(n, l)), reverse / Abs(Dot(n, v)), 0.00001f);
        Assert.InRange(integrated, 0.0, transmittance.x + 0.001);
        Assert.Equal(new Float3(0.0f), PrincipledLobes.EvaluateTransmission(n, n, n, transmittance));
    }

    [Fact]
    public void AbsorptionAndIridescence_RespectPhysicalLimits()
    {
        Float3 coefficient = new(0.1f, 0.5f, 2.0f);
        AssertVectorNear(
            PrincipledLobes.EvaluateAbsorption(coefficient, 0.0f),
            new Float3(1.0f), 0.000001f);
        Float3 attenuated = PrincipledLobes.EvaluateAbsorption(coefficient, 1.0f);
        Assert.True(attenuated.x > attenuated.y && attenuated.y > attenuated.z);
        Assert.InRange(attenuated.x, 0.0f, 1.0f);
        AssertFinite(attenuated);

        Float3 f0 = new(0.04f, 0.08f, 0.2f);
        Float3 zeroThickness = PrincipledLobes.EvaluateIridescence(f0, 1.0f, 1.4f, 0.0f);
        Float3 film = PrincipledLobes.EvaluateIridescence(f0, 0.7f, 1.4f, 420.0f);
        AssertVectorNear(zeroThickness, f0, 0.00001f);
        AssertFinite(film);
        Assert.True(film.x >= 0.0f && film.y >= 0.0f && film.z >= 0.0f);
        Assert.True(film.x <= 1.0f && film.y <= 1.0f && film.z <= 1.0f);
        Assert.True(Length(film - zeroThickness) > 0.01f);
    }

    [Fact]
    public void LobeEvaluations_RemainFiniteAtClampedAndBackFacingLimits()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 below = new(0.0f, 0.0f, -1.0f);
        Assert.Equal(new Float3(0.0f), PrincipledLobes.EvaluateDiffuseGgx(n, n, below, new Float3(1.0f), 0.0f, 0.0f));
        Assert.Equal(new Float3(0.0f), PrincipledLobes.EvaluateAnisotropicGgx(
            n, new Float3(1.0f, 0.0f, 0.0f), new Float3(0.0f, 1.0f, 0.0f),
            n, below, new Float3(1.0f), 0.0f, 1.0f));
        AssertFinite(PrincipledLobes.EvaluateIridescence(
            new Float3(1.0f), -1.0f, 0.0f, float.MaxValue));
        AssertFinite(PrincipledLobes.EvaluateAbsorption(
            new Float3(float.MaxValue, -1.0f, 0.0f), float.MaxValue));
    }

    private static double IntegrateHemisphere(Func<Float3, float> evaluate, bool belowSurface = false)
    {
        const int sampleCount = 30_000;
        float goldenAngle = Pi * (3.0f - Sqrt(5.0f));
        double integral = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            float z = (i + 0.5f) / sampleCount;
            if (belowSurface)
            {
                z = -z;
            }

            float radius = Sqrt(1.0f - z * z);
            float phi = i * goldenAngle;
            Float3 direction = new(radius * Cos(phi), radius * Sin(phi), z);
            integral += evaluate(direction) * (2.0 * Pi / sampleCount);
        }

        return integral;
    }

    private static void AssertFinite(Float3 value)
    {
        Assert.True(float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z), value.ToString());
    }

    private static void AssertVectorNear(Float3 actual, Float3 expected, float tolerance)
    {
        Assert.InRange(Abs(actual.x - expected.x), 0.0f, tolerance);
        Assert.InRange(Abs(actual.y - expected.y), 0.0f, tolerance);
        Assert.InRange(Abs(actual.z - expected.z), 0.0f, tolerance);
    }
}
