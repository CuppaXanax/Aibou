using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Absolute material vector target in engine parameter space.</summary>
public readonly record struct AvatarMaterialBind(int MaterialIndex, string Parameter, Vector4 Target);
