using System.Runtime.CompilerServices;
using TerraFX.Interop.DirectX;

namespace Aibou.RHI.D3D12;

/// <summary>
/// Writes pointer-aligned D3D12 pipeline state stream subobjects into a stack-allocated buffer for <c>ID3D12Device2::CreatePipelineState</c>.
/// </summary>
internal unsafe ref struct MeshPsoStreamWriter
{
    private readonly byte* _basePtr;
    private readonly int _capacity;
    private int _offset;

    /// <summary>
    /// Initializes a stream writer over the given byte buffer.
    /// </summary>
    /// <param name="buffer">Pointer to the destination byte buffer.</param>
    /// <param name="capacity">Total buffer capacity in bytes.</param>
    public MeshPsoStreamWriter(byte* buffer, int capacity)
    {
        _basePtr = buffer;
        _capacity = capacity;
        _offset = 0;
    }

    /// <summary>
    /// Gets the final pointer-aligned byte size written to the stream.
    /// </summary>
    public nuint SizeInBytes => (nuint)Align(_offset, sizeof(nint));

    /// <summary>
    /// Appends a subobject header and payload with proper pointer and payload alignment.
    /// </summary>
    /// <typeparam name="T">Unmanaged subobject payload type.</typeparam>
    /// <param name="type">The D3D12 subobject type tag.</param>
    /// <param name="value">The payload value to write.</param>
    /// <param name="payloadAlignment">The natural alignment of <typeparamref name="T"/> in native C++.</param>
    public void Write<T>(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE type, in T value, int payloadAlignment) where T : unmanaged
    {
        _offset = Align(_offset, sizeof(nint));
        int payloadOffset = Align(_offset + sizeof(int), payloadAlignment);
        int end = payloadOffset + sizeof(T);
        if (end > _capacity)
        {
            throw new InvalidOperationException("Mesh PSO stream buffer capacity exceeded.");
        }

        Unsafe.WriteUnaligned(_basePtr + _offset, (int)type);
        Unsafe.WriteUnaligned(_basePtr + payloadOffset, value);
        _offset = end;
    }

    private static int Align(int value, int alignment) => (value + (alignment - 1)) & ~(alignment - 1);
}
