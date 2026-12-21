using System.Diagnostics.CodeAnalysis;

namespace Aibou.Plugin.FreeType.Native;

[SuppressMessage("Performance", "CA1812", Justification = "The internal face layer consumes this factory in the follow-up implementation.")]
internal sealed class FreeTypeNativeLibrary : IDisposable
{
    private readonly FreeTypeNativeLibraryHandle _handle = FreeTypeNativeLibraryHandle.Create();

    internal FreeTypeNativeFace OpenMemoryFace(ReadOnlySpan<byte> fontData, long faceIndex = 0)
    {
        byte[] ownedFontData = fontData.ToArray();
        return new FreeTypeNativeFace(
            _handle,
            FreeTypeNativeFaceHandle.Create(_handle, ownedFontData, faceIndex));
    }

    public void Dispose() => _handle.Dispose();
}
