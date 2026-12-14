namespace Aibou.Drawing;

/// <summary>Behavior for sampling outside a gradient's domain.</summary>
public enum DrawingExtendMode
{
    /// <summary>Use the nearest endpoint color.</summary>
    Clamp,
    /// <summary>Repeat the gradient periodically.</summary>
    Repeat,
    /// <summary>Reflect each repeated interval.</summary>
    Mirror
}
