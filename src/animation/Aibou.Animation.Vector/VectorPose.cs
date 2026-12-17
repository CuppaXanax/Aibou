namespace Aibou.Animation.Vector;

/// <summary>Local pose; interpolated to the next key unless held. Rotation is in degrees.</summary>
public sealed class VectorPose : VectorFrameKey
{
    /// <summary>Translation X.</summary>
    public float X { get; init; }
    /// <summary>Translation Y.</summary>
    public float Y { get; init; }
    /// <summary>Scale along X.</summary>
    public float ScaleX { get; init; } = 1;
    /// <summary>Scale along Y.</summary>
    public float ScaleY { get; init; } = 1;
    /// <summary>Local pivot X.</summary>
    public float PivotX { get; init; }
    /// <summary>Local pivot Y.</summary>
    public float PivotY { get; init; }
    /// <summary>Clockwise degrees.</summary>
    public float Angle { get; init; }
    /// <summary>Outgoing rotation: shortest, cw, ccw or direct.</summary>
    public string Rotation { get; init; } = "shortest";
    /// <summary>Outgoing cubic motion control points [x1,y1,x2,y2] in parent coordinates.</summary>
    public float[]? Controls { get; init; }
    /// <summary>Layer opacity, zero to one.</summary>
    public float Opacity { get; init; } = 1;
    /// <summary>Hide this layer until the next pose.</summary>
    public bool Hidden { get; init; }
    /// <summary>Disable inbetweening up to the next pose.</summary>
    public bool Hold { get; init; }
}
