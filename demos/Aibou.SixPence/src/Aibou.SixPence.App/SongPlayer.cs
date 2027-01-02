using System.Diagnostics;

namespace SixPence;

static class SongPlayer
{
    public static void Play(Performance live, Song.Event[] events)
    {
        new Thread(() =>
        {
            Thread.Sleep(1500);
            var watch = Stopwatch.StartNew();
            foreach (var e in events)
            {
                while (e.Seconds - watch.Elapsed.TotalSeconds is > 0 and var wait)
                {
                    Thread.Sleep(Math.Clamp((int)(wait * 1000), 1, 50));
                }

                if (live.Practice != null)
                {
                    break;
                }

                live.Song.Send(e.Message);
            }
            live.Song.Send(0x007bb0);
        })
        { IsBackground = true, Name = "Song" }.Start();
    }

    public static void Render(Song.Event[] events, string path, int switches, float guitarVolume, float? repeat)
    {
        const int rate = 48000;
        var live = new Performance(new Rig(rate) { Switches = switches, GuitarVolume = guitarVolume, Repeats = repeat != null, RepeatTime = repeat ?? .8f });
        int frames = (int)((events[^1].Seconds + 3) * rate), next = 0;
        double peak = 0;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + frames * 4);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 4);
        for (int i = 0; i < frames; i++)
        {
            bool any = false;
            for (; next < events.Length && events[next].Seconds * rate <= i; next++)
            { live.Song.Send(events[next].Message); any = true; }
            if (any)
            {
                live.Drain();
            }

            float l = live.Rig.Sample(out float r);
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
            w.Write((short)Math.Round(l * 32767));
            w.Write((short)Math.Round(r * 32767));
        }
        Console.WriteLine($"{path}: {frames / (double)rate:F1} s, {20 * Math.Log10(peak):F2} dBFS peak");
    }
}
