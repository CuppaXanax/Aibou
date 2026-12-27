namespace Aibou.RHI.WebGpu;

/// <summary>
/// Configures initialization options for <see cref="WebGpuRHIDevice"/>.
/// </summary>
public sealed class WebGpuRHIOptions
{
    /// <summary>Optional capture or packaged shader compiler. Defaults to development WGSL encoding.</summary>
    public IShaderCompiler? ShaderCompiler { get; set; }
    /// <summary>Gets or sets the canvas element ID.</summary>
    public string CanvasElementId { get; set; } = "aibou-canvas";
    /// <summary>Gets or sets the initial width.</summary>
    public uint InitialWidth { get; set; } = 1280;
    /// <summary>Gets or sets the initial height.</summary>
    public uint InitialHeight { get; set; } = 720;
    /// <summary>Gets or sets the adapter preference.</summary>
    public RHIAdapterPreference AdapterPreference { get; set; } = RHIAdapterPreference.Default;
    /// <summary>Gets or sets the root constant ring slots.</summary>
    public int RootConstantRingSlots { get; set; } = 8192;
    /// <summary>Required device bridge. For headless validation explicitly assign a <see cref="NullWebGpuBridge"/>.</summary>
    public IWebGpuNativeBridge? Bridge { get; set; }
}
