# Variable-influence mesh skinning

glTF/VRM import retains the four inline influences in `AibouVertex` and stores
only additional influences in `AibouMesh.SkinInfluences` with per-vertex
`SkinInfluenceRanges`. This keeps the common vertex ABI at 104 bytes. Vertices
with four or fewer weights do not allocate the auxiliary streams; meshes that
use a fifth through eighth influence add packed 8-byte influence records and
one 8-byte range per vertex.

The importer reads matching `JOINTS_n` / `WEIGHTS_n` sets, removes zero or
non-finite weights, sorts by descending weight only when reduction is needed,
and normalizes retained weights. `GltfSkinningOptions.MaximumInfluences` is 4
or 8 (default 8). `KeepLargestWeights` reports lossy reductions in the
per-import result returned by `ImportModelWithDiagnosticsAsync`; each
diagnostic includes the affected mesh, reduced vertex count, maximum discarded
weight, and total discarded weight (both measured as normalized portions of
each vertex's original total). Diagnostics are isolated per import, including
concurrent imports. The content cooker prints these reductions as
`AIBOU2001` warnings and retains them in the incremental manifest so cache hits
remain visible. Set `ReductionPolicy` to `Reject` to fail import instead of
reducing.

Cooked mesh and model-package records append a tagged skin-influence extension.
Readers continue to accept older records without that extension. The CPU
reference evaluator (`AibouSkinning.EvaluatePosition`) and built-in renderer
paths consume both inline and packed weights, including current and previous
palettes. The optional compute skin cache pre-deforms the same data; when it is
disabled or unavailable, built-in vertex-shader skinning remains the fallback.
Both renderer paths bind a shared zero stream for legacy or unskinned assets.
The auxiliary stream uses logical SRV slot 17 (t5): D3D12 maps it to root
parameter 13, WebGPU to group 0 binding 8, and Vulkan to set 0 binding 21.
These backend mappings avoid collisions with existing lighting resources.

PMX import remains unchanged: PMX deformation types continue to be reduced to
the four inline runtime influences by the existing PMX importer policy.
