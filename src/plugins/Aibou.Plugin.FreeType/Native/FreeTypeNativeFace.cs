namespace Aibou.Plugin.FreeType.Native;

internal sealed unsafe partial class FreeTypeNativeFace : IDisposable
{
    private readonly object _sync = new();
    private readonly FreeTypeNativeLibraryHandle _library;
    private readonly FreeTypeNativeFaceHandle _handle;
    private bool _disposed;

    internal FreeTypeNativeFace(FreeTypeNativeLibraryHandle library, FreeTypeNativeFaceHandle handle)
    {
        _library = library;
        _handle = handle;
    }

    internal object Sync => _sync;

    internal FreeTypeNativeAbi.FaceInfo GetInfo()
    {
        lock (_sync)
        {
            return FreeTypeNativeAbi.ReadFace(GetHandle());
        }
    }

    internal string? GetFamilyName()
    {
        lock (_sync)
        {
            FreeTypeNativeAbi.FaceInfo info = FreeTypeNativeAbi.ReadFace(GetHandle());
            return FreeTypeNativeAbi.ReadUtf8Name(info.FamilyNamePointer);
        }
    }

    internal string? GetStyleName()
    {
        lock (_sync)
        {
            FreeTypeNativeAbi.FaceInfo info = FreeTypeNativeAbi.ReadFace(GetHandle());
            return FreeTypeNativeAbi.ReadUtf8Name(info.StyleNamePointer);
        }
    }

    internal uint GetGlyphIndex(uint codePoint)
    {
        lock (_sync)
        {
            return FreeTypeNativeApi.GetCharIndex(GetHandle(), codePoint);
        }
    }

    internal void SetPixelSize(uint width, uint height)
    {
        lock (_sync)
        {
            int error = FreeTypeNativeApi.SetPixelSizes(GetHandle(), width, height);
            FreeTypeNativeError.ThrowIfFailed(error, "pixel size selection");
        }
    }

    internal void SetCharacterSize(nint size26Dot6)
    {
        lock (_sync)
        {
            int error = FreeTypeNativeApi.SetCharSize(GetHandle(), 0, size26Dot6, 72, 72);
            FreeTypeNativeError.ThrowIfFailed(error, "character size selection");
        }
    }

