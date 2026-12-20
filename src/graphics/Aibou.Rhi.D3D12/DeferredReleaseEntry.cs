namespace Aibou.Rhi.D3D12;

/// <summary>
/// Tracks a native COM resource pointer awaiting release once the GPU reaches <see cref="RetireFenceValue"/>.
/// </summary>
internal struct DeferredReleaseEntry
{
    public nint ComObjectPtr;
    public ulong RetireFenceValue;
    public uint PipelineSlotToFree;
    public uint BindlessSlotToFree;
    public uint BindlessUavSlotToFree;
    public uint AccelSlotToFree;
    public uint BufferSlotToFree;
    public uint TextureSlotToFree;
}
