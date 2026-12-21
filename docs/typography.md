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

The optional shaper consumes a `TrueTypeFontFace` or a fallback chain of
TrueType faces, preserves UTF-16 cluster and line geometry, and uses HarfBuzz
for OpenType shaping. Managed Unicode algorithms from OneFont resolve
paragraph-level UAX #9 embedding levels and UAX #14 line-break opportunities
(Unicode 17); they have no native dependency and work on browser and AOT
targets. Its package includes HarfBuzz native assets for Windows, Linux, macOS,
and WebAssembly. Applications that do not reference the plugin do not load
either dependency.

The plugin applies UAX #9 line reordering to the resolved paragraph levels and
UAX #9 L1 whitespace resets per wrapped line. It uses UAX #14 mandatory and
allowed break opportunities rather than character-class heuristics. The plugin
also requires font bytes, so bitmap/vector-only faces are unsupported by it;
`TrueTypeFontFace` currently parses glyf/loca outline fonts rather than CFF
outlines. Font lookup, subsetting, and font asset discovery remain application
responsibilities.
