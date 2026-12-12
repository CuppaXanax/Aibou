using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouTexture
{
    public string Name { get; init; } = string.Empty;
    public uint Width { get; init; }
    public uint Height { get; init; }
    public byte[] RgbaPixels { get; init; } = [];
    /// <summary>Whether color channels use sRGB encoding rather than linear data values.</summary>
    public bool IsSrgb { get; set; } = true;
    /// <summary>Whether the renderer generates a complete mip chain for this texture.</summary>
    public bool GenerateMips { get; set; } = true;
    /// <summary>Alpha-test threshold used when preserving coverage in generated mips.</summary>
    public float AlphaCoverageCutoff { get; set; } = 0.5f;
    /// <summary>Whether generated alpha mips retain the base level's alpha-test coverage.</summary>
    public bool PreserveAlphaCoverage { get; set; } = true;
    public long EstimatedBytes => RgbaPixels.Length;
}
