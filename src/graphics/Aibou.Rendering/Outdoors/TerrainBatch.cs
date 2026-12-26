using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Outdoors;

/// <summary>A tile-local draw batch. Plant batches can have two wind morph targets.</summary>
public readonly record struct TerrainBatch(AibouMesh Mesh, AssetHandle<AibouMaterial> Material, int PlantCount);
