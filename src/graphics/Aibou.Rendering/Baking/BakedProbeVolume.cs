using System.Numerics;
using System.Text;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering.Baking;

/// <summary>
/// Baked SH-L1 irradiance probe volume packed in <see cref="IrradianceVolumeLayout"/> atlas format
/// for low-cost runtime GI on targets without real-time ray tracing.
/// </summary>
public sealed class BakedProbeVolume
{
    /// <summary>Default file extension for packaged baked SH-L1 probe volumes.</summary>
    public const string DefaultExtension = ".aibpv";

    private const uint Magic = 0x56504241u; // "ABPV"
    private const int FormatVersion = 1;
    private const int TrilinearCornerCount = 8;

    private readonly Vector4[] _shL1Atlas;

    /// <summary>Creates a baked probe volume from packed SH-L1 atlas texels.</summary>
    public BakedProbeVolume(IrradianceVolumeDesc volume, int dimX, int dimY, int dimZ, Vector4[] shL1Atlas)
    {
        ArgumentNullException.ThrowIfNull(shL1Atlas);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimX);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimY);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimZ);
        (uint atlasW, uint atlasH) = IrradianceVolumeLayout.AtlasSize(dimX, dimY, dimZ);
        int expected = checked((int)(atlasW * atlasH));
        if (shL1Atlas.Length != expected)
        {
            throw new ArgumentException($"Expected {expected} atlas texels, got {shL1Atlas.Length}.", nameof(shL1Atlas));
        }

        Volume = volume;
        DimX = dimX;
        DimY = dimY;
        DimZ = dimZ;
        AtlasWidth = (int)atlasW;
        AtlasHeight = (int)atlasH;
        _shL1Atlas = shL1Atlas;
    }

    /// <summary>World-space bounds and spacing of the probe grid.</summary>
    public IrradianceVolumeDesc Volume { get; }

    /// <summary>Probe count along X.</summary>
    public int DimX { get; }

    /// <summary>Probe count along Y.</summary>
    public int DimY { get; }

    /// <summary>Probe count along Z.</summary>
    public int DimZ { get; }

    /// <summary>Packed 2D atlas width (<c>DimX * 3</c>).</summary>
    public int AtlasWidth { get; }

    /// <summary>Packed 2D atlas height (<c>DimY * DimZ</c>).</summary>
    public int AtlasHeight { get; }

    /// <summary>Packed SH-L1 coefficients per channel <c>(L0, L1y, L1z, L1x)</c> in <see cref="IrradianceVolumeLayout"/> order.</summary>
    public ReadOnlySpan<Vector4> ShL1Atlas => _shL1Atlas;

    /// <summary>Evaluates trilinearly interpolated SH-L1 irradiance at a world position and surface normal.</summary>
    public Vector3 SampleIrradiance(Vector3 worldPosition, Vector3 normal)
    {
        Vector3 n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitY;
        float spacing = MathF.Max(0.1f, Volume.Spacing);
        float invSpacing = 1f / spacing;
        Vector3 g = (worldPosition - Volume.Min) * invSpacing;
        int x0 = Math.Clamp((int)MathF.Floor(g.X), 0, DimX - 1);
        int y0 = Math.Clamp((int)MathF.Floor(g.Y), 0, DimY - 1);
        int z0 = Math.Clamp((int)MathF.Floor(g.Z), 0, DimZ - 1);
        int x1 = Math.Min(x0 + 1, DimX - 1);
        int y1 = Math.Min(y0 + 1, DimY - 1);
        int z1 = Math.Min(z0 + 1, DimZ - 1);

        Span<float> weights = stackalloc float[TrilinearCornerCount];
        IrradianceVolumeLayout.ComputeTrilinearWeights(worldPosition, Volume.Min, invSpacing, DimX, DimY, DimZ, weights);

        Vector4 shR = Vector4.Zero;
        Vector4 shG = Vector4.Zero;
        Vector4 shB = Vector4.Zero;
        int idx = 0;
        for (int dz = 0; dz < 2; dz++)
        {
            int pz = dz == 0 ? z0 : z1;
            for (int dy = 0; dy < 2; dy++)
            {
                int py = dy == 0 ? y0 : y1;
                for (int dx = 0; dx < 2; dx++)
                {
                    int px = dx == 0 ? x0 : x1;
                    float w = weights[idx++];
                    shR += ReadProbeChannel(px, py, pz, 0) * w;
                    shG += ReadProbeChannel(px, py, pz, 1) * w;
                    shB += ReadProbeChannel(px, py, pz, 2) * w;
                }
            }
        }

        return new Vector3(
            MathF.Max(0f, EvaluateShL1(shR, n)),
            MathF.Max(0f, EvaluateShL1(shG, n)),
            MathF.Max(0f, EvaluateShL1(shB, n)));
    }

    /// <summary>Packs the SH-L1 atlas into RGBA16F half-precision floats ready for GPU texture upload.</summary>
    public void PackRgba16F(Span<Half> destination)
    {
        int required = checked(_shL1Atlas.Length * 4);
        if (destination.Length < required)
        {
            throw new ArgumentException($"Destination span must hold at least {required} Half values.", nameof(destination));
        }

        for (int i = 0; i < _shL1Atlas.Length; i++)
        {
            Vector4 v = _shL1Atlas[i];
            int o = i * 4;
            destination[o] = (Half)v.X;
            destination[o + 1] = (Half)v.Y;
            destination[o + 2] = (Half)v.Z;
            destination[o + 3] = (Half)v.W;
        }
    }

    /// <summary>Serializes the baked probe volume to a binary stream.</summary>
    public void Write(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);
        writer.Write(Volume.Min.X);
        writer.Write(Volume.Min.Y);
        writer.Write(Volume.Min.Z);
        writer.Write(Volume.Max.X);
        writer.Write(Volume.Max.Y);
        writer.Write(Volume.Max.Z);
        writer.Write(Volume.Spacing);
        writer.Write(DimX);
        writer.Write(DimY);
        writer.Write(DimZ);
        for (int i = 0; i < _shL1Atlas.Length; i++)
        {
            Vector4 v = _shL1Atlas[i];
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
            writer.Write(v.W);
        }
    }

    /// <summary>Deserializes a baked probe volume from a binary stream.</summary>
    public static BakedProbeVolume Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        uint magic = reader.ReadUInt32();
        if (magic != Magic)
        {
            throw new InvalidDataException("Invalid baked probe volume header.");
        }

        int version = reader.ReadInt32();
        if (version != FormatVersion)
        {
            throw new InvalidDataException($"Unsupported baked probe volume version {version}.");
        }

        Vector3 min = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 max = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float spacing = reader.ReadSingle();
        int dimX = reader.ReadInt32();
        int dimY = reader.ReadInt32();
        int dimZ = reader.ReadInt32();
        (uint atlasW, uint atlasH) = IrradianceVolumeLayout.AtlasSize(dimX, dimY, dimZ);
        int count = checked((int)(atlasW * atlasH));
        Vector4[] atlas = new Vector4[count];
        for (int i = 0; i < count; i++)
        {
            atlas[i] = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        return new BakedProbeVolume(
            new IrradianceVolumeDesc { Min = min, Max = max, Spacing = spacing },
            dimX, dimY, dimZ, atlas);
    }

    private Vector4 ReadProbeChannel(int i, int j, int k, int ch)
    {
        (int tx, int ty) = IrradianceVolumeLayout.ProbeTexel(i, j, k, ch, DimY);
        return _shL1Atlas[ty * AtlasWidth + tx];
    }

    private static float EvaluateShL1(Vector4 sh, Vector3 n)
    {
        // Cosine-lobed SH-L1 irradiance reconstruction (Ramamoorthi & Hanrahan).
        const float c0 = 0.886226925f;
        const float c1 = 1.023326708f;
        return sh.X * c0 + (sh.Y * n.Y + sh.Z * n.Z + sh.W * n.X) * c1;
    }
}
