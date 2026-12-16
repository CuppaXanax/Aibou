using System.Globalization;
using Aibou.Rhi;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Backend-agnostic visual capture and assertion helpers built on <see cref="IRhiDevice.TryReadbackTexture2D"/>
/// for CI/CD and agentic visual verification across graphics backends.
/// </summary>
public static class GameTestVisualCapture
{
    /// <summary>
    /// Reads back the current backbuffer from <paramref name="device"/> into a <see cref="GameTestFrameCapture"/>.
    /// </summary>
    public static bool TryCaptureBackBuffer(IRhiDevice device, out GameTestFrameCapture? capture)
    {
        ArgumentNullException.ThrowIfNull(device);
        return TryCaptureTexture(device, device.GetBackBufferTexture(), out capture);
    }

    /// <summary>
    /// Reads back <paramref name="texture"/> from <paramref name="device"/> into a <see cref="GameTestFrameCapture"/>.
    /// </summary>
    public static bool TryCaptureTexture(IRhiDevice device, RhiTextureHandle texture, out GameTestFrameCapture? capture)
    {
        ArgumentNullException.ThrowIfNull(device);
        capture = null;
        if (!texture.IsValid)
        {
            return false;
        }

        // Probe texture dimensions using a scratch buffer sized for up to 4K RGBA8 if needed.
        byte[] buffer = new byte[3840 * 2160 * 4];
        if (!device.TryReadbackTexture2D(texture, buffer, out uint width, out uint height) || width == 0 || height == 0)
        {
            return false;
        }

        int required = checked((int)(width * height * 4u));
        if (buffer.Length < required)
        {
            return false;
        }

        capture = new GameTestFrameCapture(width, height, buffer.AsSpan(0, required));
        return true;
    }

    /// <summary>
    /// Captures the current backbuffer from <paramref name="device"/> and writes it directly to a PNG file at <paramref name="outputPath"/>.
    /// </summary>
    public static bool TryCapturePng(IRhiDevice device, string outputPath, bool forceOpaqueAlpha = true)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!TryCaptureBackBuffer(device, out GameTestFrameCapture? capture) || capture is null)
        {
            return false;
        }

        capture.SavePng(outputPath, forceOpaqueAlpha);
        return true;
    }

    /// <summary>
    /// Asserts that <paramref name="capture"/> is not blank or a flat single-color clear by requiring at least
    /// <paramref name="minDistinctColors"/> distinct RGB values.
    /// </summary>
    public static void AssertFrameNotBlank(GameTestFrameCapture capture, int minDistinctColors = 8, string? label = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentOutOfRangeException.ThrowIfLessThan(minDistinctColors, 1);
        int distinct = capture.CountDistinctRgbColors(stridePixels: 2);
        if (distinct < minDistinctColors)
        {
            string tag = string.IsNullOrWhiteSpace(label) ? "Captured frame" : $"Captured frame '{label}'";
            throw new GameTestFailureException(
                string.Create(CultureInfo.InvariantCulture, $"{tag} appears blank or flat ({distinct} distinct RGB colors < required {minDistinctColors})."));
        }
    }

    /// <summary>
    /// Asserts that <paramref name="after"/> visually differs from <paramref name="before"/> by at least
    /// <paramref name="minMeanRgbDiff"/> per channel (in [0..255]).
    /// </summary>
    public static void AssertVisualChange(GameTestFrameCapture before, GameTestFrameCapture after, float minMeanRgbDiff = 1.0f, string? label = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minMeanRgbDiff);
        float diff = before.MeanRgbDifference(after);
        if (diff < minMeanRgbDiff)
        {
            string tag = string.IsNullOrWhiteSpace(label) ? "Visual change assertion" : $"Visual change assertion '{label}'";
            throw new GameTestFailureException(
                string.Create(CultureInfo.InvariantCulture, $"{tag} failed: mean RGB diff was {diff:F2} (< required {minMeanRgbDiff:F2})."));
        }
    }
}
