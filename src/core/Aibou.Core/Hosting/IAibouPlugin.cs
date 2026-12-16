namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a modular packaging and composition unit that registers subsystems, render passes, content providers, or simulation systems with <see cref="AibouHostBuilder"/>.
/// </summary>
public interface IAibouPlugin
{
    /// <summary>Gets the stable identifier used to register and diagnose this plugin.</summary>
    string Name { get; }
    /// <summary>Gets the version.</summary>
    Version Version => new(1, 0, 0);
    /// <summary>Registers this plugin's services and engine subsystems with the host builder.</summary>
    void Configure(AibouHostBuilder builder);
}
