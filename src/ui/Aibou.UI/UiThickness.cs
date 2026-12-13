namespace Aibou.UI;

/// <summary>
/// Describes four-sided edge thickness (margin or padding) in pixels.
/// </summary>
/// <param name="Left">Left edge thickness in pixels.</param>
/// <param name="Top">Top edge thickness in pixels.</param>
/// <param name="Right">Right edge thickness in pixels.</param>
/// <param name="Bottom">Bottom edge thickness in pixels.</param>
public readonly record struct UiThickness(float Left, float Top, float Right, float Bottom)
{
    /// <summary>
    /// Initializes a uniform <see cref="UiThickness"/> applied to all four edges.
    /// </summary>
    /// <param name="uniform">Thickness in pixels for all four edges.</param>
    public UiThickness(float uniform)
        : this(uniform, uniform, uniform, uniform)
    {
    }

    /// <summary>
    /// Initializes a symmetric <see cref="UiThickness"/> with separate horizontal and vertical values.
    /// </summary>
    /// <param name="horizontal">Left and right thickness in pixels.</param>
    /// <param name="vertical">Top and bottom thickness in pixels.</param>
    public UiThickness(float horizontal, float vertical)
        : this(horizontal, vertical, horizontal, vertical)
    {
    }

    /// <summary>Gets a zero thickness on all edges.</summary>
    public static UiThickness Zero => default;

    /// <summary>Gets the combined left and right thickness.</summary>
    public float Horizontal => Left + Right;

    /// <summary>Gets the combined top and bottom thickness.</summary>
    public float Vertical => Top + Bottom;
}
