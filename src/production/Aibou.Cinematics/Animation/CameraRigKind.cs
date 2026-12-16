namespace Aibou.Cinematics.Animation;

/// <summary>Supported camera rig kinds.</summary>
public enum CameraRigKind
{
    /// <summary>Fixed position and orientation.</summary>
    Static,
    /// <summary>Fixed look-at shot.</summary>
    LookAt,
    /// <summary>Orbital shot around a target.</summary>
    Orbit,
    /// <summary>Linear position interpolation over a shot.</summary>
    Dolly
}
