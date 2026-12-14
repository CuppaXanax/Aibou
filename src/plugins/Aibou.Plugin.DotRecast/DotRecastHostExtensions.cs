using Aibou.Core.Hosting;

namespace Aibou.Plugin.DotRecast;

/// <summary>Host builder extension methods for registering the DotRecast navigation plugin.</summary>
public static class DotRecastHostExtensions
{
    /// <summary>Registers <see cref="DotRecastNavigationPlugin"/> with the host builder.</summary>
    /// <param name="builder">Host builder to configure.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static AibouHostBuilder UseDotRecastNavigation(this AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin<DotRecastNavigationPlugin>();
    }
}
