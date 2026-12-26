namespace Aibou.Vfx;

/// <summary>A typed, per-instance data source handle scoped to one effect builder.</summary>
public sealed class VfxData<T> where T : class
{
    internal VfxData(object layout, int index)
    {
        Layout = layout;
        Index = index;
    }

    internal object Layout { get; }
    internal int Index { get; }
}
