namespace Aibou.Rendering.Authoring;

/// <summary>Immutable snapshot of structured material data.</summary>
public readonly struct MaterialBuffer<T> where T : unmanaged
{
    private readonly T[]? _data;

    /// <summary>Copies the source so subsequent edits cannot change an instance.</summary>
    public MaterialBuffer(ReadOnlySpan<T> source) => _data = source.ToArray();

    /// <summary>Gets the elements available to the surface function.</summary>
    public ReadOnlySpan<T> Data => _data;
}
