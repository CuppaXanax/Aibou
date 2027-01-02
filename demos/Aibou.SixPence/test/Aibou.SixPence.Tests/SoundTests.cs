using Xunit;
using Xunit.Abstractions;

namespace SixPence;

public class SoundTests(ITestOutputHelper log)
{
    const int Rate = 48000;

    static double Band(float[] data, double hz)
    {
        double x = 0, y = 0;
        for (int i = 0; i < data.Length; i++)
        {
            double w = data[i] * (1 - Math.Cos(2 * Math.PI * i / data.Length));
            var (s, c) = Math.SinCos(2 * Math.PI * hz * i / Rate);
            x += c * w;
            y += s * w;
        }
        return 2 * Math.Sqrt(x * x + y * y) / data.Length;
    }

    static float[] Pluck(int index, int fret, int switches, int length = Rate)
    {
        var str = new Wire(Rate, index);
        str.Play(Wire.Open[index] + fret, .8f, .13f, false);
        str.Update(0, switches);
        var data = new float[length];
        for (int i = 0; i < length; i++)
        {
            data[i] = str.Tick(0, out _);
        }

        return data;
    }

    [Fact]
    public void SongFollowsTempoRunningStatusAndBendRange()
    {
        byte[] tempo = [0, 0xff, 0x51, 3, 7, 0xa1, 0x20, 96, 0xff, 0x51, 3, 0x0f, 0x42, 0x40, 0, 0xff, 0x2f, 0];
        byte[] guitar = [0, 0xff, 3, 4, (byte)'G', (byte)'u', (byte)'i', (byte)'t',
            0, 0xb0, 101, 0, 0, 100, 0, 0, 6, 1, 0, 0x90, 64, 100, 96, 64, 0, 96, 0xe0, 0x7f, 0x7f, 0, 0x90, 67, 90, 0, 0xff, 0x2f, 0];
        byte[] file = [.. "MThd"u8, 0, 0, 0, 6, 0, 1, 0, 2, 0, 96,
            .. "MTrk"u8, 0, 0, 0, (byte)tempo.Length, .. tempo, .. "MTrk"u8, 0, 0, 0, (byte)guitar.Length, .. guitar];
        var events = Song.Arrange(new Song(file).Pick(null));
        Assert.Equal([1, 1.5, 2.5, 2.5], events.Select(e => Math.Round(e.Seconds, 6)));
        int bend = events[2].Message;
        Assert.InRange((bend >> 8 & 127) + (bend >> 16 << 7) - 8192, 4095, 4096);
        Assert.Throws<InvalidDataException>(() => new Song(file[..^5]));
    }

    [Fact]
    public void LongEchoAnswersLeftThenRightAndLeavesNothingBehind()
    {
        const float gap = .6f;
        Rig dry = new(Rate) { Echo = 0, Feedback = 0 }, wet = new(Rate) { Echo = 0, Feedback = 0, Repeats = true, RepeatTime = gap };
        dry.On(64, .8f);
        wet.On(64, .8f);
        var left = new double[20];
        var right = new double[20];
        for (int i = 0; i < 2 * Rate; i++)
        {
            if (i == Rate / 10)
            {
                dry.Silence();
                wet.Silence();
            }
            dry.Sample(out _);
            float l = wet.Sample(out float r);
            left[i * 10 / Rate] += l * l;
            right[i * 10 / Rate] += r * r;
        }
        Assert.True(left[6] > 20 * right[6], $"first repeat {left[6]} / {right[6]}");
        Assert.True(right[12] > 20 * left[12], $"second repeat {left[12]} / {right[12]}");

        wet.Repeats = false;
        for (int i = 0; i < Rate; i++)
        {
            dry.Sample(out _);
            wet.Sample(out _);
        }
        dry.On(67, .8f);
        wet.On(67, .8f);
        for (int i = 0; i < Rate; i++)
        {
            float l = dry.Sample(out float r);
            Assert.Equal(l, wet.Sample(out float wr));
            Assert.Equal(r, wr);
        }
    }

