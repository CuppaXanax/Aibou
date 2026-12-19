using System.Numerics;

namespace Aibou.Audio;

/// <summary>
/// Describes a listener's world-space position and orientation.
/// </summary>
public readonly record struct AudioListener(Vector3 Position, Quaternion Rotation);
