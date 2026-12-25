using System;

namespace Aibou.Shaders;

/// <summary>Marks a surface function that returns an object-space vertex offset.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class VertexModifierAttribute : Attribute
{
    /// <summary>Creates a vertex modifier declaration with its conservative displacement bound.</summary>
    public VertexModifierAttribute(float maxDisplacement) => MaxDisplacement = maxDisplacement;

    /// <summary>The conservative maximum offset magnitude, in object-space units.</summary>
    public float MaxDisplacement { get; }
}
