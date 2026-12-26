namespace Aibou.Vfx;

/// <summary>Strongly typed handle to a per-instance value, scoped to its authoring builder.</summary>
public sealed class VfxParameter<T> where T : unmanaged
{
    internal VfxParameter(object layout, int index)
    {
        Layout = layout;
        Index = index;
    }

    internal object Layout { get; }
    internal int Index { get; }
}
