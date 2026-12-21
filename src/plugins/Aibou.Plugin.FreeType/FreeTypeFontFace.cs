using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Drawing;
using Aibou.Plugin.FreeType.Native;

namespace Aibou.Plugin.FreeType;

/// <summary>A FreeType-backed OpenType face for metrics, outlines, and glyph rasterization.</summary>
/// <remarks>
/// The face owns a copy of the supplied font data. Its native face is serialized internally, so callers may share
/// one instance across shaping, metrics, outline, and raster work. Variable-font coordinates are applied for each
/// operation and returned to their defaults before another operation begins.
/// </remarks>
public sealed class FreeTypeFontFace :
    IDrawingOpenTypeFontFace,
    IDrawingKerningFontFace,
    IDrawingVariableFontFace,
    IDrawingColorGlyphFontFace,
    IDrawingRasterFontFace,
    IDisposable
{
    private const uint FaceFlagScalable = 1;
    private const long FaceFlagColor = 1L << 14;
    private const uint LoadNoScaleOutline = FreeTypeNativeAbi.LoadNoScale |
        FreeTypeNativeAbi.LoadNoHinting | FreeTypeNativeAbi.LoadNoBitmap;
    private const int MaximumColorLayers = 4096;
    private const int MaximumChannelValue = 255;
    private readonly byte[] _fontData;
    private readonly object _sync = new();
    private readonly FreeTypeNativeLibrary _library;
    private readonly FreeTypeNativeFace _face = null!;
    private readonly FreeTypeNativeFace.FreeTypeNativeVariation? _variation;
    private readonly FreeTypeFontVariationAxis[] _axes;
    private readonly long[] _defaultCoordinates;
    private readonly FreeTypeNativeAbi.FaceInfo _faceInfo;
    private readonly sbyte[] _colorGlyphStates;
    private bool _hasColorGlyphs;
    private bool _disposed;

    /// <summary>Loads an OpenType font or collection face from memory.</summary>
    /// <param name="fontData">The complete font or collection data.</param>
    /// <param name="faceIndex">The zero-based face index within a collection.</param>
    public FreeTypeFontFace(ReadOnlySpan<byte> fontData, int faceIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);

        _fontData = fontData.ToArray();
        _library = new FreeTypeNativeLibrary();
        try
        {
            _face = _library.OpenMemoryFace(_fontData, faceIndex);
            _faceInfo = _face.GetInfo();
            if (_faceInfo.GlyphCount <= 0 || _faceInfo.GlyphCount > int.MaxValue)
            {
                throw new InvalidDataException("The font declares an invalid glyph count.");
            }

            _colorGlyphStates = new sbyte[(int)_faceInfo.GlyphCount];
            _hasColorGlyphs = (_faceInfo.FaceFlags & FaceFlagColor) != 0;
            FamilyName = _face.GetFamilyName() ?? _face.GetStyleName() ?? "Unknown";
            UnitsPerEm = _faceInfo.UnitsPerEm == 0 ? 1 : _faceInfo.UnitsPerEm;
            Ascent = _faceInfo.Ascender;
            Descent = _faceInfo.Descender;
            LineGap = _faceInfo.Height - _faceInfo.Ascender + _faceInfo.Descender;
            FaceIndex = faceIndex;
            _variation = _face.GetVariation();
            if (_variation is null)
            {
                _axes = [];
                _defaultCoordinates = [];
            }
            else
            {
                _axes = new FreeTypeFontVariationAxis[_variation.AxisCount];
                _defaultCoordinates = new long[_variation.AxisCount];
                for (int i = 0; i < _axes.Length; i++)
                {
                    FreeTypeNativeAbi.VariationAxisInfo axis = _variation.GetAxis(i);
                    _axes[i] = new FreeTypeFontVariationAxis(
                        axis.Tag,
                        _variation.GetAxisName(i) ?? FormatTag(axis.Tag),
                        FromFixed(axis.Minimum),
                        FromFixed(axis.Default),
                        FromFixed(axis.Maximum));
                    _defaultCoordinates[i] = axis.Default;
                }

                _variation.SetDesignCoordinates(_defaultCoordinates);
            }
        }
        catch
        {
            _variation?.Dispose();
            _face?.Dispose();
            _library.Dispose();
            throw;
        }
    }

    /// <summary>Loads an OpenType font or collection face from a readable stream.</summary>
    public FreeTypeFontFace(Stream stream, int faceIndex = 0)
        : this(ReadStream(stream), faceIndex)
    {
    }

    /// <inheritdoc />
    public string FamilyName { get; }
    /// <inheritdoc />
    public float UnitsPerEm { get; }
    /// <inheritdoc />
    public float Ascent { get; }
    /// <inheritdoc />
    public float Descent { get; }
    /// <inheritdoc />
    public float LineGap { get; }
    /// <inheritdoc />
    public ReadOnlyMemory<byte> OpenTypeData
    {
        get
        {
            ThrowIfDisposed();
            return _fontData;
        }
    }
    /// <inheritdoc />
    public int FaceIndex { get; }
    /// <summary>Gets the variation axes in the order used by FreeType's design coordinates.</summary>
    public ReadOnlyMemory<FreeTypeFontVariationAxis> VariationAxes
    {
        get
        {
            ThrowIfDisposed();
            return _axes;
        }
    }
    /// <inheritdoc />
    public DrawingFontRasterCapabilities RasterCapabilities =>
        DrawingFontRasterCapabilities.Hinting |
        DrawingFontRasterCapabilities.GrayscaleCoverage |
        (_hasColorGlyphs ? DrawingFontRasterCapabilities.PremultipliedColor : DrawingFontRasterCapabilities.None);

    /// <inheritdoc />
    public bool IsColorGlyph(uint glyphId)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (!IsValidGlyph(glyphId))
            {
                return false;
            }

            sbyte state = _colorGlyphStates[glyphId];
            if (state != 0)
            {
                return state > 0;
            }

            bool isColor = HasColorLayers(glyphId) || HasColorBitmap(glyphId);
            _colorGlyphStates[glyphId] = isColor ? (sbyte)1 : (sbyte)-1;
            if (isColor)
            {
                _hasColorGlyphs = true;
            }

            return isColor;
        }
    }

    /// <summary>Resets the native face to the font's default variation coordinates.</summary>
    public void ResetVariations()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            ResetVariationsCore();
        }
    }

    /// <summary>Copies the original OpenType font bytes.</summary>
    public byte[] CopyFontData()
    {
        ThrowIfDisposed();
        return (byte[])_fontData.Clone();
    }

    /// <inheritdoc />
    public bool TryGetGlyphId(int codePoint, out uint glyphId)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if ((uint)codePoint > 0x10ffff)
            {
                glyphId = 0;
                return false;
            }

            glyphId = _face.GetGlyphIndex((uint)codePoint);
            return glyphId != 0;
        }
    }

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
        GetGlyphMetrics(glyphId, fontSize, DrawingFontVariations.Empty);

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(
        uint glyphId,
        float fontSize,
        DrawingFontVariations variations)
    {
        ArgumentNullException.ThrowIfNull(variations);
        ValidateFontSize(fontSize);
        lock (_sync)
        {
            ThrowIfDisposed();
            if (!IsValidGlyph(glyphId))
            {
                return default;
            }

            SetVariationsCore(variations);
            try
            {
                float sizeScale = SetSize(fontSize);
                uint loadFlags = FreeTypeNativeAbi.LoadNoHinting;
                if ((_faceInfo.FaceFlags & FaceFlagScalable) != 0)
                {
                    loadFlags |= FreeTypeNativeAbi.LoadNoBitmap;
                }

                FreeTypeNativeAbi.GlyphData glyph = _face.LoadGlyph(
                    glyphId,
                    loadFlags);
                return CreateScaledMetrics(glyph.Metrics, sizeScale);
            }
            finally
            {
                ResetVariationsCore();
            }
        }
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) =>
        TryGetGlyphOutline(glyphId, fontSize, DrawingFontVariations.Empty, builder);

    /// <inheritdoc />
    public bool TryGetGlyphOutline(
        uint glyphId,
        float fontSize,
        DrawingFontVariations variations,
        DrawingPathBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(variations);
        ArgumentNullException.ThrowIfNull(builder);
        if (!float.IsFinite(fontSize) || fontSize <= 0)
        {
            return false;
        }

        lock (_sync)
        {
            ThrowIfDisposed();
            builder.Reset();
            if (!IsValidGlyph(glyphId))
            {
                return false;
            }

            SetVariationsCore(variations);
            try
            {
                FreeTypeNativeAbi.GlyphData glyph = _face.LoadGlyph(glyphId, LoadNoScaleOutline);
                if (glyph.OutlinePointCount <= 0 || glyph.OutlineContourCount <= 0)
                {
                    return false;
                }

                builder.FillRule = DrawingFillRule.NonZero;
                float scale = fontSize / UnitsPerEm;
                int contourStart = 0;
                for (int contour = 0; contour < glyph.OutlineContourCount; contour++)
                {
                    int contourEnd = FreeTypeNativeAbi.ReadOutlineContourEnd(glyph, contour);
                    if (contourEnd < contourStart || contourEnd >= glyph.OutlinePointCount ||
                        !AppendContour(glyph, contourStart, contourEnd, scale, builder))
                    {
                        builder.Reset();
                        return false;
                    }

                    contourStart = contourEnd + 1;
                }

                return contourStart == glyph.OutlinePointCount;
            }
            finally
            {
                ResetVariationsCore();
            }
        }
    }

    /// <inheritdoc />
    public float GetKerning(uint leftGlyphId, uint rightGlyphId, float fontSize)
    {
        ValidateFontSize(fontSize);
        lock (_sync)
        {
            ThrowIfDisposed();
            long value = _face.GetKerning(leftGlyphId, rightGlyphId, unscaled: true);
            return value * fontSize / UnitsPerEm;
        }
    }

    /// <summary>Gets kerning at the specified variation coordinates.</summary>
    public float GetKerning(
        uint leftGlyphId,
        uint rightGlyphId,
        float fontSize,
        DrawingFontVariations variations)
    {
        ArgumentNullException.ThrowIfNull(variations);
        ValidateFontSize(fontSize);
        lock (_sync)
        {
            ThrowIfDisposed();
            SetVariationsCore(variations);
            try
            {
                return _face.GetKerning(leftGlyphId, rightGlyphId, unscaled: true) * fontSize / UnitsPerEm;
            }
            finally
            {
                ResetVariationsCore();
            }
        }
    }

    /// <inheritdoc />
    public bool TryRasterizeGlyph(
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingGlyphRaster raster)
    {
        raster = default;
        if (!float.IsFinite(fontSize) || fontSize <= 0 || !IsSupportedPixelFormat(variant.PixelFormat))
        {
            return false;
        }

        lock (_sync)
        {
            ThrowIfDisposed();
            if (!IsValidGlyph(glyphId))
            {
                return false;
            }

            SetVariationsCore(variant.Variations);
            try
            {
                float sizeScale = SetSize(fontSize);
                long xPhase = (long)Math.Round(variant.FractionalOffset.X * 64, MidpointRounding.ToEven);
                long yPhase = -(long)Math.Round(variant.FractionalOffset.Y * 64, MidpointRounding.ToEven);
                _face.SetTransformDelta(xPhase, yPhase);
                try
                {
                    uint flags = GetLoadFlags(variant.Hinting) | FreeTypeNativeAbi.LoadColor;
                    FreeTypeNativeAbi.GlyphData glyph = _face.LoadGlyph(glyphId, flags, renderNormal: true);
                    DrawingGlyphMetrics metrics = CreateScaledMetrics(glyph.Metrics, sizeScale);
                    if (glyph.PixelMode == FreeTypeNativeAbi.PixelModeBgra &&
                        TryCopyBitmap(glyph, variant, metrics, sizeScale, out raster))
                    {
                        MarkColorGlyph(glyphId);
                        return true;
                    }

                    DrawingGlyphRaster grayRaster = default;
                    bool hasGrayBitmap = IsCoveragePixelMode(glyph.PixelMode) &&
                        TryCopyBitmap(glyph, variant, metrics, sizeScale, out grayRaster);
                    if (HasColorLayers(glyphId))
                    {
                        if (TryRasterizeColorLayers(glyphId, flags, variant, metrics, out raster))
                        {
                            MarkColorGlyph(glyphId);
                            return true;
                        }

                        if (hasGrayBitmap)
                        {
                            raster = grayRaster;
                            return true;
                        }

                        return false;
                    }

                    if (hasGrayBitmap)
                    {
                        raster = grayRaster;
                        return true;
                    }

                    // A successfully rendered space has an advance but no pixels to copy.
                    if (glyph.BitmapWidth == 0 && glyph.BitmapRows == 0 && metrics.Bounds.IsEmpty)
                    {
                        raster = new DrawingGlyphRaster(ReadOnlyMemory<byte>.Empty,
                            new DrawingGlyphRasterInfo(0, 0, 0, variant.PixelFormat, variant.AlphaMode,
                                Vector2.Zero, metrics));
                        return true;
                    }

                    return false;
                }
                finally
                {
                    _face.SetTransformDelta(0, 0);
                }
            }
            finally
            {
                ResetVariationsCore();
            }
        }
    }

    private bool TryRasterizeColorLayers(
        uint glyphId,
        uint loadFlags,
        DrawingGlyphCacheVariant variant,
        DrawingGlyphMetrics metrics,
        out DrawingGlyphRaster raster)
    {
        raster = default;
        FreeTypeNativeAbi.PaletteData paletteData;
        try
        {
            paletteData = _face.GetPaletteData();
        }
        catch (FreeTypeNativeException)
        {
            return false;
        }

        if (paletteData.PaletteCount == 0 || paletteData.PaletteEntryCount == 0)
        {
            return false;
        }

        IntPtr palette;
        try
        {
            palette = _face.SelectPalette(0);
        }
        catch (FreeTypeNativeException)
        {
            return false;
        }

        if (palette == IntPtr.Zero)
        {
            return false;
        }

        List<ColorLayerBitmap> layers = [];
        FreeTypeNativeAbi.ColorLayerIterator iterator = default;
        while (_face.TryGetColorGlyphLayer(glyphId, ref iterator, out uint layerGlyph, out uint colorIndex))
        {
            if (layers.Count == MaximumColorLayers || !IsValidGlyph(layerGlyph))
            {
                return false;
            }

            (byte red, byte green, byte blue, byte alpha) = ReadPaletteColor(palette, paletteData.PaletteEntryCount, colorIndex);
            FreeTypeNativeAbi.GlyphData layerData;
            try
            {
                layerData = _face.LoadGlyph(layerGlyph, loadFlags, renderNormal: true);
            }
            catch (FreeTypeNativeException)
            {
                return false;
            }

            if (layerData.PixelMode != FreeTypeNativeAbi.PixelModeGray ||
                !TryCopyCoverage(layerData, out byte[] coverage))
            {
                return false;
            }

            layers.Add(new ColorLayerBitmap(
                coverage,
                checked((int)layerData.BitmapWidth),
                checked((int)layerData.BitmapRows),
                layerData.BitmapLeft,
                layerData.BitmapTop,
                red,
                green,
                blue,
                alpha));
        }

        if (layers.Count == 0)
        {
            return false;
        }

        int left = layers.Min(static layer => layer.Left);
        int top = layers.Max(static layer => layer.Top);
        int right = layers.Max(static layer => checked(layer.Left + layer.Width));
        int bottom = layers.Min(static layer => checked(layer.Top - layer.Height));
        int width = right - left;
        int height = top - bottom;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        byte[] rgba = new byte[checked(width * height * 4)];
        foreach (ColorLayerBitmap layer in layers)
        {
            int offsetX = layer.Left - left;
            int offsetY = top - layer.Top;
            for (int y = 0; y < layer.Height; y++)
            {
                for (int x = 0; x < layer.Width; x++)
                {
                    int coverage = layer.Coverage[y * layer.Width + x];
                    int sourceAlpha = (coverage * layer.Alpha + 127) / 255;
                    if (sourceAlpha == 0)
                    {
                        continue;
                    }

                    int destination = ((offsetY + y) * width + offsetX + x) * 4;
                    int inverseAlpha = 255 - sourceAlpha;
                    rgba[destination] = BlendPremultiplied(layer.Red, sourceAlpha, rgba[destination], inverseAlpha);
                    rgba[destination + 1] = BlendPremultiplied(layer.Green, sourceAlpha, rgba[destination + 1], inverseAlpha);
                    rgba[destination + 2] = BlendPremultiplied(layer.Blue, sourceAlpha, rgba[destination + 2], inverseAlpha);
                    rgba[destination + 3] = (byte)(sourceAlpha + (rgba[destination + 3] * inverseAlpha + 127) / 255);
                }
            }
        }

        raster = ConvertRgbaRaster(
            rgba,
            width,
            height,
            left,
            top,
            metrics,
            variant);
        return true;
    }

    private bool HasColorLayers(uint glyphId)
    {
        FreeTypeNativeAbi.ColorLayerIterator iterator = default;
        return _face.TryGetColorGlyphLayer(glyphId, ref iterator, out _, out _);
    }

    private bool HasColorBitmap(uint glyphId)
    {
        for (int strikeIndex = 0; strikeIndex < _faceInfo.FixedSizeCount; strikeIndex++)
        {
            try
            {
                _face.SelectBitmapStrike(strikeIndex);
                FreeTypeNativeAbi.GlyphData glyph = _face.LoadGlyph(
                    glyphId,
                    FreeTypeNativeAbi.LoadColor | FreeTypeNativeAbi.LoadDefault);
                if (glyph.PixelMode == FreeTypeNativeAbi.PixelModeBgra)
                {
                    return true;
                }
            }
            catch (FreeTypeNativeException)
            {
                continue;
            }
        }

        return false;
    }

    private void MarkColorGlyph(uint glyphId)
    {
        _colorGlyphStates[glyphId] = 1;
        _hasColorGlyphs = true;
    }

    private float SetSize(float fontSize)
    {
        if ((_faceInfo.FaceFlags & FaceFlagScalable) != 0)
        {
            double fixedSize = Math.Round(fontSize * 64d, MidpointRounding.ToEven);
            if (fixedSize <= 0 || fixedSize > (IntPtr.Size == 4 ? int.MaxValue : long.MaxValue))
            {
                throw new ArgumentOutOfRangeException(nameof(fontSize));
            }

            _face.SetCharacterSize((nint)fixedSize);
            return 1f;
        }

        if (_faceInfo.FixedSizeCount == 0)
        {
            throw new InvalidOperationException("The font has no scalable face or bitmap strikes.");
        }

        int bestIndex = 0;
        float bestDistance = float.PositiveInfinity;
        float bestPpem = 0;
        for (int i = 0; i < _faceInfo.FixedSizeCount; i++)
        {
            FreeTypeNativeAbi.BitmapStrikeInfo strike = _face.GetBitmapStrike(i);
            float ppem = strike.YPpem > 0 ? strike.YPpem / 64f : strike.Height;
            if (!float.IsFinite(ppem) || ppem <= 0)
            {
                continue;
            }

            float distance = MathF.Abs(ppem - fontSize);
            if (distance < bestDistance)
            {
                bestIndex = i;
                bestDistance = distance;
                bestPpem = ppem;
            }
        }

        if (bestPpem <= 0)
        {
            throw new InvalidDataException("The font has no bitmap strike with a valid ppem.");
        }

        _face.SelectBitmapStrike(bestIndex);
        return fontSize / bestPpem;
    }

    private static bool TryCopyBitmap(
        FreeTypeNativeAbi.GlyphData glyph,
        DrawingGlyphCacheVariant variant,
        DrawingGlyphMetrics metrics,
        float bitmapScale,
        out DrawingGlyphRaster raster)
    {
        raster = default;
        if (glyph.BitmapWidth == 0 || glyph.BitmapRows == 0 || glyph.BitmapBuffer == IntPtr.Zero ||
            !TryGetBitmapLayout(glyph, out int width, out int height, out int sourceStride, out int bytesPerPixel))
        {
            return false;
        }

        int outputWidth = ScaleBitmapDimension(width, bitmapScale);
        int outputHeight = ScaleBitmapDimension(height, bitmapScale);
        int outputStride = checked(outputWidth * (variant.PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4));
        byte[] pixels = new byte[checked(outputStride * outputHeight)];
        for (int y = 0; y < outputHeight; y++)
        {
            GetBitmapSampleCoordinate(y, height, bitmapScale, out int y0, out int y1, out float fractionY);
            IntPtr row0 = GetBitmapRow(glyph, y0, sourceStride, height);
            IntPtr row1 = GetBitmapRow(glyph, y1, sourceStride, height);
            for (int x = 0; x < outputWidth; x++)
            {
                GetBitmapSampleCoordinate(x, width, bitmapScale, out int x0, out int x1, out float fractionX);
                if (glyph.PixelMode == FreeTypeNativeAbi.PixelModeBgra)
                {
                    byte blue = SampleBitmapChannel(row0, row1, x0, x1, 0, fractionX, fractionY);
                    byte green = SampleBitmapChannel(row0, row1, x0, x1, 1, fractionX, fractionY);
                    byte red = SampleBitmapChannel(row0, row1, x0, x1, 2, fractionX, fractionY);
                    byte alpha = SampleBitmapChannel(row0, row1, x0, x1, 3, fractionX, fractionY);
                    if (variant.PixelFormat == DrawingPixelFormat.A8Unorm)
                    {
                        pixels[y * outputStride + x] = alpha;
                    }
                    else
                    {
                        WriteColorPixel(pixels, y * outputStride + x * 4, variant, red, green, blue, alpha);
                    }
                }
                else
                {
                    byte coverage = SampleBitmapCoverage(
                        row0,
                        row1,
                        x0,
                        x1,
                        glyph.PixelMode,
                        glyph.BitmapNumGrays,
                        fractionX,
                        fractionY);
                    WriteGrayPixel(pixels, y * outputStride, x, variant, coverage);
                }
            }
        }

        raster = new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(
            outputWidth,
            outputHeight,
            outputStride,
            variant.PixelFormat,
            variant.AlphaMode,
            new Vector2(glyph.BitmapLeft * bitmapScale, -glyph.BitmapTop * bitmapScale),
            metrics));
        return true;
    }

    private static int ScaleBitmapDimension(int dimension, float scale)
    {
        double scaled = Math.Round(dimension * (double)scale, MidpointRounding.ToEven);
        if (!double.IsFinite(scaled) || scaled > int.MaxValue)
        {
            throw new InvalidDataException("The scaled bitmap glyph dimensions exceed the supported range.");
        }

        return Math.Max(1, (int)scaled);
    }

    private static IntPtr GetBitmapRow(
        FreeTypeNativeAbi.GlyphData glyph,
        int y,
        int sourceStride,
        int height)
    {
        int sourceY = glyph.BitmapPitch >= 0 ? y : height - y - 1;
        return IntPtr.Add(glyph.BitmapBuffer, checked(sourceY * sourceStride));
    }

    private static void GetBitmapSampleCoordinate(
        int destinationCoordinate,
        int sourceSize,
        float scale,
        out int low,
        out int high,
        out float fraction)
    {
        float sourceCoordinate = Math.Clamp(((destinationCoordinate + 0.5f) / scale) - 0.5f, 0, sourceSize - 1);
        low = (int)sourceCoordinate;
        high = Math.Min(low + 1, sourceSize - 1);
        fraction = sourceCoordinate - low;
    }

    private static byte SampleBitmapCoverage(
        IntPtr row0,
        IntPtr row1,
        int x0,
        int x1,
        byte pixelMode,
        ushort grayLevels,
        float fractionX,
        float fractionY)
    {
        float top = Lerp(
            ReadCoveragePixel(row0, x0, pixelMode, grayLevels),
            ReadCoveragePixel(row0, x1, pixelMode, grayLevels),
            fractionX);
        float bottom = Lerp(
            ReadCoveragePixel(row1, x0, pixelMode, grayLevels),
            ReadCoveragePixel(row1, x1, pixelMode, grayLevels),
            fractionX);
        return (byte)Math.Clamp((int)MathF.Round(Lerp(top, bottom, fractionY)), 0, MaximumChannelValue);
    }

    private static byte SampleBitmapChannel(
        IntPtr row0,
        IntPtr row1,
        int x0,
        int x1,
        int channel,
        float fractionX,
        float fractionY)
    {
        float top = Lerp(
            Marshal.ReadByte(row0, x0 * 4 + channel),
            Marshal.ReadByte(row0, x1 * 4 + channel),
            fractionX);
        float bottom = Lerp(
            Marshal.ReadByte(row1, x0 * 4 + channel),
            Marshal.ReadByte(row1, x1 * 4 + channel),
            fractionX);
        return (byte)Math.Clamp((int)MathF.Round(Lerp(top, bottom, fractionY)), 0, MaximumChannelValue);
    }

    private static float Lerp(float first, float second, float fraction) =>
        first + ((second - first) * fraction);

    private static DrawingGlyphRaster ConvertRgbaRaster(
        byte[] sourceRgba,
        int width,
        int height,
        int left,
        int top,
        DrawingGlyphMetrics metrics,
        DrawingGlyphCacheVariant variant)
    {
        int stride = checked(width * (variant.PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4));
        byte[] pixels = new byte[checked(stride * height)];
        for (int i = 0; i < width * height; i++)
        {
            int source = i * 4;
            if (variant.PixelFormat == DrawingPixelFormat.A8Unorm)
            {
                pixels[i] = sourceRgba[source + 3];
            }
            else
            {
                WriteColorPixel(
                    pixels,
                    i * 4,
                    variant,
                    sourceRgba[source],
                    sourceRgba[source + 1],
                    sourceRgba[source + 2],
                    sourceRgba[source + 3]);
            }
        }

        return new DrawingGlyphRaster(pixels, new DrawingGlyphRasterInfo(
            width,
            height,
            stride,
            variant.PixelFormat,
            variant.AlphaMode,
            new Vector2(left, -top),
            metrics));
    }

    private static bool TryCopyCoverage(FreeTypeNativeAbi.GlyphData glyph, out byte[] coverage)
    {
        coverage = [];
        if (glyph.BitmapWidth == 0 || glyph.BitmapRows == 0 || glyph.BitmapBuffer == IntPtr.Zero ||
            !TryGetBitmapLayout(glyph, out int width, out int height, out int sourceStride, out _))
        {
            return false;
        }

        coverage = new byte[checked(width * height)];
        for (int y = 0; y < height; y++)
        {
            int sourceY = glyph.BitmapPitch >= 0 ? y : height - y - 1;
            IntPtr row = IntPtr.Add(glyph.BitmapBuffer, checked(sourceY * sourceStride));
            for (int x = 0; x < width; x++)
            {
                coverage[y * width + x] =
                    ReadCoveragePixel(row, x, glyph.PixelMode, glyph.BitmapNumGrays);
            }
        }

        return true;
    }

    private static bool TryGetBitmapLayout(
        FreeTypeNativeAbi.GlyphData glyph,
        out int width,
        out int height,
        out int sourceStride,
        out int bytesPerPixel)
    {
        width = checked((int)glyph.BitmapWidth);
        height = checked((int)glyph.BitmapRows);
        bytesPerPixel = glyph.PixelMode == FreeTypeNativeAbi.PixelModeBgra ? 4 : 1;
        sourceStride = Math.Abs(glyph.BitmapPitch);
        int minimumStride = glyph.PixelMode switch
        {
            FreeTypeNativeAbi.PixelModeBgra => checked(width * 4),
            FreeTypeNativeAbi.PixelModeGray => width,
            FreeTypeNativeAbi.PixelModeMono => checked((width + 7) / 8),
            FreeTypeNativeAbi.PixelModeGray2 => checked((width + 3) / 4),
            FreeTypeNativeAbi.PixelModeGray4 => checked((width + 1) / 2),
            _ => int.MaxValue
        };
        return sourceStride >= minimumStride;
    }

    private static byte ReadCoveragePixel(IntPtr row, int x, byte pixelMode, ushort grayLevels)
    {
        int value = pixelMode switch
        {
            FreeTypeNativeAbi.PixelModeGray => Marshal.ReadByte(row, x),
            FreeTypeNativeAbi.PixelModeMono =>
                (Marshal.ReadByte(row, x >> 3) & (0x80 >> (x & 7))) == 0 ? 0 : 255,
            FreeTypeNativeAbi.PixelModeGray2 =>
                ((Marshal.ReadByte(row, x >> 2) >> (6 - ((x & 3) * 2))) & 3) * 85,
            FreeTypeNativeAbi.PixelModeGray4 =>
                ((Marshal.ReadByte(row, x >> 1) >> ((x & 1) == 0 ? 4 : 0)) & 15) * 17,
            _ => 0
        };

        if (pixelMode == FreeTypeNativeAbi.PixelModeGray && grayLevels is > 1 and < 256)
        {
            value = (value * 255 + (grayLevels - 1) / 2) / (grayLevels - 1);
        }

        return (byte)value;
    }

    private static void WriteGrayPixel(
        byte[] pixels,
        int rowStart,
        int x,
        DrawingGlyphCacheVariant variant,
        byte coverage)
    {
        if (variant.PixelFormat == DrawingPixelFormat.A8Unorm)
        {
            pixels[rowStart + x] = coverage;
            return;
        }

        int destination = rowStart + x * 4;
        byte color = variant.AlphaMode == DrawingAlphaMode.Straight && coverage != 0
            ? byte.MaxValue
            : coverage;
        pixels[destination] = color;
        pixels[destination + 1] = color;
        pixels[destination + 2] = color;
        pixels[destination + 3] = coverage;
    }

    private static void WriteColorPixel(
        byte[] pixels,
        int destination,
        DrawingGlyphCacheVariant variant,
        byte red,
        byte green,
        byte blue,
        byte alpha)
    {
        if (variant.PixelFormat == DrawingPixelFormat.A8Unorm)
        {
            pixels[destination] = alpha;
            return;
        }

        if (alpha == 0)
        {
            red = green = blue = 0;
        }
        else if (variant.AlphaMode == DrawingAlphaMode.Straight)
        {
            red = Unpremultiply(red, alpha);
            green = Unpremultiply(green, alpha);
            blue = Unpremultiply(blue, alpha);
        }

        bool bgra = variant.PixelFormat == DrawingPixelFormat.Bgra8Unorm;
        pixels[destination] = bgra ? blue : red;
        pixels[destination + 1] = green;
        pixels[destination + 2] = bgra ? red : blue;
        pixels[destination + 3] = alpha;
    }

    private static byte Unpremultiply(byte channel, byte alpha) =>
        (byte)Math.Min(MaximumChannelValue,
            (channel * MaximumChannelValue + alpha / 2) / alpha);

    private static byte BlendPremultiplied(byte color, int alpha, byte destination, int inverseAlpha) =>
        (byte)Math.Min(
            MaximumChannelValue,
            (color * alpha + MaximumChannelValue / 2) / MaximumChannelValue +
                (destination * inverseAlpha + MaximumChannelValue / 2) / MaximumChannelValue);

    private static (byte Red, byte Green, byte Blue, byte Alpha) ReadPaletteColor(
        IntPtr palette,
        ushort entryCount,
        uint colorIndex)
    {
        if (colorIndex == 0xffff)
        {
            return (0, 0, 0, 255);
        }
        if (colorIndex >= entryCount)
        {
            throw new InvalidDataException("A COLR layer references a palette entry outside the CPAL table.");
        }

        int offset = checked((int)(colorIndex * 4));
        byte blue = Marshal.ReadByte(palette, offset);
        byte green = Marshal.ReadByte(palette, offset + 1);
        byte red = Marshal.ReadByte(palette, offset + 2);
        byte alpha = Marshal.ReadByte(palette, offset + 3);
        return (red, green, blue, alpha);
    }

    private static DrawingGlyphMetrics CreateScaledMetrics(
        FreeTypeNativeAbi.GlyphMetrics metrics,
        float sizeScale = 1f) =>
        new(
            metrics.HorizontalAdvance / 64f * sizeScale,
            new Vector2(
                metrics.HorizontalBearingX / 64f * sizeScale,
                -metrics.HorizontalBearingY / 64f * sizeScale),
            new DrawingRect(
                metrics.HorizontalBearingX / 64f * sizeScale,
                -metrics.HorizontalBearingY / 64f * sizeScale,
                metrics.Width / 64f * sizeScale,
                metrics.Height / 64f * sizeScale));

    private bool IsValidGlyph(uint glyphId) => glyphId < (ulong)_faceInfo.GlyphCount;

    private void SetVariationsCore(DrawingFontVariations variations)
    {
        if (_variation is null)
        {
            return;
        }

        Span<long> coordinates = stackalloc long[_axes.Length];
        _defaultCoordinates.AsSpan().CopyTo(coordinates);
        foreach (DrawingFontVariation coordinate in variations.Coordinates)
        {
            for (int axisIndex = 0; axisIndex < _axes.Length; axisIndex++)
            {
                FreeTypeFontVariationAxis axis = _axes[axisIndex];
                if (coordinate.AxisTag == axis.Tag)
                {
                    float clamped = Math.Clamp(coordinate.Value, axis.Minimum, axis.Maximum);
                    coordinates[axisIndex] = checked((long)Math.Round(clamped * 65536d, MidpointRounding.ToEven));
                    break;
                }
            }
        }

        _variation.SetDesignCoordinates(coordinates);
    }

    private void ResetVariationsCore() => _variation?.SetDesignCoordinates(_defaultCoordinates);

    private static bool AppendContour(
        FreeTypeNativeAbi.GlyphData glyph,
        int contourStart,
        int contourEnd,
        float scale,
        DrawingPathBuilder builder)
    {
        int count = contourEnd - contourStart + 1;
        byte firstTag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, contourStart) & 3);
        byte lastTag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, contourEnd) & 3);
        if (firstTag == 3 || lastTag == 3)
        {
            return false;
        }

        int startIndex;
        Vector2 start;
        bool syntheticStart = false;
        if (firstTag == 1)
        {
            startIndex = 0;
            start = Point(glyph, contourStart, scale);
        }
        else if (lastTag == 1)
        {
            startIndex = count - 1;
            start = Point(glyph, contourEnd, scale);
        }
        else if (firstTag == 0 && lastTag == 0)
        {
            startIndex = 0;
            start = (Point(glyph, contourEnd, scale) + Point(glyph, contourStart, scale)) * 0.5f;
            syntheticStart = true;
        }
        else
        {
            return false;
        }

        builder.MoveTo(start);
        int step = syntheticStart ? 0 : 1;
        int remaining = syntheticStart ? count : count - 1;
        while (remaining > 0)
        {
            int index = (startIndex + step) % count;
            int absoluteIndex = contourStart + index;
            byte tag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, absoluteIndex) & 3);
            Vector2 point = Point(glyph, absoluteIndex, scale);
            if (tag == 1)
            {
                if (Vector2.DistanceSquared(point, start) > 1e-12f || remaining > 1)
                {
                    builder.LineTo(point);
                }

                step++;
                remaining--;
            }
            else if (tag == 0)
            {
                int nextIndex = (index + 1) % count;
                int nextAbsoluteIndex = contourStart + nextIndex;
                byte nextTag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, nextAbsoluteIndex) & 3);
                Vector2 end;
                if (nextTag == 1)
                {
                    end = Point(glyph, nextAbsoluteIndex, scale);
                    builder.QuadTo(point, end);
                    step += 2;
                    remaining -= 2;
                }
                else if (nextTag == 0)
                {
                    end = (point + Point(glyph, nextAbsoluteIndex, scale)) * 0.5f;
                    builder.QuadTo(point, end);
                    step++;
                    remaining--;
                }
                else
                {
                    return false;
                }
            }
            else if (tag == 2)
            {
                int control2Index = (index + 1) % count;
                int endIndex = (index + 2) % count;
                byte control2Tag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, contourStart + control2Index) & 3);
                byte endTag = (byte)(FreeTypeNativeAbi.ReadOutlineTag(glyph, contourStart + endIndex) & 3);
                if (control2Tag != 2 || endTag != 1)
                {
                    return false;
                }

                builder.CubicTo(
                    point,
                    Point(glyph, contourStart + control2Index, scale),
                    Point(glyph, contourStart + endIndex, scale));
                step += 3;
                remaining -= 3;
            }
            else
            {
                return false;
            }
        }

        builder.Close();
        return true;
    }

    private static Vector2 Point(FreeTypeNativeAbi.GlyphData glyph, int index, float scale)
    {
        FreeTypeNativeAbi.FreeTypePoint point = FreeTypeNativeAbi.ReadOutlinePoint(glyph, index);
        return new Vector2(point.X * scale, -point.Y * scale);
    }

    private static uint GetLoadFlags(DrawingFontHintingMode hinting) => hinting switch
    {
        DrawingFontHintingMode.None => FreeTypeNativeAbi.LoadNoHinting,
        DrawingFontHintingMode.Light => FreeTypeNativeAbi.LoadTargetLight,
        DrawingFontHintingMode.Normal => FreeTypeNativeAbi.LoadDefault,
        DrawingFontHintingMode.Full => FreeTypeNativeAbi.LoadForceAutohint,
        _ => FreeTypeNativeAbi.LoadDefault
    };

    private static bool IsSupportedPixelFormat(DrawingPixelFormat pixelFormat) =>
        pixelFormat is DrawingPixelFormat.Rgba8Unorm or DrawingPixelFormat.Rgba8UnormSrgb or
            DrawingPixelFormat.Bgra8Unorm or DrawingPixelFormat.A8Unorm;

    private static bool IsCoveragePixelMode(byte pixelMode) =>
        pixelMode is FreeTypeNativeAbi.PixelModeGray or FreeTypeNativeAbi.PixelModeMono or
            FreeTypeNativeAbi.PixelModeGray2 or FreeTypeNativeAbi.PixelModeGray4;

    private static void ValidateFontSize(float fontSize)
    {
        if (!float.IsFinite(fontSize) || fontSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        }
    }

    private static float FromFixed(long coordinate) => coordinate / 65536f;

    private static string FormatTag(uint tag) => new([
        (char)(tag >> 24),
        (char)((tag >> 16) & 0xff),
        (char)((tag >> 8) & 0xff),
        (char)(tag & 0xff)
    ]);

    private static byte[] ReadStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The font stream must be readable.", nameof(stream));
        }

        using MemoryStream data = new();
        stream.CopyTo(data);
        return data.ToArray();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _variation?.Dispose();
            _face.Dispose();
            _library.Dispose();
        }
    }

    private readonly record struct ColorLayerBitmap(
        byte[] Coverage,
        int Width,
        int Height,
        int Left,
        int Top,
        byte Red,
        byte Green,
        byte Blue,
        byte Alpha);
}
