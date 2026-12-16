namespace Aibou.Compositing;

/// <summary>Blend operation for a compositing layer.</summary>
public enum CompositingBlendMode
{
    /// <summary>Premultiplied source-over.</summary>
    SourceOver,
    /// <summary>Add source and destination color channels.</summary>
    Additive,
    /// <summary>Multiply source and destination with premultiplied coverage.</summary>
    Multiply,
    /// <summary>Screen source and destination in linear light.</summary>
    Screen,
    /// <summary>Use source alpha to remove destination coverage without drawing source color.</summary>
    Holdout
}
