namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Defines a single bone effector target for <see cref="FullBodyIKNode"/>.
/// </summary>
/// <param name="BoneIndex">The target bone index in the rig hierarchy.</param>
/// <param name="TargetControl">The control key supplying the desired global position and orientation.</param>
/// <param name="PositionWeight">Position pull weight in <c>[0, 1]</c>.</param>
/// <param name="RotationWeight">Orientation match weight in <c>[0, 1]</c>.</param>
public readonly record struct FullBodyIKEffector(
    int BoneIndex,
    RigElementKey TargetControl,
    float PositionWeight = 1f,
    float RotationWeight = 0f);
