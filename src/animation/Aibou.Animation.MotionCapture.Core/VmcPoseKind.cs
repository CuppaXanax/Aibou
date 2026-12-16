namespace Aibou.Animation.MotionCapture;

/// <summary>Identifies the VMC transform represented by an OSC message.</summary>
public enum VmcPoseKind
{
    /// <summary>A performer root transform from <c>/VMC/Ext/Root/Pos</c>.</summary>
    Root,
    /// <summary>A named bone transform from <c>/VMC/Ext/Bone/Pos</c>.</summary>
    Bone,
    /// <summary>A named facial or other scalar channel from <c>/VMC/Ext/Blend/Val</c>.</summary>
    Blend
}
