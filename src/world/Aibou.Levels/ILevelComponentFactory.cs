using System.Text.Json;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Applies a custom component payload from a <see cref="LevelDocument"/> to a newly spawned <see cref="Entity"/> without runtime reflection.
/// </summary>
public interface ILevelComponentFactory
{
    /// <summary>
    /// Gets the unique type key matching <see cref="LevelComponentDesc.Type"/> in level JSON documents.
    /// </summary>
    string TypeKey { get; }

    /// <summary>
    /// Parses <paramref name="data"/> and attaches or configures component state on <paramref name="entity"/>.
    /// </summary>
    void Apply(Entity entity, JsonElement data);
}
