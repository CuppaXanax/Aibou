using Aibou.Core.Hosting;
using Aibou.Navigation;

namespace Aibou.Plugin.DotRecast;

/// <summary>
/// Registers DotRecast (<see cref="DotRecastNavigationWorld"/>) as the active <see cref="INavigationWorld"/> implementation.
/// </summary>
public sealed class DotRecastNavigationPlugin : IAibouPlugin
{
    /// <inheritdoc />
    public string Name => "Aibou.Plugin.DotRecast";

    /// <inheritdoc />
    public void Configure(AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSingleton<INavigationWorld>(_ => new DotRecastNavigationWorld());
    }
}
