namespace Aibou.Rendering.Sprites;

internal readonly struct SpriteSortKeyComparer : IComparer<SpriteSortKey>
{
    private readonly SpriteSortMode _mode;

    public SpriteSortKeyComparer(SpriteSortMode mode)
    {
        _mode = mode;
    }

    public int Compare(SpriteSortKey x, SpriteSortKey y)
    {
        int cmp = _mode switch
        {
            SpriteSortMode.Texture => x.TextureValue.CompareTo(y.TextureValue),
            SpriteSortMode.BackToFront => y.Depth.CompareTo(x.Depth),
            SpriteSortMode.FrontToBack => x.Depth.CompareTo(y.Depth),
            _ => 0
        };
        return cmp != 0 ? cmp : x.Sequence.CompareTo(y.Sequence);
    }
}
