namespace Aibou.Drawing;

/// <summary>Compositing operation used by drawing and layers.</summary>
public enum DrawingBlendMode
{
    /// <summary>Composites source over destination.</summary>
    SourceOver,
    /// <summary>Replaces destination with source.</summary>
    Source,
    /// <summary>Composites destination over source.</summary>
    DestinationOver,
    /// <summary>Keeps source within destination coverage.</summary>
    SourceIn,
    /// <summary>Keeps source outside destination coverage.</summary>
    SourceOut,
    /// <summary>Keeps destination within source coverage.</summary>
    DestinationIn,
    /// <summary>Keeps destination outside source coverage.</summary>
    DestinationOut,
    /// <summary>Clears covered destination pixels.</summary>
    Clear,
    /// <summary>Adds source and destination channels.</summary>
    Additive,
    /// <summary>Multiplies source and destination colors.</summary>
    Multiply,
    /// <summary>Applies screen compositing.</summary>
    Screen
}
