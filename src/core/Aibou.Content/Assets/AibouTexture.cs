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
    public bool IsSrgb { get; init; } = true;
    public long EstimatedBytes => RgbaPixels.Length;
}
