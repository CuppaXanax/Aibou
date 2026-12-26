using System.Numerics;

namespace Aibou.Rendering;

/// <summary>CPU reference implementation shared by offline transforms and numeric validation.</summary>
public static class PhysicalColorPipeline
{
    /// <summary>
    /// Transforms interleaved float RGBA pixels to display-linear RGB or the selected display signal.
    /// Alpha is preserved exactly. Source color values are decoded from the scene's input-color-encoding setting.
    /// </summary>
    public static void TransformRgba(
        Span<float> rgba,
        int width,
        int height,
        PhysicalImagingSettings settings,
        PhysicalDisplayOutputMode outputMode,
        PhysicalDisplayCalibration calibration,
        int viewIndex = 0,
        bool encodeOutputSignal = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(calibration);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions must be positive.");
        }
        int pixels = checked(width * height);
        if (rgba.Length != checked(pixels * 4))
        {
            throw new ArgumentException("Input length must exactly match width × height RGBA pixels.", nameof(rgba));
        }
        settings.ValidateForRendering();
        settings.InputColorEncoding.Validate();
        calibration.Validate();
        PhysicalColorGrade grade = settings.ColorGrade;
        grade.Validate();

        float[]? localLuminance = settings.LocalExposureStrength > 0f
            ? BuildLocalLuminance(rgba, width, height, settings.InputColorEncoding, settings.LocalExposureRadiusPixels)
            : null;
        float exposureGain = (float)settings.GetExposureGain(viewIndex);
        Vector3 whiteBalance = settings.WhiteBalanceGains;
        OcioCubeLut? displayViewLut = outputMode == PhysicalDisplayOutputMode.SdrSrgb
            ? settings.GetDisplayViewLut()
            : null;
        for (int pixel = 0; pixel < pixels; pixel++)
        {
            int offset = pixel * 4;
            Vector3 color = PhysicalColorScience.DecodeToWorkingLinear(
                new Vector3(rgba[offset], rgba[offset + 1], rgba[offset + 2]), settings.InputColorEncoding);
            color *= exposureGain;
            color *= whiteBalance;
            if (localLuminance is not null)
            {
                float local = MathF.Max(localLuminance[pixel], 1e-6f);
                float localGain = MathF.Pow(0.18f / local, settings.LocalExposureStrength);
                color *= localGain;
            }

            color = grade.ApplyValidated(color);
            Vector3 output;
            if (outputMode == PhysicalDisplayOutputMode.SdrSrgb)
            {
                output = displayViewLut is null
                    ? ApplyDisplayCurve(color, settings.DisplayTransform)
                    : PhysicalDisplayViewLut.ApplyToDisplayLinear(displayViewLut, color);
                output = encodeOutputSignal
                    ? PhysicalDisplayOutput.EncodeValidated(output, outputMode, calibration)
                    : output;
            }
            else
            {
                output = encodeOutputSignal
                    ? PhysicalDisplayOutput.EncodeValidated(color, outputMode, calibration)
                    : color;
            }

            rgba[offset] = output.X;
            rgba[offset + 1] = output.Y;
            rgba[offset + 2] = output.Z;
        }
    }

    /// <summary>Applies exposure, white balance, grade and SDR display transform, returning display-linear RGB.</summary>
    public static void TransformToDisplayLinear(Span<float> rgba, int width, int height,
        PhysicalImagingSettings settings, int viewIndex = 0)
    {
        TransformRgba(rgba, width, height, settings, PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutput.GetNeutralCalibration(), viewIndex, encodeOutputSignal: false);
    }

    private static float[] BuildLocalLuminance(ReadOnlySpan<float> rgba, int width, int height,
        PhysicalColorEncoding encoding, int radius)
    {
        var result = new float[checked(width * height)];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float v = (y + 0.5f) / height;
                float sumLogLuminance = 0f;
                for (int sampleY = -1; sampleY <= 1; sampleY++)
                {
                    for (int sampleX = -1; sampleX <= 1; sampleX++)
                    {
                        Vector3 sample = SampleLinearClamp(rgba, width, height,
                            u + sampleX * radius / (float)width,
                            v + sampleY * radius / (float)height);
                        Vector3 linear = PhysicalColorScience.DecodeToWorkingLinear(sample, encoding);
                        float luminance = Vector3.Dot(Vector3.Max(linear, Vector3.Zero),
                            new Vector3(0.2126f, 0.7152f, 0.0722f));
                        sumLogLuminance += MathF.Log2(MathF.Max(luminance, 1e-6f));
                    }
                }
                result[y * width + x] = MathF.Pow(2f, sumLogLuminance / 9f);
            }
        }
        return result;
    }

    private static Vector3 SampleLinearClamp(ReadOnlySpan<float> rgba, int width, int height, float u, float v)
    {
        float sampleX = Math.Clamp(u * width - 0.5f, 0f, width - 1f);
        float sampleY = Math.Clamp(v * height - 0.5f, 0f, height - 1f);
        int x0 = (int)sampleX;
        int y0 = (int)sampleY;
        int x1 = Math.Min(x0 + 1, width - 1);
        int y1 = Math.Min(y0 + 1, height - 1);
        float tx = sampleX - x0;
        float ty = sampleY - y0;
        Vector3 top = Vector3.Lerp(ReadRgb(rgba, width, x0, y0), ReadRgb(rgba, width, x1, y0), tx);
        Vector3 bottom = Vector3.Lerp(ReadRgb(rgba, width, x0, y1), ReadRgb(rgba, width, x1, y1), tx);
        return Vector3.Lerp(top, bottom, ty);
    }

    private static Vector3 ReadRgb(ReadOnlySpan<float> rgba, int width, int x, int y)
    {
        int offset = (y * width + x) * 4;
        return new Vector3(rgba[offset], rgba[offset + 1], rgba[offset + 2]);
    }

    private static Vector3 ApplyDisplayCurve(Vector3 color, PhysicalDisplayTransform transform)
    {
        color = Vector3.Max(color, Vector3.Zero);
        return transform switch
        {
            PhysicalDisplayTransform.Aces => new Vector3(Aces(color.X), Aces(color.Y), Aces(color.Z)),
            PhysicalDisplayTransform.AgX => AgX(color),
            PhysicalDisplayTransform.Reinhard => color / (Vector3.One + color),
            PhysicalDisplayTransform.Linear => Vector3.Clamp(color, Vector3.Zero, Vector3.One),
            _ => throw new ArgumentOutOfRangeException(nameof(transform))
        };
    }

    private static float Aces(float x) =>
        Math.Clamp((x * (2.51f * x + 0.03f)) / (x * (2.43f * x + 0.59f) + 0.14f), 0f, 1f);

    private static Vector3 AgX(Vector3 color)
    {
        const float minEv = -12.47393f;
        const float maxEv = 4.026069f;
        Vector3 c = Multiply(color,
            0.84247906f, 0.04232824f, 0.042375654f,
            0.0784336f, 0.87846863f, 0.0784336f,
            0.079223745f, 0.07916613f, 0.87914294f);
        c = new Vector3(MathF.Log2(MathF.Max(c.X, 1e-10f)),
            MathF.Log2(MathF.Max(c.Y, 1e-10f)), MathF.Log2(MathF.Max(c.Z, 1e-10f)));
        c = Vector3.Clamp(c, new Vector3(minEv), new Vector3(maxEv));
        c = (c - new Vector3(minEv)) / (maxEv - minEv);
        c = new Vector3(AgXContrast(c.X), AgXContrast(c.Y), AgXContrast(c.Z));
        c = Multiply(c,
            1.196879f, -0.05289685f, -0.052971635f,
            -0.09802088f, 1.1519032f, -0.09804345f,
            -0.09902974f, -0.09896118f, 1.1510737f);
        c = new Vector3(MathF.Pow(MathF.Max(c.X, 0f), 2.2f),
            MathF.Pow(MathF.Max(c.Y, 0f), 2.2f), MathF.Pow(MathF.Max(c.Z, 0f), 2.2f));
        return Vector3.Clamp(c, Vector3.Zero, Vector3.One);
    }

    private static float AgXContrast(float x)
    {
        float x2 = x * x;
        float x4 = x2 * x2;
        return 15.5f * x4 * x2 - 40.14f * x4 * x + 31.96f * x4 -
            6.868f * x2 * x + 0.4298f * x2 + 0.1191f * x - 0.00232f;
    }

    private static Vector3 Multiply(Vector3 value,
        float m00, float m01, float m02,
        float m10, float m11, float m12,
        float m20, float m21, float m22) =>
        new(value.X * m00 + value.Y * m01 + value.Z * m02,
            value.X * m10 + value.Y * m11 + value.Z * m12,
            value.X * m20 + value.Y * m21 + value.Z * m22);
}
