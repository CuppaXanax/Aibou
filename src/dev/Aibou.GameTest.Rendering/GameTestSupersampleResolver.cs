using System.Globalization;
using System.Numerics;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Resolves supersampled and sub-pixel-jittered RGBA8 renders into one anti-aliased frame by box-filtering
/// <see cref="Factor"/> x <see cref="Factor"/> source pixels per output pixel and averaging every added sample.
/// Color is averaged in linear light, so a hard black/white edge resolves to perceptual mid-gray instead of the
/// too-dark result of averaging sRGB-encoded bytes.
/// </summary>
public sealed class GameTestSupersampleResolver
{
    private static readonly float[] SrgbToLinear = BuildDecodeTable();
    private readonly float[] _sum;

    /// <summary>
    /// Initializes a resolver for renders of <paramref name="sourceWidth"/> x <paramref name="sourceHeight"/> pixels that
    /// downsample by <paramref name="factor"/> on each axis.
    /// </summary>
    /// <param name="sourceWidth">The width of every added render; must be a multiple of <paramref name="factor"/>.</param>
    /// <param name="sourceHeight">The height of every added render; must be a multiple of <paramref name="factor"/>.</param>
    /// <param name="factor">The integer downsample factor per axis; 1 only averages jittered samples.</param>
    public GameTestSupersampleResolver(uint sourceWidth, uint sourceHeight, int factor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 1);
        ArgumentOutOfRangeException.ThrowIfZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfZero(sourceHeight);
        if (sourceWidth % (uint)factor != 0 || sourceHeight % (uint)factor != 0)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"Source size {sourceWidth}x{sourceHeight} is not divisible by the downsample factor {factor}."), nameof(factor));
        }

        SourceWidth = sourceWidth;
        SourceHeight = sourceHeight;
        Factor = factor;
        Width = sourceWidth / (uint)factor;
        Height = sourceHeight / (uint)factor;
        _sum = new float[checked((int)(Width * Height * 4u))];
    }

    /// <summary>Gets the width every added render must have.</summary>
    public uint SourceWidth { get; }

    /// <summary>Gets the height every added render must have.</summary>
    public uint SourceHeight { get; }

    /// <summary>Gets the per-axis downsample factor.</summary>
    public int Factor { get; }

    /// <summary>Gets the resolved output width.</summary>
    public uint Width { get; }

    /// <summary>Gets the resolved output height.</summary>
    public uint Height { get; }

    /// <summary>Gets the number of renders accumulated so far.</summary>
    public int SampleCount { get; private set; }

    /// <summary>
    /// Returns the deterministic sub-pixel jitter, in source pixels within [-0.5, 0.5), for spatial sample
    /// <paramref name="sampleIndex"/>, using the Halton (2, 3) sequence so any prefix of samples is well distributed.
    /// </summary>
    /// <param name="sampleIndex">The zero-based spatial sample index.</param>
    /// <returns>The pixel offset to apply to the projection for this sample.</returns>
    public static Vector2 GetSampleOffset(int sampleIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sampleIndex);
        return new Vector2(Halton(sampleIndex + 1, 2) - 0.5f, Halton(sampleIndex + 1, 3) - 0.5f);
    }

    /// <summary>Downsamples a single capture by <paramref name="factor"/> per axis in linear light.</summary>
    /// <param name="capture">The high-resolution capture.</param>
    /// <param name="factor">The per-axis downsample factor; the capture size must be divisible by it.</param>
    /// <returns>The resolved capture.</returns>
    public static GameTestFrameCapture Downsample(GameTestFrameCapture capture, int factor)
    {
        ArgumentNullException.ThrowIfNull(capture);
        var resolver = new GameTestSupersampleResolver(capture.Width, capture.Height, factor);
        resolver.Add(capture);
        return resolver.Resolve();
    }

    /// <summary>Adds one render.</summary>
    /// <param name="capture">A capture of <see cref="SourceWidth"/> x <see cref="SourceHeight"/> pixels.</param>
    public void Add(GameTestFrameCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        if (capture.Width != SourceWidth || capture.Height != SourceHeight)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"Capture is {capture.Width}x{capture.Height}; the resolver expects {SourceWidth}x{SourceHeight}."), nameof(capture));
        }

        Add(capture.RgbaPixels);
    }

    /// <summary>Adds one render from tightly packed RGBA8 pixels.</summary>
    /// <param name="rgbaPixels">At least <see cref="SourceWidth"/> x <see cref="SourceHeight"/> x 4 bytes.</param>
    public void Add(ReadOnlySpan<byte> rgbaPixels)
    {
        int sourceWidth = (int)SourceWidth;
        int sourceHeight = (int)SourceHeight;
        int width = (int)Width;
        if (rgbaPixels.Length < sourceWidth * sourceHeight * 4)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"Expected at least {sourceWidth * sourceHeight * 4} RGBA8 bytes, got {rgbaPixels.Length}."), nameof(rgbaPixels));
        }

        for (int y = 0; y < sourceHeight; y++)
        {
            int outRow = y / Factor * width;
            for (int x = 0; x < sourceWidth; x++)
            {
                int s = (y * sourceWidth + x) * 4;
                int d = (outRow + x / Factor) * 4;
                _sum[d] += SrgbToLinear[rgbaPixels[s]];
                _sum[d + 1] += SrgbToLinear[rgbaPixels[s + 1]];
                _sum[d + 2] += SrgbToLinear[rgbaPixels[s + 2]];
                _sum[d + 3] += rgbaPixels[s + 3] / 255f;
            }
        }

        SampleCount++;
    }

    /// <summary>Returns the linear-light average of every added render, encoded back to sRGB RGBA8.</summary>
    /// <exception cref="InvalidOperationException">No render has been added.</exception>
    public GameTestFrameCapture Resolve()
    {
        if (SampleCount == 0)
        {
            throw new InvalidOperationException("Add at least one render before resolving.");
        }

        float scale = 1f / (SampleCount * Factor * Factor);
        byte[] rgba = new byte[_sum.Length];
        for (int i = 0; i < _sum.Length; i += 4)
        {
            rgba[i] = EncodeSrgb(_sum[i] * scale);
            rgba[i + 1] = EncodeSrgb(_sum[i + 1] * scale);
            rgba[i + 2] = EncodeSrgb(_sum[i + 2] * scale);
            rgba[i + 3] = (byte)MathF.Round(Math.Clamp(_sum[i + 3] * scale, 0f, 1f) * 255f);
        }

        return new GameTestFrameCapture(Width, Height, rgba);
    }

    internal static float DecodeSrgb(byte value) => SrgbToLinear[value];

    internal static byte EncodeSrgb(float linear)
    {
        float c = Math.Clamp(linear, 0f, 1f);
        float encoded = c <= 0.0031308f ? c * 12.92f : (1.055f * MathF.Pow(c, 1f / 2.4f)) - 0.055f;
        return (byte)MathF.Round(Math.Clamp(encoded, 0f, 1f) * 255f);
    }

    private static float Halton(int index, int radix)
    {
        float result = 0f;
        float fraction = 1f / radix;
        while (index > 0)
        {
            result += index % radix * fraction;
            index /= radix;
            fraction /= radix;
        }

        return result;
    }

    private static float[] BuildDecodeTable()
    {
        float[] table = new float[256];
        for (int i = 0; i < table.Length; i++)
        {
            float c = i / 255f;
            table[i] = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        return table;
    }
}
