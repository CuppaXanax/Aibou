namespace Aibou.Plugin.FreeType.Native;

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
