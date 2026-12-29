# TODO

## Shader SDK release evidence

These [ADR-0034 S6](docs/adr/ADR-0034-shader-contracts-and-packaged-execution.md#s6-remove-bypasses-and-make-the-guarantee-permanent)
checks gate release certification, not engine refactors or M1.

- [ ] **S6.3 Package CI:** Run the [installed SDK harness](tests/_packaged-sdk/README.md)
  outside the checkout. Cover direct cook, normal publish, no-build publish,
  trimmed/AOT consumers and compiler-free replay on Windows D3D12 and Vulkan,
  Linux Vulkan and browser WebGPU. Check shader-only games, referenced
  libraries and negative cases. Native Linux Vulkan evidence remains open.
- [ ] **S6.4 Release evidence:** Compare ClayFace rest, stretch/pin and look
  modes; animated material, mixed-capability compute and browser fixtures.
  Record pixel tolerances, allocations, variant counts, archive size, cook
  duration and pipeline counts. Review repeat measurements on release runners
  and enforce approved [regression budgets](tests/_release-evidence/budgets.json)
  in CI. Investigate the M5 Sprout archive (887,454 bytes versus 189,014
  proposed, unchanged variant count) and collect repeat frame timings.
  Current proposals are not approved limits.
- [ ] **ADR-0035 sustain:** Name maintenance owners for surface authoring,
  deformation, lighting integration, binding and shader delivery. Review
  the [M5 evidence](docs/adr/ADR-0035-programmable-material-surfaces.md#m5-production-exercise)
  against the release matrix, including live RSM/outline captures. Track
  the pre-existing 1,040 B/frame Vulkan host overhead separately from
  material-edit allocations.
