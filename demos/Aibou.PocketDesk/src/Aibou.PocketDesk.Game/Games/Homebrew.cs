// Rebuild from the repository root with: dotnet run --file demos\Aibou.PocketDesk\src\Aibou.PocketDesk.Game\Games\Homebrew.cs
#:property PublishAot=false
#:property NuGetAudit=false

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace PocketDesk;

internal static class Homebrew
{
    private static void Main()
    {
        static string Source([CallerFilePath] string path = "") => path;
        string output = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Source())!, "..", "..", "Content", "Cartridges"));
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "MoonHaul.gb"), Build(false));
        File.WriteAllBytes(Path.Combine(output, "TideRun.gbc"), Build(true));
        Console.WriteLine($"Wrote MoonHaul.gb and TideRun.gbc to {output}");
    }

    private static byte[] Build(bool sea)
    {
        string title = sea ? "TIDE RUN" : "MOON HAUL";
        byte[] rom = new byte[32768];
        rom[0x101] = 0xc3;
        rom[0x102] = 0x50;
        rom[0x103] = 1;
        // Original checkerboard emblem, for systems starting directly at $0100.
        for (int i = 0; i < 48; i++)
        {
            rom[0x104 + i] = (byte)((i + i / 12) % 2 == 0 ? 0xcc : 0x33);
        }

        Encoding.ASCII.GetBytes(title).CopyTo(rom, 0x134);
        rom[0x143] = sea ? (byte)0xc0 : (byte)0;
        rom[0x14a] = 1;

        var art = new Art(rom);
        art.Landscape(sea, title);
        art.Sprites(sea);
        Program(rom, sea);
        for (int i = 0x134; i <= 0x14c; i++)
        {
            rom[0x14d] = unchecked((byte)(rom[0x14d] - rom[i] - 1));
        }

        int sum = 0;
        foreach (byte b in rom)
        {
            sum += b;
        }

        rom[0x14e] = unchecked((byte)(sum >> 8));
        rom[0x14f] = unchecked((byte)sum);
        return rom;
    }

    // Emit SM83 instructions directly; fix absolute branches once all labels exist.
    private static void Program(byte[] rom, bool sea)
    {
        int pc = 0x150;
        var labels = new Dictionary<string, int>();
        var branches = new Dictionary<int, string>();
        void Emit(params int[] code)
        {
            foreach (int b in code)
            {
                rom[pc++] = (byte)b;
            }
        }
        void Label(string name) => labels.Add(name, pc);
        void Jump(string name, int opcode = 0xc3)
        {
            branches.Add(pc + 1, name);
            Emit(opcode, 0, 0);
        }
        const int Z = 0xca, NZ = 0xc2, C = 0xda, NC = 0xd2;
        const int player = 0x80, keys = 0x81, pad = 0x82, lives = 0x83,
            tens = 0x84, units = 0x85, seed = 0x86, start = 0x87;
        void Read(int port) => Emit(0xf0, port);
        void Write(int port) => Emit(0xe0, port);
        void Set(int port, int value) => Emit(0x3e, value, 0xe0, port);
        void Tone(int pitch)
        {
            Set(0x11, 0x80);
            Set(0x12, 0xa2);
            Set(0x13, pitch & 255);
            Set(0x14, 0x80 | (pitch >> 8));
        }
        void Poll(int select, int dest)
        {
            Set(0, select);
            for (int i = 0; i < 4; i++)
            {
                Read(0);
            }

            Emit(0x2f, 0xe6, 15);
            Write(dest);
        }

        Emit(0xf3, 0x31, 0xfe, 0xff); // DI; LD SP,$fffe
        Read(0x40);
        Emit(0xe6, 128);
        Jump("off", Z);
        Label("wait");
        Read(0x44);
        Emit(0xfe, 144);
        Jump("wait", NZ);
        Label("off");
        Set(0x40, 0);
        Set(0x42, 0);
        Set(0x43, 0);
        Set(0x47, 0xe4);
        Set(0x48, 0xe0); // OBJ 1/2/3 -> white/midtone/black
        Set(0x26, 0x80);
        Set(0x24, 0x77);
        Set(0x25, 0x11);
        Set(0x10, 0);
        void Copy(int source, int destination, int count)
        {
            Emit(0x21, source & 255, source >> 8, 0x11, destination & 255, destination >> 8,
                0x01, count & 255, count >> 8);
            Label($"copy{source}");
            Emit(0x2a, 0x12, 0x13, 0x0b, 0x78, 0xb1);
            Jump($"copy{source}", NZ);
        }
        if (sea)
        {
            Set(0x4f, 1);
            Copy(0x3000, 0x9800, 0x240); // CGB tile attributes
            Copy(0x3800, 0x8800, 0x800); // Extra signed tiles $80..$ff
            Set(0x4f, 0);
            Emit(0x21, 0, 0x33);
            foreach (int index in new[] { 0x68, 0x6a })
            {
                Set(index, 0x80); // Auto-increment palette RAM address
                Emit(0x06, index == 0x68 ? 64 : 24);
                Label($"palette{index}");
                Emit(0x2a);
                Write(index + 1);
                Emit(0x05);
                Jump($"palette{index}", NZ);
            }
        }
        Copy(0x1000, 0x8000, 0x1a40);
        Emit(0x21, 0, 0xfe, 0x06, 160, 0xaf);
        Label("clear");
        Emit(0x22, 0x05);
        Jump("clear", NZ);
        Set(start, 0);
        Set(0x40, 0x83);
        Label("reset");
        Set(player, sea ? 62 : 72);
        Set(lives, 3);
        Set(tens, 0x80);
        Set(units, 0x80);
        Set(seed, 57);
        int[] lanes = sea ? [36, 96, 61] : [120, 30, 72];
        for (int i = 0; i < 3; i++)
        {
            Set(0x90 + 2 * i, 10 + i * (sea ? 53 : 36));
            Set(0x91 + 2 * i, lanes[i]);
        }
        Tone(1740);
        Label("frame");
        Poll(0x10, keys);
        Poll(0x20, pad);
        Set(0, 0x30);
        Read(start);
        Emit(0x47);
        Read(keys);
        Emit(0xe6, 8);
        Write(start);
        Emit(0x4f, 0x78, 0xb9); // Previous Start < current Start
        Jump("reset", C);
        Read(lives);
        Emit(0xb7);
        Jump("sync", Z);

        // B = speed. The sub drifts down unless thrusting.
        Emit(0x06, 1);
        Read(keys);
        Emit(0xe6, 1);
        if (sea)
        {
            Jump("rise", NZ);
            Read(pad);
            Emit(0xe6, 4);
            Jump("rise", NZ);
            Read(pad);
            Emit(0xe6, 8);
            Jump("plus", Z);
            Emit(0x06, 3);
            Jump("plus");
            Label("rise");
            Emit(0x06, 2);
        }
        else
        {
            Jump("walk", Z);
            Emit(0x06, 3);
            Label("walk");
            Read(pad);
            Emit(0xe6, 1);
            Jump("plus", NZ);
            Read(pad);
            Emit(0xe6, 2);
            Jump("moved", Z);
        }
        int min = sea ? 16 : 0, max = sea ? 111 : 144;
        Read(player);
        Emit(0x90);
        Jump("minimum", C);
        Emit(0xfe, min);
        Jump("store", NC);
        Label("minimum");
        Emit(0x3e, min);
        Jump("store");
        Label("plus");
        Read(player);
        Emit(0x80, 0xfe, max);
        Jump("store", C);
        Emit(0x3e, max);
        Label("store");
        Write(player);
        Label("moved");

        // Three staggered lanes. Each object moves one pixel per frame;
        // the spare coordinate is randomized by an 8-bit LCG on respawn.
        for (int i = 0; i < 3; i++)
        {
            int age = 0x90 + 2 * i, lane = age + 1;
            Read(age);
            Emit(0x3c, 0xfe, sea ? 174 : 128);
            Jump($"check{i}", C);
            Read(seed);
            Emit(0x47, 0x87, 0x87, 0x80, 0xc6, 17);
            Write(seed);
            Emit(0xe6, 0x7f);
            if (sea)
            {
                Emit(0xfe, 96);
                Jump($"range{i}", C);
                Emit(0xd6, 64);
                Label($"range{i}");
                Emit(0xc6, 16);
            }
            else
            {
                Emit(0xc6, 8);
            }

            Write(lane);
            Emit(0xaf);
            Label($"check{i}");
            Write(age);
            Emit(0xfe, sea ? 134 : 89);
            Jump($"next{i}", NZ);
            Read(lane);
            Emit(0x47);
            Read(player);
            Emit(0x90, 0xc6, 12, 0xfe, 25);
            Jump($"next{i}", NC);
            Set(lane, 160);
            if (i == 1)
            {
                Read(lives);
                Emit(0x3d);
                Write(lives);
                Tone(630);
            }
            else
            {
                Tone(sea ? 1880 : 1917);
                Read(units);
                Emit(0x3c, 0xfe, 0x8a);
                Jump($"digit{i}", C);
                Read(tens);
                Emit(0x3c, 0xfe, 0x8a);
                Jump($"next{i}", NC);
                Write(tens);
                Emit(0x3e, 0x80);
                Label($"digit{i}");
                Write(units);
            }
            Label($"next{i}");
        }

        // Build 16 OAM entries in WRAM. B = X, C = Y (screen coordinates).
        Emit(0x21, 0, 0xc0);
        for (int i = 0; i < 4; i++)
        {
            Read(i == 0 ? player : 0x91 + (i - 1) * 2);
            Emit(sea ? 0x4f : 0x47);
            if (i == 0)
            {
                Emit(sea ? 0x06 : 0x0e, sea ? 20 : 111);
            }
            else
            {
                Read(0x90 + (i - 1) * 2);
                if (sea)
                {
                    Emit(0x2f, 0xc6, 161, 0x47);
                }
                else
                {
                    Emit(0xc6, 16, 0x4f);
                }
            }
            for (int j = 0; j < 4; j++)
            {
                Emit(0x79, 0xc6, 16 + j / 2 * 8, 0x22, 0x78, 0xc6, 8 + j % 2 * 8, 0x22);
                int sprite = i == 3 ? 1 : i;
                Emit(0x3e, 4 * sprite + j, 0x22);
                if (sea)
                {
                    Emit(0x3e, sprite, 0x22);
                }
                else
                {
                    Emit(0xaf, 0x22);
                }
            }
        }
        Label("sync");
        Read(0x44);
        Emit(0xfe, 144);
        Jump("sync", NC);
        Label("blank");
        Read(0x44);
        Emit(0xfe, 144);
        Jump("blank", C);
        Emit(0x21, 0, 0xc0, 0x11, 0, 0xfe);
        for (int i = 0; i < 64; i++)
        {
            Emit(0x2a, 0x12, 0x13);
        }

        Emit(0x21, 0x0c, 0x98);
        Read(tens);
        Emit(0x22);
        Read(units);
        Emit(0x22, 0x23, 0x23);
        for (int i = 0; i < 3; i++)
        {
            Read(lives);
            Emit(0xfe, i + 1, 0x3e, 0x8b, 0x38, 1, 0x3d, 0x22);
        }
        Read(lives);
        Emit(0xb7, 0x21, 4, 0x99);
        Jump("over", Z);
        for (int i = 0; i < 12; i++)
        {
            Emit(0x3e, rom[0x2904 + i], 0x22);
        }

        Jump("frame");
        Label("over");
        for (int i = 0; i < 12; i++)
        {
            Emit(0x3e, 0x8c + i, 0x22);
        }

        Jump("frame");

        if (pc > 0x1000)
        {
            throw new InvalidOperationException("Program overlaps graphics");
        }

        foreach (var (address, name) in branches)
        {
            rom[address] = (byte)(labels[name] & 255);
            rom[address + 1] = (byte)(labels[name] >> 8);
        }
    }

    // $1000: sprites, $1800: signed background tiles, $2800: tile map.
    private sealed class Art(byte[] rom)
    {
        private readonly byte[,] pixels = new byte[160, 144];
        private readonly Random rng = new(31415);
        private void Dot(int x, int y, int c)
        {
            if ((uint)x < 160 && (uint)y < 144)
            {
                pixels[x, y] = (byte)c;
            }
        }
        private void Box(int x, int y, int w, int h, int c)
        {
            for (int i = 0; i < w; i++)
            {
                for (int j = 0; j < h; j++)
                {
                    Dot(x + i, y + j, c);
                }
            }
        }
        private void Disc(int x, int y, int r, int c)
        {
            for (int i = -r; i <= r; i++)
            {
                for (int j = -r; j <= r; j++)
                {
                    if (i * i + j * j <= r * r + r / 2)
                    {
                        Dot(x + i, y + j, c);
                    }
                }
            }
        }
        private void Night()
        {
            Box(0, 0, 160, 64, 2);
            Box(0, 64, 160, 80, 1);
            for (int i = 0; i < 35; i++)
            {
                int x = rng.Next(160), y = rng.Next(17, 63);
                int r = i % 7 == 0 ? 2 : 0;
                Box(x - r, y, 2 * r + 1, 1, 1);
                Box(x, y - r, 1, 2 * r + 1, 1);
                Dot(x, y, 0);
            }
            Disc(119, 46, 22, 1);
            Disc(119, 46, 19, 0);
            foreach (var (x, y, r) in new[] { (109, 38, 4), (116, 34, 2), (106, 46, 2), (128, 55, 5), (120, 59, 2) })
            {
                Disc(x, y, r, 1);
            }
            foreach (var (x, y) in new[] { (6, 53), (67, 62), (133, 51), (34, 69) })
            {
                Disc(x, y, 7, 1);
                Disc(x + 8, y, 4, 1);
                Box(x - 18, y - 1, 40, 2, 1);
                Box(x - 11, y + 3, 27, 1, 0);
            }
            for (int x = 0; x < 160; x++)
            {
                int d = Math.Abs((x + 6) % 62 - 31);
                int y = 58 + d + rng.Next(3);
                Box(x, y, 1, 100 - y, 2);
                Box(x, y, 1, Math.Max(0, 12 - d + rng.Next(4)), 0);
                int ridge = 84 + (int)(7 * Math.Sin(x * .077)) - rng.Next(4);
                Box(x, ridge, 1, 98 - ridge, 3);
            }
            for (int i = 0; i < 46; i++)
            {
                Box(rng.Next(160), rng.Next(99, 126), rng.Next(2, 13), 1, i % 3 == 0 ? 0 : 2);
            }

            for (int i = 0; i < 21; i++)
            {
                Box(rng.Next(101, 125), rng.Next(99, 124), rng.Next(3, 15), 1, 0);
            }

            foreach (int x in new[] { 2, 14, 23, 139, 149, 158 })
            {
                int h = 54 - Math.Min(x, 160 - x);
                for (int j = 0; j < h; j++)
                {
                    int w = j / 6 + j % 9 / 3;
                    Box(x - w, 126 - h + j, w * 2 + 1, 1, 3);
                }
            }
            Box(0, 126, 160, 18, 3);
            Box(0, 127, 160, 2, 1);
            for (int x = 0; x < 160; x += 2)
            {
                int h = rng.Next(4);
                Box(x, 126 - h, 1, h, 3);
                Box(x, 129, 2, rng.Next(2, 6), 2);
                Dot(x, rng.Next(135, 144), 2);
            }
        }
        private void ReefPalettes()
        {
            int offset = 0x3300;
            void Palette(params int[] colors)
            {
                foreach (int rgb in colors)
                {
                    int bgr555 = (rgb >> 19) | ((rgb >> 11 & 31) << 5) | ((rgb >> 3 & 31) << 10);
                    rom[offset++] = (byte)(bgr555 & 255);
                    rom[offset++] = (byte)(bgr555 >> 8);
                }
            }

            Palette(0xfff5b4, 0x53ebdc, 0xffac43, 0x101633); // Instruments
            Palette(0xff687c, 0x53ebdc, 0x414869, 0x101633);
            Palette(0x9dffed, 0x1ebccd, 0x0878ac, 0x084b83); // Sunlit water
            Palette(0x5acde1, 0x1289b8, 0x084678, 0x10204d);
            Palette(0x55adc4, 0x286498, 0x183c73, 0x101f4d); // Ruins
            Palette(0x6ceab4, 0x167d82, 0x183c73, 0x101f4d); // Kelp
            Palette(0xff9586, 0xb64d86, 0x183c73, 0x101f4d); // Coral
            Palette(0xffc777, 0x97517d, 0x502d66, 0x101f4d); // Pebbles

            Palette(0, 0xffee78, 0xff8521, 0x201433); // Submarine
            Palette(0, 0xfffaff, 0x56f5d5, 0x132056); // Pearl
            Palette(0, 0xffff67, 0xff3b56, 0x290c38); // Mine
        }

        private static int ReefPalette(int x, int y) => y switch
        {
            0 when x is >= 16 and <= 18 => 1,
            < 2 => 0,
            < 5 => 2,
            < 9 => 3,
            < 13 => 4,
            17 => 7,
            _ when x is 0 or 1 or 5 or 6 or 17 or 18 or 19 => 5,
            _ when x is 2 or 3 or 11 or 12 or 13 => 6,
            _ => 4
        };

        private void Reef()
        {
            ReefPalettes();
            Box(0, 0, 160, 144, 1);
            Box(0, 72, 160, 72, 2);
            for (int y = 16; y < 72; y++)
            {
                foreach (int x in new[] { 23, 47, 95, 141, 151 })
                {
                    Box(x - y / 2, y, (x == 47 || x == 95 ? 16 : 5) - y / 15, 1, 0);
                }
            }

            for (int i = 0; i < 70; i++)
            {
                Box(rng.Next(160), rng.Next(16, 25), rng.Next(2, 14), 1, i % 4 == 0 ? 2 : 0);
            }

            // Scattered plankton between the shafts of light.
            for (int i = 0; i < 45; i++)
            {
                int x = rng.Next(160), y = rng.Next(27, 72);
                Dot(x, y, 0);
                if (i % 9 == 0)
                {
                    Box(x - 1, y, 3, 1, 0);
                    Box(x, y - 1, 1, 3, 0);
                }
            }

            foreach (int x in new[] { 50, 82, 114 })
            {
                Disc(x, 103, 23, 1);
                Box(x - 19, 103, 39, 28, 1);
            }
            Box(29, 79, 106, 4, 1);
            foreach (int x in new[] { 50, 82, 114 })
            {
                Disc(x, 103, 14, 3);
                Disc(x, 103, 11, 2);
                Box(x - 11, 103, 23, 28, 2);
                Box(x - 20, 79, 29, 1, 0);
                Box(x - 13, 85, 12, 1, 2);
                Box(x - 9, 83, 1, 2, 2);
                Box(x - 17, 103, 2, 19, 0);
                for (int y = 99; y < 125; y += 6)
                {
                    Box(x - 19, y, 7, 1, 2);
                }

                Box(x - 20, 101, 9, 2, 1);
            }
            for (int i = 0; i < 24; i++)
            {
                int x = rng.Next(160), y = rng.Next(32, 115);
                Disc(x, y, 2, 0);
                Disc(x, y, 1, y < 72 ? 1 : 2);
                Dot(x - 1, y - 1, 0);
                Dot(x + 4, y - 4, 0);
            }
            foreach (var (x, y) in new[] { (87, 41), (105, 36), (103, 47), (122, 43), (54, 64) })
            {
                Box(x - 4, y - 1, 8, 3, 2);
                Box(x - 2, y - 2, 4, 5, 2);
                for (int i = 0; i < 4; i++)
                {
                    Box(x + 3 + i, y - i, 1, 2 * i + 1, 2);
                }

                Dot(x - 2, y - 1, 0);
            }
            for (int x = 0; x < 160; x++)
            {
                int y = 129 + (int)(5 * Math.Sin(.08 * x)) - rng.Next(3);
                Box(x, y, 1, 24, 3);
                Dot(x, y + rng.Next(3, 11), 2);
            }
            foreach (int x in new[] { 3, 10, 21, 26, 44, 50, 93, 100, 141, 150, 155 })
            {
                int h = rng.Next(15, 30);
                for (int i = 0; i < h; i++)
                {
                    int u = x + (int)(Math.Sin(i * .33) * 2);
                    Box(u, 135 - i, 3, 1, 1);
                    Dot(u, 135 - i, 0);
                    if (i % 6 == 0)
                    {
                        int tip = u + (i % 12 == 0 ? -1 : 3);
                        Disc(tip, 133 - i, 2, 1);
                        Box(tip - 1, 131 - i, 3, 1, 0);
                    }
                }
            }
            for (int i = 0; i < 49; i++)
            {
                int x = rng.Next(160), y = rng.Next(137, 144);
                Box(x, y, rng.Next(2, 7), 1, 2);
                Dot(x, y - 1, i % 4 == 0 ? 0 : 1);
            }
        }

        private void Letter(char ch, int x, int y)
        {
            string columns = ch switch
            {
                '0' => "3E4141413E",
                '1' => "00427F4000",
                '2' => "6251494946",
                '3' => "2241494936",
                '4' => "1814127F10",
                '5' => "2745454539",
                '6' => "3E49494932",
                '7' => "0161190503",
                '8' => "3649494936",
                '9' => "264949493E",
                'A' => "7E0909097E",
                'D' => "7F4141413E",
                'E' => "7F49494941",
                'G' => "3E4141493A",
                'H' => "7F0808087F",
                'I' => "00417F4100",
                'L' => "7F40404040",
                'M' => "7F020C027F",
                'N' => "7F0204087F",
                'O' => "3E4141413E",
                'R' => "7F09192946",
                'T' => "01017F0101",
                'U' => "3F4040403F",
                'V' => "1F2040201F",
                _ => "0000000000"
            };
            foreach (byte b in Convert.FromHexString(columns))
            {
                for (int j = 0; j < 7; j++)
                {
                    if ((b & (1 << j)) != 0)
                    {
                        Dot(x, y + j, 0);
                    }
                }

                x++;
            }
        }

        private byte[] Tile(int x, int y)
        {
            byte[] tile = new byte[16];
            for (int j = 0; j < 8; j++)
            {
                for (int i = 0; i < 8; i++)
                {
                    for (int p = 0; p < 2; p++)
                    {
                        tile[2 * j + p] |= (byte)(((pixels[x + i, y + j] >> p) & 1) << (7 - i));
                    }
                }
            }

            return tile;
        }
        public void Landscape(bool sea, string title)
        {
            // Tiles $80..$89 digits, $8a..$8b lives, $8c..$97 end banner.
            Box(0, 0, 160, 16, 3);
            for (int i = 0; i < 10; i++)
            {
                Letter((char)('0' + i), 8 * i + 1, 1);
            }

            for (int i = 0; i < 2; i++)
            {
                int x = 83 + i * 8;
                Disc(x - 1, 3, 1, 2 * i);
                Disc(x + 2, 3, 1, 2 * i);
                for (int j = 0; j < 4; j++)
                {
                    Box(x - 3 + j, j + 3, 8 - 2 * j, 1, 2 * i);
                }
            }
            const string banner = " GAME OVER  ";
            for (int i = 0; i < banner.Length; i++)
            {
                Letter(banner[i], 8 * i + 4, 8);
            }

            for (int i = 0; i < 24; i++)
            {
                Tile(i % 12 * 8, i / 12 * 8).CopyTo(rom, 0x1800 + 16 * i);
            }


            if (sea)
            {
                Reef();
            }
            else
            {
                Night();
            }

            if (!sea)
            {
                for (int x = 32; x < 160; x++)
                {
                    for (int y = 128; y < 144; y++)
                    {
                        pixels[x, y] = pixels[x % 32, y];
                    }
                }
            }

            Box(0, 0, 160, 16, 3);
            Box(0, 10, 160, 1, 1);
            Box(0, 12, 160, 4, sea ? 1 : 2);
            for (int i = 0; i < title.Length; i++)
            {
                Letter(title[i], 7 + 7 * i, 1);
            }

            for (int i = 0; i < 3; i++)
            {
                Box(75 + 4 * i, 2, 2, 5, 2);
            }

            var ids = new Dictionary<string, int>();
            for (int y = 0; y < 18; y++)
            {
                for (int x = 0; x < 20; x++)
                {
                    byte[] tile = Tile(8 * x, 8 * y);
                    string key = Convert.ToHexString(tile);
                    if (!ids.TryGetValue(key, out int id))
                    {
                        id = ids.Count + 24;
                        if (id >= (sea ? 384 : 256))
                        {
                            throw new InvalidOperationException($"Too many background tiles: {title} at {x},{y}");
                        }

                        ids.Add(key, id);
                        tile.CopyTo(rom, id < 256 ? 0x1800 + 16 * id : 0x3800 + 16 * (id - 256));
                    }
                    rom[0x2800 + y * 32 + x] = (byte)((id + 128) & 255);
                    if (sea)
                    {
                        rom[0x3000 + y * 32 + x] = (byte)(ReefPalette(x, y) | (id >= 256 ? 8 : 0));
                    }
                }
            }
        }
        public void Sprites(bool sea)
        {
            Sprite(0, sea ? [
                "......3333......",
                "......3223......",
                "......3233......",
                "....33333333....",
                "...3221111123...",
                ".3321113333123..",
                "323212331113123.",
                "3132123111231133",
                "3232123112231133",
                ".33222322232123.",
                "...32223332223..",
                "....333333333...",
                "......32223.....",
                "......33333.....",
                "................",
                "................"] : [
                "..33........33..",
                "..313......313..",
                "..311333333113..",
                "..311111111113..",
                ".31113111131113.",
                ".31113111131113.",
                ".31221133112213.",
                "..311111111113..",
                "...3333333333.33",
                "...3211111123313",
                "...3211111123113",
                "...321111112333.",
                "....31111113....",
                "...3133333313...",
                "...33......33...",
                "................"]);
            Sprite(4, sea ? [
                "................",
                "................",
                "......3333......",
                "....33111133....",
                "...3111111113...",
                "...3111211113...",
                "..311122111123..",
                "..311111111123..",
                "..311111111223..",
                "..321111112223..",
                "...3211112223...",
                "...3222222223...",
                "....33222233....",
                "......3333......",
                "................",
                "................"] : [
                ".......33.......",
                "......3113......",
                "......3113......",
                ".....311113.....",
                ".....311113.....",
                ".33331111113333.",
                "3111111111111113",
                ".32111111111123.",
                "..321111111123..",
                "...3211111123...",
                "....31111113....",
                "....31122113....",
                "...3112332113...",
                "...3233..3323...",
                "...33......33...",
                "................"]);
            Sprite(8, sea ? [
                ".......33.......",
                "..33...33...33..",
                "..323333333323..",
                "...3322222233...",
                "..332222222233..",
                "..321133331123..",
                "..322113311223..",
                "3333223333223333",
                "3233222222223323",
                "..332313313233..",
                "..332333333233..",
                "..333222222333..",
                "...3333333333...",
                "..323333333323..",
                "..33...33...33..",
                ".......33......."] : [
                ".......33.......",
                "..33...33...33..",
                "..313333333313..",
                "...3333333333...",
                "..333333333333..",
                "..331133331133..",
                "..333113311333..",
                "3333333333333333",
                "3333333333333333",
                "..333313313333..",
                "..323333333323..",
                "..332222222333..",
                "...3333333333...",
                "..323333333323..",
                "..33...33...33..",
                ".......33......."]);
        }
        private void Sprite(int index, string[] rows)
        {
            for (int i = 0; i < 16; i++)
            {
                for (int j = 0; j < 16; j++)
                {
                    Dot(i, j, rows[j][i] == '.' ? 0 : rows[j][i] - '0');
                }
            }

            for (int i = 0; i < 4; i++)
            {
                Tile(i % 2 * 8, i / 2 * 8).CopyTo(rom, 0x1000 + 16 * (index + i));
            }
        }
    }
}
