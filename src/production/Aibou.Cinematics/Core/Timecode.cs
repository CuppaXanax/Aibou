using System.Globalization;
using Aibou.Core.Time;

namespace Aibou.Cinematics;

/// <summary>A frame-number timecode label; display labels never change elapsed frame time.</summary>
public readonly record struct Timecode
{
    /// <summary>Initializes a frame-number timecode.</summary>
    public Timecode(long frameNumber, FrameRate frameRate, bool dropFrame = false)
    {
        if (frameRate.Numerator == 0)
        {
            throw new ArgumentException("Frame rate must be initialized.", nameof(frameRate));
        }

        if (dropFrame && frameRate is not { Numerator: 30000, Denominator: 1001 } and not { Numerator: 60000, Denominator: 1001 })
        {
            throw new ArgumentException("Drop-frame labels are supported only at 30000/1001 and 60000/1001 fps.", nameof(frameRate));
        }

        FrameNumber = frameNumber;
        FrameRate = frameRate;
        DropFrame = dropFrame;
    }

    /// <summary>Gets the signed elapsed frame number.</summary>
    public long FrameNumber { get; }

    /// <summary>Gets the exact rational frame rate.</summary>
    public FrameRate FrameRate { get; }

    /// <summary>Gets whether SMPTE drop-frame numbering is used.</summary>
    public bool DropFrame { get; }

    /// <summary>Converts a timestamp boundary into a timecode frame number using floor rounding.</summary>
    public static Timecode FromTicks(long ticks, FrameRate tickRate, FrameRate frameRate, bool dropFrame = false) =>
        new(tickRate.ConvertFloor(ticks, frameRate), frameRate, dropFrame);

    /// <summary>Parses an HH:MM:SS:FF label, or HH:MM:SS;FF for drop-frame labels.</summary>
    public static Timecode Parse(string text, FrameRate frameRate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        bool drop = text.Contains(';', StringComparison.Ordinal);
        int separatorCount = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ';')
            {
                separatorCount++;
            }
        }

        if (separatorCount > 1 || (drop && text.IndexOf(':', text.IndexOf(';', StringComparison.Ordinal), StringComparison.Ordinal) >= 0))
        {
            throw new FormatException("Invalid timecode separator.");
        }

        string normalized = drop ? text.Replace(';', ':') : text;
        string[] fields = normalized.Split(':');
        bool negative = fields.Length > 0 && fields[0].StartsWith('-', StringComparison.Ordinal);
        string hourField = negative ? fields[0][1..] : fields.Length > 0 ? fields[0] : string.Empty;
        if (fields.Length != 4 ||
            !int.TryParse(hourField, NumberStyles.None, CultureInfo.InvariantCulture, out int hours) ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
            !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
            !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int frame) ||
            hours < 0 || minutes is < 0 or > 59 || seconds is < 0 or > 59)
        {
            throw new FormatException("Expected a non-negative HH:MM:SS:FF timecode label.");
        }

        var parsed = new Timecode(0, frameRate, drop);
        int nominal = parsed.NominalRate;
        if (frame < 0 || frame >= nominal || (drop && minutes % 10 != 0 && seconds == 0 && frame < parsed.DroppedFramesPerMinute))
        {
            throw new FormatException("The frame field is invalid for this timecode.");
        }

        long labelFrames = checked((((long)hours * 60 + minutes) * 60 + seconds) * nominal + frame);
        if (drop)
        {
            long totalMinutes = (long)hours * 60 + minutes;
            labelFrames -= parsed.DroppedFramesPerMinute * (totalMinutes - totalMinutes / 10);
        }

        return new Timecode(negative ? checked(-labelFrames) : labelFrames, frameRate, drop);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        if (FrameRate.Numerator == 0)
        {
            return string.Empty;
        }

        ulong abs = FrameNumber < 0 ? (ulong)(-(FrameNumber + 1)) + 1 : (ulong)FrameNumber;
        ulong labels = DropFrame ? ToDropFrameLabel(abs) : abs;
        int nominal = NominalRate;
        ulong totalSeconds = labels / (uint)nominal;
        int frame = (int)(labels % (uint)nominal);
        ulong seconds = totalSeconds % 60;
        ulong minutes = (totalSeconds / 60) % 60;
        ulong hours = totalSeconds / 3600;
        char separator = DropFrame ? ';' : ':';
        return string.Create(CultureInfo.InvariantCulture, $"{(FrameNumber < 0 ? "-" : string.Empty)}{hours:00}:{minutes:00}:{seconds:00}{separator}{frame:00}");
    }

    private int NominalRate => checked((int)Math.Round((double)FrameRate.Numerator / FrameRate.Denominator, MidpointRounding.AwayFromZero));
    private int DroppedFramesPerMinute => NominalRate == 60 ? 4 : 2;

    private ulong ToDropFrameLabel(ulong frames)
    {
        ulong framesPerTenMinutes = NominalRate == 60 ? 35964u : 17982u;
        ulong framesPerMinute = NominalRate == 60 ? 3596u : 1798u;
        ulong dropped = (uint)DroppedFramesPerMinute;
        ulong tenMinuteBlocks = frames / framesPerTenMinutes;
        ulong remainder = frames % framesPerTenMinutes;
        ulong extraMinutes = remainder >= dropped ? (remainder - dropped) / framesPerMinute : 0;
        return frames + dropped * (tenMinuteBlocks * 9 + extraMinutes);
    }
}
