using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Rays;

/// <summary>
/// A synchronous hardware-ray-query reference scene containing one flattened world-space BLAS.
/// </summary>
public sealed class HardwareRayScene : IRayScene
{
    private const uint ResultTexelCount = 5;
    private const uint VertexStride = 3 * sizeof(float);
    private const int RootConstantWordCount = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct RootConstants
    {
        public Vector4 OriginAndMin;
        public Vector4 DirectionAndMax;
        public uint TlasSrvIndex;
        public uint ResultUavIndex;
        public uint Padding0;
        public uint Padding1;
    }

    private readonly IRhiDevice _device;
    private readonly IRhiRayTracingCapability _rayTracing;
    private readonly IRhiRayTracingRefitCapability _refit;
    private readonly RhiBufferHandle _vertexBuffer;
    private readonly RhiBufferHandle _indexBuffer;
    private readonly RhiTextureHandle _resultTexture;
    private readonly RhiPipelineHandle _pipeline;
    private readonly RhiAccelerationStructureHandle _tlas;
    private readonly RhiAccelerationStructureHandle _blas;
    private readonly uint _vertexCount;
    private readonly uint _indexCount;
    private readonly uint[] _rootConstantScratch = new uint[RootConstantWordCount];
    private readonly Half[] _readback = new Half[ResultTexelCount * 4];
    private RayTriangle[] _triangles;
    private bool _disposed;

    /// <summary>Creates a hardware-query scene from posed world-space triangles.</summary>
    public HardwareRayScene(IRhiDevice device, IShaderCompiler compiler, ReadOnlySpan<RayTriangle> triangles)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        if (!device.Capabilities.SupportsRayTracing ||
            device is not IRhiRayTracingCapability rayTracing ||
            device is not IRhiRayTracingRefitCapability refit)
        {
            throw new NotSupportedException($"Backend '{device.BackendName}' does not support hardware ray queries and BLAS refits.");
        }

        _device = device;
        _rayTracing = rayTracing;
        _refit = refit;
        _triangles = triangles.ToArray();
        ValidateTriangles(_triangles);
        _vertexCount = checked((uint)_triangles.Length * 3u);
        _indexCount = _vertexCount;

