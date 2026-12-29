using System.Text;
using Aibou.Content;
using Aibou.Drawing;
using Aibou.Rendering.UI;
using Aibou.Surfaces;

namespace PocketDesk;

public sealed record Cartridge(string Title, byte Type, byte[] Rom, byte[] Label);

public sealed class GameBoyCartridgeImporter(IDrawingSurfaceFactory factory)
{
    private static readonly byte[] Font = BitmapFont8x8.BuildAtlasRgba();
    private static int _nextId;

    public async Task<Cartridge> LoadAsync(IContentProvider provider, string uri, CancellationToken cancellation = default)
    {
        using var source = await provider.OpenReadAsync(uri, cancellation).ConfigureAwait(false);
        const int limit = 8 * 1024 * 1024;
        if (source.CanSeek && source.Length > limit)
        {
            throw new InvalidDataException("Cartridges larger than 8 MiB are not supported.");
        }
        using var data = new MemoryStream();
        byte[] block = new byte[32768];
        int count;
        while ((count = await source.ReadAsync(block, cancellation).ConfigureAwait(false)) != 0)
        {
            if (data.Length + count > limit)
            {
                throw new InvalidDataException("Cartridges larger than 8 MiB are not supported.");
            }
            data.Write(block, 0, count);
        }
        return Import(data.ToArray());
    }

    public Cartridge Import(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length > 8 * 1024 * 1024)
        {
            throw new InvalidDataException("Cartridges larger than 8 MiB are not supported.");
        }
        if (rom.Length < 0x150)
        {
            throw new InvalidDataException("Missing Game Boy cartridge header.");
        }

        _ = rom[0x147] switch
        {
            0 or 8 or 9 or 1 or 2 or 3 or 0x0f or 0x10 or 0x11 or 0x12 or 0x13 or >= 0x19 and <= 0x1e => true,
            _ => throw new NotSupportedException($"Unsupported cartridge type 0x{rom[0x147]:X2}.")
        };

        int bytes = rom[0x148] switch
        {
            <= 8 => 32768 << rom[0x148],
            0x52 => 72 * 16384,
            0x53 => 80 * 16384,
            0x54 => 96 * 16384,
            _ => throw new InvalidDataException("Unknown Game Boy ROM size code.")
        };
        if (rom.Length < bytes)
        {
            throw new InvalidDataException("Truncated Game Boy ROM.");
        }

        byte checksum = 0;
        for (int i = 0x134; i <= 0x14c; i++)
        {
            checksum = unchecked((byte)(checksum - rom[i] - 1));
        }

        if (checksum != rom[0x14d])
        {
            throw new InvalidDataException("Invalid Game Boy header checksum.");
        }

        // DMG uses all 16 title bytes; newer CGB headers reserve four for the manufacturer.
        bool color = (rom[0x143] & 0x80) != 0;
        int limit = color ? (rom[0x14b] == 0x33 ? 11 : 15) : 16;
        int length = 0;
        while (length < limit && rom[0x134 + length] is >= 32 and <= 126)
        {
            length++;
        }

        string title = Encoding.ASCII.GetString(rom, 0x134, length).Trim();
        if (title.Length == 0)
        {
            title = "UNTITLED";
        }

        using var surface = factory.CreateSurface(new SurfaceId(Interlocked.Increment(ref _nextId)), title, 512, 512);
        surface.Render(canvas => Draw(canvas, title.ToUpperInvariant(), color, checksum, bytes / 1024));
        var pixels = surface.ReadRgba8Pixels();
        if (pixels.Length != 512 * 512 * 4)
        {
            throw new InvalidOperationException("Cartridge labels require CPU-readable drawing surfaces.");
        }

