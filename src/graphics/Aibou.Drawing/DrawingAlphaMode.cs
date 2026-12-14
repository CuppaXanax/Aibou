namespace Aibou.Drawing;

/// <summary>Describes how color channels store transparency.</summary>
public enum DrawingAlphaMode
{
    /// <summary>RGB channels are multiplied by alpha.</summary>
    Premultiplied,
    /// <summary>RGB channels are independent of alpha.</summary>
    Straight
}
