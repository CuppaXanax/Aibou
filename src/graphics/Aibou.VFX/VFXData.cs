namespace Aibou.VFX;

/// <summary>A typed, per-instance data source handle scoped to one effect builder.</summary>
public sealed class VFXData<T> where T : class
{
    internal VFXData(object layout, int index)
    {
        Layout = layout;
        Index = index;
    }

    internal object Layout { get; }
    internal int Index { get; }
}