        RhiBufferHandle vertexBuffer = RhiBufferHandle.Invalid;
        RhiBufferHandle indexBuffer = RhiBufferHandle.Invalid;
        RhiTextureHandle resultTexture = RhiTextureHandle.Invalid;
        RhiPipelineHandle pipeline = RhiPipelineHandle.Invalid;
        RhiAccelerationStructureHandle tlas = RhiAccelerationStructureHandle.Invalid;
        RhiAccelerationStructureHandle blas = RhiAccelerationStructureHandle.Invalid;
        try
        {
            ShaderCompileResult compute = HardwareRayQueryShader.Module.CompileShader(
                device,
                compiler,
                HardwareRayQueryShader.Entries.HardwareRayQueryCS,
                "AibouHardwareRayQueryCS");
            pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = compute.Bytecode,
                EntryPoint = "HardwareRayQueryCS",
                RootConstant32BitCount = RootConstantWordCount,
                DebugName = "AibouHardwareRayQueryCSO"
            });

            resultTexture = device.CreateTexture(new RhiTextureDesc(
                ResultTexelCount,
                1,
                RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.UnorderedAccess | RhiTextureUsage.CopySrc,
                DebugName: "AibouHardwareRayQueryResult"));
            tlas = rayTracing.CreateTopLevelAS(1);

            if (_triangles.Length > 0)
            {
                vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)_vertexCount * VertexStride),
                    RhiBufferUsage.Vertex,
                    DebugName: "AibouHardwareRaySceneVertices"));
                indexBuffer = device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)_indexCount * sizeof(uint)),
                    RhiBufferUsage.Index,
                    DebugName: "AibouHardwareRaySceneIndices"));

                UploadGeometry(device, _triangles, vertexBuffer, indexBuffer);
                blas = rayTracing.CreateBottomLevelAS(vertexBuffer, _vertexCount, VertexStride, indexBuffer, _indexCount);
                UpdateTlas(tlas, blas);
            }

            _vertexBuffer = vertexBuffer;
            _indexBuffer = indexBuffer;
            _resultTexture = resultTexture;
            _pipeline = pipeline;
            _tlas = tlas;
            _blas = blas;
        }
        catch
        {
            if (tlas.IsValid)
            {
                rayTracing.DestroyAccelerationStructure(tlas);
            }

            if (blas.IsValid)
            {
                rayTracing.DestroyAccelerationStructure(blas);
            }

            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }

            if (resultTexture.IsValid)
            {
                device.DestroyTexture(resultTexture);
            }

            if (indexBuffer.IsValid)
            {
                device.DestroyBuffer(indexBuffer);
            }

            if (vertexBuffer.IsValid)
            {
                device.DestroyBuffer(vertexBuffer);
            }
            throw;
        }
    }

    /// <inheritdoc />
    public bool Trace(in RaySegment ray, out RayHit hit)
    {
        ThrowIfDisposed();
        ray.Validate();
        hit = default;
        if (_triangles.Length == 0)
        {
            return false;
        }

        float queryMin = ray.MinDistance;
        for (int attempt = 0; attempt < _triangles.Length; attempt++)
        {
            if (!Query(in ray, queryMin, out float distance, out uint primitiveIndex, out Vector2 barycentrics))
            {
                return false;
            }

            if (primitiveIndex >= (uint)_triangles.Length)
            {
                throw new InvalidOperationException($"Hardware ray query returned out-of-range primitive index {primitiveIndex}.");
            }

            if (RayHitResolver.TryResolve(
                in _triangles[primitiveIndex],
                in ray,
                distance,
                barycentrics,
                out hit))
            {
                return true;
            }

            float nextMin = MathF.BitIncrement(distance);
            if (!(nextMin > queryMin) || nextMin >= ray.MaxDistance)
            {
                return false;
            }

            queryMin = nextMin;
        }

        return false;
    }

    /// <inheritdoc />
    public bool Occluded(in RaySegment ray) => Trace(in ray, out _);

    /// <inheritdoc />
    public void Refit(ReadOnlySpan<RayTriangle> triangles)
    {
        ThrowIfDisposed();
        if (triangles.Length != _triangles.Length)
        {
            throw new ArgumentException("A refit must preserve the scene triangle count.", nameof(triangles));
        }

        RayTriangle[] replacement = triangles.ToArray();
        ValidateTriangles(replacement);
        for (int i = 0; i < replacement.Length; i++)
        {
            if (replacement[i].InstanceId != _triangles[i].InstanceId ||
                replacement[i].PrimitiveIndex != _triangles[i].PrimitiveIndex)
            {
                throw new ArgumentException("A refit must retain the original instance and primitive identifiers in order.", nameof(triangles));
            }
        }

        if (replacement.Length == 0)
        {
            _triangles = replacement;
            return;
        }

        UploadVertices(_device, replacement, _vertexBuffer);
        RunFrame(commandList =>
        {
            _refit.RefitBottomLevelAS(commandList, _blas, _vertexBuffer, _vertexCount, VertexStride);
            _rayTracing.UpdateTopLevelAS(commandList, _tlas, GetInstance(_blas));
        });
        replacement.CopyTo(_triangles, 0);
    }

    private bool Query(
        in RaySegment ray,
        float minDistance,
        out float distance,
        out uint primitiveIndex,
        out Vector2 barycentrics)
    {
        var constants = new RootConstants
        {
            OriginAndMin = new Vector4(ray.Origin, minDistance),
            DirectionAndMax = new Vector4(ray.Direction, ray.MaxDistance),
            TlasSrvIndex = _rayTracing.GetAccelerationStructureSrvIndex(_tlas),
            ResultUavIndex = _device.GetBindlessUavIndex(_resultTexture).Index
        };
        MemoryMarshal.Cast<RootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstantScratch);

        RunFrame(commandList =>
        {
            Span<RhiResourceBarrier> toUav = [RhiResourceBarrier.Transition(
                _resultTexture,
                RhiResourceState.Common,
                RhiResourceState.UnorderedAccess)];
            commandList.ResourceBarrier(toUav);
            commandList.SetPipeline(_pipeline);
            commandList.SetRootConstants(0, _rootConstantScratch);
            commandList.Dispatch(1, 1, 1);
            Span<RhiResourceBarrier> toCommon = [RhiResourceBarrier.Transition(
                _resultTexture,
                RhiResourceState.UnorderedAccess,
                RhiResourceState.Common)];
            commandList.ResourceBarrier(toCommon);
        });

        if (!_device.TryReadbackRgba16Float(_resultTexture, _readback, out uint width, out uint height) ||
            width != ResultTexelCount || height != 1u)
        {
            throw new InvalidOperationException("The backend could not read back the hardware ray query result.");
        }

        uint hitFlag = ReadWord(_readback, 16);
        distance = BitConverter.UInt32BitsToSingle(ReadWord(_readback, 0));
        primitiveIndex = ReadWord(_readback, 4);
        float barycentricX = BitConverter.UInt32BitsToSingle(ReadWord(_readback, 8));
        float barycentricY = BitConverter.UInt32BitsToSingle(ReadWord(_readback, 12));
        barycentrics = new Vector2(barycentricX, barycentricY);
        return hitFlag != 0;
    }

    private static uint ReadWord(ReadOnlySpan<Half> data, int offset)
    {
        return (uint)(byte)(float)data[offset] |
            ((uint)(byte)(float)data[offset + 1] << 8) |
            ((uint)(byte)(float)data[offset + 2] << 16) |
            ((uint)(byte)(float)data[offset + 3] << 24);
    }

    private void UpdateTlas(RhiAccelerationStructureHandle tlas, RhiAccelerationStructureHandle blas)
    {
        RunFrame(commandList =>
        {
            _rayTracing.UpdateTopLevelAS(commandList, tlas, GetInstance(blas));
        });
    }

    private static ReadOnlySpan<RhiRayTracingInstance> GetInstance(RhiAccelerationStructureHandle blas)
    {
        return new RhiRayTracingInstance[]
        {
            new()
            {
                Transform = Matrix4x4.Identity,
                InstanceId = 0,
                InstanceMask = byte.MaxValue,
                BlasHandle = blas
            }
        };
    }

    private static void UploadGeometry(
        IRhiDevice device,
        RayTriangle[] triangles,
        RhiBufferHandle vertexBuffer,
        RhiBufferHandle indexBuffer)
    {
        UploadVertices(device, triangles, vertexBuffer);
        uint[] indices = new uint[checked(triangles.Length * 3)];
        for (uint i = 0; i < (uint)indices.Length; i++)
        {
            indices[i] = i;
        }

        // The BLAS index buffer uses sequential indices so each hardware primitive maps to one input triangle.
        // The device upload API accepts unmanaged spans; indices are temporary CPU-side staging data.
        device.UploadBufferData(indexBuffer, indices);
    }

    private static void UploadVertices(IRhiDevice device, RayTriangle[] triangles, RhiBufferHandle vertexBuffer)
    {
        Vector3[] positions = new Vector3[checked(triangles.Length * 3)];
        for (int i = 0, vertex = 0; i < triangles.Length; i++)
        {
            positions[vertex++] = triangles[i].A.Position;
            positions[vertex++] = triangles[i].B.Position;
            positions[vertex++] = triangles[i].C.Position;
        }

        device.UploadBufferData(vertexBuffer, positions);
    }

    private static void ValidateTriangles(ReadOnlySpan<RayTriangle> triangles)
    {
        for (int i = 0; i < triangles.Length; i++)
        {
            triangles[i].Validate();
        }
    }

    private void RunFrame(Action<IRhiCommandList> record)
    {
        _device.BeginFrame();
        try
        {
            IRhiCommandList commandList = _device.AcquireCommandList();
            record(commandList);
            _device.Submit(commandList);
        }
        finally
        {
            _device.EndFrame();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_tlas.IsValid)
        {
            _rayTracing.DestroyAccelerationStructure(_tlas);
        }

        if (_blas.IsValid)
        {
            _rayTracing.DestroyAccelerationStructure(_blas);
        }

        if (_pipeline.IsValid)
        {
            _device.DestroyPipeline(_pipeline);
        }

        if (_resultTexture.IsValid)
        {
            _device.DestroyTexture(_resultTexture);
        }

        if (_indexBuffer.IsValid)
        {
            _device.DestroyBuffer(_indexBuffer);
        }

        if (_vertexBuffer.IsValid)
        {
            _device.DestroyBuffer(_vertexBuffer);
        }
    }
}
