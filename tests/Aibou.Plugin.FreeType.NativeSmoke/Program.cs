using Aibou.Drawing;
using Aibou.Plugin.FreeType;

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

using FreeTypeFontFace face = new(File.ReadAllBytes(fontPath));
if (!face.TryGetGlyphId('A', out uint glyphIndex) || face.UnitsPerEm <= 0)
{
    return 3;
}

DrawingPathBuilder outline = new();
if (!face.TryGetGlyphOutline(glyphIndex, 20, outline) || outline.Build().Verbs.IsEmpty)
{
    return 4;
}

return face.TryRasterizeGlyph(
    glyphIndex,
    20,
    new DrawingGlyphCacheVariant(DrawingFontHintingMode.Normal),
    out DrawingGlyphRaster raster) &&
    raster.Info.Width > 0 && raster.Info.Height > 0
    ? 0
    : 5;