    internal void SelectBitmapStrike(int strikeIndex)
    {
        lock (_sync)
        {
            FreeTypeNativeAbi.FaceInfo info = FreeTypeNativeAbi.ReadFace(GetHandle());
            if ((uint)strikeIndex >= (uint)info.FixedSizeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(strikeIndex));
            }

            int error = FreeTypeNativeApi.SelectSize(GetHandle(), strikeIndex);
            FreeTypeNativeError.ThrowIfFailed(error, "bitmap strike selection");
        }
    }

    internal FreeTypeNativeAbi.BitmapStrikeInfo GetBitmapStrike(int strikeIndex)
    {
        lock (_sync)
        {
            FreeTypeNativeAbi.FaceInfo info = FreeTypeNativeAbi.ReadFace(GetHandle());
            if ((uint)strikeIndex >= (uint)info.FixedSizeCount)
            {
                throw new ArgumentOutOfRangeException(nameof(strikeIndex));
            }

            return FreeTypeNativeAbi.ReadBitmapStrike(info.FixedSizes, strikeIndex);
        }
    }

    internal FreeTypeNativeAbi.GlyphData LoadGlyph(uint glyphIndex, uint loadFlags = FreeTypeNativeAbi.LoadDefault, bool renderNormal = false)
    {
        lock (_sync)
        {
            IntPtr face = GetHandle();
            int error = FreeTypeNativeApi.LoadGlyph(face, glyphIndex, loadFlags);
            FreeTypeNativeError.ThrowIfFailed(error, "glyph load");

            FreeTypeNativeAbi.GlyphData glyph = FreeTypeNativeAbi.ReadGlyph(face);
            if (renderNormal && glyph.Format != FreeTypeNativeAbi.GlyphFormatBitmap)
            {
                IntPtr slot = GetGlyphSlot(face);
                error = FreeTypeNativeApi.RenderGlyph(slot, FreeTypeNativeAbi.RenderNormal);
                FreeTypeNativeError.ThrowIfFailed(error, "normal glyph rendering");
                glyph = FreeTypeNativeAbi.ReadGlyph(face);
            }

            return glyph;
        }
    }

    internal bool TryGetColorGlyphLayer(
        uint glyphIndex,
        ref FreeTypeNativeAbi.ColorLayerIterator iterator,
        out uint layerGlyphIndex,
        out uint colorIndex)
    {
        lock (_sync)
        {
            uint layer = 0;
            uint color = 0;
            bool found;
            fixed (FreeTypeNativeAbi.ColorLayerIterator* nativeIterator = &iterator)
            {
                found = FreeTypeNativeApi.GetColorGlyphLayer(
                    GetHandle(), glyphIndex, &layer, &color, nativeIterator) != 0;
            }
            layerGlyphIndex = layer;
            colorIndex = color;
            return found;
        }
    }

    internal IntPtr SelectPalette(ushort paletteIndex)
    {
        lock (_sync)
        {
            IntPtr palette = IntPtr.Zero;
            int error = FreeTypeNativeApi.SelectPalette(GetHandle(), paletteIndex, &palette);
            FreeTypeNativeError.ThrowIfFailed(error, "color palette selection");
            return palette;
        }
    }

    internal FreeTypeNativeAbi.PaletteData GetPaletteData()
    {
        lock (_sync)
        {
            FreeTypeNativeAbi.PaletteData data = default;
            int error = FreeTypeNativeApi.GetPaletteData(GetHandle(), &data);
            FreeTypeNativeError.ThrowIfFailed(error, "color palette metadata lookup");
            return data;
        }
    }

    internal void SetTransformDelta(long x, long y)
    {
        lock (_sync)
        {
            if (FreeTypeNativeAbi.Uses32BitLong)
            {
                int* delta = stackalloc int[FreeTypeNativeAbi.VectorComponentCount] { checked((int)x), checked((int)y) };
                FreeTypeNativeApi.SetTransform(GetHandle(), null, delta);
            }
            else
            {
                long* delta = stackalloc long[FreeTypeNativeAbi.VectorComponentCount] { x, y };
                FreeTypeNativeApi.SetTransform(GetHandle(), null, delta);
            }
        }
    }

    internal long GetKerning(uint leftGlyph, uint rightGlyph, bool unscaled = false)
    {
        lock (_sync)
        {
            byte* vector = stackalloc byte[2 * sizeof(long)];
            int error = FreeTypeNativeApi.GetKerning(
                GetHandle(), leftGlyph, rightGlyph,
                unscaled ? FreeTypeNativeAbi.KerningUnscaled : FreeTypeNativeAbi.LoadDefault, vector);
            FreeTypeNativeError.ThrowIfFailed(error, "kerning lookup");
            return FreeTypeNativeAbi.ReadKerningVector(vector, xComponent: true);
        }
    }

    internal FreeTypeNativeVariation? GetVariation()
    {
        lock (_sync)
        {
            IntPtr master = IntPtr.Zero;
            int error = FreeTypeNativeApi.GetMmVar(GetHandle(), &master);
            if (error == FreeTypeNativeError.InvalidArgument || error == FreeTypeNativeError.UnimplementedFeature)
            {
                return null;
            }

            FreeTypeNativeError.ThrowIfFailed(error, "variation metadata lookup");
            if (master == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                FreeTypeNativeVariationHandle createdHandle =
                    FreeTypeNativeVariationHandle.Create(master, _handle);
                master = IntPtr.Zero;
                FreeTypeNativeVariationHandle? handle = createdHandle;
                try
                {
                    FreeTypeNativeVariation variation = new(this, handle);
                    handle = null;
                    return variation;
                }
                finally
                {
                    handle?.Dispose();
                }
            }
            finally
            {
                if (master != IntPtr.Zero)
                {
                    _ = FreeTypeNativeApi.DoneMmVar(_library.DangerousGetHandle(), master);
                }
            }
        }
    }

    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed || _handle.IsClosed || _handle.IsInvalid, this);
    }

    internal IntPtr GetHandle()
    {
        ThrowIfDisposed();
        return _handle.DangerousGetHandle();
    }

    internal static IntPtr GetGlyphSlot(IntPtr face) => FreeTypeNativeAbi.GetGlyphSlot(face);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _handle.Dispose();
        }
    }
}
