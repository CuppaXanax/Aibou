# Typography

`Aibou.Drawing` keeps its default `BasicDrawingTextShaper` portable and free of
native dependencies. Applications that need OpenType substitutions and
positioning can reference the optional `Aibou.Plugin.HarfBuzz` project and set
`UiSurfaceHost.TextShaper` to a `HarfBuzzDrawingTextShaper` instance:

```csharp
using Aibou.Plugin.HarfBuzz;

using var textShaper = new HarfBuzzDrawingTextShaper();
uiHost.TextShaper = textShaper;
```

The optional shaper consumes any `IDrawingOpenTypeFontFace`, including
`TrueTypeFontFace` and the optional `FreeTypeFontFace`, or a fallback chain of
OpenType faces. It preserves UTF-16 cluster and line geometry and uses HarfBuzz
for OpenType shaping. Managed Unicode algorithms from OneFont resolve
paragraph-level UAX #9 embedding levels and UAX #14 line-break opportunities
(Unicode 17); they have no native dependency and work on browser and AOT
targets. Its package includes HarfBuzz native assets for Windows, Linux, macOS,
and WebAssembly. Applications that do not reference the plugin do not load
either dependency.

`Aibou.Plugin.FreeType` is a separate optional FreeType backend. Its public
`FreeTypeFontFace` implements the OpenType, kerning, variation, and raster-face
contracts from `Aibou.Drawing`; the internal binding owns memory-face pins,
collection indices, native library/face/variation lifetimes, glyph metrics,
TrueType and CFF outlines, bitmap strikes, hinted grayscale output, and BGRA
bitmap data. Windows x64/ARM64 and Linux x64
are supplied by FreeTypeSharp's redistributable native assets; Linux ARM64 uses
the system FreeType shared library. FreeTypeSharp 3.1.0 pins its native source
to [FreeTypeSharp commit `a628eb1`](https://github.com/ryancheung/FreeTypeSharp/commit/a628eb1028605703254c469d41a6d28c25442912);
the associated FreeType `csharp-patch` commit `7d3c6bb` changes `FT_Long` and
`FT_Pos` to `__int64` under `_WIN64`.
Consequently, this binding uses 64-bit long fields for Windows x64/ARM64 despite
the standard Windows `long` being 32-bit, and 32-bit fields for 32-bit targets.
The native regression fixture checks exact 1000-unit em size and unscaled glyph
metrics. Linux loading prefers the bundled native asset and falls back to the
system soname `libfreetype.so.6`, including hosts without an unversioned
development symlink.

Construct a face from font bytes or a readable stream; collection faces use the
zero-based face index. The face copies and retains its input bytes for both
FreeType and optional HarfBuzz shaping:

```csharp
using Aibou.Drawing;
using Aibou.Plugin.FreeType;

using var face = new FreeTypeFontFace(fontBytes, faceIndex: 0);
if (face.TryGetGlyphId('A', out uint glyphId))
{
    DrawingGlyphMetrics metrics = face.GetGlyphMetrics(glyphId, 20);
    var variant = new DrawingGlyphCacheVariant(
        DrawingFontHintingMode.Normal,
        DrawingPixelFormat.A8Unorm);
    if (face.TryRasterizeGlyph(glyphId, 20, variant, out DrawingGlyphRaster raster))
    {
        Console.WriteLine($"{metrics.Advance}: {raster.Info.Width}");
    }
}
```

`VariationAxes` exposes each four-byte axis tag and its design-space range.
Supply matching `DrawingFontVariation` tags through `DrawingTextStyle.Variations`
so HarfBuzz shaping and FreeType metrics, outlines, and rasters use the same
coordinates. FreeType operations apply the requested coordinates atomically
and return the native face to its defaults; `ResetVariations()` also explicitly
restores defaults. Native operations on a face are serialized, and returned
raster memory is independently owned. Bitmap-only faces select the nearest
strike and scale its pixels, bearings, and metrics to the requested ppem.
Grayscale coverage supports A8 and
four-channel output; color glyphs include FreeType BGRA strikes and COLR v0
palette layers. `IDrawingColorGlyphFontFace.IsColorGlyph(glyphId)` distinguishes
intrinsic color glyphs from grayscale glyphs in mixed-color fonts; repeated
classification is cached. `PremultipliedColor` is advertised only for color
faces or after a color glyph is confirmed.

Browser-WASM consumers receive statically linked archives through both the
plugin's project build and its NuGet `buildTransitive` targets; see
`scripts/build-freetype-wasm.ps1`. The browser archives use FreeType 2.15.0,
libpng 1.6.58, and zlib 1.3.2, and the package includes their license texts.
PNG-compressed color bitmap strikes can therefore be decoded. BGRA data is
exposed when FreeType's enabled loaders provide it.

Publish a project-reference consumer with the Mono WebAssembly linker enabled.
Run the published bundle in Node with a local font containing an outline for
`A`. This exercises the linked runtime, not just the generated import table.

```powershell
dotnet publish tests\Aibou.Plugin.FreeType.NativeSmoke\Aibou.Plugin.FreeType.NativeSmoke.csproj `
    -r browser-wasm -c Release --self-contained true `
    -p:PublishAot=false -p:UseMonoRuntime=true -p:WasmBuildNative=true
node tests\Aibou.Plugin.FreeType.NativeSmoke\bin\Release\net11.0\publish\wwwroot\main.mjs `
    (Join-Path ([Environment]::GetFolderPath('Fonts')) 'segoeui.ttf')
```

The HarfBuzz plugin applies UAX #9 line reordering to the resolved paragraph
levels and UAX #9 L1 whitespace resets per wrapped line. It uses UAX #14
mandatory and allowed break opportunities rather than character-class
heuristics. The plugin also requires OpenType font bytes, so bitmap/vector-only
faces are unsupported by it.

## Retained GPU text

For a fixed-size label, use a raster-capable face and leave `MsdfGenerator`
unset for hinted coverage. For zoomable solid text, opt into distance fields
once on the drawing device. Intrinsic color glyphs still take priority.

```csharp
gpu.MsdfGenerator = DrawingMsdfGenerator.Generate;
var label = new DrawingDisplayListBuilder()
    .DrawGlyphRun(run, origin, DrawingBrush.Solid(DrawingColor.White))
    .Build();

// Inside each frame, between the graphics device's BeginFrame and EndFrame:
gpu.DrawDisplayList(target, label);
```

`GpuDrawingDevice.DrawDisplayList` reuses private recording storage and submits
its own command list. Reuse the shaped run, brush and list rather than rebuilding
them every frame. Initial glyph uploads, new variations and atlas misses can
allocate. The warmed WARP regression includes frame acquisition and submission.
Ordinary `BeginDraw` still creates a canvas. Caller-owned command lists use
outlines because their submission lifetime is unknown; image and gradient
paints also use outlines to preserve per-pixel shading.

## Choosing fonts

Reference `Aibou.Drawing.Fonts` for desktop discovery or content-backed
fallback. On Windows and Linux, call `DrawingSystemFontCatalog.Discover()`
at setup time, choose a family, and call `OpenFace()` on the result. Keep the
face alive while it is used. Discovery can return no fonts on a minimal host,
so ship a primary face that covers your default language.

For a browser app, map inclusive code-point ranges to **prebuilt** TrueType
subsets. Given an `IContentProvider` named `content`, a `TrueTypeFontFace`
named `primary`, and a `UiText` named `label`:

```csharp
using Aibou.Drawing.Fonts;

using var fonts = new ContentFontFallbackLoader(content,
    [new DrawingFontUnicodeSubset(0x4E00, 0x9FFF, "fonts/han.ttf")]);
label.FontFace = await fonts.LoadFallbackChainAsync([primary], label.Text.AsMemory());
```

Keep `fonts` alive for the lifetime of the resulting chain. Load a new chain
when the localized content needs different ranges, not on every frame. The
loader shares reads by URI; it does not download or subset a system font.
Set `FlowDirection` on the UI container for layout and use a bidi-aware shaper
for mixed-direction text. Do not reverse the source string.
