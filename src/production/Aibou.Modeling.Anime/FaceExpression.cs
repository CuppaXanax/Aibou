using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Lid and mouth weights, signed profile amount, gaze slant and rear visibility fade.</summary>
public readonly record struct FaceExpression(float Closed, float Smile, float Side, System.Numerics.Vector2 Slant, float Behind = 0);
