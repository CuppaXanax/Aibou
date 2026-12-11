using System.Text.Json;

namespace Aibou.Levels;

/// <summary>
/// Describes a typed component attachment entry within a <see cref="LevelEntityDesc"/>.
/// </summary>
public sealed class LevelComponentDesc
{
    /// <summary>
    /// Gets or sets the registered <see cref="ILevelComponentFactory.TypeKey"/> identifying the component factory.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the raw JSON payload passed to <see cref="ILevelComponentFactory.Apply"/>.
    /// </summary>
    public JsonElement Data { get; set; }
}
