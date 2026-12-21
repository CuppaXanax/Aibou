using System.Runtime.InteropServices;

namespace Aibou.Plugin.FreeType.Native;

internal static unsafe class FreeTypeNativeAbi
{
    internal const uint LoadDefault = 0;
    internal const uint LoadNoScale = 1u << 0;
    internal const uint LoadNoHinting = 1u << 1;
    internal const uint LoadNoBitmap = 1u << 3;
    internal const uint LoadForceAutohint = 1u << 5;
    internal const uint LoadTargetLight = 1u << 16;
    internal const uint LoadColor = 1u << 20;
    internal const int RenderNormal = 0;
    internal const int GlyphFormatBitmap = 0x62697473;
    internal const int VectorComponentCount = 2;
    internal const uint KerningUnscaled = 2;
    internal const byte PixelModeGray = 2;
    internal const byte PixelModeBgra = 7;
    internal const byte PixelModeMono = 1;
    internal const byte PixelModeGray2 = 3;
    internal const byte PixelModeGray4 = 4;

    internal static bool Uses32BitLong => IntPtr.Size == sizeof(int);

    internal static FaceInfo ReadFace(IntPtr face)
    {
        if (Uses32BitLong)
        {
            FtFaceRecWasm* value = (FtFaceRecWasm*)face;
            return new(
                value->NumFaces,
                value->FaceIndex,
                value->FaceFlags,
                value->StyleFlags,
                value->NumGlyphs,
                (IntPtr)value->FamilyName,
                (IntPtr)value->StyleName,
                value->NumFixedSizes,
                (IntPtr)value->AvailableSizes,
                value->UnitsPerEm,
                value->Ascender,
                value->Descender,
                value->Height,
                value->MaxAdvanceWidth,
                value->MaxAdvanceHeight,
                value->UnderlinePosition,
                value->UnderlineThickness);
        }

        FtFaceRecUnix* unixValue = (FtFaceRecUnix*)face;
        return new(
            unixValue->NumFaces,
            unixValue->FaceIndex,
            unixValue->FaceFlags,
            unixValue->StyleFlags,
            unixValue->NumGlyphs,
            (IntPtr)unixValue->FamilyName,
            (IntPtr)unixValue->StyleName,
            unixValue->NumFixedSizes,
            (IntPtr)unixValue->AvailableSizes,
            unixValue->UnitsPerEm,
            unixValue->Ascender,
            unixValue->Descender,
            unixValue->Height,
            unixValue->MaxAdvanceWidth,
            unixValue->MaxAdvanceHeight,
            unixValue->UnderlinePosition,
            unixValue->UnderlineThickness);
    }

