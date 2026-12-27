using System.Runtime.InteropServices;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Uploads indexed triangle geometry as shader-readable structured buffers.</summary>
public sealed class GpuVFXMesh : IDisposable
{
    private readonly IRHIDevice _device;
    private RHIBufferHandle _vertices;
    private RHIBufferHandle _indices;
    private RHIResourceState _state = RHIResourceState.Common;

    /// <summary>Uploads non-empty triangle-list geometry.</summary>
    public GpuVFXMesh(IRHIDevice device, ReadOnlySpan<VFXMeshVertex> vertices, ReadOnlySpan<uint> indices)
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
        _vertices = device.CreateBuffer(new RHIBufferDesc((ulong)vertices.Length * 32UL,
            RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 32, "VFXMeshVertices"));
        try
        {
            _indices = device.CreateBuffer(new RHIBufferDesc((ulong)indices.Length * sizeof(uint),
                RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, sizeof(uint), "VFXMeshIndices"));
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

    /// <summary>Shader-resource buffer of <see cref="VFXMeshVertex"/> values.</summary>
    public RHIBufferHandle VertexBuffer => _vertices;
    /// <summary>Shader-resource buffer of 32-bit indices.</summary>
    public RHIBufferHandle IndexBuffer => _indices;
    /// <summary>Number of uploaded vertices.</summary>
    public uint VertexCount { get; }
    /// <summary>Number of uploaded indices.</summary>
    public uint IndexCount { get; }

    /// <summary>Binds vertex/index SRVs and mesh counts at caller-selected locations.</summary>
    public void Bind(IRHICommandList commands, uint group, uint vertexSlot, uint indexSlot,
        uint constantsGroup, uint constantsSlot)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ObjectDisposedException.ThrowIf(!_vertices.IsValid || !_indices.IsValid, this);
        if (_state != RHIResourceState.ShaderResource)
        {
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(_vertices, _state, RHIResourceState.ShaderResource),
                RHIResourceBarrier.Transition(_indices, _state, RHIResourceState.ShaderResource)
            ]);
            _state = RHIResourceState.ShaderResource;
        }
        commands.SetShaderBuffer(group, vertexSlot, RHIBindingKind.ReadOnlyStorageBuffer, _vertices);
        commands.SetShaderBuffer(group, indexSlot, RHIBindingKind.ReadOnlyStorageBuffer, _indices);
        var info = new VFXMeshInfo { Counts = new UInt4(VertexCount, IndexCount, 0, 0) };
        commands.SetShaderConstants(constantsGroup, constantsSlot,
            MemoryMarshal.Cast<VFXMeshInfo, uint>(MemoryMarshal.CreateReadOnlySpan(ref info, 1)));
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
