using System.Numerics;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering;

/// <summary>A physical rectangular, disk, or cylindrical lateral area emitter.</summary>
public struct AreaLight
{
    /// <summary>The maximum number of bounded deterministic quadrature samples per emitter.</summary>
    public const int MaxQuadratureSamples = 64;
    /// <summary>The default quadrature sample count used by the factory methods.</summary>
    public const int DefaultQuadratureSamples = 8;

    /// <summary>The emitter's world-space origin in metres.</summary>
    public Vector3 Position;
    /// <summary>Rotation from emitter-local axes to world axes; planar emitters face local +Z and tubes run along local +Y.</summary>
    public Quaternion Orientation;
    /// <summary>The emitter surface shape.</summary>
    public AreaLightShape Shape;
    /// <summary>The full rectangle width in metres.</summary>
    public float WidthMeters;
    /// <summary>The full rectangle height in metres.</summary>
    public float HeightMeters;
    /// <summary>The disk or tube radius in metres.</summary>
    public float RadiusMeters;
    /// <summary>The tube's lateral length in metres.</summary>
    public float LengthMeters;
    /// <summary>The emitter radiance in nits (cd/m²).</summary>
    public float RadianceNits;
    /// <summary>The maximum local-light range in metres.</summary>
    public float Range;
    /// <summary>The linear Rec.709 chromaticity, normalized to unit luminance when packed.</summary>
    public Vector3 Color;
    /// <summary>Color temperature from 1000 K through 25000 K; zero selects <see cref="Color"/>.</summary>
    public float ColorTemperatureKelvin;
    /// <summary>True for an emitter that radiates from both sides.</summary>
    public bool TwoSided;
    /// <summary>True when this emitter should contribute local shadow maps during raster lighting.</summary>
    public bool CastShadows;
    /// <summary>Minimum emitter distance in metres used to bound inverse-square attenuation.</summary>
    public float MinimumDistanceMeters;
    /// <summary>Deterministic equal-area quadrature sample count, from 1 through <see cref="MaxQuadratureSamples"/>.</summary>
    public int SampleCount;
    /// <summary>Receiver groups illuminated by this light. Zero illuminates all groups.</summary>
    public ushort LightLinkMask;

    /// <summary>Gets the surface area in square metres.</summary>
    public float AreaMetersSquared => Shape switch
    {
        AreaLightShape.Rectangle => WidthMeters * HeightMeters,
        AreaLightShape.Disk => MathF.PI * RadiusMeters * RadiusMeters,
        AreaLightShape.Tube => 2f * MathF.PI * RadiusMeters * LengthMeters,
        _ => throw new InvalidOperationException("Unsupported area-light shape.")
    };

    /// <summary>Gets the uniform probability density over the emitter surface, in inverse square metres.</summary>
    public float PdfArea => 1f / AreaMetersSquared;

    /// <summary>Creates a rectangular emitter with the specified physical dimensions and radiance.</summary>
    public static AreaLight CreateRectangle(
        Vector3 position,
        Quaternion orientation,
        float widthMeters,
        float heightMeters,
        float range,
        float radianceNits,
        Vector3 color,
        int sampleCount = DefaultQuadratureSamples) => new()
    {
        Position = position,
        Orientation = orientation,
        Shape = AreaLightShape.Rectangle,
        WidthMeters = widthMeters,
        HeightMeters = heightMeters,
        Range = range,
        RadianceNits = radianceNits,
        Color = color,
        MinimumDistanceMeters = 0.01f,
        SampleCount = sampleCount
    };

    /// <summary>Creates a circular planar emitter with the specified physical radius and radiance.</summary>
    public static AreaLight CreateDisk(
        Vector3 position,
        Quaternion orientation,
        float radiusMeters,
        float range,
        float radianceNits,
        Vector3 color,
        int sampleCount = DefaultQuadratureSamples) => new()
    {
        Position = position,
        Orientation = orientation,
        Shape = AreaLightShape.Disk,
        RadiusMeters = radiusMeters,
        Range = range,
        RadianceNits = radianceNits,
        Color = color,
        MinimumDistanceMeters = 0.01f,
        SampleCount = sampleCount
    };