    [Fact]
    public void LongEchoStaysBelowClippingWithEverythingOn()
    {
        var rig = new Rig(Rate) { Repeats = true, Harmony = true, Chord = true, Volume = 1, Drive = 1, Echo = 1, RepeatTime = .3f };
        float peak = 0;
        for (int i = 0; i < 4 * Rate; i++)
        {
            if (i % 9600 == 0)
            {
                foreach (int note in new[] { 40, 47, 52, 56, 59, 64 })
                {
                    rig.On(note, 1);
                }
            }

            if (i == 2 * Rate)
            {
                rig.RepeatTime = 1.2f;
            }

            float l = rig.Sample(out float r);
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
        }
        Assert.InRange(peak, .2f, .95f);
    }

    [Fact]
    public void Tuning()
    {
        int[] midi = [40, 45, 50, 55, 59, 64];
        double worst = 0;
        for (int i = 0; i < 6; i++)
        {
            foreach (int fret in new[] { 0, 3, 7, 12, 17, 21, 24 })
            {
                var data = Pluck(i, fret, 7);
                double expected = 440 * Math.Pow(2, (midi[i] + fret - 69) / 12d);
                double a = expected * .99, b = expected * 1.01;
                for (int k = 0; k < 18; k++)
                {
                    double l = (a * 2 + b) / 3, r = (a + 2 * b) / 3;
                    if (Band(data, l) < Band(data, r))
                    {
                        a = l;
                    }
                    else
                    {
                        b = r;
                    }
                }
                Assert.True(Band(data, (a + b) / 2) > .002);
                worst = Math.Max(worst, Math.Abs(1200 * Math.Log2((a + b) / 2 / expected)));
            }
        }

        log.WriteLine($"Worst error {worst:F3} cents");
        Assert.True(worst < 2);
    }

    [Fact]
    public void LoadedRigKeepsTheFundamentalAcrossTheKeyboard()
    {
        var data = new float[Rate];
        double worst = 0;
        int worstNote = 0;
        for (int note = 40; note <= 88; note++)
        {
            var rig = new Rig(Rate);
            rig.On(note, .8f);
            for (int i = 0; i < Rate; i++)
            {
                data[i] = (rig.Sample(out float r) + r) * .5f;
            }

            double hz = 440 * Math.Pow(2, (note - 69) / 12d);
            double a = hz * .995, b = hz * 1.005;
            for (int i = 0; i < 14; i++)
            {
                double l = (2 * a + b) / 3, r = (a + 2 * b) / 3;
                if (Band(data, l) < Band(data, r))
                {
                    a = l;
                }
                else
                {
                    b = r;
                }
            }
            double peak = (a + b) / 2;
            Assert.True(Band(data, peak) > .0001);
            double cents = Math.Abs(1200 * Math.Log2(peak / hz));
            if (cents > worst)
            { worst = cents; worstNote = note; }
        }
        log.WriteLine($"Full rig: worst {worst:F3} cents at MIDI {worstNote}");
        Assert.True(worst < 3);
    }

    [Fact]
    public void BridgeIsBrighterAndReversingPhaseCancelsBass()
    {
        var neck = Pluck(1, 0, 1);
        var bridge = Pluck(1, 0, 4);
        var series = Pluck(1, 0, 3);
        var reverse = Pluck(1, 0, 3 | 8);
        Assert.True(Band(bridge, 440) / Band(bridge, 110) > 2 * Band(neck, 440) / Band(neck, 110));
        Assert.True(Band(reverse, 110) < .45 * Band(series, 110));
        Assert.All(Pluck(1, 0, 0, 2048), x => Assert.Equal(0, x));
    }

    [Fact]
    public void TrebleDecaysFirst()
    {
        var d = Pluck(1, 0, 4, Rate * 3);
        var early = d[..(Rate / 2)];
        var late = d[^(Rate / 2)..];
        double ratio = Band(late, 110) / Band(early, 110);
        Assert.InRange(ratio, .02, .65);
        Assert.True(Band(late, 1100) / Band(early, 1100) < ratio * .65);
    }

