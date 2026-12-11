using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Applies a custom component payload from a <see cref="LevelDocument"/> to a newly spawned <see cref="Entity"/> without runtime reflection.
/// </summary>
/// <remarks>
/// Implementations typically deserialize <c>payload</c> into their own <c>[MemoryPackable]</c> type by calling
/// <c>MemoryPackSerializer.Deserialize&lt;T&gt;(payload)</c>, which uses source-generated formatters and is Native AOT safe.
/// </remarks>
public interface ILevelComponentFactory
{
    /// <summary>
    /// Gets the unique type key matching <see cref="LevelComponentDesc.Type"/> in level documents.
    /// </summary>
    string TypeKey { get; }

    /// <summary>
    /// Decodes <paramref name="payload"/> and attaches or configures component state on <paramref name="entity"/>.
    /// </summary>
    /// <param name="entity">The newly spawned entity that receives the component.</param>
    /// <param name="payload">The MemoryPack-serialized component payload bytes from <see cref="LevelComponentDesc.Payload"/>. May be empty.</param>
    void Apply(Entity entity, ReadOnlySpan<byte> payload);
}
