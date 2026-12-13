using Aibou.Core.Hosting;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Registers headless Avalonia (<see cref="AvaloniaSurfaceHost"/>) with an <see cref="AibouHostBuilder"/> so Avalonia surfaces participate in managed host lifecycle and disposal.
/// </summary>
public sealed class AvaloniaPlugin : IAibouPlugin
{
    /// <inheritdoc />
    public string Name => "Aibou.Plugin.Avalonia";

    /// <inheritdoc />
    public void Configure(AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AvaloniaHeadlessRuntime.EnsureInitialized();
        builder.AddSingleton(_ => new AvaloniaSurfaceHost());
    }
}
