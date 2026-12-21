using Aibou.Plugin.FreeType.Native;

string[] candidates =
[
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
    "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    "/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf"
];
string? fontPath = candidates.FirstOrDefault(File.Exists);
if (fontPath is null)
{
    Console.Error.WriteLine("No system TrueType font fixture is installed for the native publish probe.");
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
