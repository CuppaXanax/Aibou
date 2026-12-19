namespace Aibou.Animation.Humanoid;

/// <summary>Role naming conventions on an already imported skeleton, not native asset formats.</summary>
public enum SkeletonProfileKind
{
    /// <summary>Detect conventions from joint names and metadata.</summary>
    Auto,
    /// <summary>Exported UE mannequin, including the five-spine Manny and Quinn variants.</summary>
    UnrealMannequin,
    /// <summary>Exported MetaHuman body (not the facial control rig).</summary>
    MetaHuman,
    /// <summary>Unity HumanBodyBones names.</summary>
    UnityHumanoid,
    /// <summary>VRM 1 humanBones metadata and canonical names.</summary>
    Vrm,
    /// <summary>Four-paw, spine and tail roles.</summary>
    Quadruped,
    /// <summary>Use explicit roles, or exported joint names when no overrides are supplied.</summary>
    Custom,
}
