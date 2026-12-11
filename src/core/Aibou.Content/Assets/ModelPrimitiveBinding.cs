using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public readonly record struct ModelPrimitiveBinding(
    AssetHandle<AibouMesh> Mesh,
    AssetHandle<AibouMaterial> Material);
