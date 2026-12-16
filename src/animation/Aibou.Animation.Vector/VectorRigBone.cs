using System.Numerics;

namespace Aibou.Animation.Vector;


/// <summary>One named 2D rig bone parented to another bone or the rig root.</summary>
public readonly record struct VectorRigBone(string Name, string? Parent, Vector2 Position, float Rotation, float Length);

