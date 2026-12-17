using System.Numerics;

namespace Aibou.Drawing.Software;

/// <summary>One pen sample in raster pixels, with normalized contact pressure.</summary>
public readonly record struct PencilPoint(Vector2 Position, float Pressure = 1);
