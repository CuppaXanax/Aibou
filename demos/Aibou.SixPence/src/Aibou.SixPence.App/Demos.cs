using System.Diagnostics;

namespace SixPence;

static class Demos
{
    readonly record struct Hit(int Ms, int Note, float Value = 0);

    // Negative pitches are releases; zero and one address continuous performance controls.
    static readonly Hit[][] Songs =
    [
        [new(0,45,.86f),new(220,52,.63f),new(400,59,.79f),new(600,64,.84f),
         new(780,66,.65f),new(890,-66),new(1030,-64),new(1100,-59),new(1200,-52),
         new(1370,55,.71f),new(1580,62,.61f),new(1790,67,.73f),new(1850,0,-1.4f),
         new(2140,0),new(2500,-45),new(2650,-55),new(2720,-62),new(2880,-67)],
        [new(0,54,.85f),new(190,-54),new(210,61,.78f),new(400,63,.74f),new(480,-61),
         new(650,1,1.85f),new(840,1),new(1020,-63),new(1140,70,.78f),new(1310,-70),
         new(1360,66,.83f),new(1550,68,.87f),new(1640,-68),new(1880,-66),
         new(1910,61,.93f),new(2160,1,1),new(2840,1),new(3350,-61)],
        [new(0,57,.77f),new(220,-57),new(285,64,.83f),new(480,-64),new(530,72,.72f),
         new(735,74,.8f),new(920,-72),new(1050,-74),new(1070,69,.96f),new(1470,-69),
         new(1500,65,.82f),new(1780,-65),new(1810,62,.84f),new(2170,-62),new(2250,67,.8f),
         new(2470,-67),new(2500,71,.74f),new(2720,72,.84f),new(2810,-71),new(3020,-72),
         new(3060,69,.9f),new(3270,0,-.8f),new(3670,0),new(4150,-69)]
    ];

    public static void Render(string path)
    {
        Directory.CreateDirectory(path);
        string[] names = ["copper-stairs", "edge-of-night", "three-lanterns"];
        for (int k = 0; k < 3; k++)
        {
            const int rate = 48000, frames = rate * 6;
            var rig = new Rig(rate)
            {
                Switches = k == 0 ? 3 : k == 1 ? 6 | 16 : 6,
                Echo = k == 0 ? .13f : .49f,
                Drive = k == 0 ? .26f : .76f,
                Mod = k == 1 ? .57f : .11f,
                Harmony = k == 2,
                Tonic = 9,
                Minor = true,
                Feedback = k == 1 ? .68f : .09f
            };
            string file = Path.Combine(path, names[k] + ".wav");
            using var w = new BinaryWriter(File.Create(file));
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
            double peak = 0, energy = 0;
            int index = 0;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++)
            {
                while (index < Songs[k].Length && i >= Songs[k][index].Ms * 48)
                {
                    Hit h = Songs[k][index++];
                    if (h.Note == 0)
                    {
                        rig.Arm = h.Value;
                    }
                    else if (h.Note == 1)
                    {
                        rig.Bend = h.Value;
                    }
                    else if (h.Note < 0)
                    {
                        rig.Off(-h.Note);
                    }
                    else
                    {
                        rig.On(h.Note, h.Value);
                    }
                }
                float l = rig.Sample(out float r);
                float fade = Math.Min(1, (frames - 1 - i) / 12000f);
                l *= fade;
                r *= fade;
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                energy += l * l + r * r;
                w.Write((short)Math.Round(l * 32767));
                w.Write((short)Math.Round(r * 32767));
            }
            Console.WriteLine($"{file}: {20 * Math.Log10(peak):F2} dBFS peak, {10 * Math.Log10(energy / (2 * frames)):F2} dBFS RMS, {watch.Elapsed.TotalSeconds / 6:P1} elapsed/realtime");
        }
    }
}
