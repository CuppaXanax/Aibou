namespace Aibou.Rendering;

/// <summary>Serializable description of tagged RGB image data.</summary>
public sealed class PhysicalColorEncoding
{
    /// <summary>RGB primaries and white point.</summary>
    public PhysicalColorPrimaries Primaries { get; init; } = PhysicalColorPrimaries.Rec709;
    /// <summary>Transfer function used by the stored RGB values.</summary>
    public PhysicalTransferFunction TransferFunction { get; init; } = PhysicalTransferFunction.Linear;
    /// <summary>Reference white in cd/m² for relative linear values and HLG, or the scene white for PQ.</summary>
    public float ReferenceWhiteNits { get; init; } = 100f;

    /// <summary>Un-tagged renderer input convention: linear Rec.709, D65, relative to 100 cd/m².</summary>
    public static PhysicalColorEncoding SceneLinearRec709 { get; } = new();
    /// <summary>Standard output tagging for SDR PNG and display-referred Rec.709.</summary>
    public static PhysicalColorEncoding SrgbDisplay { get; } = new()
    {
        TransferFunction = PhysicalTransferFunction.Srgb
    };

    /// <summary>Validates that the encoding contains supported enum values and a finite positive reference white.</summary>
    public void Validate()
    {
        if ((byte)Primaries > (byte)PhysicalColorPrimaries.AcesCg)
        {
            throw new ArgumentOutOfRangeException(nameof(Primaries));
        }
        if ((byte)TransferFunction > (byte)PhysicalTransferFunction.Hlg)
        {
            throw new ArgumentOutOfRangeException(nameof(TransferFunction));
        }
        if (!float.IsFinite(ReferenceWhiteNits) || ReferenceWhiteNits <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(ReferenceWhiteNits));
        }
    }
}
