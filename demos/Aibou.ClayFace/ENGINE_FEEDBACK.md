# ClayFace engine feedback

- The generated C# shader helpers run unchanged for CPU picking. `Face.Bindings.SetC` sends the same 192-byte pose (including the lab controls) to the selected pipeline. The four anchor/displacement pairs are a toy design choice, not an engine root-constant limit. The backend chooses how to upload the block.
- With the bare render graph, the face pass and `UiOverlayPass` both target `BackBuffer` in `AfterViews`. Ordering the face at `-1` puts it under the HUD without the standard 3D stack.
- `--capture` measures current-thread managed allocations separately for toy update + HUD submission and `host.Tick`. Steady-state toy/HUD: 0 B/frame on both backends. In headless Release captures the host tick measured 0 B/frame on D3D12 and 1,040 B/frame on Vulkan. The HUD labels its counter `TOY` to distinguish it from backend allocation.
