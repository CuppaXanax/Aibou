using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using Aibou.Core.Time;

namespace Aibou.Drawing.Software;

/// <summary>Validated, immutable drawing set and exposure list. Construct a replacement before
/// publishing an edit. Repeated uses of one ID resolve to the same drawing.</summary>
public sealed class PencilSheet
{
    private readonly Dictionary<int, PencilCel> _byId = [];

    /// <summary>Prepares a sheet. Exposures must be sorted and disjoint; gaps are allowed.</summary>
    public PencilSheet(int width, int height, FrameRate rate, ImmutableArray<PencilCel> cels,
        ImmutableArray<PencilExposure> exposures)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (rate.Numerator == 0 || (long)width * height > Array.MaxLength / 4 || cels.IsDefault || exposures.IsDefault)
        {
            throw new ArgumentException("Invalid sheet dimensions, timing or content.");
        }

        foreach (PencilCel cel in cels)
        {
            if (cel is null || !_byId.TryAdd(cel.Id, cel))
            {
                throw new ArgumentException("Missing or duplicate drawing.", nameof(cels));
            }

            cel.Validate();
        }

        long previous = long.MinValue;
        foreach (PencilExposure exposure in exposures)
        {
            if (exposure.Start < previous || exposure.Start >= exposure.End || !_byId.ContainsKey(exposure.CelId))
            {
                throw new ArgumentException("Invalid exposure range or reference.", nameof(exposures));
            }

            previous = exposure.End;
        }

        Width = width;
        Height = height;
        Rate = rate;
        Cels = cels;
        Exposures = exposures;
    }

    /// <summary>Raster width in pixels.</summary>
    public int Width { get; }
    /// <summary>Raster height in pixels.</summary>
    public int Height { get; }
    /// <summary>Frames per second.</summary>
    public FrameRate Rate { get; }
    /// <summary>All drawings, including unused revisions.</summary>
    public ImmutableArray<PencilCel> Cels { get; }
    /// <summary>Ordered holds and reuses.</summary>
    public ImmutableArray<PencilExposure> Exposures { get; }

    /// <summary>Finds the drawing at an absolute frame, or null in a gap.</summary>
    public PencilCel? At(long frame)
    {
        int lo = 0, hi = Exposures.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            PencilExposure exposure = Exposures[mid];
            if (frame < exposure.Start)
            {
                hi = mid;
            }
            else if (frame >= exposure.End)
            {
                lo = mid + 1;
            }
            else
            {
                return _byId[exposure.CelId];
            }
        }

        return null;
    }

    /// <summary>Replaces target pixels using a separate layer scratch image. Both are borrowed,
    /// sheet-sized linear premultiplied RGBA8. Unexposed frames throw before any writes.</summary>
    public void Render(long frame, SoftwareDrawingImage target, SoftwareDrawingImage scratch, DrawingColor background = default)
    {
        PencilBrush.CheckImage(target);
        PencilBrush.CheckImage(scratch);
        if (target.Width != Width || target.Height != Height || scratch.Width != Width ||
            scratch.Height != Height || scratch.Buffer.Span.Overlaps(target.Buffer.Span))
        {
            throw new ArgumentException("Expected separate sheet-sized images.");
        }

        PencilCel cel = At(frame) ?? throw new ArgumentOutOfRangeException(nameof(frame));
        cel.Render(target, scratch, background);
    }

    /// <summary>Writes a versioned, little-endian sheet to a borrowed stream.</summary>
    public void Save(Stream destination)
    {
        using BinaryWriter writer = new(destination, Encoding.UTF8, leaveOpen: true);
        writer.Write("PCL1"u8);
        writer.Write(Width);
        writer.Write(Height);
        writer.Write(Rate.Numerator);
        writer.Write(Rate.Denominator);
        writer.Write(Cels.Length);
        foreach (PencilCel cel in Cels)
        {
            writer.Write(cel.Id);
            writer.Write(cel.Layers.Length);
            foreach (PencilLayer layer in cel.Layers)
            {
                writer.Write(layer.Id);
                writer.Write(layer.Visible);
                writer.Write(layer.Opacity);
                writer.Write(layer.Strokes.Length);
                foreach (PencilStroke stroke in layer.Strokes)
                {
                    writer.Write(stroke.Id);
                    PencilBrush brush = stroke.Brush;
                    writer.Write(brush.Color.R);
                    writer.Write(brush.Color.G);
                    writer.Write(brush.Color.B);
                    writer.Write(brush.Color.A);
                    writer.Write(brush.Width);
                    writer.Write(brush.Grain);
                    writer.Write(brush.Jitter);
                    writer.Write(brush.Taper);
                    writer.Write(brush.Search);
                    writer.Write(brush.Erase);
                    writer.Write(stroke.Points.Length);
                    foreach (PencilPoint point in stroke.Points)
                    {
                        writer.Write(point.Position.X);
                        writer.Write(point.Position.Y);
                        writer.Write(point.Pressure);
                    }
                }
            }
        }

        writer.Write(Exposures.Length);
        foreach (PencilExposure exposure in Exposures)
        {
            writer.Write(exposure.Start);
            writer.Write(exposure.End);
            writer.Write(exposure.CelId);
        }
    }

    /// <summary>Reads one sheet from a borrowed stream, bounding the combined counts of
    /// drawings, layers, strokes, points and exposures before allocating each collection.</summary>
    public static PencilSheet Load(Stream source, int itemLimit = 1_000_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemLimit);
        using BinaryReader reader = new(source, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("PCL1"u8))
        {
            throw new InvalidDataException("Unknown pencil sheet format.");
        }

        int width = reader.ReadInt32(), height = reader.ReadInt32();
        FrameRate rate = new(reader.ReadInt32(), reader.ReadInt32());
        var cels = ImmutableArray.CreateBuilder<PencilCel>(Count());
        while (cels.Count < cels.Capacity)
        {
            int cel = reader.ReadInt32();
            var layers = ImmutableArray.CreateBuilder<PencilLayer>(Count());
            while (layers.Count < layers.Capacity)
            {
                int layer = reader.ReadInt32();
                bool visible = Flag();
                float opacity = reader.ReadSingle();
                var strokes = ImmutableArray.CreateBuilder<PencilStroke>(Count());
                while (strokes.Count < strokes.Capacity)
                {
                    int stroke = reader.ReadInt32();
                    DrawingColor color = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    PencilBrush brush = new(color, reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                        reader.ReadSingle(), reader.ReadSingle(), Flag());
                    var points = ImmutableArray.CreateBuilder<PencilPoint>(Count());
                    while (points.Count < points.Capacity)
                    {
                        points.Add(new(new Vector2(reader.ReadSingle(), reader.ReadSingle()), reader.ReadSingle()));
                    }

                    strokes.Add(new(stroke, brush, points.MoveToImmutable()));
                }

                layers.Add(new(layer, strokes.MoveToImmutable(), visible, opacity));
            }

            cels.Add(new(cel, layers.MoveToImmutable()));
        }

        var exposures = ImmutableArray.CreateBuilder<PencilExposure>(Count());
        while (exposures.Count < exposures.Capacity)
        {
            exposures.Add(new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt32()));
        }

        return new(width, height, rate, cels.MoveToImmutable(), exposures.MoveToImmutable());

        int Count()
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > itemLimit)
            {
                throw new InvalidDataException("Invalid or excessive pencil item count.");
            }

            itemLimit -= count;
            return count;
        }

        bool Flag() => reader.ReadByte() switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException("Invalid pencil flag.")
        };
    }
}
