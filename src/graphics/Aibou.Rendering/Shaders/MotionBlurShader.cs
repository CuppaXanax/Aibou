using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Per-object directional velocity-gather motion blur with depth-aware foreground/background weighting,
/// zero-velocity early-out, and NaN-safe velocity clamping.
/// </summary>
[AibouShader("AibouMotionBlur", LogicalPath = "Passes/MotionBlur", Targets = ShaderTargets.All)]
internal static partial class MotionBlurShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static MotionBlurConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 7, BindlessIndexField = "Constants.MotionTextureIndex")]
    private static GpuTexture2D<Float4> MotionTexture;

    [ShaderBinding(1, 8, BindlessIndexField = "Constants.DepthTextureIndex")]
    private static GpuTexture2D<Float4> DepthTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderBinding(1, 2, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    /// <summary>Generates a full-screen triangle.</summary>
    /// <param name="vertexId">The vertex index.</param>
    /// <returns>Clip-space position and UV.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut MotionBlurVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    /// <summary>Gathers HDR samples along the per-pixel screen-space motion vector.</summary>
    /// <param name="input">Full-screen interpolants.</param>
    /// <returns>Motion-blurred HDR color.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 MotionBlurPS(VSOut input)
    {
        Float3 centerColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, input.UV, 0.0f).xyz);
        if (Constants.Intensity <= 0.001f || Constants.MaxVelocity <= 0.0001f)
        {
            return new Float4(centerColor, 1.0f);
        }

        float centerDepth = DepthTexture.SampleLevel(PointClamp, input.UV, 0.0f).w;
        if (centerDepth <= 0.0001f)
        {
            return new Float4(centerColor, 1.0f);
        }

        Float2 mvRaw = MotionTexture.SampleLevel(PointClamp, input.UV, 0.0f).xy;
        Float2 mvUnjittered = mvRaw + new Float2(Constants.JitterDeltaX, Constants.JitterDeltaY);
        Float2 vel = new Float2(mvUnjittered.x, -mvUnjittered.y) * Constants.Intensity;

        // NaN-safe clamp and zero-velocity early-out.
        float velLenSq = Dot(vel, vel);
        if (!(velLenSq > 2.5e-7f))
        {
            return new Float4(centerColor, 1.0f);
        }

        float velLen = Sqrt(velLenSq);
        float maxVel = Max(Constants.MaxVelocity, 0.0001f);
        if (velLen > maxVel)
        {
            vel = vel * (maxVel / velLen);
            velLen = maxVel;
        }

        Float3 accum = centerColor;
        float totalWeight = 1.0f;
        float depthScale = Max(centerDepth * 0.15f, 0.25f);

        for (int i = -4; i <= 4; i++)
        {
            if (i == 0)
            {
                continue;
            }

            float t = (float)i * (1.0f / 8.0f);
            Float2 tapUv = Clamp(input.UV + vel * t, new Float2(0.001f), new Float2(0.999f));
            Float3 tapColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, tapUv, 0.0f).xyz);
            float tapDepth = DepthTexture.SampleLevel(PointClamp, tapUv, 0.0f).w;

            float w;
            if (tapDepth <= 0.0001f)
            {
                w = 0.25f;
            }
            else if (tapDepth < centerDepth - 0.1f)
            {
                // Foreground object crossing over background contributes only if it is moving.
                Float2 tapMv = MotionTexture.SampleLevel(PointClamp, tapUv, 0.0f).xy
                    + new Float2(Constants.JitterDeltaX, Constants.JitterDeltaY);
                float tapSpeed = Length(tapMv) * Constants.Intensity;
                w = Saturate(tapSpeed / Max(velLen * 0.5f, 0.001f));
            }
            else
            {
                // Same depth layer or slightly behind center.
                w = Saturate(1.0f - Abs(tapDepth - centerDepth) / depthScale);
            }

            accum += tapColor * w;
            totalWeight += w;
        }

        return new Float4(SanitizeColor(accum / Max(totalWeight, 1e-4f)), 1.0f);
    }

    private static Float3 SanitizeColor(Float3 c) => Min(Max(c, new Float3(0.0f)), new Float3(65504.0f));

    /// <summary>Per-draw motion blur root constants.</summary>
    internal struct MotionBlurConstants
    {
        /// <summary>HDR color texture bindless index.</summary>
        public uint ColorTextureIndex;
        /// <summary>Motion vector texture bindless index.</summary>
        public uint MotionTextureIndex;
        /// <summary>Linear normal-depth texture bindless index.</summary>
        public uint DepthTextureIndex;
        /// <summary>Velocity scale multiplier.</summary>
        public float Intensity;
        /// <summary>Maximum blur velocity in UV units.</summary>
        public float MaxVelocity;
        /// <summary>Horizontal sub-pixel jitter delta.</summary>
        public float JitterDeltaX;
        /// <summary>Vertical sub-pixel jitter delta.</summary>
        public float JitterDeltaY;
        /// <summary>Reciprocal output width.</summary>
        public float InvWidth;
        /// <summary>Reciprocal output height.</summary>
        public float InvHeight;
        /// <summary>Constant buffer padding.</summary>
        public float Padding0;
        /// <summary>Constant buffer padding.</summary>
        public float Padding1;
        /// <summary>Constant buffer padding.</summary>
        public float Padding2;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        /// <summary>Clip-space position.</summary>
        [SvPosition] public Float4 Position;
        /// <summary>Normalized screen UV.</summary>
        public Float2 UV;
    }
}
