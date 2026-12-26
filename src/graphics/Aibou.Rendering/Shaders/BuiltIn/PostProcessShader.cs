using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.RetroShaderModule;
using static Aibou.Rendering.Shaders.Modules.PhysicalColorShaderModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Full-screen HDR post-processing shader: exposure, ACES / AgX / NPR graphic tone mapping, vignette, and piecewise sRGB encode.
/// </summary>
[AibouShader("AibouPost", LogicalPath = "Passes/PostProcess")]
internal static partial class PostProcessShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static PostConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.HdrTextureIndex")]
    private static GpuTexture2D<Float4> HdrTexture;

    [ShaderBinding(1, 7, BindlessIndexField = "Constants.BloomTextureIndex")]
    private static GpuTexture2D<Float4> BloomTexture;

    [ShaderBinding(1, 8, BindlessIndexField = "Constants.ColorGradingLutIndex")]
    private static GpuTexture2D<Float4> ColorGradingTexture;

    [ShaderBinding(1, 9, BindlessIndexField = "Constants.PhysicalGradeLutIndex")]
    private static GpuTexture2D<Float4> PhysicalGradeTexture;

    [ShaderBinding(1, 10, BindlessIndexField = "Constants.LensDirtTextureIndex")]
    private static GpuTexture2D<Float4> LensDirtTexture;

    [ShaderBinding(1, 11, BindlessIndexField = "Constants.PhysicalDisplayViewLutIndex")]
    private static GpuTexture2D<Float4> PhysicalDisplayViewLutTexture;

    [ShaderBinding(1, 1, Register = 1)]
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
        if (Constants.Flags == 0u && Constants.ImagingFlags == 0u && Constants.TonemapMode == 0u &&
            Constants.OutputEncoding == 0u && Constants.ColorBlindMode == 0u &&
            Constants.ColorGradingLutIndex == uint.MaxValue && Constants.BloomIntensity == 0f &&
            Constants.LensDistortion == 0f && Constants.ChromaticAberration == 0f &&
            Constants.LensFlareIntensity == 0f && Constants.LensDirtIntensity == 0f && Constants.FilmGrainIntensity == 0f)
        {
            Float3 aces = AcesFilm(SampleHdr(input.UV) * Constants.Exposure);
            Float2 offset = input.UV - 0.5f;
            aces *= Saturate(1f - Dot(offset, offset) * Constants.VignetteStrength);
            return new Float4(LinearToSrgb(ApplyTonemapGrade(aces)), 1f);
        }

        Float3 hdr = SamplePostHdr(input.UV);
        hdr += SampleLensArtifacts(input.UV);
        if (Constants.BloomIntensity > 0.0f)
        {
            hdr += BloomTexture.Sample(LinearClamp, input.UV).xyz * Constants.BloomIntensity;
        }

        Float3 mapped;
        if ((Constants.Flags & 1u) != 0u)
        {
            mapped = ShaderMath.Saturate(hdr);
        }
        else if ((Constants.ImagingFlags & 1u) != 0u)
        {
            mapped = ProcessPhysicalColor(hdr, input.UV);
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
            else if (Constants.TonemapMode == 4u)
            {
                mapped = FilmicParametric(exposed);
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

        bool physicalHdr = (Constants.ImagingFlags & 1u) != 0u && Constants.OutputEncoding != 0u;
        if (!physicalHdr && Constants.ColorBlindMode != 0u && Constants.ColorBlindStrength > 0.001f)
        {
            mapped = ApplyColorBlindFilter(mapped, Constants.ColorBlindMode, ShaderMath.Saturate(Constants.ColorBlindStrength));
        }
        if ((Constants.Flags & 1u) == 0u && (Constants.ImagingFlags & 1u) == 0u)
        {
            mapped = ApplyTonemapGrade(mapped);
        }
        if ((Constants.ImagingFlags & 2u) != 0u)
        {
            mapped = FalseColorLuminance(hdr);
        }
        else
        {
            mapped = ApplyFilmGrain(mapped, input.UV);
        }

        Float3 output = (Constants.ImagingFlags & 1u) != 0u
            ? EncodeDisplayOutput(mapped * Constants.TonemapTint, Constants.OutputEncoding,
                Constants.TonemapSlope, Constants.TonemapToe)
            : Constants.OutputEncoding == 0u ? LinearToSrgb(mapped) : ShaderMath.Saturate(mapped);
        if ((Constants.Flags & 1u) == 0u && Constants.OutputEncoding == 0u &&
            Constants.ColorGradingLutIndex != uint.MaxValue && Constants.ColorGradingLutIntensity > 0.0f)
        {
            output = ShaderMath.Lerp(output, SampleColorGradingLut(output),
                ShaderMath.Saturate(Constants.ColorGradingLutIntensity));
        }

        if ((Constants.Flags & 32u) != 0u)
        {
            UInt2 dimensions = HdrTexture.GetDimensions();
            uint line = (uint)ShaderMath.Floor(input.UV.y * (float)dimensions.y);
            float field = (line & 1u) == (Constants.FrameIndex & 1u) ? 0.0f : 1.0f;
            output = ShaderMath.Lerp(output, (output + SampleDisplayColor(input.UV + new Float2(0.0f, 1.0f / (float)dimensions.y))) * 0.5f, field);
        }
        if ((Constants.Flags & 4u) != 0u && Constants.OutputEncoding != 1u)
        {
            UInt2 dimensions = HdrTexture.GetDimensions();
            Float2 pixel = input.UV * new Float2((float)dimensions.x, (float)dimensions.y);
            if ((Constants.Flags & 8u) != 0u)
            {
                output = ApplyOrderedBayer2x2Dither(output, pixel, Constants.RetroDitherLevels);
                if ((Constants.Flags & (16u | 64u)) != 0u)
                {
                    Float2 offset = new Float2(1.0f / (float)dimensions.x, 0.0f);
                    Float3 left = ApplyOrderedBayer2x2Dither(SampleDisplayColor(input.UV - offset),
                        pixel - new Float2(1.0f, 0.0f), Constants.RetroDitherLevels);
                    Float3 right = ApplyOrderedBayer2x2Dither(SampleDisplayColor(input.UV + offset),
                        pixel + new Float2(1.0f, 0.0f), Constants.RetroDitherLevels);
                    Float3 farRight = ApplyOrderedBayer2x2Dither(SampleDisplayColor(input.UV + offset * 2.0f),
                        pixel + new Float2(2.0f, 0.0f), Constants.RetroDitherLevels);
                    Float3 farLeft = ApplyOrderedBayer2x2Dither(SampleDisplayColor(input.UV - offset * 2.0f),
                        pixel - new Float2(2.0f, 0.0f), Constants.RetroDitherLevels);
                    output = (Constants.Flags & 64u) != 0u
                        ? Apply3dfx22BitDacFilter(farLeft, left, output, right, farRight)
                        : (output + left + right + farRight) * 0.25f;
                }
            }
            else
            {
                output = ApplyOrderedBayer4x4Dither(output, pixel, Constants.RetroDitherLevels);
            }
        }
        return new Float4(output, 1.0f);
    }

    private static Float3 SampleColorGradingLut(Float3 color)
    {
        Float3 position = ShaderMath.Saturate(color) * 15.0f;
        float blue = ShaderMath.Floor(position.z);
        Float2 uv0 = new Float2((position.x + blue * 16.0f + 0.5f) / 256.0f, (position.y + 0.5f) / 16.0f);
        Float2 uv1 = uv0 + new Float2(16.0f / 256.0f, 0.0f);
        Float3 a = ColorGradingTexture.SampleLevel(LinearClamp, uv0, 0.0f).xyz;
        Float3 b = ColorGradingTexture.SampleLevel(LinearClamp, uv1, 0.0f).xyz;
        return ShaderMath.Lerp(a, b, position.z - blue);
    }

    private static Float3 ProcessPhysicalColor(Float3 hdr, Float2 uv)
    {
        Float3 exposed = ApplyExposureWhiteBalance(hdr, Constants.Exposure, Constants.WhiteBalanceGains);
        if (Constants.LocalExposureStrength > 0.0f)
        {
            exposed *= GetLocalExposureGain(uv);
        }
        if (Constants.PhysicalGradeLutIndex != uint.MaxValue)
        {
            exposed = SamplePhysicalGradeLut(exposed);
        }

        Float3 displayLinear = Constants.OutputEncoding == 0u
            ? Constants.PhysicalDisplayViewLutIndex != uint.MaxValue
                ? SamplePhysicalDisplayViewLut(exposed)
                : ApplyDisplayTransform(exposed, Constants.TonemapMode)
            : ShaderMath.Max(exposed, 0.0f);
        if (Constants.VignetteStrength != 0.0f)
        {
            Float2 centered = uv - 0.5f;
            displayLinear *= ShaderMath.Saturate(
                1.0f - ShaderMath.Dot(centered, centered) * Constants.VignetteStrength);
        }
        return displayLinear;
    }

    private static float GetLocalExposureGain(Float2 uv)
    {
        UInt2 dimensions = HdrTexture.GetDimensions();
        Float2 radius = new Float2(
            Constants.LocalExposureRadiusPixels / (float)dimensions.x,
            Constants.LocalExposureRadiusPixels / (float)dimensions.y);
        Float2 dx = new Float2(radius.x, 0.0f);
        Float2 dy = new Float2(0.0f, radius.y);
        Float2 dxy = new Float2(radius.x, radius.y);
        float sum = LocalLogLuminance(uv - dxy) + LocalLogLuminance(uv - dy) +
            LocalLogLuminance(uv + new Float2(radius.x, -radius.y)) +
            LocalLogLuminance(uv - dx) + LocalLogLuminance(uv) + LocalLogLuminance(uv + dx) +
            LocalLogLuminance(uv + new Float2(-radius.x, radius.y)) + LocalLogLuminance(uv + dy) +
            LocalLogLuminance(uv + dxy);
        return LocalExposureGain(sum / 9.0f, Constants.LocalExposureStrength);
    }

    private static float LocalLogLuminance(Float2 uv)
    {
        Float3 color = HdrTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz;
        float luminance = ShaderMath.Dot(ShaderMath.Max(color, 0.0f),
            new Float3(0.2126f, 0.7152f, 0.0722f));
        return ShaderMath.Log2(ShaderMath.Max(luminance, 1e-6f));
    }

    private static Float3 SamplePhysicalGradeLut(Float3 color)
    {
        const float logDomain = 15.999317f;
        float edge = (float)PhysicalGradeTexture.GetDimensions().y;
        Float3 position = ShaderMath.Saturate(
            ShaderMath.Log2(ShaderMath.Max(color, 0.0f) + 1.0f) / logDomain) * (edge - 1.0f);
        float blue = ShaderMath.Floor(position.z);
        float nextBlue = ShaderMath.Min(blue + 1.0f, edge - 1.0f);
        Float2 uv0 = new Float2((position.x + blue * edge + 0.5f) / (edge * edge),
            (position.y + 0.5f) / edge);
        Float2 uv1 = new Float2((position.x + nextBlue * edge + 0.5f) / (edge * edge),
            (position.y + 0.5f) / edge);
        Float3 a = PhysicalGradeTexture.SampleLevel(LinearClamp, uv0, 0.0f).xyz;
        Float3 b = PhysicalGradeTexture.SampleLevel(LinearClamp, uv1, 0.0f).xyz;
        return ShaderMath.Lerp(a, b, position.z - blue);
    }

    private static Float3 SamplePhysicalDisplayViewLut(Float3 color)
    {
        UInt2 dimensions = PhysicalDisplayViewLutTexture.GetDimensions();
        int bounds = (int)dimensions.y - 1;
        float edge = (float)bounds;
        Float3 low = PhysicalDisplayViewLutTexture.Load(new Int3(0, bounds, 0)).xyz;
        Float3 high = PhysicalDisplayViewLutTexture.Load(new Int3(1, bounds, 0)).xyz;
        Float3 position = ShaderMath.Saturate((color - low) / ShaderMath.Max(high - low, 1e-6f)) * (edge - 1.0f);
        float blue = ShaderMath.Floor(position.z);
        float nextBlue = ShaderMath.Min(blue + 1.0f, edge - 1.0f);
        float v = (position.y + 0.5f) / (float)dimensions.y;
        Float2 uv0 = new Float2((position.x + blue * edge + 0.5f) / (float)dimensions.x, v);
        Float2 uv1 = new Float2((position.x + nextBlue * edge + 0.5f) / (float)dimensions.x, v);
        Float3 a = PhysicalDisplayViewLutTexture.SampleLevel(LinearClamp, uv0, 0.0f).xyz;
        Float3 b = PhysicalDisplayViewLutTexture.SampleLevel(LinearClamp, uv1, 0.0f).xyz;
        Float3 srgbSignal = ShaderMath.Lerp(a, b, position.z - blue);
        return new Float3(DecodeTransfer(srgbSignal.x, 1u, 100.0f),
            DecodeTransfer(srgbSignal.y, 1u, 100.0f),
            DecodeTransfer(srgbSignal.z, 1u, 100.0f));
    }

    private static Float3 SampleDisplayColor(Float2 uv)
    {
        Float3 hdr = SamplePostHdr(uv);
        hdr += SampleLensArtifacts(uv);
        if (Constants.BloomIntensity > 0.0f)
        {
            hdr += BloomTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz * Constants.BloomIntensity;
        }
        bool debugBypass = (Constants.Flags & 1u) != 0u;
        Float3 mapped;
        if (debugBypass)
        {
            mapped = ShaderMath.Saturate(hdr);
        }
        else if ((Constants.ImagingFlags & 1u) != 0u)
        {
            mapped = ProcessPhysicalColor(hdr, uv);
        }
        else if (Constants.TonemapMode == 3u && Constants.OutputEncoding == 2u)
        {
            mapped = ShaderMath.Saturate(hdr);
        }
        else
        {
            Float3 exposed = hdr * Constants.Exposure;
            mapped = Constants.TonemapMode == 1u ? AgX(exposed)
                : Constants.TonemapMode == 2u ? NprGraphic(exposed)
                : Constants.TonemapMode == 3u ? ShaderMath.Saturate(exposed)
                : Constants.TonemapMode == 4u ? FilmicParametric(exposed) : AcesFilm(exposed);
            if (Constants.OutputEncoding != 2u)
            {
                Float2 centered = uv - 0.5f;
                mapped *= ShaderMath.Saturate(1.0f - ShaderMath.Dot(centered, centered) * Constants.VignetteStrength);
            }
        }
        bool physicalHdr = (Constants.ImagingFlags & 1u) != 0u && Constants.OutputEncoding != 0u;
        if (!physicalHdr && Constants.ColorBlindMode != 0u && Constants.ColorBlindStrength > 0.001f)
        {
            mapped = ApplyColorBlindFilter(mapped, Constants.ColorBlindMode, ShaderMath.Saturate(Constants.ColorBlindStrength));
        }
        if (!debugBypass && (Constants.ImagingFlags & 1u) == 0u)
        {
            mapped = ApplyTonemapGrade(mapped);
        }
        if ((Constants.ImagingFlags & 2u) != 0u)
        {
            mapped = FalseColorLuminance(hdr);
        }
        else
        {
            mapped = ApplyFilmGrain(mapped, uv);
        }

        Float3 display = (Constants.ImagingFlags & 1u) != 0u
            ? EncodeDisplayOutput(mapped * Constants.TonemapTint, Constants.OutputEncoding,
                Constants.TonemapSlope, Constants.TonemapToe)
            : Constants.OutputEncoding == 0u ? LinearToSrgb(mapped) : ShaderMath.Saturate(mapped);
        if (!debugBypass && Constants.OutputEncoding == 0u &&
            Constants.ColorGradingLutIndex != uint.MaxValue && Constants.ColorGradingLutIntensity > 0.0f)
        {
            display = ShaderMath.Lerp(display, SampleColorGradingLut(display), ShaderMath.Saturate(Constants.ColorGradingLutIntensity));
        }

        return display;
    }

    private static Float3 SampleHdr(Float2 uv) => HdrTexture.Sample(LinearClamp, uv).xyz;

    private static Float3 SamplePostHdr(Float2 uv)
    {
        if ((Constants.Flags & 1u) != 0u)
        {
            return SampleHdr(uv);
        }

        Float2 centered = uv - 0.5f;
        float radiusSquared = ShaderMath.Dot(centered, centered);
        Float2 distortedUv = uv + centered * (Constants.LensDistortion * radiusSquared);
        if (Constants.ChromaticAberration <= 0.0001f)
        {
            return SampleHdr(distortedUv);
        }

        UInt2 dimensions = HdrTexture.GetDimensions();
        float minDimension = dimensions.x < dimensions.y ? (float)dimensions.x : (float)dimensions.y;
        Float2 fringe = centered * (Constants.ChromaticAberration /
            ShaderMath.Max(minDimension, 1.0f));
        Float3 red = SampleHdr(distortedUv + fringe);
        Float3 green = SampleHdr(distortedUv);
        Float3 blue = SampleHdr(distortedUv - fringe);
        return new Float3(red.x, green.y, blue.z);
    }

    private static Float3 SampleBrightPass(Float2 uv)
    {
        if (uv.x < 0.0f || uv.y < 0.0f || uv.x > 1.0f || uv.y > 1.0f)
        {
            return new Float3(0.0f, 0.0f, 0.0f);
        }

        Float3 color = ShaderMath.Max(SampleHdr(uv), 0.0f);
        float luminance = ShaderMath.Dot(color,
            new Float3(0.2126f, 0.7152f, 0.0722f));
        float brightPass = ShaderMath.Saturate((luminance - 1.0f) /
            ShaderMath.Max(luminance, 0.0001f));
        return color * brightPass;
    }

    private static Float3 SampleLensArtifacts(Float2 uv)
    {
        if ((Constants.Flags & 1u) != 0u)
        {
            return new Float3(0.0f, 0.0f, 0.0f);
        }

        Float3 result = new Float3(0.0f, 0.0f, 0.0f);
        if (Constants.LensFlareIntensity > 0.0001f)
        {
            Float2 radial = uv - 0.5f;
            Float2 center = new Float2(0.5f);
            Float3 ghosts =
                SampleBrightPass(center - radial * 0.65f) * 0.32f +
                SampleBrightPass(center - radial * 1.15f) * 0.2f +
                SampleBrightPass(center + radial * 1.55f) * 0.13f +
                SampleBrightPass(center + radial * 2.3f) * 0.08f;
            float halo = ShaderMath.Exp2(-ShaderMath.Dot(radial, radial) * 10.0f);
            result += (ghosts + SampleBrightPass(uv) * (0.08f * halo)) *
                Constants.LensFlareIntensity;
        }

        if (Constants.LensDirtIntensity > 0.0001f)
        {
            Float3 dirt = Constants.LensDirtTextureIndex != uint.MaxValue
                ? LensDirtTexture.Sample(LinearClamp, uv).xyz
                : new Float3(
                    ShaderMath.Abs(Sin(uv.x * 71.0f + Sin(uv.y * 43.0f) * 9.0f)),
                    ShaderMath.Abs(Sin(uv.y * 83.0f + Sin(uv.x * 37.0f) * 11.0f)),
                    ShaderMath.Abs(Sin((uv.x + uv.y) * 59.0f)));
            result += SampleBrightPass(uv) * dirt *
                (Constants.LensDirtIntensity * 0.25f);
        }

        return result;
    }

    private static Float3 ApplyFilmGrain(Float3 color, Float2 uv)
    {
        if ((Constants.Flags & 1u) != 0u || Constants.FilmGrainIntensity <= 0.0001f)
        {
            return color;
        }

        UInt2 dimensions = HdrTexture.GetDimensions();
        Float2 pixel = uv * new Float2((float)dimensions.x, (float)dimensions.y);
        float seed = ShaderMath.Dot(pixel + new Float2((float)Constants.FrameIndex * 17.0f),
            new Float2(12.9898f, 78.233f));
        float value = Sin(seed) * 43758.5453f;
        float noise = value - ShaderMath.Floor(value) - 0.5f;
        float amount = ShaderMath.Saturate(Constants.FilmGrainIntensity) * 0.08f;
        Float3 grain = color + new Float3(noise * amount);
        return (Constants.ImagingFlags & 1u) != 0u && Constants.OutputEncoding != 0u
            ? ShaderMath.Max(grain, 0.0f)
            : ShaderMath.Saturate(grain);
    }

    private static Float3 FalseColorLuminance(Float3 color)
    {
        float luminance = ShaderMath.Dot(ShaderMath.Max(color, 0.0f),
            new Float3(0.2126f, 0.7152f, 0.0722f));
        float logLuminance = ShaderMath.Log2(ShaderMath.Max(luminance, 1e-10f));
        float range = ShaderMath.Max(Constants.FalseColorMaximumEv - Constants.FalseColorMinimumEv, 1e-5f);
        float value = ShaderMath.Saturate((logLuminance - Constants.FalseColorMinimumEv) / range);
        Float3 low = new Float3(0.0f, 0.05f, 1.0f);
        Float3 middle = new Float3(0.0f, 1.0f, 0.1f);
        Float3 high = new Float3(1.0f, 0.05f, 0.0f);
        Float3 colorRamp = value < 0.5f
            ? ShaderMath.Lerp(low, middle, value * 2.0f)
            : ShaderMath.Lerp(middle, high, (value - 0.5f) * 2.0f);
        if (logLuminance < Constants.FalseColorMinimumEv)
        {
            return new Float3(0.0f, 0.0f, 0.25f);
        }

        if (logLuminance > Constants.FalseColorMaximumEv)
        {
            return new Float3(1.0f, 1.0f, 1.0f);
        }

        return colorRamp;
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

    private static Float3 FilmicParametric(Float3 color)
    {
        float slope = ShaderMath.Max(Constants.TonemapSlope, 0.0001f);
        float toe = ShaderMath.Max(Constants.TonemapToe, 0.0001f);
        float shoulder = ShaderMath.Max(Constants.TonemapShoulder, 0.0001f);
        float whiteClip = ShaderMath.Max(Constants.TonemapWhiteClip, 0.0001f);
        float blackClip = ShaderMath.Max(Constants.TonemapBlackClip, 0.0f);
        return new Float3(
            FilmToneMap(color.x, slope, toe, shoulder, blackClip, whiteClip),
            FilmToneMap(color.y, slope, toe, shoulder, blackClip, whiteClip),
            FilmToneMap(color.z, slope, toe, shoulder, blackClip, whiteClip));
    }

    private static float FilmToneMap(float color, float slope, float toe, float shoulder,
        float blackClip, float whiteClip)
    {
        float logInput = ShaderMath.Log2(1.0f + ShaderMath.Max(color, 0.0f) * slope) + blackClip;
        float blackInput = blackClip;
        float mapped = FilmToneCurve(logInput, toe, shoulder);
        float black = FilmToneCurve(blackInput, toe, shoulder);
        float response = ShaderMath.Max(mapped - black, 0.0f);
        return response / (response + whiteClip);
    }

    private static float FilmToneCurve(float logInput, float toe, float shoulder)
    {
        float shoulderStart = toe + 1.0f;
        if (logInput <= toe)
        {
            return logInput * logInput / (2.0f * toe);
        }

        if (logInput <= shoulderStart)
        {
            return logInput - toe * 0.5f;
        }

        return toe * 0.5f + 1.0f + (logInput - shoulderStart) / shoulder;
    }

    private static Float3 ApplyTonemapGrade(Float3 color)
    {
        float luminance = ShaderMath.Dot(color, new Float3(0.2126f, 0.7152f, 0.0722f));
        color = ShaderMath.Lerp(new Float3(luminance), color, Constants.TonemapSaturation);
        color = (color - 0.5f) * Constants.TonemapContrast + 0.5f;
        return ShaderMath.Saturate(color * Constants.TonemapTint);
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

    private static Float3 ApplyColorBlindFilter(Float3 color, uint mode, float strength)
    {
        Float3 simulated;
        if (mode == 1u || mode == 4u)
        {
            simulated = new Float3(
                ShaderMath.Dot(color, new Float3(0.152286f, 1.052583f, -0.204868f)),
                ShaderMath.Dot(color, new Float3(0.114503f, 0.786281f, 0.099216f)),
                ShaderMath.Dot(color, new Float3(-0.003882f, -0.048116f, 1.051998f)));
        }
        else if (mode == 2u || mode == 5u)
        {
            simulated = new Float3(
                ShaderMath.Dot(color, new Float3(0.367322f, 0.860646f, -0.227968f)),
                ShaderMath.Dot(color, new Float3(0.280085f, 0.672501f, 0.047413f)),
                ShaderMath.Dot(color, new Float3(-0.011820f, 0.042940f, 0.968881f)));
        }
        else
        {
            simulated = new Float3(
                ShaderMath.Dot(color, new Float3(1.255528f, -0.076749f, -0.178779f)),
                ShaderMath.Dot(color, new Float3(-0.078411f, 0.930809f, 0.147602f)),
                ShaderMath.Dot(color, new Float3(0.004733f, 0.691367f, 0.303900f)));
        }

        Float3 target;
        if (mode <= 3u)
        {
            Float3 error = color - simulated;
            Float3 shift = mode == 3u
                ? new Float3(error.x + 0.7f * error.z, error.y + 0.7f * error.z, 0.0f)
                : new Float3(0.0f, 0.7f * error.x + error.y, 0.7f * error.x + error.z);
            target = ShaderMath.Saturate(color + shift);
        }
        else
        {
            target = ShaderMath.Saturate(simulated);
        }

        return ShaderMath.Lerp(color, target, strength);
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
        public float FilmGrainIntensity;
        public uint Flags;
        public uint TonemapMode;
        public uint OutputEncoding;
        public uint ColorGradingLutIndex;
        public uint BloomTextureIndex;
        public float BloomIntensity;
        public float ColorGradingLutIntensity;
        public float RetroDitherLevels;
        public uint FrameIndex;
        public uint ColorBlindMode;
        public float ColorBlindStrength;
        public float ChromaticAberration;
        public float TonemapSlope;
        public float TonemapToe;
        public float TonemapShoulder;
        public float TonemapBlackClip;
        public float TonemapWhiteClip;
        public float TonemapSaturation;
        public float TonemapContrast;
        public float LensDistortion;
        public Float3 TonemapTint;
        public float LensFlareIntensity;
        public uint ImagingFlags;
        public float LensDirtIntensity;
        public float LocalExposureStrength;
        public float LocalExposureRadiusPixels;
        public Float3 WhiteBalanceGains;
        public uint LensDirtTextureIndex;
        public float FalseColorMinimumEv;
        public float FalseColorMaximumEv;
        public uint PhysicalDisplayViewLutIndex;
        public uint PhysicalGradeLutIndex;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Position;

        public Float2 UV;
    }
}
