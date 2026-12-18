namespace Aibou.Content.Assets;

/// <summary>One tightly packed mip level of a cooked texture.</summary>
public sealed class AibouTextureMip
{
    /// <summary>Gets the mip width in texels.</summary>
    public uint Width { get; init; }
    /// <summary>Gets the mip height in texels.</summary>
    public uint Height { get; init; }
    /// <summary>Gets the encoded texel or compressed block bytes.</summary>
    public byte[] Data { get; init; } = [];
}
