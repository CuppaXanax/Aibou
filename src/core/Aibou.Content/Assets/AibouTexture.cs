using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>CPU-side texture asset storing tightly packed RGBA8 pixels and mip-generation color and alpha policies.</summary>
public sealed class AibouTexture
{
    /// <summary>Gets or sets the texture's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the image width in pixels.</summary>
    public uint Width { get; init; }
    /// <summary>Gets or sets the image height in pixels.</summary>
    public uint Height { get; init; }
    /// <summary>Gets or sets the tightly packed red, green, blue, alpha pixel bytes.</summary>
    public byte[] RgbaPixels { get; init; } = [];
    /// <summary>Gets the texture's cooked storage format.</summary>
    public AibouTextureFormat Format { get; init; } = AibouTextureFormat.Rgba8Srgb;
    /// <summary>Gets the tightly packed cooked mip chain, or an empty array for an authoring RGBA texture.</summary>
    public AibouTextureMip[] MipLevels { get; init; } = [];
    /// <summary>Whether color channels use sRGB encoding rather than linear data values.</summary>
    public bool IsSrgb { get; set; } = true;
    /// <summary>Whether the renderer generates a complete mip chain for this texture.</summary>
    public bool GenerateMips { get; set; } = true;
    /// <summary>Alpha-test threshold used when preserving coverage in generated mips.</summary>
    public float AlphaCoverageCutoff { get; set; } = 0.5f;
    /// <summary>Whether generated alpha mips retain the base level's alpha-test coverage.</summary>
    public bool PreserveAlphaCoverage { get; set; } = true;
    /// <summary>Gets the estimated bytes.</summary>
    public long EstimatedBytes => MipLevels.Length == 0
        ? RgbaPixels.LongLength
        : MipLevels.Sum(static mip => (long)mip.Data.Length);
}
