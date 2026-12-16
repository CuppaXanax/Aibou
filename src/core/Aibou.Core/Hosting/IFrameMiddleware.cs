using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a composable per-frame middleware component compiled into a direct delegate chain during host startup.
/// </summary>
public interface IFrameMiddleware
{
    /// <summary>Invokes the next frame middleware in the pipeline.</summary>
    void Invoke([Aibou.Core.Diagnostics.FrameScoped] FrameContext context, FrameDelegate next);
}
