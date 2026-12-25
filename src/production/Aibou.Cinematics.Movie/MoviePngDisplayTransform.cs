namespace Aibou.Cinematics.Movie;

/// <summary>Transforms one accumulated PNG frame in linear-light, straight-alpha RGBA form.</summary>
/// <remarks>The callback must be deterministic for the supplied stable fingerprint and must not retain the span.</remarks>
public delegate void MoviePngDisplayTransform(Span<float> linearStraightAlphaRgba, int width, int height);
