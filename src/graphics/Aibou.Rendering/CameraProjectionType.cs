namespace Aibou.Rendering;

/// <summary>Projection model used by a camera.</summary>
public enum CameraProjectionType
{
    /// <summary>Perspective projection, optionally derived from a physical lens.</summary>
    Perspective,
    /// <summary>Orthographic projection with a full visible vertical height in world units.</summary>
    Orthographic
}
