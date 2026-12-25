namespace Aibou.Rendering;

/// <summary>A fitted imaging gate measured in millimetres.</summary>
public readonly record struct PhysicalGate
{
    /// <summary>Creates a fitted gate in millimetres.</summary>
    public PhysicalGate(double widthMillimeters, double heightMillimeters)
    {
        WidthMillimeters = widthMillimeters;
        HeightMillimeters = heightMillimeters;
    }

    /// <summary>Gets the fitted gate width in millimetres.</summary>
    public double WidthMillimeters { get; }

    /// <summary>Gets the fitted gate height in millimetres.</summary>
    public double HeightMillimeters { get; }
}
