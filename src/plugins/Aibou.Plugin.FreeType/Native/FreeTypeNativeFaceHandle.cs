using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Aibou.Plugin.FreeType.Native;

internal sealed unsafe class FreeTypeNativeFaceHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private GCHandle _fontData;
    private bool _libraryReference;

    private FreeTypeNativeFaceHandle(
        IntPtr handle,
        FreeTypeNativeLibraryHandle library,
        GCHandle fontData,
        bool libraryReference)
        : base(ownsHandle: true)
    {
        SetHandle(handle);
        Library = library;
        _fontData = fontData;
        _libraryReference = libraryReference;
    }

    internal FreeTypeNativeLibraryHandle Library { get; }

    internal static FreeTypeNativeFaceHandle Create(
        FreeTypeNativeLibraryHandle library,
        byte[] fontData,
        long faceIndex)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        if (fontData.Length == 0)
        {
            throw new ArgumentException("Font data must not be empty.", nameof(fontData));
        }

        if (faceIndex < 0 || (FreeTypeNativeAbi.Uses32BitLong && faceIndex > int.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(faceIndex));
        }

        if (FreeTypeNativeAbi.Uses32BitLong && fontData.Length > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(fontData), "FreeType's browser-WASM FT_Long file size is 32-bit.");
        }

        GCHandle pin = GCHandle.Alloc(fontData, GCHandleType.Pinned);
        bool libraryReference = false;
        IntPtr face = IntPtr.Zero;
        try
        {
            library.DangerousAddRef(ref libraryReference);
            int error = FreeTypeNativeApi.NewMemoryFace(
                library.DangerousGetHandle(),
                (byte*)pin.AddrOfPinnedObject(),
                (nint)fontData.Length,
                (nint)faceIndex,
                &face);
            if (error != 0 || face == IntPtr.Zero)
            {
                throw new FreeTypeNativeException(error, "memory face creation");
            }

            FreeTypeNativeFaceHandle result = new(face, library, pin, libraryReference);
            face = IntPtr.Zero;
            pin = default;
            libraryReference = false;
            return result;
        }
        finally
        {
            if (face != IntPtr.Zero)
            {
                _ = FreeTypeNativeApi.DoneFace(face);
            }
            if (pin.IsAllocated)
            {
                pin.Free();
            }
            if (libraryReference)
            {
                library.DangerousRelease();
            }
        }
    }

    protected override bool ReleaseHandle()
    {
        bool released = FreeTypeNativeApi.DoneFace(handle) == 0;
        if (_fontData.IsAllocated)
        {
            _fontData.Free();
        }
        if (_libraryReference)
        {
            _libraryReference = false;
            Library.DangerousRelease();
        }

        return released;
    }
}
