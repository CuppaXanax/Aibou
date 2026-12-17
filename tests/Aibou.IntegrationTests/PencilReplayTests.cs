using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class PencilReplayTests
{
    [Fact]
    public void SheetPreparationAndLoadEnforceTheSameCumulativeStrokeLimit()
    {
        static PencilSheet Prepare(float turn)
        {
            PencilStroke stroke = new(1, new(DrawingColor.Black, 2),
                [new(new(0, 0)), new(new(turn, 0)), new(new(0, 0))]);
            return new(16, 16, new(24), [new(1, [new(1, [stroke])])], []);
        }

        using MemoryStream stream = new();
        Prepare(500_000).Save(stream);
        stream.Position = 0;
        Assert.Single(PencilSheet.Load(stream).Cels);
        Assert.Throws<ArgumentOutOfRangeException>(() => Prepare(500_001));

        // Move only the turn in the saved point sequence, leaving both endpoints in bounds.
        byte[] bytes = stream.ToArray();
        int turnOffset = bytes.AsSpan().IndexOf(BitConverter.GetBytes(500_000f));
        BitConverter.GetBytes(500_001f).CopyTo(bytes, turnOffset);
        using MemoryStream changed = new(bytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => PencilSheet.Load(changed));
    }

    [Fact]
    public void CorrectionRevealsUnderdrawingAndSurvivesRandomAccessReload()
    {
        PencilBrush blue = new(DrawingColor.Blue, 12, 0, 0, 0);
        PencilBrush black = blue with { Color = DrawingColor.Black };
        PencilStroke dot = new(5, blue, [new(new(10, 10))]);
        PencilLayer rough = new(1, [dot]);
        PencilLayer ink = new(2, [dot with { Brush = black }]);
        PencilCel original = new(7, [rough, ink]);
        PencilStroke lift = dot with { Id = 6, Brush = black with { Erase = true } };
        PencilLayer correction = ink with
        {
            Strokes = ink.Strokes.Add(lift).AddRange(
            PencilStroke.Hatch(7, new(DrawingColor.Black, 2, Search: 2), new(19, 2), new(30, 2), new(18, 15), new(29, 15), 4, 5))
        };
        PencilCel revised = original with { Id = 8, Layers = original.Layers.SetItem(1, correction) };
        PencilSheet sheet = new(32, 20, new(24000, 1001), [original, revised],
            [new(-2, 2, 7), new(2, 3, 8), new(4, 7, 7)]);
        using SoftwareDrawingImage image = new(32, 20);
        using SoftwareDrawingImage scratch = new(32, 20);
        sheet.Render(2, image, scratch);
        byte[] approved = image.Buffer.ToArray();
        int center = 10 * image.RowStrideBytes + 40;
        Assert.Equal(255, approved[center + 2]);
        Assert.Equal(255, approved[center + 3]);
        using MemoryStream stream = new();
        sheet.Save(stream);
        stream.Position = 0;
        PencilSheet reload = PencilSheet.Load(stream);
        Assert.Equal(sheet.Rate, reload.Rate);
        Assert.Same(reload.At(-2), reload.At(6));
        Assert.Null(reload.At(3));
        Assert.Null(reload.At(7));
        reload.Render(6, image, scratch);
        Assert.Equal(0, image.Buffer.Span[center + 2]);
        byte[] held = image.Buffer.ToArray();
        reload.Render(2, image, scratch);
        Assert.Equal(approved, image.Buffer.ToArray());
        reload.Render(1, image, scratch);
        Assert.Equal(held, image.Buffer.ToArray());
        Assert.Throws<ArgumentException>(() => reload.Render(2, image, image));
        Assert.Throws<ArgumentOutOfRangeException>(() => reload.Render(3, image, scratch));
        Assert.Equal(held, image.Buffer.ToArray());
    }

    [Fact]
    public void InvalidEditsAndDamagedSheetsDoNotReplacePublishedDrawing()
    {
        PencilCel cel = new(1, []);
        PencilSheet sheet = new(10, 10, new(24), [cel], [new(0, 3, 1)]);
        Assert.Throws<ArgumentException>(() => new PencilSheet(10, 10, sheet.Rate, [cel, cel], sheet.Exposures));
        Assert.Throws<ArgumentException>(() => new PencilSheet(10, 10, sheet.Rate, [cel], [new(0, 3, 2)]));
        Assert.Throws<ArgumentException>(() => new PencilSheet(10, 10, sheet.Rate, [cel], [new(0, 3, 1), new(2, 4, 1)]));
        using MemoryStream stream = new();
        sheet.Save(stream);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => PencilSheet.Load(stream, 1));
        stream.Position = 0;
        stream.SetLength(stream.Length - 1);
        Assert.Throws<EndOfStreamException>(() => PencilSheet.Load(stream));
        Assert.Same(cel, sheet.At(2));
    }
}
