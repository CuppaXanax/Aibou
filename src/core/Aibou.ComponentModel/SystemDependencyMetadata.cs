namespace Aibou.ComponentModel;

/// <summary>Generated dependency information for system scheduling.</summary>
public readonly struct SystemDependencyMetadata
{
    /// <summary>Initializes generated system dependency metadata.</summary>
    public SystemDependencyMetadata(string systemTypeName, string dependencyTypeName, bool before)
    {
        SystemTypeName = systemTypeName;
        DependencyTypeName = dependencyTypeName;
        Before = before;
    }

    /// <summary>Gets the dependent system type name.</summary>
    public string SystemTypeName { get; }
    /// <summary>Gets the dependency system type name.</summary>
    public string DependencyTypeName { get; }
    /// <summary>Gets whether the system must execute before its dependency.</summary>
    public bool Before { get; }
}
