namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Configures initialization options for <see cref="WebGpuRhiDevice"/>.
/// </summary>
public sealed class WebGpuRhiOptions
{
    public string CanvasElementId { get; set; } = "aibou-canvas";
    public uint InitialWidth { get; set; } = 1280;
    public uint InitialHeight { get; set; } = 720;
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;
    public IWebGpuNativeBridge? Bridge { get; set; }
}
