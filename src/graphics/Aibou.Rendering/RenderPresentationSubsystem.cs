using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Platform;
using Aibou.RHI;

namespace Aibou.Rendering;

internal sealed class RenderPresentationSubsystem(
    RendererSubsystem renderer,
    IPlatformSubsystem? platform) : IEngineSubsystem
{
    private PhysicalDisplayOutputMode _configuredRequestedMode = PhysicalDisplayOutputMode.SdrSrgb;

    public string Name => "Aibou.Rendering.Presentation";
    public int ExecutionOrder => -99;

    public void Initialize(IAibouServiceProvider services)
    {
        if (platform is null || platform.Window.NativeHandle == nint.Zero)
        {
            return;
        }

        IWindow window = platform.Window;
        _configuredRequestedMode = GetRequestedOutputMode();
        renderer.RHIDevice.ConfigureSwapChain(window.NativeHandle, window.Width, window.Height,
            ToRHIOutputMode(_configuredRequestedMode));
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

        PhysicalDisplayOutputMode requestedMode = GetRequestedOutputMode();
        if (requestedMode != _configuredRequestedMode)
        {
            IRHIDevice device = renderer.RHIDevice;
            RHIDisplayOutputMode previousMode = device.ActualDisplayOutputMode;
            RHIFormat previousFormat = device.BackBufferFormat;
            device.ConfigureSwapChain(window.NativeHandle, window.Width, window.Height,
                ToRHIOutputMode(requestedMode));
            _configuredRequestedMode = requestedMode;
            if (device.ActualDisplayOutputMode != previousMode || device.BackBufferFormat != previousFormat)
            {
                renderer.RebuildDisplayOutputPipelines(previousFormat);
            }
        }

        if (window.TryConsumeResize(out uint width, out uint height) && width > 0 && height > 0)
        {
            renderer.Resize(width, height);
        }
    }

    public void Shutdown() { }
    public void Dispose() { }

    private PhysicalDisplayOutputMode GetRequestedOutputMode() =>
        renderer.Scene.Imaging is { ExposureSource: not PhysicalExposureSource.Legacy } imaging
            ? imaging.OutputMode
            : PhysicalDisplayOutputMode.SdrSrgb;

    private static RHIDisplayOutputMode ToRHIOutputMode(PhysicalDisplayOutputMode mode) =>
        mode switch
        {
            PhysicalDisplayOutputMode.Hdr10Pq => RHIDisplayOutputMode.Hdr10Pq,
            PhysicalDisplayOutputMode.ScRgb => RHIDisplayOutputMode.ScRgb,
            _ => RHIDisplayOutputMode.SdrSrgb
        };
}
