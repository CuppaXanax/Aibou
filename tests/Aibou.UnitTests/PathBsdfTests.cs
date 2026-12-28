using Aibou.Rendering.Shaders.Modules;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathBsdfTests
{
    private const float Pi = 3.14159265f;

    [Theory]
    [InlineData(0.0f, 0.1f)]
    [InlineData(0.0f, 0.45f)]
    [InlineData(0.0f, 1.0f)]
    [InlineData(0.5f, 0.2f)]
    [InlineData(0.5f, 0.7f)]
    [InlineData(1.0f, 0.1f)]
    [InlineData(1.0f, 0.6f)]
    public void Evaluate_HemisphericalReflectanceDoesNotExceedIncidentEnergy(float metallic, float roughness)
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = Normalize(new Float3(0.37f, 0.0f, 0.929f));
        Float3 color = new(0.9f, 0.75f, 0.6f);
        const int sampleCount = 300_000;
        double reflectedEnergy = 0.0;
        float goldenAngle = Pi * (3.0f - Sqrt(5.0f));

        for (int i = 0; i < sampleCount; i++)
        {
            float z = (i + 0.5f) / sampleCount;
            float radius = Sqrt(1.0f - z * z);
            float phi = i * goldenAngle;
            Float3 l = new(radius * Cos(phi), radius * Sin(phi), z);
            Float4 response = PathBsdf.Evaluate(n, v, l, color, metallic, roughness);
            reflectedEnergy += response.x * z * (2.0 * Pi / sampleCount);
        }

        Assert.InRange(reflectedEnergy, 0.0, 1.04);
    }

    [Fact]
    public void Sample_ProducesDirectionsWithMatchingMixturePdf()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = Normalize(new Float3(0.3f, 0.0f, 0.9539392f));
        Float3 color = new(0.7f, 0.5f, 0.25f);
        const float metallic = 0.0f;
        const float roughness = 0.5f;
        float diffuseProbability = IndependentDiffuseProbability(color, metallic);

        Float3 diffuseSample = PathBsdf.Sample(n, v, color, metallic, roughness, 0.0f, 0.37f, 0.61f);
        Float3 specularSample = PathBsdf.Sample(n, v, color, metallic, roughness, 0.999f, 0.37f, 0.61f);
        Assert.True(Dot(n, diffuseSample) > 0.0f);
        Assert.True(Dot(n, specularSample) > 0.0f);

        AssertPdfMatchesIndependentMixture(n, v, diffuseSample, color, metallic, roughness, diffuseProbability);
        AssertPdfMatchesIndependentMixture(n, v, specularSample, color, metallic, roughness, diffuseProbability);
    }

    [Fact]
    public void Evaluate_PdfIntegratesToTheDiffuseAndVisibleGgxSampleMass()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 v = n;
        Float3 color = new(0.8f, 0.6f, 0.4f);
        const float metallic = 0.0f;
        const float roughness = 0.5f;
        const int sampleCount = 250_000;
        float diffuseProbability = IndependentDiffuseProbability(color, metallic);
        double integratedPdf = 0.0;
        float goldenAngle = Pi * (3.0f - Sqrt(5.0f));

        for (int i = 0; i < sampleCount; i++)
        {
            float z = (i + 0.5f) / sampleCount;
            float radius = Sqrt(1.0f - z * z);
            float phi = i * goldenAngle;
            Float3 l = new(radius * Cos(phi), radius * Sin(phi), z);
            integratedPdf += PathBsdf.Evaluate(n, v, l, color, metallic, roughness).w * (2.0 * Pi / sampleCount);
        }

        float alpha = roughness * roughness;
        float alphaSquared = alpha * alpha;
        float reflectedGgxMass = 1.0f / (1.0f + alphaSquared);
        float expectedPdfMass = diffuseProbability + (1.0f - diffuseProbability) * reflectedGgxMass;
        Assert.InRange(Math.Abs(integratedPdf - expectedPdfMass), 0.0, 0.003);
    }

    [Fact]
    public void Sample_ReturnsZeroForBackFacingViewAndBelowHorizonGgxReflection()
    {
        Float3 n = new(0.0f, 0.0f, 1.0f);
        Float3 below = new(0.0f, 0.0f, -1.0f);

        Assert.Equal(new Float3(0.0f), PathBsdf.Sample(n, below, new Float3(0.5f), 0.0f, 0.5f, 0.0f, 0.5f, 0.5f));
        Assert.Equal(new Float3(0.0f), PathBsdf.Sample(n, n, new Float3(0.5f), 1.0f, 1.0f, 0.999f, 0.999f, 0.5f));
    }

    [Fact]
    public void Dielectric_UsesExactFresnelSnellRefractionAndRoughPdf()
    {
        Float3 normal = new(0f, 0f, 1f);
        Assert.InRange(MathF.Abs(PathBsdf.DielectricFresnel(1f, 1f, 1.5f) - 0.04f), 0f, 0.0001f);
        Assert.Equal(1f, PathBsdf.DielectricFresnel(0.5f, 1.5f, 1f));

        Float3 view = new(Sin(Pi / 6f), 0f, Cos(Pi / 6f));
        Float3 refracted = PathBsdf.SampleDielectric(normal, view, 0.04f, 1f, 1.5f, 0.99f, 0f, 0f);
        Assert.True(Dot(normal, refracted) < 0f);
        Assert.InRange(MathF.Abs(MathF.Abs(refracted.x) - (1f / 3f)), 0f, 0.001f);
        Float4 transmitted = PathBsdf.EvaluateDielectric(normal, view, refracted, 0.2f, 1f, 1.5f);
        Assert.True(transmitted.w > 0f);
        Assert.True(transmitted.x > 0f);

        Float3 reflected = PathBsdf.SampleDielectric(normal, normal, 0.2f, 1f, 1.5f, 0f, 0f, 0f);
        Assert.True(Dot(normal, reflected) > 0f);
        Assert.True(PathBsdf.EvaluateDielectric(normal, normal, reflected, 0.2f, 1f, 1.5f).w > 0f);
    }

    private static void AssertPdfMatchesIndependentMixture(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 color,
        float metallic,
        float roughness,
        float diffuseProbability)
    {
        Float3 h = Normalize(v + l);
        float nDotL = Dot(n, l);
        float nDotH = Dot(n, h);
        float vDotH = Dot(v, h);
        float alpha = roughness * roughness;
        float alphaSquared = alpha * alpha;
        float denominator = 1.0f + nDotH * nDotH * (alphaSquared - 1.0f);
        float ggxD = alphaSquared / (Pi * denominator * denominator);
        float diffusePdf = nDotL / Pi;
        float specularPdf = ggxD * nDotH / (4.0f * vDotH);
        float expectedPdf = diffuseProbability * diffusePdf + (1.0f - diffuseProbability) * specularPdf;
        float actualPdf = PathBsdf.Evaluate(n, v, l, color, metallic, roughness).w;

        Assert.InRange(MathF.Abs(actualPdf - expectedPdf), 0.0f, 0.00001f);
    }

    private static float IndependentDiffuseProbability(Float3 color, float metallic)
    {
        float luminance = 0.2126f * color.x + 0.7152f * color.y + 0.0722f * color.z;
        float f0 = 0.04f * (1.0f - metallic) + luminance * metallic;
        float diffuseEnergy = luminance * (1.0f - metallic) * (1.0f - f0);
        return diffuseEnergy / (diffuseEnergy + f0);
    }
}
