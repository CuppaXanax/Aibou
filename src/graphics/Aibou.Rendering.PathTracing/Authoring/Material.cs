namespace Aibou.Rendering.Authoring;

/// <summary>Starts an immutable material definition.</summary>
public static class Material
{
    /// <summary>Creates a definition with a typed base layer.</summary>
    public static Material<T> Create<T>(string name, T parameters) where T : struct, IMaterialSurface =>
        new(name, parameters, []);
}
