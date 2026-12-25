namespace Aibou.Cinematics.Movie;

/// <summary>A deterministic rectangular unit of work within a movie export.</summary>
public readonly record struct MovieWorkItem
{
    /// <summary>Creates an empty work item.</summary>
    public MovieWorkItem()
        : this(0, 0, 0, 0, 0, 0)
    {
    }

    /// <summary>Creates a frame tile work item.</summary>
    public MovieWorkItem(int frame, int x, int y, int width, int height, int index)
    {
        Frame = frame;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Index = index;
    }

    /// <summary>Zero-based frame number.</summary>
    public int Frame { get; init; }

    /// <summary>Tile's left edge in output pixels.</summary>
    public int X { get; init; }

    /// <summary>Tile's top edge in output pixels.</summary>
    public int Y { get; init; }

    /// <summary>Tile width in pixels.</summary>
    public int Width { get; init; }

    /// <summary>Tile height in pixels.</summary>
    public int Height { get; init; }

    /// <summary>Stable zero-based index in the complete partition.</summary>
    public int Index { get; init; }
}
