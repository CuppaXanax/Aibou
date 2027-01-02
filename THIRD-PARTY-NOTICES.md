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
| StbImageSharp | 2.30.15 | MIT or public domain | Aibou.Content, Aibou.Avalonia.Rhi | https://github.com/StbSharp/StbImageSharp |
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

## ShaderToy fonts

ShaderToy redistributes [JetBrains Mono 2.304](https://github.com/JetBrains/JetBrainsMono/blob/v2.304/OFL.txt)
(Copyright 2020 The JetBrains Mono Project Authors) and [Inter](https://github.com/rsms/inter/blob/master/LICENSE.txt)
(Copyright 2016 The Inter Project Authors). Both use the [SIL Open Font License 1.1](https://openfontlicense.org/open-font-license-official-text/).
The Murml.Fonts.JetBrainsMono 1.11.1 package wrapper is MIT, Copyright (c) 2025 murml.com.

### SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007

PREAMBLE

The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS

"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS

Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION

This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER

THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.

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