    [Fact]
    public void GuitarPotCleansUpBeforeTheAmpRatherThanScalingTheOutput()
    {
        static (double level, double third) Measure(float knob)
        {
            var amp = new Amplifier(Rate);
            var data = new float[Rate];
            for (int i = 0; i < Rate; i++)
            {
                data[i] = amp.Tick(.22f * MathF.Sin(2 * MathF.PI * (i % 120) / 120), .72f, knob);
            }

            double level = Band(data, 400);
            return (level, Band(data, 1200) / level);
        }
        var clean = Measure(.25f);
        var pushed = Measure(1);
        log.WriteLine($"400 Hz third harmonic: {20 * Math.Log10(clean.third):F1} vs {20 * Math.Log10(pushed.third):F1} dBc");
        Assert.True(Measure(0).level < .00001);
        Assert.InRange(clean.level, .001, pushed.level);
        Assert.True(pushed.third > clean.third * 2);
    }

    [Fact]
    public void ThirdHarmonicDoesNotFoldIntoMidrange()
    {
        var amp = new Amplifier(Rate);
        var data = new float[Rate];
        for (int i = 0; i < Rate; i++)
        {
            data[i] = amp.Tick(.7f * MathF.Sin(2 * MathF.PI * 15000 * (i % 16) / Rate), 1);
        }

        var db = 20 * Math.Log10(Band(data, 3000) / Band(data, 15000));
        log.WriteLine($"15 kHz to 3 kHz alias: {db:F1} dBc");
        Assert.True(Band(data, 15000) > .0001 && db < -35);
    }

    [Fact]
    public void OverdubsDoNotGenerateDifferenceTones()
    {
        var rig = new Rig(Rate) { Harmony = true, Drive = .76f, Feedback = 0, Echo = 0 };
        rig.On(69, .8f);
        for (int i = 0; i < Rate / 4; i++)
        {
            rig.Sample(out _);
        }

        var mono = new float[Rate];
        var side = new float[Rate];
        for (int i = 0; i < Rate; i++)
        {
            float l = rig.Sample(out float r);
            mono[i] = (l + r) / 2;
            side[i] = (l - r) / 2;
        }
        double fundamental = Band(mono, 440);
        double imd = 20 * Math.Log10(Band(mono, 220) / fundamental);
        log.WriteLine($"A4 stack 220 Hz product {imd:F1} dBc, side bands {Band(side, 522):F4} / {Band(side, 661):F4}");
        Assert.True(imd < -65);
        Assert.True(Band(side, 522) > .01 && Band(side, 661) > .01);
    }

    [Fact]
    public void DiatonicVoicesFollowTheSelectedKeyWhileHeld()
    {
        var rig = new Rig(Rate) { Harmony = true, Tonic = 0, Minor = false };
        rig.On(60, .8f);
        rig.Sample(out _);
        Assert.Equal((64, 67), rig.Voicing);
        rig.Minor = true;
        for (int i = 0; i < 32; i++)
        {
            rig.Sample(out _);
        }

        Assert.Equal((63, 67), rig.Voicing);
        rig.Tonic = 2;
        for (int i = 0; i < 32; i++)
        {
            rig.Sample(out _);
        }

        Assert.Equal((64, 67), rig.Voicing);
        rig.On(64, .8f); // diminished ii in D natural minor
        rig.Sample(out _);
        Assert.Equal((67, 70), rig.Voicing);
        rig.On(68, .8f); // G# passing tone: retain the player's accidental
        rig.Sample(out _);
        Assert.Equal(68, rig.Strings[rig.Lead].Note);
        Assert.Equal((72, 76), rig.Voicing);
        rig.On(88, .8f);
        rig.Sample(out _);
        Assert.Equal((79, 82), rig.Voicing);
    }

    [Fact]
    public void MidiLegatoReturnsToHeldPitchAndChordModeSeparatesIt()
    {
        var rig = new Rig(Rate);
        var p = new Performance(rig);
        p.Midi.Send(0x604090);
        p.Midi.Send(0x514290);
        p.Midi.Send(0x7f7fe0);
        p.Midi.Send(0x7001b0);
        p.Drain();
        Assert.Single(rig.Strings, s => s.Held);
        Assert.Equal(66, rig.Strings[5].Note);
        Assert.InRange(rig.Bend, 1.99f, 2);
        Assert.True(rig.Mod > .85f);
        p.Midi.Send(0x004290);
        p.Drain();
        Assert.Equal(64, rig.Strings[5].Note);
        rig.Chord = true;
        p.Midi.Send(0x514290);
        p.Drain();
        Assert.Equal(2, rig.Strings.Count(s => s.Held));
        p.Midi.Send(0x007bb0);
        p.Drain();
        Assert.DoesNotContain(rig.Strings, s => s.Held);
    }

