using Aibou.Rendering.Shaders.Graph;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in HLSL (SM 6.0) shaders compiled via DXC:
/// 1. MainScene (4-cascade CSM PCF, Preetham SH9 + octahedral IBL + SH-L1 probe GI, 4-MRT, RSM, skinned shadows)
/// 2. Lighting (Preetham physical sky, GGX IBL octahedral strip bake, half-res GTAO, bilateral AO blur, indirect composite + debug views, RSM probe GI update)
/// 3. PostProcess (bindless HDR exposure + ACES / AgX / NPR graphic tone mapping + vignette + piecewise sRGB encode + debug bypass)
/// 4. UiOverlay (2D screen-space UI)
/// </summary>
public static class BuiltInShaders
{
    private static readonly Lazy<string> LazyMainSceneHlsl = new(() =>
    {
        var generated = new InMemoryShaderSourceProvider();
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl: false);
        generated.SetSource(surfacePath, ShaderGraphCompiler.Compile(BuiltInShaderGraphs.StandardPbr()).Hlsl);
        var provider = new CompositeShaderSourceProvider(generated, new EmbeddedShaderSourceProvider());
        var preprocessor = new ShaderPreprocessor(provider);
        var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath
        };
        return preprocessor.Preprocess("Hlsl/Passes/ForwardMain.hlsl", defines: null, virtualIncludes: virtualIncludes, emitLineDirectives: true);
    });

    /// <summary>
    /// Gets the lazily flattened HLSL source for the default forward main scene shader.
    /// </summary>
    public static string MainSceneHlsl => LazyMainSceneHlsl.Value;

    /// <summary>
    /// Gets the HLSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    public static string LightingHlsl => LightingHlslSource;

    private const string LightingHlslSource = """
    cbuffer LightingRootConstants : register(b0, space0)
    {
        uint4 R0;
        uint4 R1;
        uint4 R2;
        uint4 R3;
        uint4 R4;
        uint4 R5;
        uint4 R6;
        uint4 R7;
    };

    cbuffer LightingConstants : register(b2, space0)
    {
        float4x4 CascadeViewProj[4];
        float4   CascadeSplits;
        float4   CascadeTexelWorldSize;
        float4   ShadowParams;
        float4   CameraForward;
        float4   SkySh9[9];
        float4   PerezA;
        float4   PerezB;
        float4   PerezC;
        float4   PerezD;
        float4   PerezE;
        float4   ZenithYxy;
        float4   SunToward;
        float4   GroundRadiance;
        float4   SkyParams;
        float4   GiGridOrigin;
        float4   GiGridDims;
        uint4    TexIndices;
        uint4    RsmTexIndices;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> Tex0 : register(t0, space1);
    Texture2D<float4> Tex1 : register(t1, space1);
    Texture2D<float4> Tex2 : register(t2, space1);
    Texture2D<float4> Tex3 : register(t3, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearWrap  : register(s0, space0);
    SamplerState LinearClamp : register(s1, space0);

    struct FullscreenVSOut
    {
        float4 Position : SV_POSITION;
        float2 UV       : TEXCOORD0;
    };

    FullscreenVSOut LightingVS(uint vertexId : SV_VertexID)
    {
        FullscreenVSOut o;
        float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
        o.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 1.0, 1.0);
        o.UV = uv;
        return o;
    }

    float3 EvalPerez(float cosTheta, float gamma, float cosGamma)
    {
        float invCos = 1.0 / max(cosTheta, 0.01);
        float cg2 = cosGamma * cosGamma;
        return (1.0 + PerezA.xyz * exp(PerezB.xyz * invCos))
             * (1.0 + PerezC.xyz * exp(PerezD.xyz * gamma) + PerezE.xyz * cg2);
    }

    float3 EvalPreethamSky(float3 dir)
    {
        float scale = ZenithYxy.w;
        if (scale <= 0.0) return float3(0.0, 0.0, 0.0);

        float3 d = normalize(dir);
        if (d.y < 0.0)
        {
            return GroundRadiance.rgb;
        }

        float cosTheta = max(d.y, 0.01);
        float cosGamma = clamp(dot(d, SunToward.xyz), -1.0, 1.0);
        float gamma = acos(cosGamma);
        float cosThetaS = clamp(SunToward.y, 0.008726535, 1.0);
        float thetaS = acos(cosThetaS);

        float3 fDir = EvalPerez(cosTheta, gamma, cosGamma);
        float3 fZen = EvalPerez(1.0, thetaS, cosThetaS);

        float Y = max(ZenithYxy.x * (fDir.x / max(fZen.x, 1e-4)), 0.0);
        float x = ZenithYxy.y * (fDir.y / max(fZen.y, 1e-4));
        float y = max(ZenithYxy.z * (fDir.z / max(fZen.z, 1e-4)), 1e-4);

        float X = (x / y) * Y;
        float Z = ((1.0 - x - y) / y) * Y;

        float3 rgb;
        rgb.r =  3.2404542 * X - 1.5371385 * Y - 0.4985314 * Z;
        rgb.g = -0.9692660 * X + 1.8760108 * Y + 0.0415560 * Z;
        rgb.b =  0.0556434 * X - 0.2040259 * Y + 1.0572252 * Z;
        return max(rgb, 0.0) * scale;
    }

    float3 OctDecode(float2 uv)
    {
        float2 f = uv * 2.0 - 1.0;
        float3 n = float3(f.x, 1.0 - abs(f.x) - abs(f.y), f.y);
        float t = saturate(-n.y);
        n.x += (n.x >= 0.0 ? -t : t);
        n.z += (n.z >= 0.0 ? -t : t);
        return normalize(n);
    }

    float RadicalInverseVdC(uint bits)
    {
        bits = (bits << 16u) | (bits >> 16u);
        bits = ((bits & 0x55555555u) << 1u) | ((bits & 0xAAAAAAAAu) >> 1u);
        bits = ((bits & 0x33333333u) << 2u) | ((bits & 0xCCCCCCCCu) >> 2u);
        bits = ((bits & 0x0F0F0F0Fu) << 4u) | ((bits & 0xF0F0F0F0u) >> 4u);
        bits = ((bits & 0x00FF00FFu) << 8u) | ((bits & 0xFF00FF00u) >> 8u);
        return float(bits) * 2.3283064365386963e-10;
    }

    float2 Hammersley(uint i, uint n)
    {
        return float2(float(i) / float(n), RadicalInverseVdC(i));
    }

    float3 ImportanceSampleGgx(float2 xi, float3 N, float roughness)
    {
        float a = roughness * roughness;
        float phi = 6.283185307 * xi.x;
        float cosTheta = sqrt((1.0 - xi.y) / max(1.0 + (a * a - 1.0) * xi.y, 1e-5));
        float sinTheta = sqrt(max(1.0 - cosTheta * cosTheta, 0.0));

        float3 H = float3(cos(phi) * sinTheta, sin(phi) * sinTheta, cosTheta);
        float3 up = abs(N.y) < 0.999 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
        float3 tangent = normalize(cross(up, N));
        float3 bitangent = cross(N, tangent);
        return normalize(tangent * H.x + bitangent * H.y + N * H.z);
    }

    float4 SkyPS(FullscreenVSOut input) : SV_TARGET0
    {
        float4 r0 = asfloat(R0);
        float4 r1 = asfloat(R1);
        float4 r2 = asfloat(R2);
        float4 r3 = asfloat(R3);
        float4 sunCol = asfloat(R4); // y=r, z=g, w=b

        float2 ndc = float2(input.UV.x * 2.0 - 1.0, 1.0 - input.UV.y * 2.0);
        float4 pNear = ndc.x * r0 + ndc.y * r1 + r3;
        float4 pFar  = ndc.x * r0 + ndc.y * r1 + r2 + r3;
        float3 rayDir = normalize(pFar.xyz / pFar.w - pNear.xyz / pNear.w);

        float3 sky = EvalPreethamSky(rayDir);
        float cosAng = dot(rayDir, SunToward.xyz);
        float disk = smoothstep(SunToward.w - 0.0001, SunToward.w + 0.00005, cosAng);
        sky += float3(sunCol.y, sunCol.z, sunCol.w) * disk * 6.0;
        return float4(sky, 1.0);
    }

    float4 IblBakePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint sampleCount = max(R0.z, 1u);
        float roughness = asfloat(R1.x);
        float3 N = OctDecode(input.UV);
        float3 V = N;

        if (roughness < 0.01)
        {
            return float4(EvalPreethamSky(N), 1.0);
        }

        float3 prefiltered = float3(0.0, 0.0, 0.0);
        float totalWeight = 0.0;
        for (uint i = 0u; i < sampleCount; i++)
        {
            float2 xi = Hammersley(i, sampleCount);
            float3 H = ImportanceSampleGgx(xi, N, roughness);
            float3 L = normalize(2.0 * dot(V, H) * H - V);
            float NdotL = max(dot(N, L), 0.0);
            if (NdotL > 0.0)
            {
                prefiltered += EvalPreethamSky(L) * NdotL;
                totalWeight += NdotL;
            }
        }
        return float4(prefiltered / max(totalWeight, 1e-4), 1.0);
    }

    float2 GtaoPS(FullscreenVSOut input) : SV_TARGET0
    {
        uint normalDepthIdx = R0.x;
        uint frameIndex = R0.y;
        float2 invHalfRes = float2(asfloat(R0.z), asfloat(R0.w));
        float4 projInfo = asfloat(R1);
        float4 viewRow0 = asfloat(R2);
        float4 viewRow1 = asfloat(R3);
        float4 viewRow2 = asfloat(R4);
        float4 gtaoParams = asfloat(R5); // x=radius, y=intensity, z=maxDist, w=falloff

        #ifdef AIBOU_WEBGPU
        float4 nd = Tex0.SampleLevel(LinearClamp, input.UV, 0.0);
        #else
        Texture2D<float4> ndTex = BindlessTextures[NonUniformResourceIndex(normalDepthIdx)];
        float4 nd = ndTex.SampleLevel(LinearClamp, input.UV, 0.0);
        #endif

        float centerDepth = nd.w;
        if (centerDepth <= 0.0001 || centerDepth > gtaoParams.z)
        {
            return float2(1.0, centerDepth);
        }

        float3 Nw = normalize(nd.xyz);
        float3 Nv = normalize(float3(dot(viewRow0.xyz, Nw), dot(viewRow1.xyz, Nw), dot(viewRow2.xyz, Nw)));
        float3 P = float3(
            (input.UV.x * 2.0 - 1.0) * projInfo.x * centerDepth,
            (1.0 - input.UV.y * 2.0) * projInfo.y * centerDepth,
            -centerDepth);
        float3 V = normalize(-P);

        float worldRadius = gtaoParams.x;
        float screenRadiusPx = clamp((worldRadius * projInfo.z) / max(centerDepth, 0.05), 3.0, 48.0);
        float2 pxPos = floor(input.Position.xy);
        float noise = frac(52.9829189 * frac(dot(pxPos, float2(0.06711056, 0.00583715))) + float(frameIndex & 63u) * 0.61803399);

        float visibility = 0.0;
        const int sliceCount = 4;
        const int stepCount = 4;
        for (int s = 0; s < sliceCount; s++)
        {
            float phi = (float(s) + noise) * (3.14159265 / float(sliceCount));
            float2 dir = float2(cos(phi), sin(phi));
            float3 sliceDir = float3(dir.x, -dir.y, 0.0);
            float3 orthoDir = sliceDir - dot(sliceDir, V) * V;
            float3 axis = normalize(cross(sliceDir, V));
            float3 projN = Nv - axis * dot(Nv, axis);
            float projNLen = max(length(projN), 1e-4);
            float cosN = clamp(dot(projN / projNLen, V), -1.0, 1.0);
            float nAngle = sign(dot(orthoDir, projN)) * acos(cosN);

            float hMax0 = -1.0;
            float hMax1 = -1.0;
            for (int k = 1; k <= stepCount; k++)
            {
                float fracK = (float(k) - 0.25) / float(stepCount);
                float2 off = dir * (fracK * screenRadiusPx) * invHalfRes;

                float2 uv0 = saturate(input.UV + off);
                float2 uv1 = saturate(input.UV - off);
                #ifdef AIBOU_WEBGPU
                float d0 = Tex0.SampleLevel(LinearClamp, uv0, 0.0).w;
                float d1 = Tex0.SampleLevel(LinearClamp, uv1, 0.0).w;
                #else
                float d0 = ndTex.SampleLevel(LinearClamp, uv0, 0.0).w;
                float d1 = ndTex.SampleLevel(LinearClamp, uv1, 0.0).w;
                #endif

                if (d0 > 0.0001)
                {
                    float3 P0 = float3((uv0.x * 2.0 - 1.0) * projInfo.x * d0, (1.0 - uv0.y * 2.0) * projInfo.y * d0, -d0);
                    float3 diff = P0 - P;
                    float dist = length(diff);
                    float falloff = saturate((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01));
                    float h = dot(diff / max(dist, 1e-4), V);
                    hMax0 = max(hMax0, lerp(-1.0, h, falloff));
                }
                if (d1 > 0.0001)
                {
                    float3 P1 = float3((uv1.x * 2.0 - 1.0) * projInfo.x * d1, (1.0 - uv1.y * 2.0) * projInfo.y * d1, -d1);
                    float3 diff = P1 - P;
                    float dist = length(diff);
                    float falloff = saturate((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01));
                    float h = dot(diff / max(dist, 1e-4), V);
                    hMax1 = max(hMax1, lerp(-1.0, h, falloff));
                }
            }

            float h0 = clamp(acos(clamp(hMax0, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
            float h1 = clamp(-acos(clamp(hMax1, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
            float arc = 0.25 * (-cos(2.0 * h0 - nAngle) + cosN + 2.0 * h0 * sin(nAngle))
                      + 0.25 * (-cos(2.0 * h1 - nAngle) + cosN + 2.0 * h1 * sin(nAngle));
            visibility += projNLen * max(arc, 0.0);
        }

        float ao = saturate(visibility / float(sliceCount));
        ao = pow(ao, gtaoParams.y);
        return float2(ao, centerDepth);
    }

    float2 AoBlurPS(FullscreenVSOut input) : SV_TARGET0
    {
        uint aoRawIdx = R0.x;
        float depthSigma = max(asfloat(R0.y), 0.001);
        float2 invHalfRes = float2(asfloat(R0.z), asfloat(R0.w));

        #ifdef AIBOU_WEBGPU
        float2 center = Tex0.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        #else
        Texture2D<float4> aoTex = BindlessTextures[NonUniformResourceIndex(aoRawIdx)];
        float2 center = aoTex.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        #endif

        float centerD = center.y;
        if (centerD <= 0.0001)
        {
            return float2(1.0, 0.0);
        }

        float sumAo = 0.0;
        float sumW = 0.0;
        float invDepthDenom = 1.0 / max(centerD * depthSigma, 0.001);
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                float2 uv = saturate(input.UV + float2(float(x), float(y)) * invHalfRes);
                #ifdef AIBOU_WEBGPU
                float2 s = Tex0.SampleLevel(LinearClamp, uv, 0.0).rg;
                #else
                float2 s = aoTex.SampleLevel(LinearClamp, uv, 0.0).rg;
                #endif
                float spatialW = exp(-0.5 * float(x * x + y * y) / 2.25);
                float depthW = (s.y > 0.0001) ? exp(-abs(s.y - centerD) * invDepthDenom) : 0.0;
                float w = spatialW * depthW;
                sumAo += s.x * w;
                sumW += w;
            }
        }
        return float2(sumAo / max(sumW, 1e-4), centerD);
    }

    float4 CompositePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint indirectIdx = R0.x;
        uint aoFinalIdx = R0.y;
        uint normalDepthIdx = R0.z;
        uint debugView = R0.w;
        uint flags = R2.x;

        #ifdef AIBOU_WEBGPU
        float4 indirect = Tex0.SampleLevel(LinearClamp, input.UV, 0.0);
        float2 aoSample = Tex1.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        float4 nd = Tex2.SampleLevel(LinearClamp, input.UV, 0.0);
        #else
        float4 indirect = BindlessTextures[NonUniformResourceIndex(indirectIdx)].SampleLevel(LinearClamp, input.UV, 0.0);
        float2 aoSample = (aoFinalIdx != 0xFFFFFFFFu)
            ? BindlessTextures[NonUniformResourceIndex(aoFinalIdx)].SampleLevel(LinearClamp, input.UV, 0.0).rg
            : float2(1.0, 1.0);
        float4 nd = BindlessTextures[NonUniformResourceIndex(normalDepthIdx)].SampleLevel(LinearClamp, input.UV, 0.0);
        #endif

        float ao = ((flags & 1u) != 0u) ? aoSample.x : 1.0;

        if (debugView == 0u)
        {
            if (nd.w <= 0.0001)
            {
                return float4(0.0, 0.0, 0.0, 0.0);
            }
            return float4(indirect.rgb * ao, 0.0);
        }

        if (debugView == 1u)
        {
            if (nd.w <= 0.0001) return float4(0.0, 0.0, 0.0, 1.0);
            if (nd.w < CascadeSplits.x) return float4(1.0, 0.15, 0.15, 1.0);
            if (nd.w < CascadeSplits.y) return float4(0.15, 1.0, 0.15, 1.0);
            if (nd.w < CascadeSplits.z) return float4(0.15, 0.35, 1.0, 1.0);
            if (nd.w < CascadeSplits.w) return float4(1.0, 1.0, 1.0, 1.0);
            return float4(0.4, 0.4, 0.4, 1.0);
        }

        if (debugView == 2u)
        {
            float s = (nd.w > 0.0001) ? indirect.a : 1.0;
            return float4(s, s, s, 1.0);
        }

        if (debugView == 3u)
        {
            float v = (nd.w > 0.0001) ? ao : 1.0;
            return float4(v, v, v, 1.0);
        }

        if (debugView == 4u)
        {
            return float4(indirect.rgb, 1.0);
        }

        if (debugView == 5u)
        {
            if (nd.w <= 0.0001) return float4(0.0, 0.0, 0.0, 1.0);
            return float4(normalize(nd.xyz) * 0.5 + 0.5, 1.0);
        }

        return float4(indirect.rgb * ao, 1.0);
    }

    float2 Hash23(uint3 p)
    {
        p = uint3(p.x * 374761393u + p.y * 668265263u + p.z * 2147483647u,
                  p.x * 1274126177u + p.y * 374761393u + p.z * 668265263u,
                  p.z);
        p ^= (p >> 13u);
        p *= 1274126177u;
        p ^= (p >> 16u);
        return float2(p.x & 0xFFFFu, p.y & 0xFFFFu) / 65536.0;
    }

    float4 GiUpdatePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint prevAtlasIdx = R0.x;
        uint frameIndex = R0.y;
        uint samplesPerProbe = max(R0.z, 1u);
        uint flags = R0.w;
        float hysteresis = asfloat(R1.x);
        float sampleArea = asfloat(R1.y);
        float minDist2 = max(asfloat(R1.z), 0.01);
        float sunIntensity = asfloat(R1.w);

        int tx = (int)input.Position.x;
        int ty = (int)input.Position.y;
        int dimX = (int)GiGridDims.x;
        int dimY = (int)GiGridDims.y;
        int dimZ = (int)GiGridDims.z;

        int i = tx / 3;
        int ch = tx - i * 3;
        int k = ty / max(dimY, 1);
        int j = ty - k * dimY;
        if (i >= dimX || j >= dimY || k >= dimZ)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }

        float3 probePos = GiGridOrigin.xyz + float3(float(i), float(j), float(k)) * GiGridOrigin.w;

        #ifndef AIBOU_WEBGPU
        Texture2D<float4> rsmAlbedo = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.x)];
        Texture2D<float4> rsmNormal = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.y)];
        Texture2D<float4> rsmPos    = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.z)];
        #endif

        float4 sh = float4(0.0, 0.0, 0.0, 0.0);
        const float c0 = 0.28209479 * 3.14159265;
        const float c1 = 0.48860251 * (2.0 * 3.14159265 / 3.0);

        for (uint s = 0u; s < samplesPerProbe; s++)
        {
            uint gx = s & 7u;
            uint gy = (s >> 3u) & 7u;
            float2 jitter = Hash23(uint3((uint)tx + gx * 17u, (uint)ty + gy * 31u, frameIndex + s));
            float2 uv = (float2(float(gx), float(gy)) + jitter) * 0.125;

            #ifdef AIBOU_WEBGPU
            float4 posS = Tex2.SampleLevel(LinearClamp, uv, 0.0);
            #else
            float4 posS = rsmPos.SampleLevel(LinearClamp, uv, 0.0);
            #endif
            if (posS.w < 0.5) continue;

            #ifdef AIBOU_WEBGPU
            float3 alb = Tex0.SampleLevel(LinearClamp, uv, 0.0).rgb;
            float3 nrm = normalize(Tex1.SampleLevel(LinearClamp, uv, 0.0).rgb * 2.0 - 1.0);
            #else
            float3 alb = rsmAlbedo.SampleLevel(LinearClamp, uv, 0.0).rgb;
            float3 nrm = normalize(rsmNormal.SampleLevel(LinearClamp, uv, 0.0).rgb * 2.0 - 1.0);
            #endif

            float3 toProbe = probePos - posS.xyz;
            float dist2 = dot(toProbe, toProbe);
            float dist = sqrt(max(dist2, 1e-6));
            float3 dir = toProbe / dist;

            float vplCos = max(dot(nrm, dir), 0.0);
            float nDotSun = max(dot(nrm, SunToward.xyz), 0.0);
            float formFactor = (vplCos * sampleArea) / max(dist2, minDist2);
            float chAlbedo = (ch == 0) ? alb.r : ((ch == 1) ? alb.g : alb.b);
            float rad = min((chAlbedo / 3.14159265) * sunIntensity * nDotSun * formFactor, 8.0);

            float3 omegaIn = -dir;
            sh.x += rad * c0;
            sh.y += rad * c1 * omegaIn.y;
            sh.z += rad * c1 * omegaIn.z;
            sh.w += rad * c1 * omegaIn.x;
        }

        if ((flags & 1u) != 0u || prevAtlasIdx == 0xFFFFFFFFu)
        {
            return sh;
        }

        #ifdef AIBOU_WEBGPU
        float4 prev = Tex3.Load(int3(tx, ty, 0));
        #else
        float4 prev = BindlessTextures[NonUniformResourceIndex(prevAtlasIdx)].Load(int3(tx, ty, 0));
        #endif
        return lerp(prev, sh, hysteresis);
    }
    """;

    public const string PostProcessHlsl = """
    cbuffer PostConstants : register(b0, space0)
    {
        uint  HdrTextureIndex;
        float Exposure;
        float VignetteStrength;
        float TimeSeconds;
        uint  Flags;
        uint  TonemapMode;
        uint  Pad1;
        uint  Pad2;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> HdrTexture : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearClamp : register(s1, space0);

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float2 UV       : TEXCOORD0;
    };

    VSOut PostVS(uint vertexId : SV_VertexID)
    {
        VSOut o;
        float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
        o.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
        o.UV = uv;
        return o;
    }

    float3 AcesFilm(float3 x)
    {
        const float a = 2.51;
        const float b = 0.03;
        const float c = 2.43;
        const float d = 0.59;
        const float e = 0.14;
        return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
    }

    float3 AgxContrast(float3 x)
    {
        float3 x2 = x * x;
        float3 x4 = x2 * x2;
        return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - 0.00232;
    }

    float3 AgX(float3 color)
    {
        const float3x3 inset = float3x3(
            0.842479062253094, 0.0423282422610123, 0.0423756549057051,
            0.0784335999999992, 0.878468636469772, 0.0784336,
            0.0792237451477643, 0.0791661274605434, 0.879142973793104);
        const float3x3 outset = float3x3(
            1.19687900512017, -0.0528968517574562, -0.0529716355144438,
            -0.0980208811401368, 1.15190312990417, -0.0980434501171241,
            -0.0990297440797205, -0.0989611768448433, 1.15107367264116);
        const float minEv = -12.47393;
        const float maxEv = 4.026069;

        float3 c = mul(max(color, 0.0), inset);
        c = clamp(log2(max(c, 1e-10)), minEv, maxEv);
        c = (c - minEv) / (maxEv - minEv);
        c = AgxContrast(c);
        c = mul(c, outset);
        return saturate(pow(max(c, 0.0), 2.2));
    }

    float3 NprGraphic(float3 color)
    {
        color = max(color, 0.0);
        float peak = max(max(color.r, color.g), color.b);
        float mappedPeak = 1.0 - exp2(-peak * 1.6);
        float3 c = peak > 1e-5 ? color * (mappedPeak / peak) : float3(0.0, 0.0, 0.0);
        float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
        return saturate(lerp(float3(luma, luma, luma), c, 1.2));
    }

    float3 LinearToSrgb(float3 c)
    {
        c = saturate(c);
        float3 lo = c * 12.92;
        float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
        return lerp(hi, lo, step(c, 0.0031308));
    }

    float4 PostPS(VSOut input) : SV_TARGET0
    {
        #ifdef AIBOU_WEBGPU
        float3 hdr = HdrTexture.Sample(LinearClamp, input.UV).rgb;
        #else
        float3 hdr = BindlessTextures[NonUniformResourceIndex(HdrTextureIndex)].Sample(LinearClamp, input.UV).rgb;
        #endif

        float3 mapped;
        if ((Flags & 1u) != 0u)
        {
            mapped = saturate(hdr);
        }
        else
        {
            float3 exposed = hdr * Exposure;
            if (TonemapMode == 1u)
            {
                mapped = AgX(exposed);
            }
            else if (TonemapMode == 2u)
            {
                mapped = NprGraphic(exposed);
            }
            else
            {
                mapped = AcesFilm(exposed);
            }
            float2 centered = input.UV - 0.5;
            float vig = 1.0 - dot(centered, centered) * VignetteStrength;
            mapped *= saturate(vig);
        }

        float3 srgb = LinearToSrgb(mapped);
        return float4(srgb, 1.0);
    }
    """;

    public const string UiOverlayHlsl = """
    cbuffer UiConstants : register(b0, space0)
    {
        uint  TextureIndex;
        float InvWidth;
        float InvHeight;
        uint  Pad;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> UiTexture : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearClamp : register(s1, space0);

    struct VSIn
    {
        float2 Position : POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    VSOut UiVS(VSIn input)
    {
        VSOut o;
        float ndcX = input.Position.x * InvWidth * 2.0 - 1.0;
        float ndcY = 1.0 - input.Position.y * InvHeight * 2.0;
        o.Position = float4(ndcX, ndcY, 0.0, 1.0);
        o.TexCoord = input.TexCoord;
        o.Color = input.Color;
        return o;
    }

    float4 UiPS(VSOut input) : SV_TARGET0
    {
        #ifdef AIBOU_WEBGPU
        float4 texel = UiTexture.Sample(LinearClamp, input.TexCoord);
        #else
        float4 texel = BindlessTextures[NonUniformResourceIndex(TextureIndex)].Sample(LinearClamp, input.TexCoord);
        #endif
        return texel * input.Color;
    }
    """;

    public const string SpriteBatchHlsl = """
    cbuffer SpriteConstants : register(b0, space0)
    {
        uint  TextureIndex;
        float InvWidth;
        float InvHeight;
        uint  SamplerMode;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> SpriteTexture : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearWrap  : register(s0, space0);
    SamplerState LinearClamp : register(s1, space0);
    SamplerState PointClamp  : register(s2, space0);
    SamplerState PointWrap   : register(s3, space0);

    struct VSIn
    {
        float2 Position : POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    VSOut SpriteVS(VSIn input)
    {
        VSOut o;
        float ndcX = input.Position.x * InvWidth * 2.0 - 1.0;
        float ndcY = 1.0 - input.Position.y * InvHeight * 2.0;
        o.Position = float4(ndcX, ndcY, 0.0, 1.0);
        o.TexCoord = input.TexCoord;
        o.Color = input.Color;
        return o;
    }

    float4 SpritePS(VSOut input) : SV_TARGET0
    {
        #ifdef AIBOU_WEBGPU
        Texture2D<float4> tex = SpriteTexture;
        #else
        Texture2D<float4> tex = BindlessTextures[NonUniformResourceIndex(TextureIndex)];
        #endif
        float4 texel;
        if (SamplerMode == 1u)
        {
            texel = tex.Sample(PointClamp, input.TexCoord);
        }
        else if (SamplerMode == 2u)
        {
            texel = tex.Sample(LinearWrap, input.TexCoord);
        }
        else if (SamplerMode == 3u)
        {
            texel = tex.Sample(PointWrap, input.TexCoord);
        }
        else
        {
            texel = tex.Sample(LinearClamp, input.TexCoord);
        }
        return texel * input.Color;
    }
    """;
}
