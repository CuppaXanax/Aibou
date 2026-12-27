using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

[AibouShader("AibouVFXFluidVolume", LogicalPath = "VFX/Fluid/Volume")]
internal static partial class VFXFluidVolumeShader
{
    internal struct VolumeConstants
    {
        public UInt4 GridAndKind;
        public Float4 ViewProjectionInverseX, ViewProjectionInverseY;
        public Float4 ViewProjectionInverseZ, ViewProjectionInverseW;
        public Float4 CameraPositionAndSteps;
        public Float4 CameraForwardAndDepth;
        public Float4 BoundsMin, BoundsMax;
        public Float4 ExtinctionDensityGain;
        public Float4 SunDirection, SunColor, Ambient;
        public UInt4 TargetSize;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Uv;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static VolumeConstants Constants;
    [ShaderBinding(0, 1)]
    internal static GpuStructuredBuffer<Float4> Field;
    [ShaderBinding(0, 2)]
    internal static GpuTexture2D<Float4> NormalDepth;

    private static uint CellIndex(uint x, uint y, uint z, uint width, uint height) =>
        x + width * (y + height * z);

    private static Float4 SampleField(Float3 uv)
    {
        uint width = Constants.GridAndKind.x;
        uint height = Constants.GridAndKind.y;
        uint depth = Constants.GridAndKind.z;
        Float3 p = Clamp(uv, new Float3(0.0f), new Float3(1.0f))
            * new Float3((float)(width - 1u), (float)(height - 1u), (float)(depth - 1u));
        uint x0 = (uint)Floor(p.x);
        uint y0 = (uint)Floor(p.y);
        uint z0 = (uint)Floor(p.z);
        uint x1 = Min(x0 + 1u, width - 1u);
        uint y1 = Min(y0 + 1u, height - 1u);
        uint z1 = Min(z0 + 1u, depth - 1u);
        float tx = p.x - (float)x0;
        float ty = p.y - (float)y0;
        float tz = p.z - (float)z0;
        Float4 low = Lerp(
            Lerp(Field[CellIndex(x0, y0, z0, width, height)], Field[CellIndex(x1, y0, z0, width, height)], tx),
            Lerp(Field[CellIndex(x0, y1, z0, width, height)], Field[CellIndex(x1, y1, z0, width, height)], tx), ty);
        Float4 high = Lerp(
            Lerp(Field[CellIndex(x0, y0, z1, width, height)], Field[CellIndex(x1, y0, z1, width, height)], tx),
            Lerp(Field[CellIndex(x0, y1, z1, width, height)], Field[CellIndex(x1, y1, z1, width, height)], tx), ty);
        return Lerp(low, high, tz);
    }

    private static float Density(Float4 field, uint kind)
    {
        if (kind == 0u)
        {
            return Max(0.0f, (field.x + field.y + field.z) * 0.33333334f);
        }
        if (kind == 1u)
        {
            return Max(field.w, Max(field.x, Max(field.y, field.z)));
        }
        return Max(field.z, field.x * 0.2f);
    }

    private static Float3 Tint(Float4 field, uint kind)
    {
        if (kind == 2u)
        {
            float heat = Saturate(field.y * 0.5f + field.w * 0.3f);
            return Lerp(new Float3(1.0f, 0.11f, 0.015f), new Float3(1.0f, 0.82f, 0.34f), heat);
        }
        return Max(field.xyz, new Float3(0.04f));
    }

    private static float SampleDensity(Float3 uv, uint kind)
    {
        if (uv.x < 0.0f || uv.y < 0.0f || uv.z < 0.0f
            || uv.x > 1.0f || uv.y > 1.0f || uv.z > 1.0f)
        {
            return 0.0f;
        }
        return Density(SampleField(uv), kind);
    }

