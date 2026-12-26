# Hybrid reflections

Set `RendererOptions.EnableHybridReflections = true` before startup. This replaces the standalone SSR and ray-traced reflection passes; it does not change their defaults. Use `SsrIntensity` for the single HDR blend, `SsrMaxDistance` and `SsrThickness` for screen tracing, and `RtShadowBias` and `RtShadowMaxDistance` for the ray origin and query range. Multisampling is not supported.

On bindless SM 6.6 D3D12 and Vulkan the opaque pass packs evaluated material roughness into the normal length. The trace reads stable HDR before outlines, transparent geometry and atmosphere. It fades screen hits near screen edges, depth mismatches and the march limit. Roughness fades screen detail out by 0.55 and ray detail by 0.75. Inline closest hits use a **base color plus emissive factor approximation**, not a second material evaluation, texture lookup or shadow ray. Only geometry in the renderer's TLAS participates. Set `HybridReflectionRayQueries = false` to force the same fallback used without ray queries. On non-bindless, lower shader tiers or WGSL the renderer uses standalone SSR only.

```csharp
renderer.Scene.ReflectionProbes.Add(new Aibou.Rendering.Lighting.ReflectionProbe(
    Center: new Vector3(0, 1, 0), Radius: 6,
    Upper: new Vector3(1.4f, 1.1f, 0.8f), Lower: new Vector3(0.1f, 0.08f, 0.05f)));
```

Up to 16 scene-relative spherical probes supply authored linear HDR hemisphere colors, not captured cubemaps. The outer quarter of the radius fades to neighboring probes or the analytic sky/ground fallback (black if sky is disabled). World-origin shifts move the probe centers. The resolve uses roughness-dependent 3×3 filtering, motion reprojection, neighborhood clipping, and depth, normal and roughness rejection. Call `Scene.ResetMotionHistory()` for cuts. Two per-view RGBA16F history pairs and one transient RGBA16F trace are allocated at render resolution.

`HybridReflectionGpuTests.MirrorTracksCardBeyondScreenThenReturnsToLocalProbe` checks HDR patches on both native backends with queries disabled and requested. Set `AIBOU_CREATIVE_CAPTURES` to a directory to save `hybrid-reflections-{backend}.png`. `VulkanRayQueryCompilationTests.HybridReflectionVariantsCompileOffline` checks both permutations without opening a graphics device.