    internal static GlyphData ReadGlyph(IntPtr face)
    {
        IntPtr slot = Uses32BitLong
            ? (IntPtr)((FtFaceRecWasm*)face)->Glyph
            : (IntPtr)((FtFaceRecUnix*)face)->Glyph;
        if (slot == IntPtr.Zero)
        {
            return default;
        }

        if (Uses32BitLong)
        {
            FtGlyphSlotRecWasm* value = (FtGlyphSlotRecWasm*)slot;
            FtGlyphMetricsWasm metrics = value->Metrics;
            return new(
                value->GlyphIndex,
                value->Format,
                new(metrics.Width, metrics.Height, metrics.HoriBearingX, metrics.HoriBearingY,
                    metrics.HoriAdvance, metrics.VertBearingX, metrics.VertBearingY, metrics.VertAdvance),
                value->Advance.X,
                value->Advance.Y,
                value->Bitmap.Width,
                value->Bitmap.Rows,
                value->Bitmap.Pitch,
                value->Bitmap.NumGrays,
                value->Bitmap.PixelMode,
                (IntPtr)value->Bitmap.Buffer,
                (IntPtr)value->Bitmap.Palette,
                value->BitmapLeft,
                value->BitmapTop,
                value->Outline.NumPoints,
                value->Outline.NumContours,
                (IntPtr)value->Outline.Points,
                (IntPtr)value->Outline.Tags,
                (IntPtr)value->Outline.Contours);
        }

        FtGlyphSlotRecUnix* unixValue = (FtGlyphSlotRecUnix*)slot;
        FtGlyphMetricsUnix unixMetrics = unixValue->Metrics;
        return new(
            unixValue->GlyphIndex,
            unixValue->Format,
            new(unixMetrics.Width, unixMetrics.Height, unixMetrics.HoriBearingX, unixMetrics.HoriBearingY,
                unixMetrics.HoriAdvance, unixMetrics.VertBearingX, unixMetrics.VertBearingY, unixMetrics.VertAdvance),
            unixValue->Advance.X,
            unixValue->Advance.Y,
            unixValue->Bitmap.Width,
            unixValue->Bitmap.Rows,
            unixValue->Bitmap.Pitch,
            unixValue->Bitmap.NumGrays,
            unixValue->Bitmap.PixelMode,
            (IntPtr)unixValue->Bitmap.Buffer,
            (IntPtr)unixValue->Bitmap.Palette,
            unixValue->BitmapLeft,
            unixValue->BitmapTop,
            unixValue->Outline.NumPoints,
            unixValue->Outline.NumContours,
            (IntPtr)unixValue->Outline.Points,
            (IntPtr)unixValue->Outline.Tags,
            (IntPtr)unixValue->Outline.Contours);
    }

    internal static IntPtr GetGlyphSlot(IntPtr face) =>
        Uses32BitLong
            ? (IntPtr)((FtFaceRecWasm*)face)->Glyph
            : (IntPtr)((FtFaceRecUnix*)face)->Glyph;

    internal static BitmapStrikeInfo ReadBitmapStrike(IntPtr strikes, int index)
    {
        if (Uses32BitLong)
        {
            FtBitmapSizeWasm* value = (FtBitmapSizeWasm*)strikes + index;
            return new(value->Height, value->Width, value->Size, value->XPpem, value->YPpem);
        }

        FtBitmapSizeUnix* unixValue = (FtBitmapSizeUnix*)strikes + index;
        return new(unixValue->Height, unixValue->Width, unixValue->Size, unixValue->XPpem, unixValue->YPpem);
    }

    internal static VariationAxisInfo ReadVariationAxis(IntPtr axes, int index)
    {
        if (Uses32BitLong)
        {
            FtVariationAxisWasm* value = (FtVariationAxisWasm*)axes + index;
            return new(value->Name, value->Minimum, value->Default, value->Maximum, (uint)value->Tag, value->StringId);
        }

        FtVariationAxisUnix* unixValue = (FtVariationAxisUnix*)axes + index;
        return new(unixValue->Name, unixValue->Minimum, unixValue->Default, unixValue->Maximum,
            checked((uint)unixValue->Tag), unixValue->StringId);
    }

    internal static VariationMasterInfo ReadVariationMaster(IntPtr master)
    {
        FtVariationMaster* value = (FtVariationMaster*)master;
        return new(value->AxisCount, value->Axes);
    }

    internal static string? ReadUtf8Name(IntPtr name) =>
        name == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(name);

