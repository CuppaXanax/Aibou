using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Uploads indexed triangle geometry as shader-readable structured buffers.</summary>
public sealed class GpuVfxMesh : IDisposable
{
    private readonly IRhiDevice _device;
    private RhiBufferHandle _vertices;
    private RhiBufferHandle _indices;
    private RhiResourceState _state = RhiResourceState.Common;

    /// <summary>Uploads non-empty triangle-list geometry.</summary>
    public GpuVfxMesh(IRhiDevice device, ReadOnlySpan<VfxMeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (vertices.IsEmpty || indices.IsEmpty || indices.Length % 3 != 0)
        {
            throw new ArgumentException("Mesh geometry requires vertices and a non-empty triangle-list index buffer.");
        }
        for (int i = 0; i < indices.Length; i++)
        {
            if (indices[i] >= vertices.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(indices), "Every mesh index must reference an uploaded vertex.");
            }
        }

        _device = device;
        VertexCount = (uint)vertices.Length;
        IndexCount = (uint)indices.Length;
        _vertices = device.CreateBuffer(new RhiBufferDesc((ulong)vertices.Length * 24UL,
            RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 24, "VfxMeshVertices"));
        try
        {
            _indices = device.CreateBuffer(new RhiBufferDesc((ulong)indices.Length * sizeof(uint),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, sizeof(uint), "VfxMeshIndices"));
            device.UploadBufferData(_vertices, vertices);
            device.UploadBufferData(_indices, indices);
        }
        catch
        {
            if (_indices.IsValid)
            {
                device.DestroyBuffer(_indices);
                _indices = default;
            }
            device.DestroyBuffer(_vertices);
            _vertices = default;
            throw;
        }
    }

    /// <summary>Shader-resource buffer of <see cref="VfxMeshVertex"/> values.</summary>
    public RhiBufferHandle VertexBuffer => _vertices;
    /// <summary>Shader-resource buffer of 32-bit indices.</summary>
    public RhiBufferHandle IndexBuffer => _indices;
    /// <summary>Number of uploaded vertices.</summary>
    public uint VertexCount { get; }
    /// <summary>Number of uploaded indices.</summary>
    public uint IndexCount { get; }

    /// <summary>Binds vertex/index SRVs and mesh counts at caller-selected locations.</summary>
    public void Bind(IRhiCommandList commands, uint group, uint vertexSlot, uint indexSlot,
        uint constantsGroup, uint constantsSlot)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(!_vertices.IsValid || !_indices.IsValid, this);
        if (_state != RhiResourceState.ShaderResource)
        {
            commands.ResourceBarrier([
                RhiResourceBarrier.Transition(_vertices, _state, RhiResourceState.ShaderResource),
                RhiResourceBarrier.Transition(_indices, _state, RhiResourceState.ShaderResource)
            ]);
            _state = RhiResourceState.ShaderResource;
        }
        commands.SetShaderBuffer(group, vertexSlot, RhiBindingKind.ReadOnlyStorageBuffer, _vertices);
        commands.SetShaderBuffer(group, indexSlot, RhiBindingKind.ReadOnlyStorageBuffer, _indices);
        var info = new VfxMeshInfo { Counts = new UInt4(VertexCount, IndexCount, 0, 0) };
        commands.SetShaderConstants(constantsGroup, constantsSlot,
            MemoryMarshal.Cast<VfxMeshInfo, uint>(MemoryMarshal.CreateReadOnlySpan(ref info, 1)));
    }

    /// <summary>Releases both SRVs after all recorded uses have completed.</summary>
    public void Dispose()
    {
        if (_indices.IsValid)
        {
            _device.DestroyBuffer(_indices);
            _indices = default;
        }
        if (_vertices.IsValid)
        {
            _device.DestroyBuffer(_vertices);
            _vertices = default;
        }
    }
}
