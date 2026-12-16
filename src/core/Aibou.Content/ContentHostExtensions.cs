using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

/// <summary>Host-builder extensions for configuring the content manager and registering content providers.</summary>
public static class ContentHostExtensions
{
    /// <summary>Adds content system.</summary>
    public static AibouHostBuilder AddContentSystem(this AibouHostBuilder builder, Action<ContentSystemOptions>? configure = null)
    {
        var opts = new ContentSystemOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSubsystem(sp => new ContentManager(opts, sp.GetRequiredService<MemoryBudgetTracker>()));
        builder.AddSingleton<IContentManager>(sp => sp.GetRequiredService<ContentManager>());
        return builder;
    }

    /// <summary>Adds content provider.</summary>
    public static AibouHostBuilder AddContentProvider<TProvider>(this AibouHostBuilder builder, Func<IAibouServiceProvider, TProvider> factory)
        where TProvider : class, IContentProvider
    {
        builder.AddSingleton<IContentProvider>(factory);
        return builder;
    }
}
