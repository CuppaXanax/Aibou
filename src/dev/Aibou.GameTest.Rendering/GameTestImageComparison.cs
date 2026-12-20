using System.Globalization;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Deterministic image metrics (RMSE, SSIM), difference heat maps, and contact sheets over <see cref="GameTestFrameCapture"/>.
/// </summary>
public static class GameTestImageComparison
{
    private const int SsimWindow = 8;
    private const int SsimStride = 4;
    private const double SsimC1 = 0.01 * 255 * 0.01 * 255;
    private const double SsimC2 = 0.03 * 255 * 0.03 * 255;

    /// <summary>Computes the root-mean-square RGB error between two equally sized captures, in 8-bit units.</summary>
    /// <param name="expected">The reference capture.</param>
    /// <param name="actual">The capture under test.</param>
    /// <returns>The RMSE in [0, 255].</returns>
    public static double RootMeanSquareError(GameTestFrameCapture expected, GameTestFrameCapture actual)
    {
        RequireSameSize(expected, actual);
        ReadOnlySpan<byte> a = expected.RgbaPixels;
        ReadOnlySpan<byte> b = actual.RgbaPixels;
        double sum = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            for (int c = 0; c < 3; c++)
            {
                double d = a[i + c] - b[i + c];
                sum += d * d;
            }
        }