    internal static FreeTypePoint ReadOutlinePoint(in GlyphData glyph, int index)
    {
        if ((uint)index >= (uint)glyph.OutlinePointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        byte* point = (byte*)glyph.OutlinePoints + index * (Uses32BitLong ? sizeof(int) * 2 : sizeof(long) * 2);
        return Uses32BitLong
            ? new(*(int*)point, *(int*)(point + sizeof(int)))
            : new(*(long*)point, *(long*)(point + sizeof(long)));
    }

    internal static byte ReadOutlineTag(in GlyphData glyph, int index)
    {
        if ((uint)index >= (uint)glyph.OutlinePointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return *((byte*)glyph.OutlineTags + index);
    }

    internal static int ReadOutlineContourEnd(in GlyphData glyph, int index)
    {
        if ((uint)index >= (uint)glyph.OutlineContourCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return *((short*)glyph.OutlineContours + index);
    }

    internal static long ReadKerningVector(void* vector, bool xComponent)
    {
        if (Uses32BitLong)
        {
            return xComponent ? *(int*)vector : *((int*)vector + 1);
        }

        return xComponent ? *(long*)vector : *((long*)vector + 1);
    }

    internal readonly record struct FaceInfo(
        long FaceCount,
        long FaceIndex,
        long FaceFlags,
        long StyleFlags,
        long GlyphCount,
        IntPtr FamilyNamePointer,
        IntPtr StyleNamePointer,
        int FixedSizeCount,
        IntPtr FixedSizes,
        ushort UnitsPerEm,
        short Ascender,
        short Descender,
        short Height,
        short MaxAdvanceWidth,
        short MaxAdvanceHeight,
        short UnderlinePosition,
        short UnderlineThickness);

    internal readonly record struct GlyphMetrics(
        long Width,
        long Height,
        long HorizontalBearingX,
        long HorizontalBearingY,
        long HorizontalAdvance,
        long VerticalBearingX,
        long VerticalBearingY,
        long VerticalAdvance);

    internal readonly record struct GlyphData(
        uint GlyphIndex,
        int Format,
        GlyphMetrics Metrics,
        long AdvanceX,
        long AdvanceY,
        uint BitmapWidth,
        uint BitmapRows,
        int BitmapPitch,
        ushort BitmapNumGrays,
        byte PixelMode,
        IntPtr BitmapBuffer,
        IntPtr BitmapPalette,
        int BitmapLeft,
        int BitmapTop,
        short OutlinePointCount,
        short OutlineContourCount,
        IntPtr OutlinePoints,
        IntPtr OutlineTags,
        IntPtr OutlineContours);

    internal readonly record struct FreeTypePoint(long X, long Y);
    [StructLayout(LayoutKind.Sequential)]
    internal struct ColorLayerIterator
    {
        internal uint LayerCount;
        internal uint Layer;
        internal IntPtr Pointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct PaletteData
    {
        internal ushort PaletteCount;
        internal ushort* PaletteNameIds;
        internal ushort* PaletteFlags;
        internal ushort PaletteEntryCount;
        internal ushort* PaletteEntryNameIds;
    }

    internal readonly record struct BitmapStrikeInfo(short Height, short Width, long Size, long XPpem, long YPpem);
    internal readonly record struct VariationAxisInfo(IntPtr Name, long Minimum, long Default, long Maximum, uint Tag, uint StringId);
    internal readonly record struct VariationMasterInfo(uint AxisCount, IntPtr Axes);

    [StructLayout(LayoutKind.Sequential)]
    private struct FtGeneric
    {
        public IntPtr Data;
        public IntPtr Finalizer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtBBoxWasm
    {
        public int XMin, YMin, XMax, YMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtBBoxUnix
    {
        public long XMin, YMin, XMax, YMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtList
    {
        public IntPtr Head, Tail;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtFaceRecWasm
    {
        public int NumFaces, FaceIndex, FaceFlags, StyleFlags, NumGlyphs;
        public byte* FamilyName;
        public byte* StyleName;
        public int NumFixedSizes;
        public FtBitmapSizeWasm* AvailableSizes;
        public int NumCharmaps;
        public IntPtr Charmaps;
        public FtGeneric Generic;
        public FtBBoxWasm BBox;
        public ushort UnitsPerEm;
        public short Ascender, Descender, Height, MaxAdvanceWidth, MaxAdvanceHeight, UnderlinePosition, UnderlineThickness;
        public FtGlyphSlotRecWasm* Glyph;
        public IntPtr Size, Charmap, Driver, Memory, Stream;
        public FtList SizesList;
        public FtGeneric Autohint;
        public IntPtr Extensions, Internal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtFaceRecUnix
    {
        public long NumFaces, FaceIndex, FaceFlags, StyleFlags, NumGlyphs;
        public byte* FamilyName;
        public byte* StyleName;
        public int NumFixedSizes;
        public FtBitmapSizeUnix* AvailableSizes;
        public int NumCharmaps;
        public IntPtr Charmaps;
        public FtGeneric Generic;
        public FtBBoxUnix BBox;
        public ushort UnitsPerEm;
        public short Ascender, Descender, Height, MaxAdvanceWidth, MaxAdvanceHeight, UnderlinePosition, UnderlineThickness;
        public FtGlyphSlotRecUnix* Glyph;
        public IntPtr Size, Charmap, Driver, Memory, Stream;
        public FtList SizesList;
        public FtGeneric Autohint;
        public IntPtr Extensions, Internal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtGlyphMetricsWasm
    {
        public int Width, Height, HoriBearingX, HoriBearingY, HoriAdvance, VertBearingX, VertBearingY, VertAdvance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtGlyphMetricsUnix
    {
        public long Width, Height, HoriBearingX, HoriBearingY, HoriAdvance, VertBearingX, VertBearingY, VertAdvance;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtVectorWasm
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtVectorUnix
    {
        public long X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtBitmap
    {
        public uint Rows, Width;
        public int Pitch;
        public byte* Buffer;
        public ushort NumGrays;
        public byte PixelMode, PaletteMode;
        public IntPtr Palette;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtOutlineWasm
    {
        public short NumContours, NumPoints;
        public FtVectorWasm* Points;
        public byte* Tags;
        public short* Contours;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtOutlineUnix
    {
        public short NumContours, NumPoints;
        public FtVectorUnix* Points;
        public byte* Tags;
        public short* Contours;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtGlyphSlotRecWasm
    {
        public IntPtr Library, Face, Next;
        public uint GlyphIndex;
        public FtGeneric Generic;
        public FtGlyphMetricsWasm Metrics;
        public int LinearHoriAdvance, LinearVertAdvance;
        public FtVectorWasm Advance;
        public int Format;
        public FtBitmap Bitmap;
        public int BitmapLeft, BitmapTop;
        public FtOutlineWasm Outline;
        public uint NumSubglyphs;
        public IntPtr Subglyphs, ControlData;
        public int ControlLength;
        public int LsbDelta, RsbDelta;
        public IntPtr Other, Internal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct FtGlyphSlotRecUnix
    {
        public IntPtr Library, Face, Next;
        public uint GlyphIndex;
        public FtGeneric Generic;
        public FtGlyphMetricsUnix Metrics;
        public long LinearHoriAdvance, LinearVertAdvance;
        public FtVectorUnix Advance;
        public int Format;
        public FtBitmap Bitmap;
        public int BitmapLeft, BitmapTop;
        public FtOutlineUnix Outline;
        public uint NumSubglyphs;
        public IntPtr Subglyphs, ControlData;
        public long ControlLength;
        public long LsbDelta, RsbDelta;
        public IntPtr Other, Internal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtBitmapSizeWasm
    {
        public short Height, Width;
        public int Size, XPpem, YPpem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtBitmapSizeUnix
    {
        public short Height, Width;
        public long Size;
        public long XPpem, YPpem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtVariationMaster
    {
        public uint AxisCount, DesignCount, NamedStyleCount;
        public IntPtr Axes, NamedStyles;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtVariationAxisWasm
    {
        public IntPtr Name;
        public int Minimum, Maximum, Default, Tag;
        public uint StringId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FtVariationAxisUnix
    {
        public IntPtr Name;
        public long Minimum, Maximum, Default;
        public long Tag;
        public uint StringId;
    }
}
