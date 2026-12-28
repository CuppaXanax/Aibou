using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.HybridSampling;
using static Aibou.Rendering.PathTracing.Shaders.Modules.ReflectionWeights;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathLightModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathRandom;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathSurfaceModule;
using static Aibou.Shaders.ShaderMath;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathBindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathTraversalModule;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule(RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class PathSamplingModule
{
    internal static float LightTarget(uint light, uint locals, uint offset, Float3 position, Float3 normal)
    {
        if (light == locals)
        {
            return Length(CameraData[15u].xyz) * Max(0.0f, Dot(normal, Normalize(CameraData[14u].xyz)));
        }
        uint address = offset + light * LightStride;
        Float4 source = Data[address];
        Float3 delta = source.xyz - position;
        float distance = Max(0.0001f, Length(delta));
        Float4 power = Data[address + 1u];
        float attenuation = DistanceAttenuation(Data[address + 2u].w, distance, source.w, Data[address + 3u].z);
        return Length(power.xyz) * power.w * attenuation * Max(0.0f, Dot(normal, delta / distance));
    }

    internal static Float3 SampleLocalLight(
        uint lightOffset,
        Float3 position,
        Float3 normal,
        Float3 viewDirection,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 packedCharacter,
        float transmission,
        float etaIncident,
        float etaTransmitted,
        bool twoHemispheres,
        uint coverageSeed,
        uint objectMask)
    {
        Float4 controls = Data[lightOffset + 4u];
        if (!Reaches((uint)controls.x, objectMask))
        {
            return new Float3(0.0f);
        }

        Float4 positionAndRange = Data[lightOffset];
        Float4 colorAndIntensity = Data[lightOffset + 1u];
        Float4 directionAndType = Data[lightOffset + 2u];
        Float4 shape = Data[lightOffset + 3u];
        Float3 toLight = positionAndRange.xyz - position;
        float distance = Length(toLight);
        if (distance <= 0.0002f)
        {
            return new Float3(0.0f);
        }

        Float3 lightDirection = toLight / distance;
        float cosine = Dot(normal, lightDirection);
        cosine = twoHemispheres ? Abs(cosine) : Max(cosine, 0.0f);
        float attenuation = DistanceAttenuation(directionAndType.w, distance, positionAndRange.w, shape.z);
        if (IsSpot(directionAndType.w))
        {
            attenuation *= Smoothstep(shape.y, shape.x, Dot(-lightDirection, directionAndType.xyz));
            if (controls.y > 0.5f && attenuation > 0.0f)
            {
                Float3 cookie = CookieCoordinates(directionAndType.xyz, shape.y, lightDirection);
                attenuation *= cookie.z > 0.0f ? SampleProfile((uint)controls.y, cookie.xy, false) : 0.0f;
            }
        }
        if (controls.z > 0.5f && attenuation > 0.0f)
        {
            Float2 polar = IesCoordinates(IsSpot(directionAndType.w), directionAndType.xyz, lightDirection);
            attenuation *= SampleProfile((uint)controls.z, polar, true);
        }
        if (cosine * attenuation <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (shape.w > 0.5f)
        {
            RayQueryHit shadowHit = TraceFirstVisibleHit(
                position, lightDirection, 0.0001f, distance - 0.0001f, coverageSeed, false);
            if (shadowHit.Hit)
            {
                return new Float3(0.0f);
            }
        }

        Float4 bsdf = EvaluatePathBsdf(
            normal, viewDirection, lightDirection, baseColor, metallic, roughness,
            packedCharacter, transmission, etaIncident, etaTransmitted);
        return bsdf.xyz * colorAndIntensity.xyz * (colorAndIntensity.w * attenuation * cosine);
    }

    internal static Float4 EvaluatePathBsdf(
        Float3 normal,
        Float3 viewDirection,
        Float3 outgoing,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 packedCharacter,
        float transmission,
        float etaIncident,
        float etaTransmitted)
    {
        if (transmission <= 0.0f)
        {
            return EvaluateCharacter(
                normal, viewDirection, outgoing, baseColor, metallic, roughness, packedCharacter);
        }
        Float4 dielectric = PathBsdf.EvaluateDielectric(
            normal, viewDirection, outgoing, roughness, etaIncident, etaTransmitted);
        return new Float4(
            dielectric.xyz * Saturate(transmission),
            dielectric.w);
    }

    internal static Float3 SamplePathBsdf(
        Float3 normal,
        Float3 viewDirection,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 packedCharacter,
        float transmission,
        float etaIncident,
        float etaTransmitted,
        float select,
        float u,
        float v) =>
        transmission > 0.0f
            ? PathBsdf.SampleDielectric(
                normal, viewDirection, roughness, etaIncident, etaTransmitted, select, u, v)
            : SampleCharacter(
                normal, viewDirection, baseColor, metallic, roughness, packedCharacter, select, u, v);

    internal static float SampleProfile(uint offset, Float2 uv, bool wrapX)
    {
        float x = uv.x * ProfileSize - 0.5f;
        float y = Clamp(uv.y * ProfileSize - 0.5f, 0.0f, ProfileSize - 1.0f);
        x = wrapX ? x : Clamp(x, 0.0f, ProfileSize - 1.0f);
        float x0 = Floor(x);
        float y0 = Floor(y);
        float x1 = wrapX ? (x0 + 1.0f >= ProfileSize ? 0.0f : x0 + 1.0f) : Min(x0 + 1.0f, ProfileSize - 1.0f);
        float y1 = Min(y0 + 1.0f, ProfileSize - 1.0f);
        float left = x0 < 0.0f ? ProfileSize - 1.0f : x0;
        float top = Lerp(ProfileTexel(offset, left, y0), ProfileTexel(offset, x1, y0), x - x0);
        float bottom = Lerp(ProfileTexel(offset, left, y1), ProfileTexel(offset, x1, y1), x - x0);
        return Lerp(top, bottom, y - y0);
    }

    internal static float ProfileTexel(uint offset, float x, float y)
    {
        uint index = (uint)(y * ProfileSize + x);
        Float4 texels = Data[offset + (index >> 2)];
        uint lane = index & 3u;
        return lane == 0u ? texels.x : lane == 1u ? texels.y : lane == 2u ? texels.z : texels.w;
    }

    internal static float EmitterPdf(uint triangleIndex, float distance, Float3 geometricNormal, Float3 rayDirection, bool twoSided)
    {
        uint triangleOffset = triangleIndex * TriangleStride;
        Float3 a = Data[triangleOffset].xyz;
        Float3 b = Data[triangleOffset + 1u].xyz;
        Float3 c = Data[triangleOffset + 2u].xyz;
        float area = 0.5f * Length(Cross(b - a, c - a));
        float cosine = Dot(geometricNormal, -rayDirection);
        cosine = twoSided ? Abs(cosine) : Max(cosine, 0.0f);
        if (Constants.EmitterCount > 0u && area > 1e-8f && cosine > 1e-8f)
        {
            return distance * distance / (cosine * area * (float)Constants.EmitterCount);
        }

        return 0.0f;
    }

    internal static float PowerHeuristic(float pdfA, float pdfB)
    {
        if (pdfA <= 0.0f)
        {
            return 0.0f;
        }
        float ratio = pdfB / pdfA;
        return 1.0f / (1.0f + ratio * ratio);
    }
}
