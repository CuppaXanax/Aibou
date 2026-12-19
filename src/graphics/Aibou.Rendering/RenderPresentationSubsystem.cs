using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Platform;

namespace Aibou.Rendering;

internal sealed class RenderPresentationSubsystem(
    RendererSubsystem renderer,
    IPlatformSubsystem? platform) : IEngineSubsystem
{
    public string Name => "Aibou.Rendering.Presentation";
    public int ExecutionOrder => -99;

    public void Initialize(IAibouServiceProvider services)
    {
        if (platform is null || platform.Window.NativeHandle == nint.Zero)
        {
            return;
        }

        IWindow window = platform.Window;
        renderer.RhiDevice.ConfigureSwapChain(window.NativeHandle, window.Width, window.Height);
    }

    public void Tick(FrameContext context)
    {
        if (platform is null || platform.Window.NativeHandle == nint.Zero)
        {
            return;
        }

        IWindow window = platform.Window;
        if (window.IsClosing)
        {
            context.ShouldExit = true;
            return;
        }

        if (window.TryConsumeResize(out uint width, out uint height) && width > 0 && height > 0)
        {
            renderer.Resize(width, height);
        }
    }

    public void Shutdown() { }
    public void Dispose() { }
}
