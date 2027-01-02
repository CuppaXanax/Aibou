using System.Buffers.Binary;
using System.Text;

namespace SixPence;

/// <summary>A standard MIDI file, with tempo changes already turned into seconds.</summary>
public sealed class Song
{
    public readonly record struct Event(double Seconds, int Message);
    public sealed record Track(int Number, string Name, Event[] Events)
    {
        public int Notes => Events.Count(e => IsNote(e.Message));
        public int Playable => Events.Count(e => IsNote(e.Message) && (e.Message >> 8 & 127) is >= 40 and <= 88);
    }

    public Track[] Tracks { get; }

    public static bool IsNote(int message) => (message & 0xf0) == 0x90 && (message >> 16 & 127) > 0;

    public Song(byte[] file)
    {
        try
        { Tracks = Parse(file); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("The MIDI file is cut short or damaged.", e);
        }
    }

    /// <summary>The chosen track, or the one whose name looks most like a lead guitar.</summary>
    public Track Pick(int? number)
    {
        if (number is int n)
        {
            return Tracks.FirstOrDefault(t => t.Number == n && t.Notes > 0) ?? throw new InvalidDataException($"Track {n} has no notes.");
        }

        var playable = Tracks.Where(t => t.Playable > 0).ToArray();
        if (playable.Length == 1)
        {
            return playable[0];
        }

        return playable.Where(t => t.Name.Contains("guit", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.Name.Contains("lead", StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
            ?? throw new InvalidDataException("No track is named as a guitar. Choose one with --track N.");
    }

    static Track[] Parse(byte[] b)
    {
        if (b.Length < 14 || !b.AsSpan(0, 4).SequenceEqual("MThd"u8))
        {
            throw new InvalidDataException("Not a MIDI file.");
        }

        int division = BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(12));
        if (division <= 0)
        {
            throw new InvalidDataException("MIDI files timed in film frames are not supported.");
        }

        List<(long Tick, double Beat)> tempos = [(0, .5)];
        List<(string Name, List<(long Tick, int Message)> Events)> raw = [];
        int next = 8 + BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(4));
        while (next + 8 <= b.Length)
        {
            int i = next + 8, end = checked(i + BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(next + 4)));
            if (end < i || end > b.Length)
            {
                throw new InvalidDataException("The MIDI file is cut short or damaged.");
            }

            bool track = b.AsSpan(next, 4).SequenceEqual("MTrk"u8);
            next = end;
            if (!track)
            {
                continue;
            }

            string name = "";
            List<(long, int)> events = [];
            long tick = 0;
            int status = 0;
            byte Read()
            {
                byte value = b[i];
                i++;
                return value;
            }
            int Length()
            {
                int v = 0;
                while (true)
                {
                    int c = Read();
                    v = v << 7 | c & 127;
                    if (c < 128)
                    {
                        return v;
                    }
                }
            }
            while (i < end)
            {
                tick += Length();
                int s = status;
                if (b[i] >= 128)
                {
                    s = Read();
                }

                if (s is 0xff or 0xf0 or 0xf7)
                {
                    int kind = -1;
                    if (s == 0xff)
                    {
                        kind = Read();
                    }

                    int length = Length();
                    var data = b.AsSpan(i, length);
                    i += length;
                    if (kind == 0x51 && length == 3)
                    {
                        tempos.Add((tick, (data[0] << 16 | data[1] << 8 | data[2]) / 1e6));
                    }

                    if (name == "" && (kind == 3 || kind == 1 && events.Count == 0))
                    {
                        name = Encoding.Latin1.GetString(data).Trim('\0', ' ');
                    }

                    continue;
                }
                if (s < 128)
                {
                    throw new InvalidDataException("The MIDI file is damaged.");
                }

                status = s;
                int a = Read(), v = 0;
                if ((s & 0xf0) is not (0xc0 or 0xd0))
                {
                    v = Read();
                }

                events.Add((tick, s | a << 8 | v << 16));
            }
            raw.Add((name, events));
        }

        tempos = [.. tempos.OrderBy(t => t.Tick)];
        return [.. raw.Select((t, number) =>
        {
            int k = 0;
            double seconds = 0;
            long at = 0;
            var events = new Event[t.Events.Count];
            for (int e = 0; e < events.Length; e++)
            {
                var (tick, message) = t.Events[e];
                for (; k + 1 < tempos.Count && tempos[k + 1].Tick <= tick; k++)
                {
                    seconds += (tempos[k + 1].Tick - at) * tempos[k].Beat / division;
                    at = tempos[k + 1].Tick;
                }
                seconds += (tick - at) * tempos[k].Beat / division;
                at = tick;
                events[e] = new(seconds, message);
            }
            return new Track(number, t.Name, events);
        })];
    }

    /// <summary>Starts a second before the first note and scales bends to the guitar's two semitones.</summary>
    public static Event[] Arrange(Track track)
    {
        double start = track.Events.First(e => IsNote(e.Message)).Seconds - 1;
        List<Event> result = [];
        double range = 2;
        int parameter = 0x3fff;
        foreach (var e in track.Events)
        {
            int kind = e.Message & 0xf0, a = e.Message >> 8 & 127, v = e.Message >> 16 & 127, message = e.Message;
            if (kind == 0xb0)
            {
                if (a == 101)
                {
                    parameter = parameter & 127 | v << 7;
                }

                if (a == 100)
                {
                    parameter = parameter & 0x3f80 | v;
                }

                if (a == 6 && parameter == 0)
                {
                    range = v;
                }

                if (a is not (1 or 120 or 123))
                {
                    continue;
                }
            }
            else if (kind == 0xe0)
            {
                int bend = (int)Math.Clamp(Math.Round(((a | v << 7) - 8192) * range / 2) + 8192, 0, 16383);
                message = e.Message & 0xff | (bend & 127) << 8 | bend >> 7 << 16;
            }
            else if (kind is not (0x80 or 0x90))
            {
                continue;
            }

            result.Add(new(Math.Max(0, e.Seconds - start), message));
        }
        // Files often park a reset at the end of the whole song, long after this part has finished.
        int last = result.FindLastIndex(e => (e.Message & 0xf0) is 0x80 or 0x90);
        return [.. result.Take(last + 1)];
    }
}
