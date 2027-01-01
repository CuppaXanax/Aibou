# Third-party notices

Aibou depends on the open-source components listed below. Each component is
licensed by its authors under the license shown; the full license text ships
inside the component's own NuGet or npm package and in its upstream repository.

This file is an inventory, grouped by how each component reaches users. Update it
in the same change that adds, removes, or re-versions a dependency.

## Bundled inside Aibou packages

These binaries are copied into an Aibou `.nupkg` and therefore redistributed by
Aibou directly.

| Component | Version | License | Bundled in | Source |
| --- | --- | --- | --- | --- |
| BCnEncoder.Net | 2.1.0 | MIT OR Unlicense | Aibou.Sdk (cooker) | https://github.com/Nominom/BCnEncoder.NET |
| Microsoft.Toolkit.HighPerformance | transitive | MIT | Aibou.Sdk (cooker) | https://github.com/CommunityToolkit/WindowsCommunityToolkit |
| Concentus | 2.2.2 | BSD-3-Clause (Opus) | Aibou.Sdk (cooker) | https://github.com/lostromb/concentus |
| Concentus.Oggfile | 1.0.6 | MS-PL | Aibou.Sdk (cooker) | https://github.com/lostromb/concentus.oggfile |
| MemoryPack | 1.21.4 | MIT | Aibou.Sdk (cooker) | https://github.com/Cysharp/MemoryPack |
| NativeCompressions | 1.3.4 | MIT | Aibou.Sdk (cooker) | https://github.com/Cysharp/NativeCompressions |
| Zstandard (native `libzstd`, via NativeCompressions) | bundled | BSD-3-Clause | Aibou.Sdk (cooker) | https://github.com/facebook/zstd |
| LZ4 (native `lz4`, via NativeCompressions) | bundled | BSD-2-Clause | Aibou.Sdk (cooker) | https://github.com/lz4/lz4 |
| NVorbis | 0.10.5 | MIT | Aibou.Sdk (cooker) | https://github.com/NVorbis/NVorbis |
| StbImageSharp | 2.30.15 | MIT or public domain | Aibou.Sdk (cooker) | https://github.com/StbSharp/StbImageSharp |
| TerraFX.Interop.Windows | 10.0.26100.2 | MIT | Aibou.Sdk (cooker) | https://github.com/terrafx/terrafx.interop.windows |
| System.CommandLine | 2.0.16 | MIT | Aibou.Tool | https://github.com/dotnet/command-line-api |
| FreeType (static browser-WASM archive) | 2.15.0 | FreeType License (FTL) | Aibou.Plugin.FreeType | https://gitlab.freedesktop.org/freetype/freetype |
| libpng (static browser-WASM archive) | 1.6.58 | libpng License | Aibou.Plugin.FreeType | https://github.com/pnggroup/libpng |
| zlib (static browser-WASM archive) | 1.3.2 | zlib License | Aibou.Plugin.FreeType | https://github.com/madler/zlib |

## Runtime dependencies of Aibou libraries

Games restore these from NuGet when they reference the Aibou library named in the
last column, and the game's published output then contains them. A game that
ships these binaries carries their notice obligations.

| Component | Version | License | Referenced by | Source |
| --- | --- | --- | --- | --- |
| Concentus | 2.2.2 | BSD-3-Clause (Opus) | Aibou.Audio | https://github.com/lostromb/concentus |
| Concentus.Oggfile | 1.0.6 | MS-PL | Aibou.Audio | https://github.com/lostromb/concentus.oggfile |
| MemoryPack | 1.21.4 | MIT | Aibou.Levels | https://github.com/Cysharp/MemoryPack |
| NativeCompressions (+ native zstd, LZ4) | 1.3.4 | MIT; BSD-3-Clause; BSD-2-Clause | Aibou.Content.Compression | https://github.com/Cysharp/NativeCompressions |
| StbImageSharp | 2.30.15 | MIT or public domain | Aibou.Content | https://github.com/StbSharp/StbImageSharp |
| R3 | 1.3.0 | MIT | Aibou.UI, Aibou.Plugin.Avalonia | https://github.com/Cysharp/R3 |
| TerraFX.Interop.Windows | 10.0.26100.2 | MIT | Aibou.RHI.D3D12 | https://github.com/terrafx/terrafx.interop.windows |
| RecursiveAI.OneFont | 1.10.0 | MIT OR Apache-2.0 | Aibou.Plugin.HarfBuzz | https://github.com/recursive-ai-oss/onefont-csharp |
| Box2D.NET | 3.1.654 | MIT | Aibou.Plugin.Box2D | https://github.com/ikpil/Box2D.NET |
| DotRecast (Recast, Detour, Detour.Crowd) | 2026.3.1 | Zlib | Aibou.Plugin.DotRecast | https://github.com/ikpil/DotRecast |
| JoltPhysics | 5.3.0 | MIT | Aibou.Plugin.Jolt | https://github.com/jrouwe/JoltPhysics |
| Avalonia, Avalonia.Skia, Avalonia.Headless, Avalonia.Themes.Fluent (+ SkiaSharp, HarfBuzzSharp) | 11.2.3 | MIT (Skia: BSD-3-Clause; HarfBuzz: MIT-style) | Aibou.Plugin.Avalonia | https://github.com/AvaloniaUI/Avalonia |
| HarfBuzzSharp (+ Win32, Linux, macOS, WebAssembly native assets) | 14.2.1.1 | MIT | Aibou.Plugin.HarfBuzz | https://github.com/mono/SkiaSharp |
| FreeTypeSharp (+ FreeType 2.13.2 native assets) | 3.1.0 | MIT (FreeType: FTL) | Aibou.Plugin.FreeType | https://github.com/ryancheung/FreeTypeSharp |

## Restored at build time, not redistributed

| Component | Version | License | Used by | Source |
| --- | --- | --- | --- | --- |
| Microsoft.Direct3D.DXC | 1.10.2611.19 | See package: LICENSE-LLVM.txt (NCSA), LICENSE-MIT.txt, LICENSE-MS.txt | Aibou.Sdk shader cooking | https://github.com/microsoft/DirectXShaderCompiler |

Aibou.Sdk adds a private `PackageReference` to Microsoft's package so each
developer's restore fetches DXC directly from Microsoft under Microsoft's terms.
Aibou does not copy DXC binaries into its own packages. Override the version with
`AibouDxcPackageVersion` or point at a local compiler with `AibouDxcExecutable`.

## Development, build, and test only

These are never shipped in Aibou packages or games.

| Component | License | Used for |
| --- | --- | --- |
| Microsoft.CodeAnalysis (Roslyn) packages | MIT | Analyzers and source generators |
| Microsoft.CodeAnalysis.PublicApiAnalyzers | MIT | Public API ledgers |
| System.Composition.AttributedModel | MIT | Analyzer code fixes |
| xunit, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk | Apache-2.0; MIT | Tests |
| coverlet.collector | MIT | Test coverage |
| BenchmarkDotNet | MIT | Benchmarks |
| ZLinq | MIT | Benchmark comparisons |
| PublishWithSatoriGC and its runtime pack | MIT | Opt-in gameplay GC benchmark only |
| TypeScript | Apache-2.0 | Web bridge compilation |
| @webgpu/types | BSD-3-Clause | Web bridge type checking |

The .NET runtime and SDK (MIT) are provided by Microsoft and are not listed
individually.

## Anime Pilot

The procedural modeling, studio, anime shading and Pilot example adapt code and guide examples from https://github.com/andrewtdiz/anime-pilot. Reference artwork is not included.

MIT License

Copyright (c) 2026 Andrew DiZenzo

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
