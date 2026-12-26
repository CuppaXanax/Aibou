namespace Aibou.Rendering;

/// <summary>RGB primary sets understood by physical image transforms.</summary>
public enum PhysicalColorPrimaries : byte
{
    /// <summary>Rec.709 / sRGB primaries with a D65 white point.</summary>
    Rec709 = 0,
    /// <summary>Display-P3 primaries with a D65 white point.</summary>
    DisplayP3 = 1,
    /// <summary>Rec.2020 primaries with a D65 white point.</summary>
    Rec2020 = 2,
    /// <summary>ACEScg AP1 primaries with a D60 white point.</summary>
    AcesCg = 3
}
