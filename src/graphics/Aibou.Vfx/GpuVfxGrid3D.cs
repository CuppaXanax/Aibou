using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Owns the shader-resource buffer for a <see cref="VfxGrid3D"/> field.</summary>
public sealed class GpuVfxGrid3D : IDisposable
{
    private readonly IRhiDevice _device;
    private RhiBufferHandle _buffer;
    private RhiResourceState _state = RhiResourceState.Common;

    internal GpuVfxGrid3D(IRhiDevice device, VfxGrid3D grid, ReadOnlySpan<Float4> values)
    {
        _device = device;
        Width = (uint)grid.Width;
        Height = (uint)grid.Height;
        Depth = (uint)grid.Depth;
        Origin = grid.Origin;
        Spacing = grid.Spacing;
        _buffer = device.CreateBuffer(new RhiBufferDesc((ulong)values.Length * 16UL,
            RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 16,
            "VfxGrid3D"));
        try
        {
            device.UploadBufferData(_buffer, values);
        }
        catch
        {
            device.DestroyBuffer(_buffer);
            _buffer = default;
            throw;
        }
    }

    /// <summary>SRV containing float4 values in Z/Y/X nested row-major order.</summary>
    public RhiBufferHandle Buffer => _buffer;
    /// <summary>Number of samples on X.</summary>
    public uint Width { get; }
    /// <summary>Number of samples on Y.</summary>
    public uint Height { get; }
    /// <summary>Number of samples on Z.</summary>
    public uint Depth { get; }
    /// <summary>World position of sample (0,0,0).</summary>
    public Vector3 Origin { get; }
    /// <summary>World distance between adjacent samples.</summary>
    public float Spacing { get; }

    /// <summary>Binds the SRV and its metadata constants at caller-selected shader locations.</summary>
    public void Bind(IRhiCommandList commands, uint bufferGroup, uint bufferSlot, uint constantsGroup, uint constantsSlot)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(!_buffer.IsValid, this);
        if (_state != RhiResourceState.ShaderResource)
        {
            commands.ResourceBarrier([RhiResourceBarrier.Transition(_buffer, _state, RhiResourceState.ShaderResource)]);
            _state = RhiResourceState.ShaderResource;
        }
        var info = new VfxGrid3DInfo
        {
            OriginSpacing = new Float4(Origin.X, Origin.Y, Origin.Z, Spacing),
            Dimensions = new UInt4(Width, Height, Depth, 0)
        };
        BindField(commands, _buffer, info, bufferGroup, bufferSlot, constantsGroup, constantsSlot);
    }

    internal static void BindField(IRhiCommandList commands, RhiBufferHandle buffer, VfxGrid3DInfo info,
        uint bufferGroup, uint bufferSlot, uint constantsGroup, uint constantsSlot)
    {
        commands.SetShaderBuffer(bufferGroup, bufferSlot, RhiBindingKind.ReadOnlyStorageBuffer, buffer);
        commands.SetShaderConstants(constantsGroup, constantsSlot,
            MemoryMarshal.Cast<VfxGrid3DInfo, uint>(MemoryMarshal.CreateReadOnlySpan(ref info, 1)));
    }

    /// <summary>Releases the SRV after all recorded uses have completed.</summary>
    public void Dispose()
    {
        if (_buffer.IsValid)
        {
            _device.DestroyBuffer(_buffer);
            _buffer = default;
        }
    }
}
