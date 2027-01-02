# ADR-0040: Render an Avalonia tool through Aibou

## Status

Implemented for the ShaderToy foundation gate. Extends
[ADR-0023](ADR-0023-ui-surfaces-and-editor-viewports.md), not the headless game UI plug-in.

## Decision

Use Avalonia's actual Win32, X11 and browser windowing, dispatcher, input and composition services.
Select their software *windowing modes* to avoid platform GL or composition devices. Never acquire a
software framebuffer. Bind `IPlatformRenderInterface` and `IFontManagerImpl` instead. HarfBuzz shapes
the application's bundled TrueType font; Aibou draws the positioned glyphs from its MSDF atlas.

Keep the unstable interfaces in `tools/Aibou.Avalonia.Rhi`. It references Drawing.Gpu, Avalonia and
HarfBuzz, not ShaderToy, a specific RHI driver, Rendering or World. ShaderToy.Shared consumes that
adapter, the shader generator, Inter, Fluent and AvaloniaEdit. Only the executable heads choose drivers:
Windows → D3D12 or Vulkan, Linux → Vulkan, Web → WebGpu. These edges are tested separately from the
`src` graph in `AssemblyLayeringGuardrailTests`.

X11 and Browser normally depend on Avalonia.Skia. Download the exact host packages without resolving
their dependency graphs; reference the host assemblies and explicitly select their required services.
`UseBrowser` itself calls `UseSkia` unconditionally. With 12.2.2 we can pre-register its runtime and
windowing initializers before `StartBrowserAppAsync`. This requires two non-public types, so disable
browser trimming and revalidate these hooks, the native link inputs and the runtime module inventory
on any upgrade. The browser's input element overlays a single WebGPU presentation canvas; no Avalonia
2D context presents UI pixels.

## Frame and ownership contract

The outer application owns the dispatcher, device, pipeline, presenter and window. On the UI thread,
Avalonia's direct renderer writes a retained display list. An `ICustomDrawOperation` marks the
viewport at its actual transform and clip. Split the UI there into two GPU textures; the upper one
contains any overlapping overlay popup. A UI invalidation records the complete pair again, since
the split point can move. Animation alone draws the generated shader into a third texture and
replays the three-image composition to the current swapchain buffer. There is no CPU pixel transfer,
shared handle, second swapchain or child window.

Three in-flight frames with up to three canvas submissions each require nine independent upload pairs.
Image barriers may end a render pass, so Drawing.Gpu rebinds the destination and restores its scissor
before sampling another drawing target. Resizing waits for GPU retirement before releasing targets.
Canvas backing size changes at the RHI configure boundary, not asynchronously in a DOM observer.

## Limits

One window, one axis-aligned viewport, rectangular clips, solid brushes, a single bundled face and
the editor's basic geometry are the current contract. Not a general-purpose replacement for all
Avalonia drawing features: bitmap codecs, masks, arbitrary clips, shadows, complex pen styles,
fallback fonts and offscreen Avalonia layers are not implemented. Do not introduce a hidden Skia or
CPU fallback for them. Full device recreation after loss and broader UI validation remain open.
See the [runbook](../../tools/Aibou.ShaderToy/README.md).
