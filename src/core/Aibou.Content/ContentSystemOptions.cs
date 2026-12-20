using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

/// <summary>Configures asset caching, decode concurrency and limits, GPU upload buffering, and the content root.</summary>
public sealed class ContentSystemOptions
{
    /// <summary>Color quantization applied to textures registered with the content manager.</summary>
    public RetroTexturePolicy RetroTexturePolicy { get; set; } = RetroTexturePolicy.None;
    /// <summary>Gets or sets the advisory cache threshold in bytes.</summary>
    public long CacheBudgetBytes { get; set; } = 256L * 1024 * 1024;
    /// <summary>Gets or sets the optional enforced hard limit for cached content. Zero is unlimited.</summary>
    public long CacheHardLimitBytes { get; set; }
    /// <summary>Gets or sets how the content cache responds when its budget is exceeded.</summary>
    public ContentCacheBudgetPolicy CacheBudgetPolicy { get; set; } = ContentCacheBudgetPolicy.Observe;
    /// <summary>Maximum number of concurrent decode operations.</summary>
    public int MaxConcurrentLoads { get; set; } = 4;
    /// <summary>Maximum number of distinct load operations waiting for a decode slot.</summary>
    public int MaxQueuedLoads { get; set; } = 1024;
    /// <summary>Maximum encoded asset size accepted by a load or reload.</summary>
    public long MaxAssetBytes { get; set; } = 256L * 1024 * 1024;
    /// <summary>Maximum time allowed for a shared decode operation.</summary>
    public TimeSpan LoadTimeout { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>Capacity of the bounded renderer upload queue.</summary>
    public int UploadQueueCapacity { get; set; } = 1024;
    /// <summary>Gets or sets the content root.</summary>
    public string ContentRoot { get; set; } = AppContext.BaseDirectory;
}
