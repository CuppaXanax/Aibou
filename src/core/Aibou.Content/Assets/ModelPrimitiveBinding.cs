using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Represents a mesh and material binding for a model primitive.</summary>
/// <param name="Mesh">The mesh asset handle.</param>
/// <param name="Material">The material asset handle.</param>
public readonly record struct ModelPrimitiveBinding(
    AssetHandle<AibouMesh> Mesh,
    AssetHandle<AibouMaterial> Material);
