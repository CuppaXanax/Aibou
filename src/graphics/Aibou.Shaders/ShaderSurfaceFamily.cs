namespace Aibou.Shaders;

/// <summary>Identifies a standard renderer pass family inherited by a shader surface.</summary>
#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderSurfaceFamily
{
    /// <summary>No standard pass family is inherited.</summary>
    None = 0,
    /// <summary>The physically based standard material pass family.</summary>
    Standard = 1,
    /// <summary>The MToon material pass family.</summary>
    MToon = 2,
    /// <summary>The unlit material pass family.</summary>
    Unlit = 3,
}