    /// <summary>Creates a cylindrical lateral emitter with its axis along local +Y.</summary>
    public static AreaLight CreateTube(
        Vector3 position,
        Quaternion orientation,
        float radiusMeters,
        float lengthMeters,
        float range,
        float radianceNits,
        Vector3 color,
        int sampleCount = DefaultQuadratureSamples) => new()
    {
        Position = position,
        Orientation = orientation,
        Shape = AreaLightShape.Tube,
        RadiusMeters = radiusMeters,
        LengthMeters = lengthMeters,
        Range = range,
        RadianceNits = radianceNits,
        Color = color,
        MinimumDistanceMeters = 0.01f,
        SampleCount = sampleCount
    };

    /// <summary>
    /// Returns one deterministic, equal-weight area quadrature sample. Each index for the same count
    /// always produces the same point, normal, and area PDF.
    /// </summary>
    /// <param name="sampleIndex">Zero-based sample index.</param>
    /// <returns>The sampled world-space surface point and its area probability density.</returns>
    public AreaLightSample SampleSurface(int sampleIndex)
    {
        Validate();
        if (sampleIndex < 0 || sampleIndex >= SampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleIndex));
        }

        return SampleValidatedSurface(sampleIndex);
    }

    internal AreaLightSample SampleValidatedSurface(int sampleIndex)
    {
        float u = (sampleIndex + 0.5f) / SampleCount;
        float v = RadicalInverse(sampleIndex);
        Vector3 localPosition;
        Vector3 localNormal;
        Vector3 localTangent = Vector3.Zero;
        float patchWidth = 0f;
        float patchHeight = 0f;
        switch (Shape)
        {
            case AreaLightShape.Rectangle:
            {
                int columns = RectangleGridColumns(SampleCount);
                int rows = SampleCount / columns;
                int column = sampleIndex % columns;
                int row = sampleIndex / columns;
                patchWidth = WidthMeters / columns;
                patchHeight = HeightMeters / rows;
                localPosition = new Vector3(
                    ((column + 0.5f) / columns - 0.5f) * WidthMeters,
                    ((row + 0.5f) / rows - 0.5f) * HeightMeters,
                    0f);
                localNormal = Vector3.UnitZ;
                localTangent = Vector3.UnitX;
                break;
            }
            case AreaLightShape.Disk:
            {
                float radius = RadiusMeters * MathF.Sqrt(u);
                float angle = 2f * MathF.PI * v;
                localPosition = new Vector3(radius * MathF.Cos(angle), radius * MathF.Sin(angle), 0f);
                localNormal = Vector3.UnitZ;
                break;
            }
            case AreaLightShape.Tube:
            {
                float angle = 2f * MathF.PI * v;
                float normalX = MathF.Cos(angle);
                float normalZ = MathF.Sin(angle);
                localPosition = new Vector3(
                    RadiusMeters * normalX,
                    (u - 0.5f) * LengthMeters,
                    RadiusMeters * normalZ);
                localNormal = new Vector3(normalX, 0f, normalZ);
                break;
            }
            default:
                throw new InvalidOperationException("Unsupported area-light shape.");
        }

        Quaternion orientation = Quaternion.Normalize(Orientation);
        Vector3 worldPosition = Position + Vector3.Transform(localPosition, orientation);
        Vector3 worldNormal = Vector3.Normalize(Vector3.Transform(localNormal, orientation));
        Vector3 worldTangent = localTangent == Vector3.Zero
            ? Vector3.Zero
            : Vector3.Normalize(Vector3.Transform(localTangent, orientation));
        float area = AreaMetersSquared;
        return new AreaLightSample(
            worldPosition,
            worldNormal,
            1f / area,
            area / SampleCount,
            worldTangent,
            patchWidth,
            patchHeight);
    }

    /// <summary>
    /// Converts the uniform area density to solid-angle density at a reference point. Returns zero
    /// for coincident points or points on the non-emitting side of a one-sided emitter.
    /// </summary>
    public float PdfSolidAngle(Vector3 referencePosition, in AreaLightSample sample)
    {
        Validate();
        Vector3 toReference = referencePosition - sample.Position;
        float distanceSquared = toReference.LengthSquared();
        if (!float.IsFinite(distanceSquared) || distanceSquared <= 1e-12f)
        {
            return 0f;
        }

        float cosine = Vector3.Dot(sample.Normal, toReference / MathF.Sqrt(distanceSquared));
        cosine = TwoSided ? MathF.Abs(cosine) : cosine;
        if (cosine <= 0f)
        {
            return 0f;
        }

        return distanceSquared / (AreaMetersSquared * cosine);
    }

    internal Vector3 ValidateAndGetColor()
    {
        Validate();
        Vector3 color = Photometry.ValidatePhysicalLocal(
            Position,
            Vector3.Zero,
            Range,
            RadianceNits,
            Color,
            ColorTemperatureKelvin,
            MinimumDistanceMeters,
            isSpot: false,
            innerCosAngle: 0f,
            outerCosAngle: 0f);
        double peak = Math.Max(color.X, Math.Max(color.Y, color.Z)) * (double)RadianceNits * AreaMetersSquared / SampleCount;
        if (!double.IsFinite(peak) || peak > float.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(RadianceNits), "Radiance and emitter area must produce finite GPU intensity.");
        }

        return color;
    }

    internal void Validate()
    {
        if (!float.IsFinite(Position.X) || !float.IsFinite(Position.Y) || !float.IsFinite(Position.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(Position), "Position must be finite.");
        }

        float orientationLengthSquared = Orientation.LengthSquared();
        if (!float.IsFinite(Orientation.X) || !float.IsFinite(Orientation.Y)
            || !float.IsFinite(Orientation.Z) || !float.IsFinite(Orientation.W)
            || !float.IsFinite(orientationLengthSquared) || orientationLengthSquared <= 1e-8f)
        {
            throw new ArgumentOutOfRangeException(nameof(Orientation), "Orientation must be a finite non-zero quaternion.");
        }

        if (!float.IsFinite(Range) || Range <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(Range), "Range must be finite and positive.");
        }

        if (!float.IsFinite(MinimumDistanceMeters) || MinimumDistanceMeters < 1e-18f)
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumDistanceMeters), "Minimum distance must be finite and at least 1e-18 metres.");
        }

        if (SampleCount is < 1 or > MaxQuadratureSamples)
        {
            throw new ArgumentOutOfRangeException(nameof(SampleCount), $"Sample count must be between 1 and {MaxQuadratureSamples}.");
        }

        if (!float.IsFinite(RadianceNits) || RadianceNits < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(RadianceNits), "Radiance must be finite and non-negative.");
        }

        bool validShape = Shape switch
        {
            AreaLightShape.Rectangle => float.IsFinite(WidthMeters) && WidthMeters > 0f
                && float.IsFinite(HeightMeters) && HeightMeters > 0f,
            AreaLightShape.Disk => float.IsFinite(RadiusMeters) && RadiusMeters > 0f,
            AreaLightShape.Tube => float.IsFinite(RadiusMeters) && RadiusMeters > 0f
                && float.IsFinite(LengthMeters) && LengthMeters > 0f,
            _ => false
        };
        if (!validShape || !float.IsFinite(AreaMetersSquared) || AreaMetersSquared <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(Shape), "Area-light shape dimensions must be finite and positive.");
        }
    }

    private static float RadicalInverse(int value)
    {
        uint bits = (uint)value;
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x00ff00ffu) << 8) | ((bits & 0xff00ff00u) >> 8);
        bits = ((bits & 0x0f0f0f0fu) << 4) | ((bits & 0xf0f0f0f0u) >> 4);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xccccccccu) >> 2);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xaaaaaaaau) >> 1);
        return bits * 2.3283064365386963e-10f;
    }

    private static int RectangleGridColumns(int sampleCount)
    {
        int columns = (int)MathF.Sqrt(sampleCount);
        while (sampleCount % columns != 0)
        {
            columns--;
        }

        return columns;
    }
}
