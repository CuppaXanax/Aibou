using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;

namespace Aibou.Playground;

sealed partial class Playground
{
    public void ShowPortals()
    {
        Equip(Tool.Portal);
        Camera(new(0, 2.1f, 21), new(0, 2.1f, 27));
        Place(Trace(), false);
        Camera(new(-4.5f, 2.1f, -.4f), new(-4.5f, 2.1f, -4));
        Place(Trace(), true);
        if (Blue == null || Orange == null)
        {
            throw new InvalidOperationException("Portal fixture placement failed.");
        }

        Recoil = 0;
    }

    public void ShowAvatars()
    {
        for (int i = 0; i < 4; ++i)
        {
            var doll = Spawn(Item.Catalog[6 + i], new((i - 1.5f) * 1.36f, 1.02f, 17));
            World.AddImpulse(doll.Parts[2].Body, new(-2.8f, 1.4f, 0));
        }
        Camera(new(0, 1.46f, 20.2f), new(0, 1.04f, 17));
        for (int i = 0; i < 16; ++i)
        {
            Frame(Tick, default);
        }
    }

    public Prop ShowStraddle()
    {
        Blue = Orange = null;
        Camera(new(-1.55f, 2, -22), new(-1.55f, 2, -27));
        Place(Trace(), false);
        Camera(new(1.55f, 2, -22), new(1.55f, 2, -27));
        Place(Trace(), true);
        if (Blue == null || Orange == null)
        {
            throw new InvalidOperationException("Straddle panels not found.");
        }

        Equip(Tool.Phys);
        Camera(new(-3.65f, 3.35f, -24.05f), Blue.Point);
        float distance = Vector3.Distance(Eye, Blue.Point);
        var crate = Spawn(Item.Crate, Eye + (distance - 1.75f) * Forward);
        Flying = true;
        Frame(Tick, new(Primary: true, Left: true));
        Frame(Tick, new(Left: true, Wheel: 2));
        for (int i = 0; i < 64; i++)
        {
            Frame(Tick, new(Left: true));
        }

        Flying = false;
        if (Held != crate.Root || crate.Twin?.Entry != Blue || Blue.Signed(Position(crate.Root)) is < 0 or > .06f)
        {
            throw new InvalidOperationException("PhysGun did not hold the crate at the aperture.");
        }

        return crate;
    }
}

static class Snapshot
{
    public static void Check(string name, byte[] rgba, int width, int height, bool capture)
    {
        HashSet<int> colors = [];
        int cyan = 0, wall = 0, tower = 0, emerging = 0;
        for (int y = 90; y < height - 140; y += 4)
        {
            for (int x = 60; x < width - 60; x += 4)
            {
                int k = (y * width + x) * 4;
                colors.Add(rgba[k] << 16 | rgba[k + 1] << 8 | rgba[k + 2]);
                if (x > 740 && y > 420 && rgba[k] < 70 && rgba[k + 1] > 160 && rgba[k + 2] > 180)
                {
                    cyan++;
                }

                if (x is > 310 and < 390 && y is > 220 and < 510 && rgba[k] > 125 && rgba[k + 1] > 125)
                {
                    wall++;
                }

                if (x is > 470 and < 575 && y is > 190 and < 315 && rgba[k] > 120 && rgba[k] > 1.5f * rgba[k + 1])
                {
                    tower++;
                }

                if (x is > 435 and < 515 && y is > 420 and < 510 && rgba[k] > 200 && rgba[k + 1] > 45 && rgba[k + 2] < 75)
                {
                    emerging++;
                }
            }
        }

        if (colors.Count < 128)
        {
            throw new InvalidOperationException($"Flat frame: {colors.Count} interior colors.");
        }

        if (name == "wall" && cyan < 50)
        {
            throw new InvalidOperationException("Tool lost its illuminated housing at the wall.");
        }

        if (name == "straddle" && emerging < 100)
        {
            throw new InvalidOperationException("Missing crate face at orange exit.");
        }

        if (name == "portal" && (tower < 30 || wall < 900))
        {
            throw new InvalidOperationException($"Portal interior/exterior mismatch: {tower} tower, {wall} wall samples.");
        }

        Console.WriteLine($"  {width}x{height}: {colors.Count} sampled RGB values");
        if (!capture)
        {
            return;
        }

        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        Chunk("IHDR"u8, header);
        using var bytes = new MemoryStream();
        using (var z = new ZLibStream(bytes, CompressionLevel.Fastest, true))
        {
            for (int i = 3; i < rgba.Length; i += 4)
            {
                rgba[i] = 255;
            }

            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(rgba, y * width * 4, width * 4);
            }
        }
        Chunk("IDAT"u8, bytes.GetBuffer().AsSpan(0, (int)bytes.Length));
        Chunk("IEND"u8, []);

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            file.Write(word);
            uint crc = uint.MaxValue;
            Write(type);
            Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
            file.Write(word);
            void Write(ReadOnlySpan<byte> source)
            {
                file.Write(source);
                foreach (byte b in source)
                {
                    crc ^= b;
                    for (int j = 0; j < 8; j++)
                    {
                        crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
                    }
                }
            }
        }
    }
}
