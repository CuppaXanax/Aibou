namespace Aibou.Rendering;

/// <summary>
/// Specifies the operator that maps scene-referred HDR radiance to display-referred color in the post-process pass.
/// </summary>
public enum TonemapMode : uint
{
    /// <summary>
    /// Fitted ACES filmic curve applied per channel. Bright saturated colors shift toward white.
    /// </summary>
    Aces = 0,

    /// <summary>
    /// AgX log-encoded sigmoid applied in an inset working space. Preserves hue and desaturates smoothly toward white
    /// over a wide dynamic range of approximately 16.5 stops.
    /// </summary>
    AgX = 1,

    /// <summary>
    /// Hue-preserving shoulder applied to the brightest channel followed by a saturation boost, intended for
    /// non-photorealistic, illustrated, or cel-shaded content where flat colors must stay vivid.
    /// </summary>
    NprGraphic = 2,

    /// <summary>
    /// No tone mapping curve is applied; colors are clamped to [0, 1] without hue or contrast shifts.
    /// </summary>
    None = 3,

    /// <summary>UE-style parametric filmic curve with configurable toe, shoulder, and grading.</summary>
    FilmicParametric = 4
}
