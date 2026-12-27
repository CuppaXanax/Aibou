using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.Rendering.Reference;
using Aibou.RHI;

namespace Aibou.Rendering.Authoring;

/// <summary>Owns the GPU resources of one generated parameter block. Dispose after GPU use.</summary>
public sealed class MaterialWriter : IDisposable
{
    private readonly IRHIDevice _device;
    private readonly PathTextureSet _textures;
    private readonly List<RHIBufferHandle> _buffers = [];
    private const int InitialBlockBytes = 4 * 16;
    private byte[] _bytes = new byte[InitialBlockBytes];
    private int _length;
    private bool _sealed;
    private bool _disposed;

    private MaterialWriter(IRHIDevice device)
    {
        _device = device;
        _textures = new(device);
    }

    /// <summary>Gets the bindless structured float4 buffer index.</summary>
    public uint Index { get; private set; }

    /// <summary>Gets the packed rows, including resolved descriptor indices.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes.AsSpan(0, _length);

    /// <summary>Places the block index and row count in a custom row on a single instance.
    /// Keep the block alive until the instance stops using it and outstanding draws finish.</summary>
    public bool Bind(RenderScene scene, uint instanceId, string row = MaterialParameterNames.Custom3)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return scene.SetMaterialCustomVector(instanceId, row, new Vector4(Index, _length / 16, 0, 0));
    }

    /// <summary>Uploads an independent snapshot. The caller owns the returned block.</summary>
    public static MaterialWriter Upload<T>(IRHIDevice device, in T parameters) where T : IMaterialParameters
    {
        ArgumentNullException.ThrowIfNull(device);
        var writer = new MaterialWriter(device);
        try
        {
            parameters.WriteParameters(writer);
            writer.Index = writer.UploadRows(writer.Bytes);
            writer._sealed = true;
            return writer;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    private uint UploadRows(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw new ArgumentException("A GPU material buffer cannot be empty.", nameof(bytes));
        }
        var handle = _device.CreateBuffer(new RHIBufferDesc((ulong)bytes.Length,
            RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 16, "MaterialRows"));
        _buffers.Add(handle);
        _device.UploadBufferData<Vector4>(handle, MemoryMarshal.Cast<byte, Vector4>(bytes));
        return _device.GetBindlessIndex(handle).Index;
    }

    private Span<byte> Reserve(string name, int offset, int size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_sealed || offset != _length || size <= 0 || size % 16 != 0)
        {
            throw new InvalidOperationException($"Invalid row for '{name}' at byte {offset}.");
        }
        _length = checked(offset + size);
        if (_length > _bytes.Length)
        {
            Array.Resize(ref _bytes, Math.Max(_length, checked(_bytes.Length * 2)));
        }
        return _bytes.AsSpan(offset, size);
    }

    /// <summary>Writes a scalar, vector or row-major matrix, zero padding the final row.</summary>
    public void Write<T>(string name, int offset, T value) where T : unmanaged
    {
        Span<byte> row = Reserve(name, offset, (Unsafe.SizeOf<T>() + 15) & ~15);
        MemoryMarshal.Write(row, in value);
    }

    /// <summary>Writes the texture descriptor and its dimensions.</summary>
    public void Write(string name, int offset, Texture2D value)
    {
        Span<uint> row = MemoryMarshal.Cast<byte, uint>(Reserve(name, offset, 16));
        var texture = value.Texture;
        row[0] = _textures.Descriptor(texture);
        row[1] = texture.Source.Width;
        row[2] = texture.Source.Height;
    }

    /// <summary>Writes clamp and point flags in the first two lanes.</summary>
    public void Write(string name, int offset, MaterialSampler value)
    {
        Span<uint> row = MemoryMarshal.Cast<byte, uint>(Reserve(name, offset, 16));
        row[0] = value.Clamp ? 1u : 0u;
        row[1] = value.Point ? 1u : 0u;
    }

    /// <summary>Writes a descriptor, element count and byte stride for tightly packed data.</summary>
    public void Write<T>(string name, int offset, MaterialBuffer<T> value) where T : unmanaged
    {
        Span<uint> row = MemoryMarshal.Cast<byte, uint>(Reserve(name, offset, 16));
        ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(value.Data);
        byte[] padded = new byte[checked(source.Length + 15) & ~15];
        source.CopyTo(padded);
        row[0] = UploadRows(padded);
        row[1] = (uint)value.Data.Length;
        row[2] = (uint)Unsafe.SizeOf<T>();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        foreach (var buffer in _buffers)
        {
            _device.DestroyBuffer(buffer);
        }
        _textures.Dispose();
    }
}
