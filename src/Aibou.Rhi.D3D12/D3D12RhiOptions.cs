namespace Aibou.Rhi.D3D12;

public sealed class D3D12RhiOptions
{
    public bool EnableDebugLayer { get; set; } = false;
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;
    public uint InitialWidth { get; set; } = 1280;
    public uint InitialHeight { get; set; } = 720;
    public nint WindowHandle { get; set; } = nint.Zero;
}
