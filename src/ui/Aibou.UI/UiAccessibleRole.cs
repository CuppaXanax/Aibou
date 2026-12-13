namespace Aibou.UI;

/// <summary>
/// Identifies the semantic accessibility role of a <see cref="UiElement"/>.
/// </summary>
public enum UiAccessibleRole
{
    /// <summary>No semantic role.</summary>
    None = 0,

    /// <summary>A structural container or grouping panel.</summary>
    Panel = 1,

    /// <summary>Static or reactive text content.</summary>
    Text = 2,

    /// <summary>An interactive pressable button.</summary>
    Button = 3,

    /// <summary>An adjustable range slider.</summary>
    Slider = 4
}
