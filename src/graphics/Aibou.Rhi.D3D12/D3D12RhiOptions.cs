namespace Aibou.Rhi.D3D12;

/// <summary>Represents d 3D 12r hi options.</summary>
public sealed class D3D12RhiOptions
{
    /// <summary>Optional capture or packaged shader compiler. Defaults to development DXC.</summary>
    public IShaderCompiler? ShaderCompiler { get; set; }
    /// <summary>Gets or sets the shader model used when a compile request does not specify a profile.</summary>
    public RhiShaderTarget ShaderTarget { get; set; } = RhiShaderTarget.Hlsl6_6;
    /// <summary>Gets or sets the enable debug layer.</summary>
    public bool EnableDebugLayer { get; set; }
    /// <summary>Gets or sets the adapter preference.</summary>
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;
    /// <summary>Gets or sets the initial width.</summary>
    public uint InitialWidth { get; set; } = 1280;
    /// <summary>Gets or sets the initial height.</summary>
    public uint InitialHeight { get; set; } = 720;
    /// <summary>Gets or sets the window handle.</summary>
    public nint WindowHandle { get; set; } = nint.Zero;
}
