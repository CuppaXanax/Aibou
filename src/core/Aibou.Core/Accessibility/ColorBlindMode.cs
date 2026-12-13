namespace Aibou.Core.Accessibility;

/// <summary>
/// Specifies the color-vision deficiency correction or simulation mode applied during post-processing.
/// </summary>
public enum ColorBlindMode : byte
{
    /// <summary>
    /// No color-vision filter is applied; output remains unmodified.
    /// </summary>
    None = 0,

    /// <summary>
    /// Applies Daltonization correction for protanopia (L-cone deficiency).
    /// </summary>
    ProtanopiaCorrection = 1,

    /// <summary>
    /// Applies Daltonization correction for deuteranopia (M-cone deficiency).
    /// </summary>
    DeuteranopiaCorrection = 2,

    /// <summary>
    /// Applies Daltonization correction for tritanopia (S-cone deficiency).
    /// </summary>
    TritanopiaCorrection = 3,

    /// <summary>
    /// Simulates protanopia (L-cone deficiency) for visual accessibility verification.
    /// </summary>
    ProtanopiaSimulation = 4,

    /// <summary>
    /// Simulates deuteranopia (M-cone deficiency) for visual accessibility verification.
    /// </summary>
    DeuteranopiaSimulation = 5,

    /// <summary>
    /// Simulates tritanopia (S-cone deficiency) for visual accessibility verification.
    /// </summary>
    TritanopiaSimulation = 6
}
