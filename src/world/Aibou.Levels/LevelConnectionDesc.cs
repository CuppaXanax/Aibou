using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes a directed signal connection between two entities in a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelConnectionDesc
{
    /// <summary>
    /// Gets or sets the identifier of the emitting source entity.
    /// </summary>
    public string From { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the output signal emitted by <see cref="From"/>.
    /// </summary>
    public string Output { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the identifier of the receiving target entity.
    /// </summary>
    public string To { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the input signal delivered to <see cref="To"/>.
    /// </summary>
    public string Input { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional delivery delay in seconds.
    /// </summary>
    public float Delay { get; set; }
}
