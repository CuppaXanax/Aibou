using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes a typed component attachment entry within a <see cref="LevelEntityDesc"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelComponentDesc
{
    /// <summary>
    /// Gets or sets the registered <see cref="ILevelComponentFactory.TypeKey"/> identifying the component factory.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the MemoryPack-serialized component payload bytes passed to <see cref="ILevelComponentFactory.Apply"/>.
    /// </summary>
    public byte[] Payload { get; set; } = [];

    /// <summary>
    /// Gets or sets an optional human-readable JSON payload string for diffable authoring levels (<c>.aiboulvl.json</c>).
    /// </summary>
    public string? JsonPayload { get; set; }

    /// <summary>
    /// Creates a component descriptor whose <see cref="Payload"/> is the MemoryPack serialization of <paramref name="payload"/>.
    /// </summary>
    /// <typeparam name="T">A <c>[MemoryPackable]</c> payload type.</typeparam>
    /// <param name="type">The registered <see cref="ILevelComponentFactory.TypeKey"/> of the component factory.</param>
    /// <param name="payload">The component payload value to serialize.</param>
    /// <returns>A new <see cref="LevelComponentDesc"/> instance.</returns>
    public static LevelComponentDesc Create<T>(string type, T payload)
        where T : IMemoryPackable<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        return new LevelComponentDesc { Type = type, Payload = MemoryPackSerializer.Serialize(payload) };
    }
}
