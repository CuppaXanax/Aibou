namespace Aibou.Content.Assets;

/// <summary>MorphIndex is local to the indicated primitive.</summary>
public readonly record struct AvatarMorphBind(int PrimitiveIndex, int MorphIndex, float Weight);
