using System.Numerics;

namespace Aibou.Rendering;

/// <summary>A deterministic area-light surface sample and its probability density.</summary>
public readonly struct AreaLightSample
{
    /// <summary>The world-space position sampled on the emitter.</summary>
    public Vector3 Position { get; }
    /// <summary>The outward unit surface normal at the sample.</summary>
    public Vector3 Normal { get; }
    /// <summary>The sample density in inverse square metres.</summary>
    public float PdfArea { get; }
    /// <summary>The equal quadrature weight in square metres represented by this sample.</summary>
    public float SampleArea { get; }
    /// <summary>The unit width tangent; non-rectangle emitters return the zero vector.</summary>
    public Vector3 Tangent { get; }
    /// <summary>The full width of this sample's rectangular subpatch in metres; zero for other shapes.</summary>
    public float PatchWidthMeters { get; }
    /// <summary>The full height of this sample's rectangular subpatch in metres; zero for other shapes.</summary>
    public float PatchHeightMeters { get; }

    internal AreaLightSample(
        Vector3 position,
        Vector3 normal,
        float pdfArea,
        float sampleArea,
        Vector3 tangent,
        float patchWidthMeters,
        float patchHeightMeters)
    {
        Position = position;
        Normal = normal;
        PdfArea = pdfArea;
        SampleArea = sampleArea;
        Tangent = tangent;
        PatchWidthMeters = patchWidthMeters;
        PatchHeightMeters = patchHeightMeters;
    }
}
