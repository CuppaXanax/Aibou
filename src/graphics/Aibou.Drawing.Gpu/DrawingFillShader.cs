using Aibou.Shaders;

namespace Aibou.Drawing.Gpu;

/// <summary>GPU shader module for solid and interpolated 2D drawing paint.</summary>
[AibouShader("AibouDrawingFill", LogicalPath = "Drawing/Fill")]
internal static partial class DrawingFillShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static FillConstants Constants;

    [ShaderBinding(1, 0)]
    private static GpuTexture2D<Float4> ImageTexture;

    [ShaderBinding(1, 1, Register = 0, SamplerType = ShaderBindingSamplerType.Filtering)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VertexOutput FillVS(VertexInput input)
    {
        VertexOutput output;
        output.Position = new Float4(input.Position.x * Constants.ViewportInverseWidth * 2.0f - 1.0f,
            1.0f - input.Position.y * Constants.ViewportInverseHeight * 2.0f, 0.0f, 1.0f);
        output.LocalPosition = input.LocalPosition;
        output.Color = input.Color;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 FillPS(VertexOutput input)
    {
        if (Constants.BrushKind == 5u)
        {
            Float4 distanceSample = ImageTexture.SampleLevel(LinearClamp, input.LocalPosition, 0.0f);
            float median = ShaderMath.Max(
                ShaderMath.Min(distanceSample.x, distanceSample.y),
                ShaderMath.Min(ShaderMath.Max(distanceSample.x, distanceSample.y), distanceSample.z));
            Float2 uvDx = ShaderMath.Ddx(input.LocalPosition);
            Float2 uvDy = ShaderMath.Ddy(input.LocalPosition);
            float texelsPerPixel = ShaderMath.Max(
                ShaderMath.Max(ShaderMath.Abs(uvDx.x) + ShaderMath.Abs(uvDy.x),
                    ShaderMath.Abs(uvDx.y) + ShaderMath.Abs(uvDy.y)) * 1024.0f,
                0.0001f);
            float screenDistance = (median - 0.5f) * 8.0f / texelsPerPixel;
            float coverage = ShaderMath.Clamp(screenDistance + 0.5f, 0.0f, 1.0f);
            return input.Color * (Constants.Opacity * coverage);
        }

        if (Constants.BrushKind == 6u)
        {
            // Separable Gaussian, sampled every half sigma out to three sigma.
            Float2 stepUv = new Float2(Constants.GradientStartX, Constants.GradientStartY);
            Float4 sum = new Float4(0f);
            float weights = 0f;
            for (int i = -6; i <= 6; i++)
            {
                float x = (float)i;
                float weight = ShaderMath.Exp(-0.125f * x * x);
                sum = sum + ImageTexture.SampleLevel(LinearClamp, input.LocalPosition + stepUv * x, 0f) * weight;
                weights = weights + weight;
            }
            return sum * (1f / weights) * input.Color;
        }
        if (Constants.BrushKind == 3u || Constants.BrushKind == 4u)
        {
            Float2 uv = input.LocalPosition;
            if (Constants.ExtendMode == 1u)
            {
                uv = new Float2(uv.x - ShaderMath.Floor(uv.x), uv.y - ShaderMath.Floor(uv.y));
            }
            else if (Constants.ExtendMode == 2u)
            {
                float tx = uv.x - ShaderMath.Floor(uv.x * 0.5f) * 2f;
                float ty = uv.y - ShaderMath.Floor(uv.y * 0.5f) * 2f;
                uv = new Float2(1f - ShaderMath.Abs(tx - 1f), 1f - ShaderMath.Abs(ty - 1f));
            }
            Float4 sample = ImageTexture.SampleLevel(LinearClamp, uv, 0.0f);
            if (Constants.BrushKind == 4u)
            {
                sample = sample.rrrr;
            }

            return sample * input.Color * Constants.Opacity;
        }

        if (Constants.BrushKind == 1u || Constants.BrushKind == 2u)
        {
            Float2 point = new Float2(
                input.LocalPosition.x * Constants.Transform0X + input.LocalPosition.y * Constants.Transform0Y + Constants.Transform0Z,
                input.LocalPosition.x * Constants.Transform1X + input.LocalPosition.y * Constants.Transform1Y + Constants.Transform1Z);
            float t;
            if (Constants.BrushKind == 1u)
            {
                Float2 gradientStart = new Float2(Constants.GradientStartX, Constants.GradientStartY);
                Float2 gradientEnd = new Float2(Constants.GradientEndX, Constants.GradientEndY);
                Float2 delta = gradientEnd - gradientStart;
                float lengthSquared = delta.x * delta.x + delta.y * delta.y;
                Float2 relative = point - gradientStart;
                t = lengthSquared > 0.0f ? (relative.x * delta.x + relative.y * delta.y) / lengthSquared : 0.0f;
            }
            else
            {
                Float2 relative = point - new Float2(Constants.GradientStartX, Constants.GradientStartY);
                t = Constants.Radius > 0.0f
                    ? ShaderMath.Sqrt(relative.x * relative.x + relative.y * relative.y) / Constants.Radius
                    : 1.0f;
            }

            if (Constants.ExtendMode == 1u)
            {
                t = t - ShaderMath.Floor(t);
            }
            else if (Constants.ExtendMode == 2u)
            {
                t = t - ShaderMath.Floor(t * 0.5f) * 2.0f;
                if (t > 1.0f)
                {
                    t = 2.0f - t;
                }
            }
            else
            {
                t = ShaderMath.Clamp(t, 0.0f, 1.0f);
            }

            return EvaluateGradient(t) * input.Color * Constants.Opacity;
        }

        return input.Color * Constants.Opacity;
    }

    private static Float4 EvaluateGradient(float t)
    {
        if (Constants.StopCount == 0u)
        {
            return new Float4(0.0f);
        }

        if (Constants.StopCount == 1u || t <= Constants.StopPosition0)
        {
            return GetStopColor0();
        }

        if (t <= Constants.StopPosition1)
        {
            float amount = (t - Constants.StopPosition0) / ShaderMath.Max(Constants.StopPosition1 - Constants.StopPosition0, 0.000001f);
            return GetStopColor0() + (GetStopColor1() - GetStopColor0()) * amount;
        }
        if (Constants.StopCount == 2u)
        {
            return GetStopColor1();
        }

        if (t <= Constants.StopPosition2)
        {
            float amount = (t - Constants.StopPosition1) / ShaderMath.Max(Constants.StopPosition2 - Constants.StopPosition1, 0.000001f);
            return GetStopColor1() + (GetStopColor2() - GetStopColor1()) * amount;
        }
        if (Constants.StopCount == 3u)
        {
            return GetStopColor2();
        }

        if (t <= Constants.StopPosition3)
        {
            float amount = (t - Constants.StopPosition2) / ShaderMath.Max(Constants.StopPosition3 - Constants.StopPosition2, 0.000001f);
            return GetStopColor2() + (GetStopColor3() - GetStopColor2()) * amount;
        }
        return GetStopColor3();
    }

    private static Float4 GetStopColor0() => new Float4(Constants.Stop0R, Constants.Stop0G, Constants.Stop0B, Constants.Stop0A);
    private static Float4 GetStopColor1() => new Float4(Constants.Stop1R, Constants.Stop1G, Constants.Stop1B, Constants.Stop1A);
    private static Float4 GetStopColor2() => new Float4(Constants.Stop2R, Constants.Stop2G, Constants.Stop2B, Constants.Stop2A);
    private static Float4 GetStopColor3() => new Float4(Constants.Stop3R, Constants.Stop3G, Constants.Stop3B, Constants.Stop3A);

    internal struct FillConstants
    {
        public float ViewportInverseWidth;
        public float ViewportInverseHeight;
        public uint BrushKind;
        public uint ExtendMode;
        public float Opacity;
        public float GradientStartX;
        public float GradientStartY;
        public float GradientEndX;
        public float GradientEndY;
        public float Radius;
        public uint StopCount;
        public float Transform0X;
        public float Transform0Y;
        public float Transform0Z;
        public float Transform1X;
        public float Transform1Y;
        public float Transform1Z;
        public float StopPosition0;
        public float StopPosition1;
        public float StopPosition2;
        public float StopPosition3;
        public float Stop0R;
        public float Stop0G;
        public float Stop0B;
        public float Stop0A;
        public float Stop1R;
        public float Stop1G;
        public float Stop1B;
        public float Stop1A;
        public float Stop2R;
        public float Stop2G;
        public float Stop2B;
        public float Stop2A;
        public float Stop3R;
        public float Stop3G;
        public float Stop3B;
        public float Stop3A;
        public uint Reserved0;
        public uint Reserved1;
        public uint Reserved2;
    }

    internal struct VertexOutput
    {
        [SvPosition]
        public Float4 Position;
        public Float2 LocalPosition;
        public Float4 Color;
    }

    internal struct VertexInput
    {
        [VertexInput("POSITION")]
        public Float2 Position;

        [VertexInput("TEXCOORD")]
        public Float2 LocalPosition;

        [VertexInput("COLOR")]
        public Float4 Color;
    }
}
