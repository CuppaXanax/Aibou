using Aibou.Shaders;

namespace Aibou.Samples.WebDemo;

/// <summary>
/// WGSL-only instanced cube shader used by the WebGPU bridge's default fallback pipeline (hemisphere + two-light shading with distance fog).
/// </summary>
/// <remarks>
/// The generated WGSL is handed to <c>aibou-webgpu.js</c> through <c>setFallbackShader</c> during <see cref="WebDemoApp.Initialize(int, int)"/>.
/// </remarks>
[AibouShader(Name = "AibouWebDemoFallback", Targets = ShaderTargets.Wgsl)]
internal static partial class FallbackCubeShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static CameraUniform Camera;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<InstanceData> Instances;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut FallbackVS(VSIn input, [SvInstanceId] uint instanceId)
    {
        InstanceData instance = Instances[instanceId];
        Float4 worldPos = ShaderMath.Mul(instance.Model, new Float4(input.Position, 1.0f));
        Float3 worldNormal = ShaderMath.Normalize(ShaderMath.Mul(instance.Model, new Float4(input.Normal, 0.0f)).xyz);

        VSOut output;
        output.ClipPosition = ShaderMath.Mul(Camera.ViewProj, worldPos);
        output.WorldPosition = worldPos.xyz;
        output.WorldNormal = worldNormal;
        output.Color = instance.Color.xyz;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 FallbackPS(VSOut input)
    {
        Float3 n = ShaderMath.Normalize(input.WorldNormal);
        Float3 v = ShaderMath.Normalize(Camera.CamPosTime.xyz - input.WorldPosition);
        Float3 l1 = ShaderMath.Normalize(new Float3(0.6f, 0.85f, 0.45f));
        Float3 l2 = ShaderMath.Normalize(new Float3(-0.7f, 0.35f, -0.5f));

        float ndl1 = ShaderMath.Max(ShaderMath.Dot(n, l1), 0.0f);
        float ndl2 = ShaderMath.Max(ShaderMath.Dot(n, l2), 0.0f);

        Float3 h1 = ShaderMath.Normalize(l1 + v);
        float spec = ShaderMath.Pow(ShaderMath.Max(ShaderMath.Dot(n, h1), 0.0f), 48.0f) * 0.55f;
        float fresnel = ShaderMath.Pow(1.0f - ShaderMath.Max(ShaderMath.Dot(n, v), 0.0f), 3.0f) * 0.28f;

        Float3 hemi = ShaderMath.Lerp(new Float3(0.08f, 0.10f, 0.16f), new Float3(0.26f, 0.34f, 0.48f), n.y * 0.5f + 0.5f);
        Float3 lit = input.Color * (hemi + new Float3(1.15f, 1.08f, 0.98f) * ndl1 + new Float3(0.35f, 0.50f, 0.85f) * ndl2)
            + new Float3(spec + fresnel * 0.7f, spec + fresnel * 0.85f, spec + fresnel);

        float dist = ShaderMath.Length(Camera.CamPosTime.xyz - input.WorldPosition);
        float fog = ShaderMath.Clamp((dist - 28.0f) / 55.0f, 0.0f, 0.75f);
        Float3 background = new Float3(0.05f, 0.07f, 0.12f);
        return new Float4(ShaderMath.Lerp(lit, background, fog), 1.0f);
    }

    /// <summary>Camera constants written by <see cref="WebDemoApp"/> (view-projection plus camera position and time).</summary>
    internal struct CameraUniform
    {
        public Float4x4 ViewProj;
        public Float4 CamPosTime;
    }

    /// <summary>Per-instance model matrix and color (80 bytes).</summary>
    internal struct InstanceData
    {
        public Float4x4 Model;
        public Float4 Color;
    }

    /// <summary>Cube vertex layout: position and normal.</summary>
    internal struct VSIn
    {
        [VertexInput("POSITION")]
        public Float3 Position;

        [VertexInput("NORMAL")]
        public Float3 Normal;
    }

    /// <summary>Vertex-to-fragment varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 ClipPosition;

        public Float3 WorldPosition;

        public Float3 WorldNormal;

        public Float3 Color;
    }
}
