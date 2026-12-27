using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CsmModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.IblModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.PbrModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

[AibouShader("AibouDeferred")]
internal static partial class DeferredLightingShader
{
    // Overlays b0: the matrix occupies four draw constants, then padding aligns the texture indices.
    internal struct Parameters
    {
        public Float4x4 InverseViewProjection;
        public Float4 Padding0;
        public Float4 Padding1;
        public uint NormalDepthIndex;
        public uint BaseMetalIndex;
        public uint ViewRoughnessIndex;
        public uint IncidentIndex;
    }

    [ShaderBinding(1, 13, BindlessIndexField = "BaseTex")]
    private static GpuTexture2D<Float4> NormalDepth;
    [ShaderBinding(1, 14, BindlessIndexField = "NormalTex")]
    private static GpuTexture2D<Float4> BaseMetal;
    [ShaderBinding(1, 15, BindlessIndexField = "EmissiveTex")]
    private static GpuTexture2D<Float4> ViewRoughness;
    [ShaderBinding(1, 16, BindlessIndexField = "MetalRoughTex")]
    private static GpuTexture2D<Float4> Incident;

    internal struct Vertex
    {
        [SvPosition] public Float4 Position;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static Vertex DeferredVS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Vertex output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    public static PSOutput DeferredPS(Vertex input)
    {
        if (drawConst.BaseTex == InvalidTextureIndex ||
            drawConst.NormalTex == InvalidTextureIndex ||
            drawConst.EmissiveTex == InvalidTextureIndex ||
            drawConst.MetalRoughTex == InvalidTextureIndex)
        {
            return default;
        }

        Int3 pixel = new Int3((int)input.Position.x, (int)input.Position.y, 0);
        Float4 incident = Incident.Load(pixel);
        if (incident.w == 0.0f)
        {
            return default;
        }

        Float4 baseMetal = BaseMetal.Load(pixel);
        Float4 viewRoughness = ViewRoughness.Load(pixel);
        Float4 normalDepth = NormalDepth.Load(pixel);
        Float3 normal = Normalize(normalDepth.xyz);
        float roughness = Clamp(viewRoughness.z, 0.04f, 1.0f);
        float viewDepth = Max(normalDepth.w, 0.001f);
        Float2 ndc = new Float2(
            input.Position.x * frameConst.ScreenParams.x * 2.0f - 1.0f,
            1.0f - input.Position.y * frameConst.ScreenParams.y * 2.0f);
        Float4x4 inverseViewProjection = new Float4x4(
            drawConst.BaseColor, drawConst.EmissiveCutoff, drawConst.Surface, drawConst.Npr);
        Float4 nearClip = Mul(new Float4(ndc, 0.0f, 1.0f), inverseViewProjection);
        Float4 farClip = Mul(new Float4(ndc, 1.0f, 1.0f), inverseViewProjection);
        Float3 nearPos = nearClip.xyz / Max(Abs(nearClip.w), 0.0001f);
        Float3 farPos = farClip.xyz / Max(Abs(farClip.w), 0.0001f);
        Float3 ray = Normalize(farPos - nearPos);
        float rayDepth = Dot(ray, lightingConst.CameraForward.xyz);
        float nearDepth = Dot(nearPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz);
        Float3 worldPos = nearPos + ray * ((viewDepth - nearDepth) / Max(rayDepth, 0.0001f));
        Float3 viewDir = Normalize(frameConst.CameraPos.xyz - worldPos);
        uint objectIndex = (uint)Max(incident.x, 0.0f);
        float fog = Saturate(incident.y);
        float occlusion = Saturate(viewRoughness.w);
        float metallic = Saturate(baseMetal.w);
        Float3 baseColor = baseMetal.xyz;
        Float3 lightDir = Normalize(-frameConst.LightDir.xyz);
        float shadow = SampleShadowCascade(worldPos, normal, viewDepth);
        Float3 direct = EvaluatePbrLight(normal, viewDir, lightDir, baseColor, metallic, roughness) *
            (frameConst.LightColor.xyz * frameConst.LightColor.w * shadow);
        direct += EvaluateLocalLights(worldPos, normal, viewDir, baseColor, metallic, roughness, objectIndex);

        float nDotV = Max(Dot(normal, viewDir), 0.001f);
        Float3 f0 = Lerp(new Float3(0.04f), baseColor, metallic);
        Float3 kD = (1.0f - f0) * (1.0f - metallic);
        Float3 irradiance = EvaluateReceiverIrradiance(
            worldPos, normal, viewRoughness.xy, objectIndex);
        Float3 indirect = kD * (baseColor / 3.14159265f) * irradiance;
        if ((lightingConst.TexIndices.w & 2u) != 0u &&
            lightingConst.TexIndices.y != InvalidTextureIndex)
        {
            Float3 environment = SampleIblAtlas(Reflect(-viewDir, normal), roughness) * lightingConst.SkyParams.y;
            Float2 split = EnvBrdfApprox(roughness, nDotV);
            indirect += environment * (f0 * split.x + split.y);
        }

        PSOutput output = default;
        output.HdrColor = new Float4(direct * (1.0f - fog), 0.0f);
        output.IndirectColor = new Float4(indirect * (occlusion * (1.0f - fog)), 0.0f);
        return output;
    }

    internal struct PSOutput
    {
        [SvTarget(0)] public Float4 HdrColor;
        [SvTarget(1)] public Float4 IndirectColor;
    }
}
