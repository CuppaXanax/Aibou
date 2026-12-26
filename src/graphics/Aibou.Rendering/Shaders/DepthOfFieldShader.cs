using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Thin-lens Circle-of-Confusion and 16-tap golden-angle Vogel-disk HDR bokeh depth of field.
/// </summary>
[AibouShader("AibouDepthOfField", LogicalPath = "Passes/DepthOfField")]
internal static partial class DepthOfFieldShader
{
    private const float GoldenAngle = 2.39996323f;
    private const float Pi = 3.14159265f;

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static DepthOfFieldConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 7, BindlessIndexField = "Constants.DepthTextureIndex")]
    private static GpuTexture2D<Float4> DepthTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderBinding(1, 2, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    /// <summary>Generates a full-screen triangle.</summary>
    /// <param name="vertexId">The vertex index.</param>
    /// <returns>Clip-space position and UV.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut DofVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    /// <summary>Evaluates thin-lens CoC and gathers a 16-tap golden-angle Vogel bokeh disk in HDR.</summary>
    /// <param name="input">Full-screen interpolants.</param>
    /// <returns>Depth-of-field blurred HDR color.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 DofPS(VSOut input)
    {
        Float3 centerColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, input.UV, 0.0f).xyz);
        if (Constants.MaxBlurRadius <= 0.01f)
        {
            return new Float4(centerColor, 1.0f);
        }

        float centerDepth = DepthTexture.SampleLevel(PointClamp, input.UV, 0.0f).w;
        float centerCoc = ComputeSignedCoc(centerDepth);
        float absCoc = Abs(centerCoc);
        if (absCoc < 0.01f)
        {
            return new Float4(centerColor, 1.0f);
        }

        Float2 texel = new Float2(Constants.InvWidth, Constants.InvHeight);
        float diskRadius = absCoc * Constants.MaxBlurRadius;

        Float3 accum = centerColor;
        float totalWeight = 1.0f;

        for (int i = 0; i < 16; i++)
        {
            float fi = (float)i;
            float r = Sqrt((fi + 0.5f) * (1.0f / 16.0f));
            float theta = fi * GoldenAngle;
            float apertureScale = 1.0f;
            if (Constants.BokehBladeCount >= 3u)
            {
                float bladeCount = Min((float)Constants.BokehBladeCount, 11.0f);
                float sector = (2.0f * Pi) / bladeCount;
                float rotated = theta + Constants.BokehRotationRadians;
                float localAngle = rotated - Floor(rotated / sector) * sector - sector * 0.5f;
                apertureScale = Cos(Pi / bladeCount) / Max(Cos(localAngle), 0.2f);
            }

            float anamorphic = Clamp(Constants.BokehAnamorphicRatio, 0.25f, 4.0f);
            Float2 aperture = new Float2(Cos(theta), Sin(theta)) * (r * apertureScale);
            aperture = new Float2(aperture.x * anamorphic, aperture.y / anamorphic);
            Float2 offset = aperture * diskRadius * texel;
            Float2 tapUv = Clamp(input.UV + offset, new Float2(0.001f), new Float2(0.999f));

            Float3 tapColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, tapUv, 0.0f).xyz);
            float tapDepth = DepthTexture.SampleLevel(PointClamp, tapUv, 0.0f).w;
            float tapAbsCoc = Abs(ComputeSignedCoc(tapDepth));

            // Prevent sharp foreground pixels from bleeding into out-of-focus background.
            float depthWeight = 1.0f;
            if (tapDepth > 0.0001f && centerDepth > 0.0001f && tapDepth < centerDepth - 0.15f)
            {
                depthWeight = Saturate(tapAbsCoc / Max(absCoc, 0.01f));
            }

            // Mild HDR luminance boost so bright specular highlights form circular bokeh disks.
            float luma = Dot(tapColor, new Float3(0.2126f, 0.7152f, 0.0722f));
            float highlight = Max(luma - Max(Constants.BokehThreshold, 0.0f), 0.0f);
            float bokehWeight = depthWeight *
                (1.0f + Clamp(Constants.BokehIntensity, 0.0f, 4.0f) * Min(highlight, 4.0f));

            accum += tapColor * bokehWeight;
            totalWeight += bokehWeight;
        }

        return new Float4(SanitizeColor(accum / Max(totalWeight, 1e-4f)), 1.0f);
    }

    private static float ComputeSignedCoc(float linearDepth)
    {
        float focus = Max(Constants.FocusDistance, 0.01f);
        float range = Max(Constants.FocalRange, 0.01f);
        float effectiveDepth = linearDepth > 0.0001f ? linearDepth : focus + range * 4.0f;
        return Clamp((effectiveDepth - focus) / range, -1.0f, 1.0f);
    }

    private static Float3 SanitizeColor(Float3 c) => Min(Max(c, new Float3(0.0f)), new Float3(65504.0f));

    /// <summary>Per-draw depth-of-field root constants.</summary>
    internal struct DepthOfFieldConstants
    {
        /// <summary>HDR color texture bindless index.</summary>
        public uint ColorTextureIndex;
        /// <summary>Linear normal-depth texture bindless index.</summary>
        public uint DepthTextureIndex;
        /// <summary>Focus plane distance in world units.</summary>
        public float FocusDistance;
        /// <summary>Focal range half-width in world units.</summary>
        public float FocalRange;
        /// <summary>Maximum bokeh disk radius in pixels.</summary>
        public float MaxBlurRadius;
        /// <summary>Reciprocal output width.</summary>
        public float InvWidth;
        /// <summary>Reciprocal output height.</summary>
        public float InvHeight;
        /// <summary>Highlight emphasis in the bokeh gather.</summary>
        public float BokehIntensity;
        /// <summary>Luminance threshold for bokeh highlight emphasis.</summary>
        public float BokehThreshold;
        /// <summary>Horizontal-to-vertical aperture aspect ratio.</summary>
        public float BokehAnamorphicRatio;
        /// <summary>Aperture rotation in radians.</summary>
        public float BokehRotationRadians;
        /// <summary>Polygon blade count; zero produces a circular aperture.</summary>
        public uint BokehBladeCount;
        /// <summary>Constant buffer padding.</summary>
        public float Padding0;
        /// <summary>Constant buffer padding.</summary>
        public float Padding1;
        /// <summary>Uniform layout padding.</summary>
        public float Padding2;
        /// <summary>Uniform layout padding.</summary>
        public float Padding3;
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
