using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Defines a composable per-frame middleware component compiled into a direct delegate chain during host startup.
/// </summary>
public interface IFrameMiddleware
{
    /// <summary>Performs the invoke operation.</summary>
    void Invoke(FrameContext context, FrameDelegate next);
}
