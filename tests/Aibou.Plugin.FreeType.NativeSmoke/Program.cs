using Aibou.Plugin.FreeType.Native;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: Aibou.Plugin.FreeType.NativeSmoke <font-path>");
    return 2;
}

string fontPath = Path.GetFullPath(args[0]);
if (!File.Exists(fontPath))
{
    Console.Error.WriteLine($"Font file does not exist: {fontPath}");
    return 2;
}

using FreeTypeNativeLibrary library = new();
using FreeTypeNativeFace face = library.OpenMemoryFace(File.ReadAllBytes(fontPath));
FreeTypeNativeAbi.FaceInfo info = face.GetInfo();
uint glyphIndex = face.GetGlyphIndex('A');
if (info.GlyphCount <= 0 || info.UnitsPerEm == 0 || glyphIndex == 0)
{
    return 3;
}

face.SetPixelSize(0, 20);
FreeTypeNativeAbi.GlyphData glyph = face.LoadGlyph(
    glyphIndex, FreeTypeNativeAbi.LoadDefault, renderNormal: true);
return glyph.BitmapWidth > 0 && glyph.BitmapRows > 0 && glyph.BitmapBuffer != IntPtr.Zero
    ? 0
    : 4;