    private static bool IntersectBox(Float3 origin, Float3 inverseDirection, out float nearT, out float farT)
    {
        Float3 a = (Constants.BoundsMin.xyz - origin) * inverseDirection;
        Float3 b = (Constants.BoundsMax.xyz - origin) * inverseDirection;
        Float3 lower = Min(a, b);
        Float3 upper = Max(a, b);
        nearT = Max(Max(lower.x, lower.y), lower.z);
        farT = Min(Min(upper.x, upper.y), upper.z);
        return farT > Max(nearT, 0.0f);
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VolumeVS([SvVertexId] uint vertexId)
    {
        float u = (float)((vertexId << 1) & 2u);
        float v = (float)(vertexId & 2u);
        Varyings output;
        output.Position = new Float4(u * 2.0f - 1.0f, 1.0f - v * 2.0f, 0.0f, 1.0f);
        output.Uv = new Float2(u, v);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 VolumePS(Varyings input)
    {
        Float4 clip = new Float4(input.Uv.x * 2.0f - 1.0f, 1.0f - input.Uv.y * 2.0f, 1.0f, 1.0f);
        Float4 worldH = new Float4(
            Dot(clip, Constants.ViewProjectionInverseX),
            Dot(clip, Constants.ViewProjectionInverseY),
            Dot(clip, Constants.ViewProjectionInverseZ),
            Dot(clip, Constants.ViewProjectionInverseW));
        Float3 farPoint = worldH.xyz / Max(Abs(worldH.w), 1e-6f);
        Float3 rayDirection = Normalize(farPoint - Constants.CameraPositionAndSteps.xyz);
        Float3 inverseDirection = new Float3(
            1.0f / (Abs(rayDirection.x) > 1e-6f ? rayDirection.x : 1e-6f),
            1.0f / (Abs(rayDirection.y) > 1e-6f ? rayDirection.y : 1e-6f),
            1.0f / (Abs(rayDirection.z) > 1e-6f ? rayDirection.z : 1e-6f));
        float nearT;
        float farT;
        if (!IntersectBox(Constants.CameraPositionAndSteps.xyz, inverseDirection, out nearT, out farT))
        {
            return new Float4(0.0f);
        }

        float rayEnd = farT;
        if (Constants.CameraForwardAndDepth.w > 0.5f)
        {
            Int3 pixel = new Int3((int)input.Position.x, (int)input.Position.y, 0);
            float sceneDepth = NormalDepth.Load(pixel).w;
            float viewRay = Dot(rayDirection, Constants.CameraForwardAndDepth.xyz);
            if (sceneDepth > 0.0f && viewRay > 1e-5f)
            {
                rayEnd = Min(rayEnd, sceneDepth / viewRay);
            }
        }

        float startT = Max(nearT, 0.0f);
        float segmentLength = Max(rayEnd - startT, 0.0f);
        float steps = Clamp(Constants.CameraPositionAndSteps.w, 1.0f, 128.0f);
        float stepLength = segmentLength / steps;
        Float3 accumulated = new Float3(0.0f);
        float transmittance = 1.0f;
        uint count = (uint)steps;
        for (uint i = 0u; i < count; i++)
        {
            float t = startT + ((float)i + 0.5f) * stepLength;
            Float3 worldPosition = Constants.CameraPositionAndSteps.xyz + rayDirection * t;
            Float3 uv = (worldPosition - Constants.BoundsMin.xyz)
                / (Constants.BoundsMax.xyz - Constants.BoundsMin.xyz);
            Float4 field = SampleField(uv);
            float density = Max(0.0f, Density(field, Constants.GridAndKind.w)
                * Constants.ExtinctionDensityGain.y);
            if (density > 1e-4f)
            {
                // Beer-Lambert extinction with a one-sample directional self-shadow toward the sun.
                Float3 shadowUv = uv + Constants.SunDirection.xyz
                    * Constants.ExtinctionDensityGain.w
                    / (Constants.BoundsMax.xyz - Constants.BoundsMin.xyz);
                float shadowDensity = SampleDensity(shadowUv, Constants.GridAndKind.w);
                float sunVisibility = Exp(-shadowDensity * Constants.ExtinctionDensityGain.x * 1.5f);
                float opticalDepth = density * Constants.ExtinctionDensityGain.x * stepLength;
                float sceneFade = Saturate((rayEnd - t) / Max(stepLength * 2.0f, 1e-4f));
                float sampleAlpha = (1.0f - Exp(-opticalDepth)) * sceneFade;
                Float3 tint = Tint(field, Constants.GridAndKind.w);
                Float3 scatter = tint * (Constants.Ambient.xyz
                    + Constants.SunColor.xyz * (0.2f + 0.8f * sunVisibility));
                Float3 emission = Constants.GridAndKind.w == 2u
                    ? tint * Max(field.y, field.w) * 1.8f
                    : new Float3(0.0f);
                accumulated += transmittance * (scatter + emission) * sampleAlpha;
                transmittance *= 1.0f - sampleAlpha;
                if (transmittance < 0.015f)
                {
                    break;
                }
            }
        }
        float alpha = 1.0f - transmittance;
        return new Float4(accumulated, alpha);
    }
}
