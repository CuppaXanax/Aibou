namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a modular packaging and composition unit that registers subsystems, render passes, content providers, or simulation systems with <see cref="AibouHostBuilder"/>.
/// </summary>
public interface IAibouPlugin
{
    string Name { get; }
    Version Version => new(1, 0, 0);
    void Configure(AibouHostBuilder builder);
}
