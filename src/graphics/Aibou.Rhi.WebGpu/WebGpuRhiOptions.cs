namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Configures initialization options for <see cref="WebGpuRhiDevice"/>.
/// </summary>
public sealed class WebGpuRhiOptions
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
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;
    /// <summary>Gets or sets the root constant ring slots.</summary>
    public int RootConstantRingSlots { get; set; } = 8192;
    /// <summary>Required device bridge. For headless validation explicitly assign a <see cref="NullWebGpuBridge"/>.</summary>
    public IWebGpuNativeBridge? Bridge { get; set; }
}
