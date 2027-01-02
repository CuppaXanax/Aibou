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
before sampling another drawing target. Swapchain changes synchronise with the device. A viewport-only
resize replaces the texture without waiting; native backends defer resource release against frame fences.
Canvas backing size changes at the RHI configure boundary, not asynchronously in a DOM observer.
The playback clock is a small retained annotation between the viewport and the upper UI layer.
Changing a text label every second would otherwise replay both UI recordings, including the editor.

The adapter records isolated opacity groups and draws alpha masks with destination-in blending.
Rounded, geometry and region clips use the same mask path. Inset and outer shadows use two separable
Gaussian passes and destination-in/out. Bitmap upload converts straight or premultiplied BGRA/RGBA
to premultiplied RGBA once. CPU pixels are used for codecs, explicit locks and explicit captures,
never as a fallback renderer for the viewport. Font selection and glyph outlines use the same
application-provided TrueType faces for layout, rendering and fallback.

`Aibou.ShaderToy.Compiler` depends on Roslyn and the generator, not on the application or the GPU.
Its structured output includes the exact generator contract and per-entry artifacts. It embeds
reference metadata for browser translation, and uses explicit portable asset IDs. The UI owns
one replaceable pending edit and publishes only the newest revision, after all pipeline creation
succeeds. Browser validation uses WebGPU's asynchronous pipeline warmup API.

The Web build runs `Aibou.ShaderToy.Bake` on the host against the embedded gallery. It stores
generator results keyed by exact source text, not filenames or document metadata. This avoids
running Roslyn on the critical path for unchanged documents without authorizing stale output
for edits. A separate Aurora artifact lets the app draw the generated fullscreen pass on the
same WebGPU device and canvas while .NET starts. The managed surface takes over at its first
configuration; no second device or renderer is needed. Quarantine suppresses this early pass.
The local compiler worker warms up independently and remains the authority for new source. It
also owns the browser debounce timer, so a busy UI paint cannot delay dispatch to Roslyn.

Only the two desktop heads reference `Microsoft.CodeAnalysis.CSharp.Features`; they inject the
workspace completion service. The browser uses semantic-model lookup with the same editor context.
Feedback is double-buffered RGBA16F, separate from the RGBA8 preview. A paused parameter redraw
samples the current history without writing or swapping it.

## Limits

One window and one axis-aligned viewport. Keep the live split outside a non-rectangular mask or isolated
opacity group: those operations are supported within each UI recording, not across the live split.
The bundled faces do not cover every script. RGBA8888 and BGRA8888 are the native bitmap formats.
WebGPU does not expose synchronous GPU bitmap readback; the browser viewport PNG command uses async
buffer mapping instead. Unsupported brushes (including conic and displaced radial gradients) are
logged and rendered in magenta. Browser device loss reloads the page in quarantine mode. Native
loss notifications recreate the device. Both use a safe built-in colour rather than replaying the
suspect program; injected loss after idle does not prove a driver reset can always be recovered.
See the [runbook](../../tools/Aibou.ShaderToy/README.md).
