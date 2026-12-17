using System.Collections.ObjectModel;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Connected background regions detected in a tightly packed row-major ink mask.</summary>
public sealed class VectorInkRegionMap
{
    private readonly int[] _labels;
    private readonly VectorInkRegion[] _regions;
    private readonly ReadOnlyCollection<VectorInkRegion> _regionView;

    private VectorInkRegionMap(int width, int height, int[] labels, VectorInkRegion[] regions)
    {
        Width = width;
        Height = height;
        _labels = labels;
        _regions = regions;
        _regionView = Array.AsReadOnly(regions);
    }

    /// <summary>Gets the mask width in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets the mask height in pixels.</summary>
    public int Height { get; }
    /// <summary>Gets the immutable row-major region labels; zero marks ink and positive values identify regions.</summary>
    public ReadOnlyMemory<int> Labels => _labels;
    /// <summary>Gets regions in ascending label order.</summary>
    public IReadOnlyList<VectorInkRegion> Regions => _regionView;

    /// <summary>Labels four-connected non-ink components; components touching the image edge are exterior.</summary>
    public static VectorInkRegionMap Detect(ReadOnlySpan<byte> inkMask, int width, int height)
    {
        int pixelCount = VectorInkMaskValidation.Validate(inkMask, width, height);
        int[] labels = new int[pixelCount];
        Array.Fill(labels, -1);
        int[] queue = new int[pixelCount];
        List<VectorInkRegion> regions = [];

        for (int seed = 0; seed < pixelCount; seed++)
        {
            if (inkMask[seed] != 0)
            {
                labels[seed] = 0;
                continue;
            }
            if (labels[seed] >= 0)
            {
                continue;
            }

            int id = regions.Count + 1;
            int head = 0, tail = 0;
            queue[tail++] = seed;
            labels[seed] = id;
            int minX = width, minY = height, maxX = -1, maxY = -1;
            bool touchesEdge = false;
            while (head < tail)
            {
                int index = queue[head++];
                int x = index % width, y = index / width;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                touchesEdge |= x == 0 || y == 0 || x == width - 1 || y == height - 1;

                if (x > 0)
                {
                    QueueNeighbor(inkMask, labels, queue, ref tail, id, index - 1);
                }
                if (x + 1 < width)
                {
                    QueueNeighbor(inkMask, labels, queue, ref tail, id, index + 1);
                }
                if (y > 0)
                {
                    QueueNeighbor(inkMask, labels, queue, ref tail, id, index - width);
                }
                if (y + 1 < height)
                {
                    QueueNeighbor(inkMask, labels, queue, ref tail, id, index + width);
                }
            }

            regions.Add(new VectorInkRegion(id, tail, new DrawingRect(minX, minY, maxX - minX + 1, maxY - minY + 1), !touchesEdge));
        }

        return new VectorInkRegionMap(width, height, labels, regions.ToArray());
    }

    /// <summary>Gets the region label at a pixel; zero denotes ink.</summary>
    public int GetLabelAt(int x, int y)
    {
        if ((uint)x >= (uint)Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }
        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }
        return _labels[y * Width + x];
    }

    /// <summary>Gets metadata for a positive region label.</summary>
    public VectorInkRegion GetRegion(int regionId)
    {
        if ((uint)(regionId - 1) >= (uint)_regions.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(regionId));
        }
        return _regions[regionId - 1];
    }

    /// <summary>Writes 255 for pixels in a region and zero for all other pixels.</summary>
    public void CopyRegionMask(int regionId, Span<byte> destination)
    {
        ValidateDestination(destination);
        _ = GetRegion(regionId);
        for (int i = 0; i < _labels.Length; i++)
        {
            destination[i] = _labels[i] == regionId ? byte.MaxValue : (byte)0;
        }
    }

    /// <summary>Writes 255 for enclosed-region pixels and zero for ink and exterior pixels.</summary>
    public void CopyEnclosedMask(Span<byte> destination)
    {
        ValidateDestination(destination);
        for (int i = 0; i < _labels.Length; i++)
        {
            int label = _labels[i];
            destination[i] = label > 0 && _regions[label - 1].IsEnclosed ? byte.MaxValue : (byte)0;
        }
    }

    /// <summary>Copies enclosed fills with one pixel of overlap beneath adjacent ink.
    /// Use behind antialiased strokes to avoid paper showing at a shared edge.</summary>
    public void CopyUnderpaintMask(Span<byte> destination)
    {
        CopyEnclosedMask(destination);
        for (int i = 0; i < _labels.Length; i++)
        {
            if (_labels[i] != 0)
            {
                continue;
            }
            int x = i % Width;
            if ((x > 0 && Enclosed(i - 1)) || (x + 1 < Width && Enclosed(i + 1)) ||
                (i >= Width && Enclosed(i - Width)) || (i < _labels.Length - Width && Enclosed(i + Width)))
            {
                destination[i] = byte.MaxValue;
            }
        }

        bool Enclosed(int index) => _labels[index] > 0 && _regions[_labels[index] - 1].IsEnclosed;
    }

    internal void ValidateDestination(Span<byte> destination)
    {
        if (destination.Length != _labels.Length)
        {
            throw new ArgumentException($"Expected a destination with exactly {_labels.Length} pixels.", nameof(destination));
        }
    }

    internal void ValidateDestination(Span<DrawingColor> destination)
    {
        if (destination.Length != _labels.Length)
        {
            throw new ArgumentException($"Expected a destination with exactly {_labels.Length} pixels.", nameof(destination));
        }
    }

    private static void QueueNeighbor(ReadOnlySpan<byte> inkMask, int[] labels, int[] queue, ref int tail, int id, int neighbor)
    {
        if (labels[neighbor] == -1 && inkMask[neighbor] == 0)
        {
            labels[neighbor] = id;
            queue[tail++] = neighbor;
        }
    }
}
