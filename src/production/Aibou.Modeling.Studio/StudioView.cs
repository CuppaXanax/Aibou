using System.Numerics;

namespace Aibou.Modeling.Studio;

/// <summary>Square perspective shot in metres, turning from +Z toward +X, with positive Y up.</summary>
public readonly record struct StudioView(string Name, float Degrees, float CenterY, float Height, float CenterX = 0, float Fov = 5)
{
    /// <summary>Unit direction from the subject to the lens.</summary>
    public Vector3 Direction => new(MathF.Sin(Degrees * MathF.PI / 180), 0, MathF.Cos(Degrees * MathF.PI / 180));

    /// <summary>Defines named shots at the specified yaw angles.</summary>
    public static IEnumerable<StudioView> Orbit(string prefix, IEnumerable<int> angles, float center, float height)
    {
        foreach (int angle in angles)
        {
            yield return new($"{prefix}{angle}", angle, center, height);
        }
    }
}
