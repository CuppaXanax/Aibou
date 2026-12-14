namespace Aibou.Animation.Curves;

/// <summary>
/// Specifies how a curve or timeline behaves when sampled outside its defined time range.
/// </summary>
public enum CurveWrapMode
{
    /// <summary>Clamps sample time to the start or end boundary.</summary>
    Clamp = 0,

    /// <summary>Repeats the range cyclically from start to end.</summary>
    Loop = 1,

    /// <summary>Alternates forward and backward across the range.</summary>
    PingPong = 2,
}
