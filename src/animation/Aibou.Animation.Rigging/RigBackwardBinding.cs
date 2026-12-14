using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

/// <summary>
/// Maps a rig control to a skeletal bone so <see cref="ControlRig.EvaluateBackwards"/> can snap controls
/// to the current bone pose for clip baking and FK/IK matching.
/// </summary>
/// <param name="ControlKey">The control element key to update during backward evaluation.</param>
/// <param name="BoneIndex">The source bone index in the rig hierarchy.</param>
/// <param name="Offset">The local offset from the bone transform to the control transform.</param>
public readonly record struct RigBackwardBinding(RigElementKey ControlKey, int BoneIndex, Transform Offset)
{
    /// <summary>
    /// Creates a backward binding with an identity offset.
    /// </summary>
    /// <param name="controlKey">The control element key.</param>
    /// <param name="boneIndex">The source bone index.</param>
    public RigBackwardBinding(RigElementKey controlKey, int boneIndex)
        : this(controlKey, boneIndex, Transform.Identity)
    {
    }
}
