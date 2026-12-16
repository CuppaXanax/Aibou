namespace Aibou.ComponentModel;

/// <summary>Declares that a system must execute before or after another system.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SystemDependencyAttribute : Attribute
{
    /// <summary>Initializes a dependency on another system type.</summary>
    public SystemDependencyAttribute(Type dependencyType, bool before = false)
    {
        DependencyType = dependencyType ?? throw new ArgumentNullException(nameof(dependencyType));
        Before = before;
    }

    /// <summary>Gets the system type this system depends on.</summary>
    public Type DependencyType { get; }
    /// <summary>Gets whether the attributed system must run before the dependency.</summary>
    public bool Before { get; }
}
