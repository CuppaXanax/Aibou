using System.Numerics;
using System.Text;

namespace Aibou.Rendering.Baking;

/// <summary>Baked 2D scene-linear irradiance lightmap with deterministic binary serialization.</summary>
public sealed class BakedLightmap
{
    /// <summary>Default file extension for packaged baked lightmaps.</summary>
    public const string DefaultExtension = ".aiblm";

    private const uint Magic = 0x4D4C4241u; // "ABLM"
    private const int FormatVersion = 1;

    private readonly Vector3[] _irradiance;
    private readonly byte[] _validMask;

    /// <summary>Creates a baked lightmap from linear RGB irradiance texels and a coverage mask.</summary>
    public BakedLightmap(int width, int height, Vector3[] irradiance, byte[] validMask)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(irradiance);
        ArgumentNullException.ThrowIfNull(validMask);
        int expected = checked(width * height);
        if (irradiance.Length != expected || validMask.Length != expected)
        {
            throw new ArgumentException("Lightmap buffers must match Width * Height.");
        }

        Width = width;
        Height = height;
        _irradiance = irradiance;
        _validMask = validMask;
    }

    /// <summary>Lightmap width in texels.</summary>
    public int Width { get; }

    /// <summary>Lightmap height in texels.</summary>
    public int Height { get; }

    /// <summary>Scene-linear RGB irradiance texels, row-major.</summary>
    public ReadOnlySpan<Vector3> Irradiance => _irradiance;

    /// <summary>Per-texel validity mask (1 = rasterized or dilated, 0 = empty).</summary>
    public ReadOnlySpan<byte> ValidMask => _validMask;

    /// <summary>
    /// Packs the baked lightmap into an RGBA16F texture buffer where RGB stores scene-linear irradiance
    /// and A stores the coverage mask (1 for valid lightmapped texels, 0 for unmapped texels).
    /// </summary>
    public void PackRgba16F(Span<Half> destination)
    {
        int expected = checked(Width * Height * 4);
        if (destination.Length < expected)
        {
            throw new ArgumentException($"Destination span requires at least {expected} Half elements.", nameof(destination));
        }

        for (int i = 0; i < _irradiance.Length; i++)
        {
            Vector3 c = _irradiance[i];
            int dst = i * 4;
            destination[dst] = (Half)Math.Clamp(float.IsFinite(c.X) ? c.X : 0f, 0f, 65504f);
            destination[dst + 1] = (Half)Math.Clamp(float.IsFinite(c.Y) ? c.Y : 0f, 0f, 65504f);
            destination[dst + 2] = (Half)Math.Clamp(float.IsFinite(c.Z) ? c.Z : 0f, 0f, 65504f);
            destination[dst + 3] = _validMask[i] != 0 ? (Half)1f : (Half)0f;
        }
    }

    /// <summary>Bilinearly samples the baked lightmap at normalized UV coordinates.</summary>
    public Vector3 SampleBilinear(Vector2 uv)
    {
        float u = Math.Clamp(uv.X, 0f, 1f) * (Width - 1);
        float v = Math.Clamp(uv.Y, 0f, 1f) * (Height - 1);
        int x0 = (int)MathF.Floor(u);
        int y0 = (int)MathF.Floor(v);
        int x1 = Math.Min(x0 + 1, Width - 1);
        int y1 = Math.Min(y0 + 1, Height - 1);
        float fx = u - x0;
        float fy = v - y0;

        Vector3 c00 = _irradiance[y0 * Width + x0];
        Vector3 c10 = _irradiance[y0 * Width + x1];
        Vector3 c01 = _irradiance[y1 * Width + x0];
        Vector3 c11 = _irradiance[y1 * Width + x1];
        return Vector3.Lerp(Vector3.Lerp(c00, c10, fx), Vector3.Lerp(c01, c11, fx), fy);
    }

    /// <summary>Serializes the baked lightmap to a binary stream.</summary>
    public void Write(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);
        writer.Write(Width);
        writer.Write(Height);
        for (int i = 0; i < _irradiance.Length; i++)
        {
            Vector3 c = _irradiance[i];
            writer.Write(c.X);
            writer.Write(c.Y);
            writer.Write(c.Z);
        }

        writer.Write(_validMask);
    }

    /// <summary>Deserializes a baked lightmap from a binary stream.</summary>
    public static BakedLightmap Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        uint magic = reader.ReadUInt32();
        if (magic != Magic)
        {
            throw new InvalidDataException("Invalid baked lightmap header.");
        }

        int version = reader.ReadInt32();
        if (version != FormatVersion)
        {
            throw new InvalidDataException($"Unsupported baked lightmap version {version}.");
        }

        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        int count = checked(width * height);
        Vector3[] irradiance = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            irradiance[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        byte[] mask = reader.ReadBytes(count);
        if (mask.Length != count)
        {
            throw new EndOfStreamException("Unexpected end of baked lightmap mask.");
        }

        return new BakedLightmap(width, height, irradiance, mask);
    }
}
