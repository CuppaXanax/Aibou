using System.Reflection;

namespace Aibou.GameApplication;

/// <summary>Describes whether the application is running as a development or packaged build.</summary>
public sealed class GameApplicationEnvironment
{
    internal GameApplicationEnvironment(bool isPackaged, string? configuration)
    {
        IsPackaged = isPackaged;
        IsDevelopment = !isPackaged && string.Equals(configuration, "Debug", StringComparison.OrdinalIgnoreCase);
        ContentPrefix = isPackaged ? "pak://" : string.Empty;
    }

    /// <summary>Gets whether the entry assembly was built as a packaged application.</summary>
    public bool IsPackaged { get; }

    /// <summary>Gets whether the entry assembly is a non-packaged Debug build.</summary>
    public bool IsDevelopment { get; }

    /// <summary>Gets the content URI prefix used by packaged applications.</summary>
    public string ContentPrefix { get; }

    internal static GameApplicationEnvironment CreateForEntryAssembly()
    {
        Assembly? assembly = Assembly.GetEntryAssembly();
        if (assembly is null)
        {
            return new GameApplicationEnvironment(false, null);
        }

        AssemblyMetadataAttribute[] metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
        bool isPackaged = metadata.Any(static attribute =>
            string.Equals(attribute.Key, "Aibou.Packaged", StringComparison.Ordinal) &&
            string.Equals(attribute.Value, "true", StringComparison.OrdinalIgnoreCase));
        string? configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        configuration ??= metadata.FirstOrDefault(static attribute =>
            string.Equals(attribute.Key, "Aibou.Configuration", StringComparison.Ordinal))?.Value;
        return new GameApplicationEnvironment(isPackaged, configuration);
    }
}
