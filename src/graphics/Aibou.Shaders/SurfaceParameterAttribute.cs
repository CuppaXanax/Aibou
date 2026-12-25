namespace Aibou.Shaders;

/// <summary>Declares a named scalar or vector value stored in one custom material row.</summary>
/// <remarks>Names reserved by built-in material parameters cannot be declared; choose a distinct name such as <c>FinishRoughness</c>.</remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SurfaceParameterAttribute : Attribute
{
    /// <summary>Declares a scalar surface parameter stored in the X component of a custom material row.</summary>
    public SurfaceParameterAttribute(string name, int row, float x)
    {
        Name = name;
        Row = row;
        X = x;
    }

    /// <summary>Declares a vector surface parameter stored in a custom material row.</summary>
    public SurfaceParameterAttribute(string name, int row, float x, float y, float z, float w)
    {
        Name = name;
        Row = row;
        IsVector = true;
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    /// <summary>Gets the parameter's source-level name.</summary>
    public string Name { get; }

    /// <summary>Gets the zero-based custom material row, from zero through three.</summary>
    public int Row { get; }

    /// <summary>Gets whether this parameter uses all four components of its row.</summary>
    public bool IsVector { get; }

    /// <summary>Gets the default X component.</summary>
    public float X { get; }

    /// <summary>Gets the default Y component.</summary>
    public float Y { get; }

    /// <summary>Gets the default Z component.</summary>
    public float Z { get; }

    /// <summary>Gets the default W component.</summary>
    public float W { get; }
}