        return Math.Sqrt(sum / (a.Length / 4 * 3.0));
    }

    /// <summary>
    /// Computes the mean structural similarity (SSIM) of Rec. 709 luminance over 8x8 windows with a stride of 4 pixels.
    /// </summary>
    /// <param name="expected">The reference capture; at least 8x8 pixels.</param>
    /// <param name="actual">The capture under test.</param>
    /// <returns>The mean SSIM; 1 for identical images.</returns>
    public static double StructuralSimilarity(GameTestFrameCapture expected, GameTestFrameCapture actual)
    {
        RequireSameSize(expected, actual);
        int width = (int)expected.Width;
        int height = (int)expected.Height;
        if (width < SsimWindow || height < SsimWindow)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"SSIM needs at least {SsimWindow}x{SsimWindow} pixels; got {width}x{height}."), nameof(expected));
        }

        double[] la = Luminance(expected);
        double[] lb = Luminance(actual);
        double total = 0;
        int windows = 0;
        const double n = SsimWindow * SsimWindow;
        for (int y0 = 0; y0 + SsimWindow <= height; y0 += SsimStride)
        {
            for (int x0 = 0; x0 + SsimWindow <= width; x0 += SsimStride)
            {
                double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
                for (int y = y0; y < y0 + SsimWindow; y++)
                {
                    int row = y * width;
                    for (int x = x0; x < x0 + SsimWindow; x++)
                    {
                        double va = la[row + x];
                        double vb = lb[row + x];
                        sa += va;
                        sb += vb;
                        saa += va * va;
                        sbb += vb * vb;
                        sab += va * vb;
                    }
                }

                double ma = sa / n, mb = sb / n;
                double varA = Math.Max(0, (saa / n) - (ma * ma));
                double varB = Math.Max(0, (sbb / n) - (mb * mb));
                double cov = (sab / n) - (ma * mb);
                total += ((2 * ma * mb) + SsimC1) * ((2 * cov) + SsimC2) /
                    (((ma * ma) + (mb * mb) + SsimC1) * (varA + varB + SsimC2));
                windows++;
            }
        }

        return total / windows;
    }

    /// <summary>Computes every difference metric between two equally sized captures.</summary>
    /// <param name="expected">The reference capture; at least 8x8 pixels.</param>
    /// <param name="actual">The capture under test.</param>
    /// <param name="changeThreshold">The largest per-channel error, in 8-bit units, still counted as unchanged.</param>
    /// <returns>The difference summary.</returns>
    public static GameTestImageDifference Compare(GameTestFrameCapture expected, GameTestFrameCapture actual, int changeThreshold = 2)
    {
        RequireSameSize(expected, actual);
        ArgumentOutOfRangeException.ThrowIfNegative(changeThreshold);
        ReadOnlySpan<byte> a = expected.RgbaPixels;
        ReadOnlySpan<byte> b = actual.RgbaPixels;
        long absolute = 0;
        int max = 0, changed = 0;
        int pixels = a.Length / 4;
        for (int i = 0; i < a.Length; i += 4)
        {
            int pixelMax = 0;
            for (int c = 0; c < 3; c++)
            {
                int d = Math.Abs(a[i + c] - b[i + c]);
                absolute += d;
                pixelMax = Math.Max(pixelMax, d);
            }

            max = Math.Max(max, pixelMax);
            if (pixelMax > changeThreshold)
            {
                changed++;
            }
        }

        return new GameTestImageDifference(
            RootMeanSquareError(expected, actual),
            StructuralSimilarity(expected, actual),
            absolute / (pixels * 3.0),
            max,
            changed,
            pixels);
    }

    /// <summary>
    /// Builds a heat map of where <paramref name="actual"/> differs from <paramref name="expected"/>: unchanged pixels show the
    /// reference as dim gray, and changed pixels ramp blue to yellow to red with the amplified largest channel error.
    /// </summary>
    /// <param name="expected">The reference capture.</param>
    /// <param name="actual">The capture under test.</param>
    /// <param name="gain">The error amplification; 8 maps a 32/255 error to full red.</param>
    /// <returns>The heat-map capture.</returns>
    public static GameTestFrameCapture CreateDifferenceHeatmap(GameTestFrameCapture expected, GameTestFrameCapture actual, float gain = 8f)
    {
        RequireSameSize(expected, actual);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gain);
        ReadOnlySpan<byte> a = expected.RgbaPixels;
        ReadOnlySpan<byte> b = actual.RgbaPixels;
        byte[] heat = new byte[a.Length];
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
            if (d == 0)
            {
                byte gray = (byte)(((0.2126 * a[i]) + (0.7152 * a[i + 1]) + (0.0722 * a[i + 2])) * 0.3);
                heat[i] = gray;
                heat[i + 1] = gray;
                heat[i + 2] = gray;
            }
            else
            {
                float t = Math.Clamp(d / 255f * gain, 0f, 1f);
                (float r, float g, float bl) = t < 0.5f
                    ? (2f * t, 2f * t, 1f - (2f * t))
                    : (1f, 1f - ((t - 0.5f) * 2f), 0f);
                heat[i] = (byte)MathF.Round(r * 255f);
                heat[i + 1] = (byte)MathF.Round(g * 255f);
                heat[i + 2] = (byte)MathF.Round(bl * 255f);
            }

            heat[i + 3] = 255;
        }

        return new GameTestFrameCapture(expected.Width, expected.Height, heat);
    }

    /// <summary>Lays captures out left to right on a black sheet, top-aligned.</summary>
    /// <param name="panels">The captures to place, in order.</param>
    /// <returns>The contact-sheet capture.</returns>
    public static GameTestFrameCapture CreateSheet(params GameTestFrameCapture[] panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        if (panels.Length == 0)
        {
            throw new ArgumentException("At least one panel is required.", nameof(panels));
        }

        uint width = 0, height = 0;
        foreach (GameTestFrameCapture panel in panels)
        {
            ArgumentNullException.ThrowIfNull(panel, nameof(panels));
            width += panel.Width;
            height = Math.Max(height, panel.Height);
        }

        byte[] sheet = new byte[checked((int)(width * height * 4u))];
        for (int i = 3; i < sheet.Length; i += 4)
        {
            sheet[i] = 255;
        }

        int x0 = 0;
        foreach (GameTestFrameCapture panel in panels)
        {
            int rowBytes = (int)panel.Width * 4;
            for (int y = 0; y < (int)panel.Height; y++)
            {
                panel.RgbaPixels.Slice(y * rowBytes, rowBytes).CopyTo(sheet.AsSpan(((y * (int)width) + x0) * 4, rowBytes));
            }

            x0 += (int)panel.Width;
        }

        return new GameTestFrameCapture(width, height, sheet);
    }

    private static double[] Luminance(GameTestFrameCapture capture)
    {
        ReadOnlySpan<byte> p = capture.RgbaPixels;
        double[] luma = new double[p.Length / 4];
        for (int i = 0; i < luma.Length; i++)
        {
            int o = i * 4;
            luma[i] = (0.2126 * p[o]) + (0.7152 * p[o + 1]) + (0.0722 * p[o + 2]);
        }

        return luma;
    }

    private static void RequireSameSize(GameTestFrameCapture expected, GameTestFrameCapture actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"Capture sizes differ ({expected.Width}x{expected.Height} vs {actual.Width}x{actual.Height})."), nameof(actual));
        }
    }
}
