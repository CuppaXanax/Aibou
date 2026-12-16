namespace Aibou.ComponentModel;

/// <summary>Exposes a supported public static method as a generated console command.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ConsoleCommandAttribute : Attribute
{
    /// <summary>Initializes a console command.</summary>
    public ConsoleCommandAttribute(string name) => Name = name;

    /// <summary>Gets the command name.</summary>
    public string Name { get; }
}
