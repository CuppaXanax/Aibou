using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Composable frame middleware (ASP.NET Core-inspired), compiled into a direct delegate chain at startup.
/// </summary>
public interface IFrameMiddleware
{
    void Invoke(FrameContext context, FrameDelegate next);
}