        return new Cartridge(title, rom[0x147], rom, pixels.ToArray());
    }

    private static void Draw(IDrawingCanvas canvas, string title, bool color, byte serial, int kb)
    {
        canvas.AntialiasMode = DrawingAntialiasMode.None;
        static DrawingBrush Paint(uint rgb) => DrawingBrush.Solid(DrawingColor.FromRgba8Straight(rgb << 8 | 255));
        bool sea = title == "TIDE RUN" || (title != "MOON HAUL" && (serial & 1) != 0);
        var ink = Paint(sea ? 0x092746u : 0x21173du);
        var paper = Paint(0xfff4cf);
        var gold = Paint(0xffcc4c);
        var coral = Paint(0xff535d);
        var mint = Paint(0x68ffdb);
        var sky = Paint(sea ? 0xff8257u : 0x433397u);
        var haze = Paint(sea ? 0xffb95bu : 0xa052c8u);
        var mid = Paint(sea ? 0x0796bbu : 0x6936a3u);
        var accent = sea
            ? Paint(0xffb540u + ((uint)(serial % 61) << 8) + (uint)(serial / 4))
            : Paint(0x48ffb0u + ((uint)(serial / 3) << 16) + (uint)(serial % 78));

        void Box(int x, int y, int w, int h, DrawingBrush brush) => canvas.FillRect(new(x, y, w, h), brush);
        void Text(string text, int x, int y, int w, int h, DrawingBrush brush)
        {
            foreach (char c in text)
            {
                int glyph = c - 32;
                int origin = (glyph / 16 * 128 + glyph % 16) * 8;
                for (int row = 0; row < 8; row++)
                {
                    for (int col = 0; col < 8; col++)
                    {
                        if (Font[(origin + row * 128 + col) * 4 + 3] != 0)
                        {
                            Box(x + col * w, y + row * h, w, h, brush);
                        }
                    }
                }

                x += w * 8;
            }
        }

        canvas.Clear(paper.Color);
        Box(12, 12, 488, 488, ink);
        for (int i = 0; i < 4; i++)
        {
            DrawingBrush stripe = i switch { 0 => coral, 1 => gold, 2 => mint, _ => mid };
            Box(28 + i * 24, 30, 20, 16, stripe);
            Box(464 - i * 24, 30, 20, 16, stripe);
        }
        Text("POCKET  SERIES", 144, 30, 2, 2, paper);
        int scale = Math.Min(8, 456 / (8 * title.Length));
        int left = 256 - title.Length * scale * 4;
        Text(title, left + 4, 74, scale, 10, coral);
        Text(title, left, 68, scale, 10, accent);

        // A 114 x 70 pixel postcard, scaled on an integer grid.
        void Pixel(int x, int y, int w, int h, DrawingBrush brush) => Box(28 + 4 * x, 160 + 4 * y, w * 4, h * 4, brush);
        Pixel(0, 0, 114, 70, sky);
        Pixel(0, 27, 114, 11, haze);
        Pixel(0, 38, 114, 6, sea ? gold : coral);
        for (int y = -17; y <= 17; y++)
        {
            int r = (int)Math.Sqrt(306 - y * y);
            if (!sea || y < 4 || y % 4 != 0)
            {
                Pixel(78 - r, 22 + y, r * 2, 1, sea ? paper : mint);
            }
        }
        var rng = new Random(serial);
        if (sea)
        {
            Pixel(0, 44, 114, 26, mid);
            for (int i = 0; i < 48; i++)
            {
                Pixel(rng.Next(104), rng.Next(45, 69), rng.Next(2, 10), 1, i % 4 == 0 ? paper : mint);
            }

            for (int y = 0; y < 30; y++)
            {
                Pixel(38 - y, 15 + y, 1 + y, 1, paper);
                Pixel(41, 20 + y, 1 + y / 2, 1, coral);
            }
            Pixel(38, 11, 2, 42, ink);
            Pixel(40, 11, 11, 4, coral);
            Pixel(9, 48, 30, 2, gold);
            for (int i = 0; i < 8; i++)
            {
                Pixel(7 + i, 52 + i, 58 - 3 * i, 1, ink);
            }

            Pixel(14, 54, 38, 2, coral);
            Pixel(2, 60, 48, 1, paper);
        }
        else
        {
            for (int i = 0; i < 32; i++)
            {
                int x = rng.Next(2, 112), y = rng.Next(2, 25);
                if (x is > 57 and < 99)
                {
                    continue;
                }

                Pixel(x, y, 1, 1, paper);
                if (i % 5 != 0)
                {
                    continue;
                }

                Pixel(x - 1, y, 3, 1, gold);
                Pixel(x, y - 2, 1, 5, gold);
            }
            Pixel(82, 12, 7, 4, paper);
            Pixel(85, 18, 4, 2, paper);
            for (int x = 0; x < 114; x++)
            {
                int y = 30 + Math.Abs(x % 40 - 20);
                Pixel(x, y, 1, 70 - y, x % 40 < 20 ? haze : mid);
                if (y < 36)
                {
                    Pixel(x, y, 1, 3, paper);
                }

                int ridge = 61 - Math.Abs(x - 57) / 3 + rng.Next(3);
                Pixel(x, ridge, 1, 70 - ridge, ink);
            }
            Pixel(10, 23, 32, 2, coral);
            Pixel(20, 20, 20, 2, gold);
            Pixel(30, 14, 8, 15, coral);
            for (int i = 0; i < 8; i++)
            {
                Pixel(35, 15 + i, 5 + i * 2, 15 - i * 2, paper);
            }

            Pixel(40, 19, 7, 5, ink);
            Pixel(41, 19, 4, 2, mint);
            Pixel(29, 24, 13, 3, coral);
        }

        Text(color ? "CGB" : "DMG", 30, 460, 3, 3, accent);
        Text($"{kb}K", 146, 460, 3, 3, paper);
        for (int i = 0; i < 24; i++)
        {
            Box(306 + 5 * i, 458, rng.Next(1, 5), 24, paper);
        }

        Text($"{serial:X2}", 448, 462, 2, 2, accent);
    }
}
