namespace Aibou.Content.Assets;

/// <summary>Clamped linear mapping from angle magnitude to gaze output.</summary>
public readonly record struct AvatarRangeMap(float InputMaxDegrees, float OutputScale);
