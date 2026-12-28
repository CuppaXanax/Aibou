namespace Aibou.Rendering.Authoring;

/// <summary>Sampling policy. The default is linear repeat.</summary>
public readonly record struct MaterialSampler(bool Clamp = false, bool Point = false);
