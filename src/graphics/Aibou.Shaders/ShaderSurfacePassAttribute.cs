namespace Aibou.Shaders;

/// <summary>Assigns a generated program as an override for one pass in a declared surface family.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ShaderSurfacePassAttribute : Attribute
{
    /// <summary>Declares a typed pass override for a named surface.</summary>
    /// <param name="surfaceName">The surface declared by <see cref="ShaderSurfaceAttribute"/>.</param>
    /// <param name="pass">The standard pass to override.</param>
    /// <param name="programName">The generated program implementing the override.</param>
    public ShaderSurfacePassAttribute(string surfaceName, ShaderSurfacePass pass, string programName)
    {
        SurfaceName = surfaceName;
        Pass = pass;
        ProgramName = programName;
    }

    /// <summary>Gets the target surface name.</summary>
    public string SurfaceName { get; }

    /// <summary>Gets the standard rendering pass replaced by this override.</summary>
    public ShaderSurfacePass Pass { get; }

    /// <summary>Gets the generated program name implementing this pass.</summary>
    public string ProgramName { get; }
}
