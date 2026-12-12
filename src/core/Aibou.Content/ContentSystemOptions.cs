using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

public sealed class ContentSystemOptions
{
    /// <summary>Color quantization applied to textures registered with the content manager.</summary>
    public RetroTexturePolicy RetroTexturePolicy { get; set; } = RetroTexturePolicy.None;
    public long CacheBudgetBytes { get; set; } = 256L * 1024 * 1024;
    public string ContentRoot { get; set; } = AppContext.BaseDirectory;
}
