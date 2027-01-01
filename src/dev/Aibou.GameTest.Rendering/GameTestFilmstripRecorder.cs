using Aibou.Rendering;
using Aibou.RHI;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Ring-buffered visual filmstrip recorder that captures recent rendered frames and stitches them horizontally
/// into a single diagnostic PNG on test failure so CI and agents can immediately inspect what happened.
/// </summary>
public sealed class GameTestFilmstripRecorder
{
    private readonly GameTestFrameCapture?[] _ring;
    private int _writeIndex;
    private int _count;

    /// <summary>Initializes a new recorder retaining up to <paramref name="maxFrames"/> recent frames.</summary>
    public GameTestFilmstripRecorder(int maxFrames = 6)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrames, 1);
        _ring = new GameTestFrameCapture?[maxFrames];
    }

    /// <summary>Gets the number of frames currently stored in the ring buffer.</summary>
    public int FrameCount => _count;

    /// <summary>Gets the maximum frame capacity of this recorder.</summary>
    public int Capacity => _ring.Length;

    /// <summary>Captures the current backbuffer from <paramref name="device"/> and appends it to the ring.</summary>
    public bool RecordBackBuffer(IRHIDevice device)
    {
        if (!GameTestVisualCapture.TryCaptureBackBuffer(device, out GameTestFrameCapture? frame) || frame is null)
        {
            return false;
        }

        RecordFrame(frame);
        return true;
    }

    /// <summary>Appends an already-captured <paramref name="frame"/> to the ring buffer.</summary>
    public void RecordFrame(GameTestFrameCapture frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _ring[_writeIndex] = frame;
        _writeIndex = (_writeIndex + 1) % _ring.Length;
        if (_count < _ring.Length)
        {
            _count++;
        }
    }

    /// <summary>Clears all recorded frames.</summary>
    public void Clear()
    {
        Array.Clear(_ring);
        _writeIndex = 0;
        _count = 0;
    }

    /// <summary>
    /// Stitches all recorded frames left-to-right (oldest to newest) into a single PNG at <paramref name="outputPath"/>.
    /// Returns <see langword="false"/> if no frames have been recorded.
    /// </summary>
    public bool TrySaveFilmstripPng(string outputPath, bool forceOpaqueAlpha = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (_count == 0)
        {
            return false;
        }

        int oldest = (_writeIndex - _count + _ring.Length) % _ring.Length;
        GameTestFrameCapture? first = _ring[oldest];
        if (first is null)
        {
            return false;
        }

        uint frameW = first.Width;
        uint frameH = first.Height;
        uint totalW = checked(frameW * (uint)_count);
        byte[] stitched = new byte[checked((int)(totalW * frameH * 4u))];
        int frameRowBytes = checked((int)(frameW * 4u));
        int totalRowBytes = checked((int)(totalW * 4u));

        for (int i = 0; i < _count; i++)
        {
            GameTestFrameCapture? frame = _ring[(oldest + i) % _ring.Length];
            if (frame is null)
            {
                continue;
            }

            if (frame.Width != frameW || frame.Height != frameH)
            {
                continue;
            }

            ReadOnlySpan<byte> src = frame.RgbaPixels;
            int dstXOffset = i * frameRowBytes;
            for (int y = 0; y < (int)frameH; y++)
            {
                src.Slice(y * frameRowBytes, frameRowBytes)
                    .CopyTo(stitched.AsSpan(y * totalRowBytes + dstXOffset, frameRowBytes));
            }
        }

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = File.Create(outputPath);
        PngEncoder.WriteRgba(fs, totalW, frameH, stitched, forceOpaqueAlpha);
        return true;
    }
}
