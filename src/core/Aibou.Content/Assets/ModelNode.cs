using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>A named rigid instance or pivot in the model's parent-first default scene.</summary>
/// <param name="Name">Node name; not necessarily unique.</param>
/// <param name="ParentIndex">Index of the parent node or -1 for a root.</param>
/// <param name="LocalTransform">Rest transform relative to the parent. Multiply its matrix by the parent's world matrix.</param>
/// <param name="FirstPrimitive">First referenced primitive in the model, or -1 for a pivot.</param>
/// <param name="PrimitiveCount">Number of consecutive primitives used by this instance.</param>
public readonly record struct ModelNode(string Name, int ParentIndex, Transform LocalTransform, int FirstPrimitive, int PrimitiveCount);
