using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// Declares the helper functions referenced by surfaces generated from C# shader graphs, published as the
/// <c>Hlsl/Aibou/ShaderGraph.hlsli</c> and <c>Wgsl/Aibou/ShaderGraph.wgsli</c> include files.
/// </summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/ShaderGraph.hlsli", WgslPath = "Wgsl/Aibou/ShaderGraph.wgsli")]
internal static partial class ShaderGraphModule
{
    /// <summary>
    /// Computes a Schlick-style Fresnel rim term.
    /// </summary>
    /// <param name="n">The surface normal.</param>
    /// <param name="v">The view direction.</param>
    /// <param name="power">The falloff exponent.</param>
    /// <returns>The Fresnel factor in [0, 1].</returns>
    internal static float AibouFresnel(Float3 n, Float3 v, float power)
    {
        return Pow(1.0f - Saturate(Dot(Normalize(n), Normalize(v))), Max(power, 1e-4f));
    }

    /// <summary>
    /// Computes the interference tint of a thin dielectric film (index 1.33) over a reflective base.
    /// </summary>
    /// <param name="thickness">The film thickness, normalized so that 1.0 corresponds to 1000 nm.</param>
    /// <param name="cosTheta">The cosine of the incidence angle.</param>
    /// <returns>The RGB interference tint.</returns>
    internal static Float3 AibouThinFilm(float thickness, float cosTheta)
    {
        const float filmIor = 1.33f;
        float sinT2 = Saturate(1.0f - cosTheta * cosTheta) / (filmIor * filmIor);
        float cosT = Sqrt(Saturate(1.0f - sinT2));
        float opticalPathNm = 2.0f * filmIor * Max(thickness, 0.0f) * 1000.0f * cosT;
        Float3 wavelengthsNm = new Float3(650.0f, 532.0f, 450.0f);
        return new Float3(0.5f) + Cos(new Float3(6.28318530718f * opticalPathNm) / wavelengthsNm) * 0.5f;
    }

    /// <summary>
    /// Hashes a 3D point to a pseudo-random value in [0, 1).
    /// </summary>
    /// <param name="p">The point to hash.</param>
    /// <returns>The hash value.</returns>
    internal static float AibouHash31(Float3 p)
    {
        Float3 q = Frac(p * 0.1031f);
        q += new Float3(Dot(q, q.zyx + new Float3(31.32f)));
        return Frac((q.x + q.y) * q.z);
    }

    /// <summary>
    /// Evaluates trilinearly interpolated 3D value noise.
    /// </summary>
    /// <param name="p">The sample position.</param>
    /// <returns>The noise value in [0, 1).</returns>
    internal static float AibouNoise3D(Float3 p)
    {
        Float3 cell = Floor(p);
        Float3 f = Frac(p);
        Float3 u = f * f * (new Float3(3.0f) - f * 2.0f);
        float n000 = AibouHash31(cell);
        float n100 = AibouHash31(cell + new Float3(1.0f, 0.0f, 0.0f));
        float n010 = AibouHash31(cell + new Float3(0.0f, 1.0f, 0.0f));
        float n110 = AibouHash31(cell + new Float3(1.0f, 1.0f, 0.0f));
        float n001 = AibouHash31(cell + new Float3(0.0f, 0.0f, 1.0f));
        float n101 = AibouHash31(cell + new Float3(1.0f, 0.0f, 1.0f));
        float n011 = AibouHash31(cell + new Float3(0.0f, 1.0f, 1.0f));
        float n111 = AibouHash31(cell + new Float3(1.0f, 1.0f, 1.0f));
        float x00 = Lerp(n000, n100, u.x);
        float x10 = Lerp(n010, n110, u.x);
        float x01 = Lerp(n001, n101, u.x);
        float x11 = Lerp(n011, n111, u.x);
        return Lerp(Lerp(x00, x10, u.y), Lerp(x01, x11, u.y), u.z);
    }

    /// <summary>
    /// Evaluates fractional Brownian motion built from <see cref="AibouNoise3D"/>.
    /// </summary>
    /// <param name="p">The sample position.</param>
    /// <param name="octaves">The number of octaves, clamped to eight.</param>
    /// <returns>The normalized noise value.</returns>
    internal static float AibouFbm3D(Float3 p, int octaves)
    {
        float sum = 0.0f;
        float amplitude = 0.5f;
        float norm = 0.0f;
        Float3 q = p;
        for (int o = 0; o < 8; o++)
        {
            if (o >= octaves)
            {
                break;
            }

            sum += amplitude * AibouNoise3D(q);
            norm += amplitude;
            q = q * 2.03f + new Float3(17.1f);
            amplitude *= 0.5f;
        }

        return sum / Max(norm, 1e-4f);
    }

    /// <summary>
    /// Applies a tangent-space normal map texel to the interpolated surface normal.
    /// </summary>
    /// <param name="i">The surface input.</param>
    /// <param name="texIdx">The bindless index of the normal texture.</param>
    /// <param name="texel">The sampled normal map texel.</param>
    /// <param name="strength">The normal map strength.</param>
    /// <returns>The perturbed world-space normal, or the interpolated normal when no texture is bound.</returns>
    internal static Float3 AibouPerturbNormal(SurfaceInput i, uint texIdx, Float4 texel, float strength)
    {
        Float3 n = Normalize(i.WorldNormal);
        if (texIdx == InvalidTextureIndex)
        {
            return n;
        }

        Float3 nTs = texel.xyz * 2.0f - new Float3(1.0f);
        nTs = new Float3(nTs.xy * strength, nTs.z);
        Float3 t = i.WorldTangent.xyz - n * Dot(n, i.WorldTangent.xyz);
        float tLen = Length(t);
        if (tLen < 1e-5f)
        {
            return n;
        }

        t /= tLen;
        Float3 b = Cross(n, t) * (i.WorldTangent.w < 0.0f ? -1.0f : 1.0f);
        return Normalize(t * nTs.x + b * nTs.y + n * nTs.z);
    }
}
