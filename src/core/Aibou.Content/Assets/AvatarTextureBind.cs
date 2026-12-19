using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Absolute texture transform in glTF UV space.</summary>
public readonly record struct AvatarTextureBind(int MaterialIndex, Vector2 Scale, Vector2 Offset);
