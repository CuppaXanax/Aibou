namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a modular packaging and composition unit that registers subsystems, render passes, content providers, or simulation systems with <see cref="AibouHostBuilder"/>.
/// </summary>
public interface IAibouPlugin
{
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Gets the version.</summary>
    Version Version => new(1, 0, 0);
    /// <summary>Performs the configure operation.</summary>
    void Configure(AibouHostBuilder builder);
}
