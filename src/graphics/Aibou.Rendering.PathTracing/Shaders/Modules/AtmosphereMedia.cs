using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>CPU-callable atmospheric and volumetric density helpers shared with shaders.</summary>
[ShaderModule("Aibou/AtmosphereMedia")]
internal static partial class AtmosphereMedia
{
    private const float Pi = 3.14159265358979323846f;
    private const float Epsilon = 1e-6f;

    /// <summary>Evaluates the normalized Henyey-Greenstein phase function.</summary>
    public static float Phase(float cosine, float anisotropy)
    {
        float g = Clamp(anisotropy, -0.999f, 0.999f);
        float mu = Clamp(cosine, -1.0f, 1.0f);
        float denominator = Max(1.0f + g * g - 2.0f * g * mu, Epsilon);
        return (1.0f - g * g) / (4.0f * Pi * denominator * Sqrt(denominator));
    }

    /// <summary>Applies Beer-Lambert attenuation for extinction per metre over a nonnegative distance.</summary>
    public static float Transmittance(float extinction, float metres) =>
        Exp(-Max(extinction, 0.0f) * Max(metres, 0.0f));

    /// <summary>Evaluates exponential atmospheric density above sea level, clamping below-sea-level height to zero.</summary>
    public static float HeightDensity(float height, float scaleHeight)
    {
        if (scaleHeight <= 0.0f)
        {
            return 0.0f;
        }

        return Exp(-Max(height, 0.0f) / Max(scaleHeight, Epsilon));
    }

    /// <summary>Exact density integral along a segment, including a crossing of sea level.</summary>
    public static float HeightColumn(float heightA, float heightB, float metres, float scaleHeight)
    {
        float low = Min(heightA, heightB);
        float high = Max(heightA, heightB);
        float span = high - low;
        if (span < Epsilon || high <= 0.0f)
        {
            return metres * HeightDensity(low, scaleHeight);
        }

        float above = high - Max(0.0f, low);
        float x = above / Max(scaleHeight, Epsilon);
        float mean = x < 0.001f ? 1.0f - 0.5f * x : (1.0f - Exp(-x)) / x;
        return metres * ((span - above) + above * HeightDensity(low, scaleHeight) * mean) / span;
    }

    /// <summary>Ray interval inside a horizontal layer, clipped to the visible path.</summary>
    public static Float2 LayerRange(float height, float slope, float baseHeight, float thickness, float distance)
    {
        float bottom = baseHeight - height;
        if (Abs(slope) < 1e-7f)
        {
            return new Float2(0.0f, bottom < 0.0f && bottom + thickness > 0.0f ? distance : 0.0f);
        }

        float a = bottom / slope;
        float b = (bottom + thickness) / slope;
        return new Float2(Clamp(Min(a, b), 0.0f, distance), Clamp(Max(a, b), 0.0f, distance));
    }

    /// <summary>Integrates only the part of the solar ray inside the advected cloud slab.</summary>
    public static float CloudVisibility(Float3 position, Float3 sun, Float4 layer, Float2 optics, float limit, uint steps)
    {
        Float2 range = LayerRange(position.y, sun.y, layer.y, layer.z, limit);
        if (steps == 0u || range.y <= range.x)
        {
            return 1.0f;
        }

        float stride = (range.y - range.x) / (float)steps;
        float sum = 0.0f;
        for (uint i = 0u; i < steps; i++)
        {
            Float3 samplePoint = position + sun * (range.x + stride * ((float)i + 0.5f));
            sum += CloudDensity(samplePoint, layer.y, layer.z, layer.w, optics.x);
        }

        return Transmittance(optics.y * sum, stride);
    }

    /// <summary>Evaluates a softly edged unit-box volume with bounded value-noise modulation.</summary>
    public static float VolumeDensity(Float3 local, float edge, float noiseScale, float noiseAmount)
    {
        float extent = Max(Abs(local.x), Max(Abs(local.y), Abs(local.z)));
        if (extent >= 1.0f)
        {
            return 0.0f;
        }

        float edgeWidth = Saturate(edge);
        float edgeFade = edgeWidth > Epsilon
            ? Smooth01((1.0f - extent) / edgeWidth)
            : 1.0f;
        float amount = Saturate(noiseAmount);
        float noise = Noise3D(local * noiseScale);
        float modulation = Saturate(1.0f + (noise * 2.0f - 1.0f) * amount);
        return edgeFade * modulation;
    }

    /// <summary>
    /// Evaluates a smooth cloud-layer profile with four-octave 3D value-noise detail. Position and scale are in metres;
    /// callers can apply wind advection to position before invoking this method.
    /// </summary>
    public static float CloudDensity(Float3 position, float baseHeight, float thickness, float coverage, float scale)
    {
        if (thickness <= 0.0f)
        {
            return 0.0f;
        }

        float cloudCoverage = Saturate(coverage);
        if (cloudCoverage <= 0.0f)
        {
            return 0.0f;
        }

        float relativeHeight = (position.y - baseHeight) / thickness;
        if (relativeHeight <= 0.0f || relativeHeight >= 1.0f)
        {
            return 0.0f;
        }

        float bottom = Smooth01(relativeHeight / 0.15f);
        float top = Smooth01((1.0f - relativeHeight) / 0.25f);
        float heightProfile = bottom * top;
        float noise = Fbm3D(position / Max(scale, Epsilon));
        float coverageThreshold = 1.0f - cloudCoverage;
        float coveredNoise = Smooth01((noise - coverageThreshold) / Max(cloudCoverage, Epsilon));
        return heightProfile * coveredNoise;
    }

    private static float Smooth01(float value)
    {
        float t = Saturate(value);
        return t * t * (3.0f - 2.0f * t);
    }

    private static float Hash31(Float3 position)
    {
        Float3 q = Frac(position * 0.1031f);
        q += new Float3(Dot(q, q.zyx + new Float3(31.32f)));
        return Frac((q.x + q.y) * q.z);
    }

    private static float Noise3D(Float3 position)
    {
        Float3 cell = Floor(position);
        Float3 fraction = Frac(position);
        Float3 blend = fraction * fraction * (new Float3(3.0f) - fraction * 2.0f);
        float n000 = Hash31(cell);
        float n100 = Hash31(cell + new Float3(1.0f, 0.0f, 0.0f));
        float n010 = Hash31(cell + new Float3(0.0f, 1.0f, 0.0f));
        float n110 = Hash31(cell + new Float3(1.0f, 1.0f, 0.0f));
        float n001 = Hash31(cell + new Float3(0.0f, 0.0f, 1.0f));
        float n101 = Hash31(cell + new Float3(1.0f, 0.0f, 1.0f));
        float n011 = Hash31(cell + new Float3(0.0f, 1.0f, 1.0f));
        float n111 = Hash31(cell + new Float3(1.0f, 1.0f, 1.0f));
        float x00 = Lerp(n000, n100, blend.x);
        float x10 = Lerp(n010, n110, blend.x);
        float x01 = Lerp(n001, n101, blend.x);
        float x11 = Lerp(n011, n111, blend.x);
        return Lerp(Lerp(x00, x10, blend.y), Lerp(x01, x11, blend.y), blend.z);
    }

    private static float Fbm3D(Float3 position)
    {
        float sum = 0.0f;
        float amplitude = 0.5f;
        float norm = 0.0f;
        Float3 point = position;
        for (int octave = 0; octave < 4; octave++)
        {
            sum += amplitude * Noise3D(point);
            norm += amplitude;
            point = point * 2.03f + new Float3(17.1f);
            amplitude *= 0.5f;
        }

        return sum / norm;
    }
}
