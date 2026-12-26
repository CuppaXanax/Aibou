namespace Aibou.Rendering;

/// <summary>Transfer functions understood by physical image transforms.</summary>
public enum PhysicalTransferFunction : byte
{
    /// <summary>Linear-light values relative to the declared reference white.</summary>
    Linear = 0,
    /// <summary>Piecewise sRGB transfer function.</summary>
    Srgb = 1,
    /// <summary>SMPTE ST 2084 perceptual quantizer, with absolute 10,000-nit scaling.</summary>
    Pq = 2,
    /// <summary>ARIB STD-B67 HLG transfer function.</summary>
    Hlg = 3
}
