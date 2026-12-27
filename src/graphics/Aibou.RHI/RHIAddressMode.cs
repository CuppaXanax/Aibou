namespace Aibou.RHI;

/// <summary>Specifies the texture address mode of a GPU sampler.</summary>
public enum RHIAddressMode
{
    /// <summary>Repeat coordinates outside the unit interval.</summary>
    Wrap,
    /// <summary>Clamp coordinates to the texture border.</summary>
    Clamp,
    /// <summary>Repeat the texture with every other tile reflected.</summary>
    Mirror
}
