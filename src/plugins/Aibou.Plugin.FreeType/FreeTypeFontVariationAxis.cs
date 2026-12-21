namespace Aibou.Plugin.FreeType;

/// <summary>Variation-axis metadata discovered from a FreeType font face.</summary>
public readonly struct FreeTypeFontVariationAxis
{
    /// <summary>Creates an empty axis value.</summary>
    public FreeTypeFontVariationAxis()
    {
        Tag = 0;
        Name = string.Empty;
        Minimum = 0;
        Default = 0;
        Maximum = 0;
    }

    /// <summary>Creates variation-axis metadata.</summary>
    public FreeTypeFontVariationAxis(uint tag, string name, float minimum, float defaultValue, float maximum)
    {
        Tag = tag;
        Name = name;
        Minimum = minimum;
        Default = defaultValue;
        Maximum = maximum;
    }

    /// <summary>Gets the four-byte OpenType axis tag in big-endian order.</summary>
    public uint Tag { get; }
    /// <summary>Gets the human-readable axis name supplied by the font.</summary>
    public string Name { get; }
    /// <summary>Gets the minimum design-space coordinate.</summary>
    public float Minimum { get; }
    /// <summary>Gets the default design-space coordinate.</summary>
    public float Default { get; }
    /// <summary>Gets the maximum design-space coordinate.</summary>
    public float Maximum { get; }
}
