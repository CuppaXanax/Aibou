using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Full-screen HDR post-processing shader: exposure, ACES / AgX / NPR graphic tone mapping, vignette, and piecewise sRGB encode.
/// </summary>
[AibouShader(Name = "AibouPost", HlslPath = BuiltInShaders.PostProcessHlslPath, WgslPath = "Wgsl/Passes/PostProcess.wgsl")]
internal static partial class PostProcessShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static PostConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> HdrTexture;

    [WgslBinding(1, 7)]
    private static GpuTexture2D<Float4> BloomTexture;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut PostVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 PostPS(VSOut input)
    {
        Float3 hdr = (Constants.Flags & 2u) != 0u
            ? SampleFxaa(input.UV) : SampleHdr(input.UV);
        if (Constants.BloomIntensity > 0.0f)
        {
            if (ShaderTarget.IsWgsl)
            {
                hdr += BloomTexture.Sample(LinearClamp, input.UV).xyz * Constants.BloomIntensity;
            }
            else
            {
                hdr += BindlessTextures[ShaderMath.NonUniform(Constants.BloomTextureIndex)].Sample(LinearClamp, input.UV).xyz
                    * Constants.BloomIntensity;
            }
        }

        Float3 mapped;
        if ((Constants.Flags & 1u) != 0u)
        {
            mapped = ShaderMath.Saturate(hdr);
        }
        else if (Constants.TonemapMode == 3u && Constants.OutputEncoding == 2u)
        {
            mapped = ShaderMath.Saturate(hdr);
        }
        else
        {
            Float3 exposed = hdr * Constants.Exposure;
            if (Constants.TonemapMode == 1u)
            {
                mapped = AgX(exposed);
            }
            else if (Constants.TonemapMode == 2u)
            {
                mapped = NprGraphic(exposed);
            }
            else if (Constants.TonemapMode == 3u)
            {
                mapped = ShaderMath.Saturate(exposed);
            }
            else
            {
                mapped = AcesFilm(exposed);
            }

            if (Constants.OutputEncoding != 2u)
            {
                Float2 centered = input.UV - 0.5f;
                float vig = 1.0f - ShaderMath.Dot(centered, centered) * Constants.VignetteStrength;
                mapped *= ShaderMath.Saturate(vig);
            }
        }

        Float3 output = Constants.OutputEncoding == 0u ? LinearToSrgb(mapped) : ShaderMath.Saturate(mapped);
        return new Float4(output, 1.0f);
    }

    private static Float3 SampleHdr(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            return HdrTexture.Sample(LinearClamp, uv).xyz;
        }
        return BindlessTextures[ShaderMath.NonUniform(Constants.HdrTextureIndex)].Sample(LinearClamp, uv).xyz;
    }

    private static float Luma(Float3 color) =>
        ShaderMath.Dot(color, new Float3(0.299f, 0.587f, 0.114f));

    private static Float3 SampleFxaa(Float2 uv)
    {
        UInt2 dimensions;
        if (ShaderTarget.IsWgsl)
        {
            dimensions = HdrTexture.GetDimensions();
        }
        else
        {
            dimensions = BindlessTextures[ShaderMath.NonUniform(Constants.HdrTextureIndex)].GetDimensions();
        }
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float3 center = SampleHdr(uv);
        Float3 nw = SampleHdr(uv + texel * new Float2(-1.0f, -1.0f));
        Float3 ne = SampleHdr(uv + texel * new Float2(1.0f, -1.0f));
        Float3 sw = SampleHdr(uv + texel * new Float2(-1.0f, 1.0f));
        Float3 se = SampleHdr(uv + texel);
        float c = Luma(center);
        float a = Luma(nw);
        float b = Luma(ne);
        float d = Luma(sw);
        float e = Luma(se);
        float lo = ShaderMath.Min(c, ShaderMath.Min(ShaderMath.Min(a, b), ShaderMath.Min(d, e)));
        float hi = ShaderMath.Max(c, ShaderMath.Max(ShaderMath.Max(a, b), ShaderMath.Max(d, e)));
        if (hi - lo < ShaderMath.Max(0.0312f, hi * 0.125f))
        {
            return center;
        }

        Float2 direction = new Float2(-((a + b) - (d + e)), (a + d) - (b + e));
        float reduction = ShaderMath.Max((a + b + d + e) * (0.25f * 0.0312f), 0.0078125f);
        float magnitude = ShaderMath.Min(ShaderMath.Abs(direction.x), ShaderMath.Abs(direction.y)) + reduction;
        direction = ShaderMath.Clamp(direction / magnitude, new Float2(-8.0f), new Float2(8.0f)) * texel;
        Float3 pair = (SampleHdr(uv + direction * (-1.0f / 6.0f)) +
                       SampleHdr(uv + direction * (1.0f / 6.0f))) * 0.5f;
        Float3 wider = pair * 0.5f +
            (SampleHdr(uv + direction * -0.5f) + SampleHdr(uv + direction * 0.5f)) * 0.25f;
        float wideLuma = Luma(wider);
        return wideLuma < lo || wideLuma > hi ? pair : wider;
    }

    private static Float3 AcesFilm(Float3 x)
    {
        const float a = 2.51f;
        const float b = 0.03f;
        const float c = 2.43f;
        const float d = 0.59f;
        const float e = 0.14f;
        return ShaderMath.Saturate((x * (a * x + b)) / (x * (c * x + d) + e));
    }

    private static Float3 AgxContrast(Float3 x)
    {
        Float3 x2 = x * x;
        Float3 x4 = x2 * x2;
        return 15.5f * x4 * x2 - 40.14f * x4 * x + 31.96f * x4 - 6.868f * x2 * x + 0.4298f * x2 + 0.1191f * x - 0.00232f;
    }

    private static Float3 AgX(Float3 color)
    {
        Float3x3 inset = new Float3x3(
            0.842479062253094f, 0.0423282422610123f, 0.0423756549057051f,
            0.0784335999999992f, 0.878468636469772f, 0.0784336f,
            0.0792237451477643f, 0.0791661274605434f, 0.879142973793104f);
        Float3x3 outset = new Float3x3(
            1.19687900512017f, -0.0528968517574562f, -0.0529716355144438f,
            -0.0980208811401368f, 1.15190312990417f, -0.0980434501171241f,
            -0.0990297440797205f, -0.0989611768448433f, 1.15107367264116f);
        const float minEv = -12.47393f;
        const float maxEv = 4.026069f;

        Float3 c = ShaderMath.Mul(ShaderMath.Max(color, 0.0f), inset);
        c = ShaderMath.Clamp(ShaderMath.Log2(ShaderMath.Max(c, 1e-10f)), minEv, maxEv);
        c = (c - minEv) / (maxEv - minEv);
        c = AgxContrast(c);
        c = ShaderMath.Mul(c, outset);
        return ShaderMath.Saturate(ShaderMath.Pow(ShaderMath.Max(c, 0.0f), 2.2f));
    }

    private static Float3 NprGraphic(Float3 color)
    {
        color = ShaderMath.Max(color, 0.0f);
        float peak = ShaderMath.Max(ShaderMath.Max(color.x, color.y), color.z);
        float mappedPeak = 1.0f - ShaderMath.Exp2(-peak * 1.6f);
        Float3 c = peak > 1e-5f ? color * (mappedPeak / peak) : new Float3(0.0f, 0.0f, 0.0f);
        float luma = ShaderMath.Dot(c, new Float3(0.2126f, 0.7152f, 0.0722f));
        return ShaderMath.Saturate(ShaderMath.Lerp(new Float3(luma, luma, luma), c, 1.2f));
    }

    private static Float3 LinearToSrgb(Float3 c)
    {
        c = ShaderMath.Saturate(c);
        Float3 lo = c * 12.92f;
        Float3 hi = 1.055f * ShaderMath.Pow(c, 1.0f / 2.4f) - 0.055f;
        return ShaderMath.Lerp(hi, lo, ShaderMath.Step(c, 0.0031308f));
    }

    /// <summary>Post-processing constants (matches the renderer's post constant upload).</summary>
    internal struct PostConstants
    {
        public uint HdrTextureIndex;
        public float Exposure;
        public float VignetteStrength;
        public float TimeSeconds;
        public uint Flags;
        public uint TonemapMode;
        public uint OutputEncoding;
        public uint Pad2;
        public uint BloomTextureIndex;
        public float BloomIntensity;
        public uint Pad3;
        public uint Pad4;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Position;

        public Float2 UV;
    }
}
