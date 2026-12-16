namespace Aibou.Rhi.D3D12;

/// <summary>Options for creating and configuring the Direct3D 12 rendering hardware interface device.</summary>
public sealed class D3D12RhiOptions
{
    /// <summary>Optional capture or packaged shader compiler. Defaults to development DXC.</summary>
    public IShaderCompiler? ShaderCompiler { get; set; }
    /// <summary>Gets or sets the shader model used when a compile request does not specify a profile.</summary>
    public RhiShaderTarget ShaderTarget { get; set; } = RhiShaderTarget.Hlsl6_6;
    /// <summary>Enables the Direct3D 12 debug layer during device creation.</summary>
    public bool EnableDebugLayer { get; set; }
    /// <summary>Selects the GPU adapter preference used when choosing a device.</summary>
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;
    /// <summary>Initial swap-chain width in pixels.</summary>
    public uint InitialWidth { get; set; } = 1280;
    /// <summary>Initial swap-chain height in pixels.</summary>
    public uint InitialHeight { get; set; } = 720;
    /// <summary>Native window handle for the initial swap chain, or zero to defer swap-chain creation.</summary>
    public nint WindowHandle { get; set; } = nint.Zero;
}