    [Fact]
    public void BridgeMovesUnplayedStringsAndSpeakerSustainsThenReleases()
    {
        static (double late, double released, double neighbour) Measure(float feedback)
        {
            var rig = new Rig(Rate) { Echo = 0, Feedback = feedback, Drive = .82f };
            rig.On(69, .27f);
            double late = 0, released = 0, neighbour = 0;
            for (int i = 0; i < Rate * 9; i++)
            {
                if (i == Rate * 6)
                {
                    rig.Off(69);
                }

                float l = rig.Sample(out _);
                if (i < Rate)
                {
                    neighbour = Math.Max(neighbour, Math.Abs(rig.Strings[1].Motion));
                }

                if (i >= Rate * 5 && i < Rate * 6)
                {
                    late += l * l;
                }

                if (i >= Rate * 8)
                {
                    released += l * l;
                }
            }
            return (Math.Sqrt(late / Rate), Math.Sqrt(released / Rate), neighbour);
        }
        var dry = Measure(0);
        var wet = Measure(1);
        log.WriteLine($"Bridge peak {dry.neighbour:F6}, 5s RMS {dry.late:F6} vs {wet.late:F6}, released {wet.released:F6}");
        Assert.True(dry.neighbour > 1e-6);
        Assert.True(wet.late > dry.late * 2);
        Assert.True(wet.released < wet.late * .4);
    }

    [Fact]
    public void LiveKeyAndRigChangesStayFinite()
    {
        var rig = new Rig(Rate) { Harmony = true, Volume = 1, Feedback = 1, Echo = 1 };
        var random = new Random(413);
        rig.On(69, .8f);
        for (int i = 0; i < Rate; i++)
        {
            rig.Sample(out _);
        }

        double peak = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int block = 0; block < 120 * 20; block++)
        {
            rig.Tonic = random.Next(12);
            rig.Minor = random.Next(2) == 0;
            rig.Harmony = random.Next(4) != 0;
            rig.Drive = random.Next(2) == 0 ? 1 : random.NextSingle();
            rig.GuitarVolume = block % 8 == 0 ? 0 : block % 3 == 0 ? .25f : 1;
            rig.Switches = random.Next(64);
            rig.Mod = random.NextSingle();
            rig.Bend = random.NextSingle() * 4 - 2;
            rig.Arm = random.NextSingle() * 5 - 3;
            rig.Position = .055f + random.NextSingle() * .22f;
            if (block % 3 == 0)
            {
                rig.Off(random.Next(40, 89));
            }
            else
            {
                rig.On(random.Next(40, 89), random.NextSingle());
            }

            for (int i = 0; i < Rate / 20; i++)
            {
                float left = rig.Sample(out float right);
                peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
            }
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        log.WriteLine($"120 s key/control stress: peak {peak:F4}, allocated {bytes} bytes");
        Assert.InRange(peak, .01, .94);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void MaxRigIsBoundedAndAllocationFree()
    {
        var rig = new Rig(Rate) { Drive = 1, Feedback = 1, Echo = 1, Harmony = true, Mod = 1, Switches = 7 };
        foreach (int note in Wire.Open)
        {
            rig.On(note, 1);
        }

        for (int i = 0; i < Rate; i++)
        {
            rig.Sample(out _);
        }

        double peak = 0, energy = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Rate * 10; i++)
        {
            rig.Arm = i % 9000 < 4500 ? -3 : 2;
            float l = rig.Sample(out var r);
            energy += l * l + r * r;
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        log.WriteLine($"Peak {peak:F4}, RMS {Math.Sqrt(energy / (20 * Rate)):F4}, allocated {bytes} bytes");
        Assert.InRange(peak, .01, .99);
        Assert.True(double.IsFinite(energy));
        Assert.Equal(0, bytes);
    }
}
