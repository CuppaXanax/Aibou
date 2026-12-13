using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Full-screen lighting passes: Preetham physical sky, GGX prefiltered octahedral IBL bake, half-resolution GTAO, bilateral
/// AO blur, indirect light composite with debug views, and reflective-shadow-map probe GI update.
/// </summary>
/// <remarks>
/// Each pass reads its parameters from the eight <see cref="LightingRootConstants"/> registers. Direct3D 12 addresses its
/// inputs through the bindless texture table, while WebGPU binds up to four inputs to fixed texture slots.
/// </remarks>
[AibouShader("AibouLighting", LogicalPath = "Passes/Lighting")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1823:Avoid unused private fields", Justification = "Shader binding fields reserve explicit WGSL/HLSL bind-group layout slots for the shader source generator.")]
internal static partial class LightingShader
{
    private const float Pi = 3.14159265f;

    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static LightingRootConstants rc;

    [ConstantBuffer]
    [HlslBinding(2)]
    [WgslBinding(0, 1, HasDynamicOffset = true)]
    private static Modules.BindingsModule.LightingConstants lightingConst;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> tex0;

    [WgslBinding(1, 1, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> tex1;

    [WgslBinding(1, 2, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> tex2;

    [WgslBinding(1, 3, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> tex3;

    [HlslBinding(1)]
    [WgslBinding(1, 4, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler linearClamp;

    [HlslBinding(0)]
    [WgslBinding(1, 5)]
    private static GpuSampler linearWrap;

    /// <summary>
    /// Generates a full-screen triangle from the vertex index.
    /// </summary>
    /// <param name="vertexId">The vertex index (0, 1, or 2).</param>
    /// <returns>The clip-space position at the far plane and the texture coordinate.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static FullscreenVSOut LightingVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        FullscreenVSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 1.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    /// <summary>
    /// Renders the Preetham sky and the sun disk behind the scene.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>The sky radiance.</returns>
    /// <remarks>
    /// Registers R0 to R3 hold the rows of the inverse view-projection matrix, and R4.yzw holds the linear sun color.
    /// </remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 SkyPS(FullscreenVSOut input)
    {
        Float4 r0 = AsFloat(rc.R0);
        Float4 r1 = AsFloat(rc.R1);
        Float4 r2 = AsFloat(rc.R2);
        Float4 r3 = AsFloat(rc.R3);
        Float4 sunCol = AsFloat(rc.R4);
        Float2 ndc = new Float2(input.UV.x * 2.0f - 1.0f, 1.0f - input.UV.y * 2.0f);
        Float4 pNear = r0 * ndc.x + r1 * ndc.y + r3;
        Float4 pFar = r0 * ndc.x + r1 * ndc.y + r2 + r3;
        Float3 rayDir = Normalize(pFar.xyz / pFar.w - pNear.xyz / pNear.w);
        Float3 sky = EvalPreethamSky(rayDir);
        float cosAng = Dot(rayDir, lightingConst.SunToward.xyz);
        float disk = Smoothstep(lightingConst.SunToward.w - 0.0001f, lightingConst.SunToward.w + 0.00005f, cosAng);
        sky += sunCol.yzw * disk * 6.0f;
        return new Float4(sky, 1.0f);
    }

    /// <summary>
    /// Prefilters the sky radiance for one roughness level of the octahedral IBL atlas.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>The prefiltered radiance.</returns>
    /// <remarks>R0.z holds the sample count and R1.x the roughness bits.</remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 IblBakePS(FullscreenVSOut input)
    {
        uint sampleCount = Max(rc.R0.z, 1u);
        float roughness = AsFloat(rc.R1.x);
        Float3 n = OctDecode(input.UV);
        Float3 v = n;
        if (roughness < 0.01f)
        {
            return new Float4(EvalPreethamSky(n), 1.0f);
        }

        Float3 prefiltered = new Float3(0.0f);
        float totalWeight = 0.0f;
        for (uint i = 0u; i < sampleCount; i++)
        {
            Float2 xi = Hammersley(i, sampleCount);
            Float3 h = ImportanceSampleGgx(xi, n, roughness);
            Float3 l = Normalize(h * (2.0f * Dot(v, h)) - v);
            float nDotL = Max(Dot(n, l), 0.0f);
            if (nDotL > 0.0f)
            {
                prefiltered += EvalPreethamSky(l) * nDotL;
                totalWeight += nDotL;
            }
        }

        return new Float4(prefiltered / Max(totalWeight, 1e-4f), 1.0f);
    }

    /// <summary>
    /// Computes half-resolution ground-truth ambient occlusion from the normal-depth target.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>The ambient visibility (x) and the linear view depth (y).</returns>
    /// <remarks>
    /// R0 holds the normal-depth index, frame index, and inverse half resolution; R1 the projection info; R2 to R4 the view
    /// matrix rows; and R5 the radius, intensity, maximum distance, and falloff.
    /// </remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float2 GtaoPS(FullscreenVSOut input)
    {
        uint normalDepthIdx = rc.R0.x;
        uint frameIndex = rc.R0.y;
        Float2 invHalfRes = new Float2(AsFloat(rc.R0.z), AsFloat(rc.R0.w));
        Float4 projInfo = AsFloat(rc.R1);
        Float4 viewRow0 = AsFloat(rc.R2);
        Float4 viewRow1 = AsFloat(rc.R3);
        Float4 viewRow2 = AsFloat(rc.R4);
        Float4 gtaoParams = AsFloat(rc.R5);
        Float4 nd = SampleSlot0(normalDepthIdx, input.UV);
        float centerDepth = nd.w;
        if (centerDepth <= 0.0001f || centerDepth > gtaoParams.z)
        {
            return new Float2(1.0f, centerDepth);
        }

        Float3 nw = Normalize(nd.xyz);
        Float3 nv = Normalize(new Float3(Dot(viewRow0.xyz, nw), Dot(viewRow1.xyz, nw), Dot(viewRow2.xyz, nw)));
        Float3 p = new Float3(
            (input.UV.x * 2.0f - 1.0f) * projInfo.x * centerDepth,
            (1.0f - input.UV.y * 2.0f) * projInfo.y * centerDepth,
            -centerDepth);
        Float3 v = Normalize(-p);
        float worldRadius = gtaoParams.x;
        float screenRadiusPx = Clamp((worldRadius * projInfo.z) / Max(centerDepth, 0.05f), 3.0f, 48.0f);
        Float2 pxPos = Floor(input.Position.xy);
        float noise = Frac(52.9829189f * Frac(Dot(pxPos, new Float2(0.06711056f, 0.00583715f))) + (float)(frameIndex & 63u) * 0.61803399f);
        float visibility = 0.0f;
        const int sliceCount = 4;
        const int stepCount = 4;
        for (int s = 0; s < sliceCount; s++)
        {
            float phi = ((float)s + noise) * (Pi / (float)sliceCount);
            Float2 dir = new Float2(Cos(phi), Sin(phi));
            Float3 sliceDir = new Float3(dir.x, -dir.y, 0.0f);
            Float3 orthoDir = sliceDir - v * Dot(sliceDir, v);
            Float3 axis = Normalize(Cross(sliceDir, v));
            Float3 projN = nv - axis * Dot(nv, axis);
            float projNLen = Max(Length(projN), 1e-4f);
            float cosN = Clamp(Dot(projN / projNLen, v), -1.0f, 1.0f);
            float nAngle = Sign(Dot(orthoDir, projN)) * Acos(cosN);
            float hMax0 = -1.0f;
            float hMax1 = -1.0f;
            for (int k = 1; k <= stepCount; k++)
            {
                float fracK = ((float)k - 0.25f) / (float)stepCount;
                Float2 off = dir * (fracK * screenRadiusPx) * invHalfRes;
                Float2 uv0 = Saturate(input.UV + off);
                Float2 uv1 = Saturate(input.UV - off);
                float d0 = SampleSlot0(normalDepthIdx, uv0).w;
                float d1 = SampleSlot0(normalDepthIdx, uv1).w;
                if (d0 > 0.0001f)
                {
                    hMax0 = Max(hMax0, HorizonCosine(uv0, d0, p, v, projInfo, worldRadius, gtaoParams.w));
                }

                if (d1 > 0.0001f)
                {
                    hMax1 = Max(hMax1, HorizonCosine(uv1, d1, p, v, projInfo, worldRadius, gtaoParams.w));
                }
            }

            float h0 = Clamp(Acos(Clamp(hMax0, -1.0f, 1.0f)), nAngle - 1.5707963f, nAngle + 1.5707963f);
            float h1 = Clamp(-Acos(Clamp(hMax1, -1.0f, 1.0f)), nAngle - 1.5707963f, nAngle + 1.5707963f);
            float arc = 0.25f * (-Cos(2.0f * h0 - nAngle) + cosN + 2.0f * h0 * Sin(nAngle))
                + 0.25f * (-Cos(2.0f * h1 - nAngle) + cosN + 2.0f * h1 * Sin(nAngle));
            visibility += projNLen * Max(arc, 0.0f);
        }

        float ao = Saturate(visibility / (float)sliceCount);
        ao = Pow(ao, gtaoParams.y);
        return new Float2(ao, centerDepth);
    }

    /// <summary>
    /// Applies a depth-aware 5x5 Gaussian blur to the raw ambient occlusion.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>The blurred visibility (x) and the center view depth (y).</returns>
    /// <remarks>R0 holds the raw AO index, the depth sigma bits, and the inverse half resolution.</remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float2 AoBlurPS(FullscreenVSOut input)
    {
        uint aoRawIdx = rc.R0.x;
        float depthSigma = Max(AsFloat(rc.R0.y), 0.001f);
        Float2 invHalfRes = new Float2(AsFloat(rc.R0.z), AsFloat(rc.R0.w));
        Float2 center = SampleSlot0(aoRawIdx, input.UV).xy;
        float centerD = center.y;
        if (centerD <= 0.0001f)
        {
            return new Float2(1.0f, 0.0f);
        }

        float sumAo = 0.0f;
        float sumW = 0.0f;
        float invDepthDenom = 1.0f / Max(centerD * depthSigma, 0.001f);
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                Float2 uv = Saturate(input.UV + new Float2((float)x, (float)y) * invHalfRes);
                Float2 s = SampleSlot0(aoRawIdx, uv).xy;
                float spatialW = Exp(-0.5f * (float)(x * x + y * y) / 2.25f);
                float depthW = s.y > 0.0001f ? Exp(-Abs(s.y - centerD) * invDepthDenom) : 0.0f;
                float w = spatialW * depthW;
                sumAo += s.x * w;
                sumW += w;
            }
        }

        return new Float2(sumAo / Max(sumW, 1e-4f), centerD);
    }

    /// <summary>
    /// Composites the indirect light with ambient occlusion, or renders one of the lighting debug views.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>The indirect radiance to add to the HDR target, or the debug view color.</returns>
    /// <remarks>
    /// R0 holds the indirect, final AO, and normal-depth indices and the debug view; R2.x holds the flags (bit 0 enables AO).
    /// </remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 CompositePS(FullscreenVSOut input)
    {
        uint indirectIdx = rc.R0.x;
        uint aoFinalIdx = rc.R0.y;
        uint normalDepthIdx = rc.R0.z;
        uint debugView = rc.R0.w;
        uint flags = rc.R2.x;
        Float4 indirect;
        Float2 aoSample;
        Float4 nd;
        if (ShaderTarget.IsWgsl)
        {
            indirect = tex0.SampleLevel(linearClamp, input.UV, 0.0f);
            aoSample = tex1.SampleLevel(linearClamp, input.UV, 0.0f).xy;
            nd = tex2.SampleLevel(linearClamp, input.UV, 0.0f);
        }
        else
        {
            indirect = BindlessTextures[NonUniform(indirectIdx)].SampleLevel(linearClamp, input.UV, 0.0f);
            aoSample = new Float2(1.0f);
            if (aoFinalIdx != 0xFFFFFFFFu)
            {
                aoSample = BindlessTextures[NonUniform(aoFinalIdx)].SampleLevel(linearClamp, input.UV, 0.0f).xy;
            }

            nd = BindlessTextures[NonUniform(normalDepthIdx)].SampleLevel(linearClamp, input.UV, 0.0f);
        }

        bool skipAo = indirect.w < 0.0f;
        float shadowVis = skipAo ? -indirect.w - 0.001f : indirect.w;
        float ao = (flags & 1u) != 0u && !skipAo ? aoSample.x : 1.0f;
        if (debugView == 0u)
        {
            if (nd.w <= 0.0001f)
            {
                return new Float4(0.0f);
            }

            return new Float4(indirect.xyz * ao, 0.0f);
        }

        if (debugView == 1u)
        {
            return CascadeDebugColor(nd.w);
        }

        if (debugView == 2u)
        {
            float s = nd.w > 0.0001f ? shadowVis : 1.0f;
            return new Float4(s, s, s, 1.0f);
        }

        if (debugView == 3u)
        {
            float v = nd.w > 0.0001f ? ao : 1.0f;
            return new Float4(v, v, v, 1.0f);
        }

        if (debugView == 4u)
        {
            return new Float4(indirect.xyz, 1.0f);
        }

        if (debugView == 5u)
        {
            if (nd.w <= 0.0001f)
            {
                return new Float4(0.0f, 0.0f, 0.0f, 1.0f);
            }

            return new Float4(Normalize(nd.xyz) * 0.5f + 0.5f, 1.0f);
        }

        return new Float4(indirect.xyz * ao, 1.0f);
    }

    /// <summary>
    /// Injects reflective shadow map texels into the SH-L1 irradiance probe atlas with temporal hysteresis.
    /// </summary>
    /// <param name="input">The full-screen interpolants; each atlas texel stores one color channel of one probe.</param>
    /// <returns>The SH-L1 coefficients of the texel's probe and channel.</returns>
    /// <remarks>
    /// R0 holds the previous atlas index, frame index, samples per probe, and flags (bit 0 resets history); R1 holds the
    /// hysteresis, sample area, minimum squared distance, and sun intensity bits.
    /// </remarks>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 GiUpdatePS(FullscreenVSOut input)
    {
        uint prevAtlasIdx = rc.R0.x;
        uint frameIndex = rc.R0.y;
        uint samplesPerProbe = Max(rc.R0.z, 1u);
        uint flags = rc.R0.w;
        float hysteresis = AsFloat(rc.R1.x);
        float sampleArea = AsFloat(rc.R1.y);
        float minDist2 = Max(AsFloat(rc.R1.z), 0.01f);
        float sunIntensity = AsFloat(rc.R1.w);
        int tx = (int)input.Position.x;
        int ty = (int)input.Position.y;
        int dimX = (int)lightingConst.GiGridDims.x;
        int dimY = (int)lightingConst.GiGridDims.y;
        int dimZ = (int)lightingConst.GiGridDims.z;
        int i = tx / 3;
        int ch = tx - i * 3;
        int k = ty / Max(dimY, 1);
        int j = ty - k * dimY;
        if (i >= dimX || j >= dimY || k >= dimZ)
        {
            return new Float4(0.0f);
        }

        Float3 probePos = lightingConst.GiGridOrigin.xyz + new Float3((float)i, (float)j, (float)k) * lightingConst.GiGridOrigin.w;
        Float4 sh = new Float4(0.0f);
        const float c0 = 0.28209479f * Pi;
        const float c1 = 0.48860251f * (2.0f * Pi / 3.0f);
        for (uint s = 0u; s < samplesPerProbe; s++)
        {
            uint gx = s & 7u;
            uint gy = (s >> 3) & 7u;
            Float2 jitter = Hash23((uint)tx + gx * 17u, (uint)ty + gy * 31u, frameIndex + s);
            Float2 uv = (new Float2((float)gx, (float)gy) + jitter) * 0.125f;
            Float4 posS = SampleSlot2(lightingConst.RsmTexIndices.z, uv);
            if (posS.w < 0.5f)
            {
                continue;
            }

            Float3 alb = SampleSlot0(lightingConst.RsmTexIndices.x, uv).xyz;
            Float3 nrm = Normalize(SampleSlot1(lightingConst.RsmTexIndices.y, uv).xyz * 2.0f - 1.0f);
            Float3 toProbe = probePos - posS.xyz;
            float dist2 = Dot(toProbe, toProbe);
            float dist = Sqrt(Max(dist2, 1e-6f));
            Float3 dir = toProbe / dist;
            float vplCos = Max(Dot(nrm, dir), 0.0f);
            float nDotSun = Max(Dot(nrm, lightingConst.SunToward.xyz), 0.0f);
            float formFactor = (vplCos * sampleArea) / Max(dist2, minDist2);
            float chAlbedo = ch == 0 ? alb.x : (ch == 1 ? alb.y : alb.z);
            float rad = Min((chAlbedo / Pi) * sunIntensity * nDotSun * formFactor, 8.0f);
            Float3 omegaIn = -dir;
            sh += new Float4(rad * c0, rad * c1 * omegaIn.y, rad * c1 * omegaIn.z, rad * c1 * omegaIn.x);
        }

        if ((flags & 1u) != 0u || prevAtlasIdx == 0xFFFFFFFFu)
        {
            return sh;
        }

        Float4 prev;
        if (ShaderTarget.IsWgsl)
        {
            prev = tex3.Load(new Int3(tx, ty, 0));
        }
        else
        {
            prev = BindlessTextures[NonUniform(prevAtlasIdx)].Load(new Int3(tx, ty, 0));
        }

        return Lerp(prev, sh, hysteresis);
    }

    private static Float4 SampleSlot0(uint bindlessIndex, Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            return tex0.SampleLevel(linearClamp, uv, 0.0f);
        }
        else
        {
            return BindlessTextures[NonUniform(bindlessIndex)].SampleLevel(linearClamp, uv, 0.0f);
        }
    }

    private static Float4 SampleSlot1(uint bindlessIndex, Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            return tex1.SampleLevel(linearClamp, uv, 0.0f);
        }
        else
        {
            return BindlessTextures[NonUniform(bindlessIndex)].SampleLevel(linearClamp, uv, 0.0f);
        }
    }

    private static Float4 SampleSlot2(uint bindlessIndex, Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            return tex2.SampleLevel(linearClamp, uv, 0.0f);
        }
        else
        {
            return BindlessTextures[NonUniform(bindlessIndex)].SampleLevel(linearClamp, uv, 0.0f);
        }
    }

    private static float HorizonCosine(Float2 uv, float depth, Float3 p, Float3 v, Float4 projInfo, float worldRadius, float falloffScale)
    {
        Float3 ps = new Float3((uv.x * 2.0f - 1.0f) * projInfo.x * depth, (1.0f - uv.y * 2.0f) * projInfo.y * depth, -depth);
        Float3 diff = ps - p;
        float dist = Length(diff);
        float falloff = Saturate((worldRadius - dist) / Max(worldRadius * falloffScale, 0.01f));
        float h = Dot(diff / Max(dist, 1e-4f), v);
        return Lerp(-1.0f, h, falloff);
    }

    private static Float4 CascadeDebugColor(float depth)
    {
        if (depth <= 0.0001f)
        {
            return new Float4(0.0f, 0.0f, 0.0f, 1.0f);
        }

        if (depth < lightingConst.CascadeSplits.x)
        {
            return new Float4(1.0f, 0.15f, 0.15f, 1.0f);
        }

        if (depth < lightingConst.CascadeSplits.y)
        {
            return new Float4(0.15f, 1.0f, 0.15f, 1.0f);
        }

        if (depth < lightingConst.CascadeSplits.z)
        {
            return new Float4(0.15f, 0.35f, 1.0f, 1.0f);
        }

        if (depth < lightingConst.CascadeSplits.w)
        {
            return new Float4(1.0f, 1.0f, 1.0f, 1.0f);
        }

        return new Float4(0.4f, 0.4f, 0.4f, 1.0f);
    }

    private static Float3 EvalPerez(float cosTheta, float gamma, float cosGamma)
    {
        float invCos = 1.0f / Max(cosTheta, 0.01f);
        float cg2 = cosGamma * cosGamma;
        return (1.0f + lightingConst.PerezA.xyz * Exp(lightingConst.PerezB.xyz * invCos))
            * (1.0f + lightingConst.PerezC.xyz * Exp(lightingConst.PerezD.xyz * gamma) + lightingConst.PerezE.xyz * cg2);
    }

    private static Float3 EvalPreethamSky(Float3 dir)
    {
        float scale = lightingConst.ZenithYxy.w;
        if (scale <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 d = Normalize(dir);
        if (d.y < 0.0f)
        {
            return lightingConst.GroundRadiance.xyz;
        }

        float cosTheta = Max(d.y, 0.01f);
        float cosGamma = Clamp(Dot(d, lightingConst.SunToward.xyz), -1.0f, 1.0f);
        float gamma = Acos(cosGamma);
        float cosThetaS = Clamp(lightingConst.SunToward.y, 0.008726535f, 1.0f);
        float thetaS = Acos(cosThetaS);
        Float3 fDir = EvalPerez(cosTheta, gamma, cosGamma);
        Float3 fZen = EvalPerez(1.0f, thetaS, cosThetaS);
        float lum = Max(lightingConst.ZenithYxy.x * (fDir.x / Max(fZen.x, 1e-4f)), 0.0f);
        float cx = lightingConst.ZenithYxy.y * (fDir.y / Max(fZen.y, 1e-4f));
        float cy = Max(lightingConst.ZenithYxy.z * (fDir.z / Max(fZen.z, 1e-4f)), 1e-4f);
        float bigX = (cx / cy) * lum;
        float bigZ = ((1.0f - cx - cy) / cy) * lum;
        Float3 rgb = new Float3(
            3.2404542f * bigX - 1.5371385f * lum - 0.4985314f * bigZ,
            -0.9692660f * bigX + 1.8760108f * lum + 0.0415560f * bigZ,
            0.0556434f * bigX - 0.2040259f * lum + 1.0572252f * bigZ);
        return Max(rgb, new Float3(0.0f)) * scale;
    }

    private static Float3 OctDecode(Float2 uv)
    {
        Float2 f = uv * 2.0f - 1.0f;
        Float3 n = new Float3(f.x, 1.0f - Abs(f.x) - Abs(f.y), f.y);
        float t = Saturate(-n.y);
        n.x += n.x >= 0.0f ? -t : t;
        n.z += n.z >= 0.0f ? -t : t;
        return Normalize(n);
    }

    private static float RadicalInverseVdC(uint value)
    {
        uint bits = (value << 16) | (value >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        return (float)bits * 2.3283064365386963e-10f;
    }

    private static Float2 Hammersley(uint i, uint n)
    {
        return new Float2((float)i / (float)n, RadicalInverseVdC(i));
    }

    private static Float3 ImportanceSampleGgx(Float2 xi, Float3 n, float roughness)
    {
        float a = roughness * roughness;
        float phi = 6.283185307f * xi.x;
        float cosTheta = Sqrt((1.0f - xi.y) / Max(1.0f + (a * a - 1.0f) * xi.y, 1e-5f));
        float sinTheta = Sqrt(Max(1.0f - cosTheta * cosTheta, 0.0f));
        Float3 h = new Float3(Cos(phi) * sinTheta, Sin(phi) * sinTheta, cosTheta);
        Float3 up = Abs(n.y) < 0.999f ? new Float3(0.0f, 1.0f, 0.0f) : new Float3(1.0f, 0.0f, 0.0f);
        Float3 tangent = Normalize(Cross(up, n));
        Float3 bitangent = Cross(n, tangent);
        return Normalize(tangent * h.x + bitangent * h.y + n * h.z);
    }

    private static Float2 Hash23(uint px, uint py, uint pz)
    {
        uint x = px * 374761393u + py * 668265263u + pz * 2147483647u;
        uint y = px * 1274126177u + py * 374761393u + pz * 668265263u;
        x ^= x >> 13;
        y ^= y >> 13;
        x *= 1274126177u;
        y *= 1274126177u;
        x ^= x >> 16;
        y ^= y >> 16;
        return new Float2((float)(x & 0xFFFFu), (float)(y & 0xFFFFu)) / 65536.0f;
    }

    /// <summary>The eight 128-bit root constant registers shared by the lighting passes.</summary>
    internal struct LightingRootConstants
    {
        /// <summary>Register 0.</summary>
        public UInt4 R0;

        /// <summary>Register 1.</summary>
        public UInt4 R1;

        /// <summary>Register 2.</summary>
        public UInt4 R2;

        /// <summary>Register 3.</summary>
        public UInt4 R3;

        /// <summary>Register 4.</summary>
        public UInt4 R4;

        /// <summary>Register 5.</summary>
        public UInt4 R5;

        /// <summary>Register 6.</summary>
        public UInt4 R6;

        /// <summary>Register 7.</summary>
        public UInt4 R7;
    }

    /// <summary>The full-screen triangle interpolants.</summary>
    internal struct FullscreenVSOut
    {
        /// <summary>The clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>The texture coordinate.</summary>
        public Float2 UV;
    }
}