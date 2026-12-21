using System.Numerics;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DrawingGlyphRunTests
{
    [Fact]
    public void ShaperPreservesUtf16GraphemeRangesAndLineGeometry()
    {
        BasicDrawingTextShaper shaper = new();
        DrawingGlyphRun run = shaper.Shape("A\u0301B😀\r\n\nC".AsSpan(),
            new DrawingTextStyle(new TestFontFace(), 10, DrawingColor.White));

        Assert.Equal(5, run.Glyphs.Length);
        Assert.Equal(0, run.CharIndexAt(new Vector2(4, -2)));
        Assert.Equal(2, run.CharIndexAt(new Vector2(17, -2)));
        Assert.Equal(7, run.CharIndexAt(new Vector2(100, 8)));
        Assert.Equal(9, run.CharIndexAt(new Vector2(100, 18)));
        Assert.Equal(16, run.GetCaretBounds(1).X, 3);
        Assert.Equal(0, run.GetCaretBounds(1).Width);
        Assert.Equal(34, run.GetCaretBounds(4).X, 3);
        Assert.Equal(2, run.GetCaretBounds(7).Y, 3);
        Assert.Equal(12, run.GetCaretBounds(8).Y, 3);

        Span<DrawingRect> selection = stackalloc DrawingRect[4];
        int count = run.GetSelectionRects(1, 1, selection);
        Assert.Equal(1, count);
        Assert.Equal(new DrawingRect(0, -8, 16, 10), selection[0]);
        Assert.Equal(1, run.GetSelectionRects(4, 1, selection));
        Assert.Equal(new DrawingRect(24, -8, 10, 10), selection[0]);
        Assert.Equal(0, run.GetSelectionRects(0, 0, selection));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.GetCaretBounds(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.GetSelectionRects(0, -1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.CharIndexAt(float.NaN));

        DrawingGlyphRun empty = shaper.Shape(ReadOnlySpan<char>.Empty, new DrawingTextStyle(new TestFontFace(), 10, DrawingColor.White));
        Assert.Empty(empty.Glyphs.ToArray());
        Assert.Equal(0, empty.CharIndexAt(new Vector2(0, 0)));
        Assert.Equal(-8, empty.GetCaretBounds(0).Y);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DrawingGlyphRun(new TestFontFace(), 10, [], [new DrawingTextCluster(0, 1, 1, 0, 1)],
                [new DrawingTextLine(0, 1, 0, 1, 0, 10)]));
    }

    [Fact]
    public void ShaperKeepsMissingGlyphsKerningAndWrappedUtf16Indices()
    {
        TestFontFace face = new();
        BasicDrawingTextShaper shaper = new();
        DrawingGlyphRun kerned = shaper.Shape("AB\u2603".AsSpan(), new DrawingTextStyle(face, 10, DrawingColor.White));
        Assert.Equal(2, kerned.Glyphs.Length);
        Assert.Equal(8, kerned.Glyphs.Span[1].Position.X);
        Assert.Equal(3, kerned.CharIndexAt(new Vector2(30, -2)));
        Assert.Equal(3, kerned.CharIndexAt(new Vector2(16, -2)));
        Assert.Equal(0, kerned.GetSelectionRects(2, 1, stackalloc DrawingRect[1]));

        DrawingGlyphRun malformed = shaper.Shape("A\uD800B".AsSpan(), new DrawingTextStyle(face, 10, DrawingColor.White));
        Assert.Equal(3, malformed.Glyphs.Length);
        Assert.Equal(2, malformed.CharIndexAt(new Vector2(15, -2)));

        DrawingGlyphRun wrapped = shaper.Shape("ABC".AsSpan(),
            new DrawingTextStyle(face, 10, DrawingColor.White) { MaxWidth = 11 });
        Assert.Equal(3, wrapped.CharIndexAt(new Vector2(5, 14)));
        Assert.Equal(2, wrapped.GetCaretBounds(1).Y);
        Assert.Equal(12, wrapped.GetCaretBounds(2).Y);
        Span<DrawingRect> insufficient = stackalloc DrawingRect[1];
        Assert.Equal(3, wrapped.GetSelectionRects(0, 3, insufficient));
        Assert.Equal(new DrawingRect(0, -8, 10, 10), insufficient[0]);
    }

    [Fact]
    public void EmptyCrLfLinesKeepDistinctUtf16RangesIncludingTrailingLine()
    {
        BasicDrawingTextShaper shaper = new();
        DrawingGlyphRun run = shaper.Shape("\r\n\r\n".AsSpan(),
            new DrawingTextStyle(new TestFontFace(), 10, DrawingColor.White));

        Assert.Equal(0, run.CharIndexAt(new Vector2(0, -4)));
        Assert.Equal(2, run.CharIndexAt(new Vector2(0, 6)));
        Assert.Equal(4, run.CharIndexAt(new Vector2(0, 16)));
        Assert.Equal(2, run.GetCaretBounds(2).Y);
        Assert.Equal(12, run.GetCaretBounds(4).Y);
        Assert.Equal(3, shaper.Measure("\r\n\r\n".AsSpan(),
            new DrawingTextStyle(new TestFontFace(), 10, DrawingColor.White)).LineCount);
    }

    [Fact]
    public void WrappingMeasuresAndMovesWholeMultiScalarGraphemes()
    {
        BasicDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(new TestFontFace(), 10, DrawingColor.White) { MaxWidth = 19 };
        DrawingGlyphRun run = shaper.Shape("BA\u0301C".AsSpan(), style);

        Assert.Equal(3, shaper.Measure("BA\u0301C".AsSpan(), style).LineCount);
        Assert.Equal(12, run.GetCaretBounds(3).Y);
        Assert.Equal(3, run.CharIndexAt(new Vector2(1, 14)));
    }

    [Fact]
    public void SelectionAndHitTestingRespectVisualOrderForRtlClusters()
    {
        DrawingTextLine[] lines = [new DrawingTextLine(0, 2, 20, 0, 0, 12)];
        DrawingTextCluster[] clusters =
        [
            new DrawingTextCluster(0, 1, 0, 20, 10),
            new DrawingTextCluster(1, 1, 0, 0, 10)
        ];
        DrawingGlyphRun run = new(new TestFontFace(), 12, [], clusters, lines);

        Assert.Equal(1, run.CharIndexAt(new Vector2(2, 5)));
        Assert.Equal(0, run.CharIndexAt(new Vector2(18, 5)));
        Assert.Equal(20, run.GetCaretBounds(0).X);
        Assert.Equal(0, run.GetCaretBounds(1).X);
        Span<DrawingRect> rects = stackalloc DrawingRect[2];
        Assert.Equal(1, run.GetSelectionRects(0, 1, rects));
        Assert.Equal(new DrawingRect(10, 0, 10, 12), rects[0]);
        Assert.Equal(1, run.GetSelectionRects(1, 1, rects));
        Assert.Equal(new DrawingRect(0, 0, 10, 12), rects[0]);
    }

    [Fact]
    public void GlyphRunHitTestingAndSelectionDoNotAllocate()
    {
        DrawingGlyphRun run = new BasicDrawingTextShaper().Shape("AB😀\nCD".AsSpan(),
            new DrawingTextStyle(new TestFontFace(), 10, DrawingColor.White));
        DrawingRect[] selection = new DrawingRect[4];
        int hit = 0;
        int rectCount = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            hit = run.CharIndexAt(new Vector2(6, -2));
            _ = run.GetCaretBounds(hit);
            rectCount = run.GetSelectionRects(0, 4, selection);
        }, warmupFrames: 20, measuredFrames: 100);

        Assert.InRange(hit, 0, 1);
        Assert.True(rectCount > 0);
    }

    private sealed class TestFontFace : IDrawingFontFace, IDrawingKerningFontFace
    {
        public string FamilyName => "Test";
        public float UnitsPerEm => 10;
        public float Ascent => 8;
        public float Descent => -2;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId)
        {
            glyphId = codePoint == 0x2603 ? 0 : (uint)codePoint;
            return glyphId != 0;
        }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            new(fontSize, Vector2.Zero, new DrawingRect(0, -fontSize, fontSize, fontSize));
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;
        public float GetKerning(uint leftGlyphId, uint rightGlyphId, float fontSize) => -2;
    }
}
