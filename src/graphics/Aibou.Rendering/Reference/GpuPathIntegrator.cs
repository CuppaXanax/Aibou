using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>Runs synchronous batched reference path tracing through a flattened hardware ray-tracing scene.</summary>
internal sealed class GpuPathIntegrator : IDisposable
{
    private const uint VertexStride = 3u * sizeof(float);
    private const uint GroupSize = 8u;
    private const int RootConstantWordCount = 32;
    private const uint ComputeUav0 = 5u;

    [StructLayout(LayoutKind.Sequential)]
    private struct RootConstants
    {
        public uint Width;
        public uint Height;
        public uint TlasIndex;
        public uint ResultIndex;
        public uint DataIndex;
        public uint TriangleCount;
        public uint EmitterCount;
        public uint MaxBounces;
        public Vector4 Environment;
        public uint CameraDriven;
        public uint HistoryColorOutputUavIndex;
        public uint HistoryGeometryOutputUavIndex;
        public uint HistoryCount;
        public uint PointCount;
        public uint HistoryColorIndex;
        public uint FrameNumber;
        public uint IsOrthographic;
        public uint NormalDepthIndex;
        public uint SpotCount;
        public uint HistoryGeometryIndex;
        public uint CameraDataIndex;
        public uint AlternateSampling;
        public uint BvhDataIndex;
        public uint BvhNodeCount;
        public uint RadianceCacheReadIndex;
        public uint RadianceCacheStagingIndex;
        public uint Pad0;
        public uint Pad1;
        public uint Pad2;
    }

    private readonly IRhiDevice _device;
    private readonly IRhiRayTracingCapability _rayTracing;
    private readonly RayTriangle[] _triangles;
    private readonly Vector4[] _data;
    private readonly uint[] _rootConstantScratch = new uint[RootConstantWordCount];
    private readonly Half[] _readback;
    private readonly RhiResourceBarrier[] _barrier = new RhiResourceBarrier[1];
    private readonly uint _width;
    private readonly uint _height;
    private readonly int _pixelCount;
    private readonly uint _triangleCount;
    private readonly uint _emitterCount;
    private readonly int _inputDataOffset;
    private readonly Vector3 _environment;
    private readonly RhiBufferHandle _vertexBuffer;
    private readonly RhiBufferHandle _indexBuffer;
    private readonly RhiBufferHandle _dataBuffer;
    private readonly RhiBufferHandle _unusedCacheClaims;
    private readonly RhiTextureHandle _resultTexture;
    private readonly RhiPipelineHandle _pipeline;
    private readonly RhiAccelerationStructureHandle _tlas;
    private readonly RhiAccelerationStructureHandle _blas;
    private bool _disposed;

    internal GpuPathIntegrator(IRhiDevice device, IShaderCompiler compiler, PathScene scene, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(scene);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The output dimensions must be positive.");
        }

        if (!device.Capabilities.SupportsRayTracing || device is not IRhiRayTracingCapability rayTracing)
        {
            throw new NotSupportedException($"Backend '{device.BackendName}' does not support hardware ray tracing.");
        }

        _device = device;
        _rayTracing = rayTracing;
        _width = checked((uint)width);
        _height = checked((uint)height);
        _pixelCount = checked(width * height);
        _environment = scene.Environment;
        _triangles = scene.Triangles.ToArray();
        _triangleCount = checked((uint)_triangles.Length);
        int emitterCount = scene.Emitters.Length;
        _emitterCount = checked((uint)emitterCount);
        _inputDataOffset = checked(_triangles.Length * 9 + emitterCount);
        _data = new Vector4[checked(_inputDataOffset + _pixelCount * 3)];
        _readback = new Half[checked(_pixelCount * 4)];

        if (!float.IsFinite(_environment.X) || !float.IsFinite(_environment.Y) || !float.IsFinite(_environment.Z))
        {
            throw new ArgumentException("The environment color must be finite.", nameof(scene));
        }

        ReadOnlySpan<int> emitters = scene.Emitters;
        for (int i = 0; i < _triangles.Length; i++)
        {
            RayTriangle triangle = _triangles[i];
            triangle.Validate();
            ValidateOpaqueTriangle(in triangle, i);
            PathMaterial material = scene.Material(i);
            ValidateMaterial(in material, i);
            PackTriangle(_data.AsSpan(i * 9, 9), in triangle, in material);
        }

        for (int i = 0; i < emitters.Length; i++)
        {
            int triangleIndex = emitters[i];
            if ((uint)triangleIndex >= (uint)_triangles.Length)
            {
                throw new ArgumentException($"Emitter {i} references out-of-range triangle {triangleIndex}.", nameof(scene));
            }
            _data[_triangles.Length * 9 + i] = new Vector4(triangleIndex, 0f, 0f, 0f);
        }

        RhiBufferHandle vertexBuffer = RhiBufferHandle.Invalid;
        RhiBufferHandle indexBuffer = RhiBufferHandle.Invalid;
        RhiBufferHandle dataBuffer = RhiBufferHandle.Invalid;
        RhiBufferHandle unusedCacheClaims = RhiBufferHandle.Invalid;
        RhiTextureHandle resultTexture = RhiTextureHandle.Invalid;
        RhiPipelineHandle pipeline = RhiPipelineHandle.Invalid;
        RhiAccelerationStructureHandle tlas = RhiAccelerationStructureHandle.Invalid;
        RhiAccelerationStructureHandle blas = RhiAccelerationStructureHandle.Invalid;
        try
        {
            ShaderCompileResult compute = PathTraceShader.Module.CompileShader(
                device,
                compiler,
                PathTraceShader.Entries.PathTraceCS,
                "AibouPathTraceCS",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["AIBOU_RAY_QUERY"] = "1" });
            pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = compute.Bytecode,
                EntryPoint = "PathTraceCS",
                RootConstant32BitCount = RootConstantWordCount,
                DebugName = "AibouPathTraceCSO"
            });

            resultTexture = device.CreateTexture(new RhiTextureDesc(
                _width,
                _height,
                RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.UnorderedAccess | RhiTextureUsage.CopySrc,
                DebugName: "AibouPathTraceResult"));
            dataBuffer = device.CreateBuffer(new RhiBufferDesc(
                checked((ulong)_data.Length * 16UL),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default,
                16u,
                "AibouPathTraceData"));
            device.UploadBufferData<Vector4>(dataBuffer, _data.AsSpan(0, _inputDataOffset));
            // Reference rays disable the cache via constants, but the shared shader
            // still statically uses u0 and requires a valid descriptor.
            unusedCacheClaims = device.CreateBuffer(new RhiBufferDesc(
                sizeof(uint), RhiBufferUsage.UnorderedAccess, RhiHeapType.Default,
                sizeof(uint), "AibouPathTraceUnusedCacheClaims"));

            tlas = rayTracing.CreateTopLevelAS(1u);
            if (_triangles.Length > 0)
            {
                uint vertexCount = checked(_triangleCount * 3u);
                vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)vertexCount * VertexStride),
                    RhiBufferUsage.Vertex,
                    DebugName: "AibouPathTraceVertices"));
                indexBuffer = device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)vertexCount * sizeof(uint)),
                    RhiBufferUsage.Index,
                    DebugName: "AibouPathTraceIndices"));
                UploadGeometry(device, _triangles, vertexBuffer, indexBuffer);
                blas = rayTracing.CreateBottomLevelAS(vertexBuffer, vertexCount, VertexStride, indexBuffer, vertexCount);
                BuildTlas(tlas, blas);
            }

            _vertexBuffer = vertexBuffer;
            _indexBuffer = indexBuffer;
            _dataBuffer = dataBuffer;
            _unusedCacheClaims = unusedCacheClaims;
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
            if (unusedCacheClaims.IsValid)
            {
                device.DestroyBuffer(unusedCacheClaims);
            }
            if (dataBuffer.IsValid)
            {
                device.DestroyBuffer(dataBuffer);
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

    internal void Render(ReadOnlySpan<RaySegment> rays, ReadOnlySpan<uint> seeds, Span<Vector3> output, int maxBounces)
    {
        ThrowIfDisposed();
        if (rays.Length != _pixelCount)
        {
            throw new ArgumentException("The ray count must match the output dimensions.", nameof(rays));
        }
        if (seeds.Length != _pixelCount)
        {
            throw new ArgumentException("The seed count must match the output dimensions.", nameof(seeds));
        }
        if (output.Length != _pixelCount)
        {
            throw new ArgumentException("The output length must match the configured dimensions.", nameof(output));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(maxBounces);

        for (int i = 0; i < _pixelCount; i++)
        {
            RaySegment ray = rays[i];
            bool active = ray.MaxDistance != 0f;
            if (active)
            {
                ray.Validate();
            }

            int input = _inputDataOffset + i * 3;
            _data[input] = new Vector4(ray.Origin, active ? ray.MinDistance : 0f);
            _data[input + 1] = new Vector4(ray.Direction, active ? ray.MaxDistance : 0f);
            _data[input + 2] = new Vector4(seeds[i] & 0x00ffffffu, active ? 1f : 0f, 0f, 0f);
        }

        _device.UploadBufferData<Vector4>(_dataBuffer, _data.AsSpan(_inputDataOffset),
            (ulong)_inputDataOffset * 4 * sizeof(float));
        var constants = new RootConstants
        {
            Width = _width,
            Height = _height,
            TlasIndex = _rayTracing.GetAccelerationStructureSrvIndex(_tlas),
            ResultIndex = _device.GetBindlessUavIndex(_resultTexture).Index,
            DataIndex = _device.GetBindlessIndex(_dataBuffer).Index,
            TriangleCount = _triangleCount,
            EmitterCount = _emitterCount,
            MaxBounces = checked((uint)maxBounces),
            Environment = new Vector4(_environment, 1f),
            RadianceCacheReadIndex = uint.MaxValue,
            RadianceCacheStagingIndex = uint.MaxValue
        };
        MemoryMarshal.Cast<RootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstantScratch);

        _device.BeginFrame();
        try
        {
            IRhiCommandList commandList = _device.AcquireCommandList();
            _barrier[0] = RhiResourceBarrier.Transition(
                _resultTexture,
                RhiResourceState.Common,
                RhiResourceState.UnorderedAccess);
            commandList.ResourceBarrier(_barrier);
            commandList.SetPipeline(_pipeline);
            commandList.SetRootConstants(0u, _rootConstantScratch);
            commandList.SetUnorderedAccessBuffer(ComputeUav0, _unusedCacheClaims);
            commandList.Dispatch(
                (_width + GroupSize - 1u) / GroupSize,
                (_height + GroupSize - 1u) / GroupSize,
                1u);
            _barrier[0] = RhiResourceBarrier.Transition(
                _resultTexture,
                RhiResourceState.UnorderedAccess,
                RhiResourceState.Common);
            commandList.ResourceBarrier(_barrier);
            _device.Submit(commandList);
        }
        finally
        {
            _device.EndFrame();
        }

        if (!_device.TryReadbackRgba16Float(_resultTexture, _readback, out uint readWidth, out uint readHeight) ||
            readWidth != _width || readHeight != _height)
        {
            throw new InvalidOperationException("The backend could not read back the path-tracing result.");
        }

        for (int i = 0; i < _pixelCount; i++)
        {
            int rgba = i * 4;
            output[i] = rays[i].MaxDistance == 0f
                ? Vector3.Zero
                : new Vector3((float)_readback[rgba], (float)_readback[rgba + 1], (float)_readback[rgba + 2]);
        }
    }

    private void BuildTlas(RhiAccelerationStructureHandle tlas, RhiAccelerationStructureHandle blas)
    {
        _device.BeginFrame();
        try
        {
            IRhiCommandList commandList = _device.AcquireCommandList();
            RhiRayTracingInstance instance = new()
            {
                Transform = Matrix4x4.Identity,
                InstanceId = 0u,
                InstanceMask = byte.MaxValue,
                BlasHandle = blas
            };
            _rayTracing.UpdateTopLevelAS(commandList, tlas, MemoryMarshal.CreateReadOnlySpan(ref instance, 1));
            _device.Submit(commandList);
        }
        finally
        {
            _device.EndFrame();
        }
    }

    private static void UploadGeometry(
        IRhiDevice device,
        RayTriangle[] triangles,
        RhiBufferHandle vertexBuffer,
        RhiBufferHandle indexBuffer)
    {
        Vector3[] positions = new Vector3[checked(triangles.Length * 3)];
        uint[] indices = new uint[positions.Length];
        for (int i = 0; i < triangles.Length; i++)
        {
            int vertex = i * 3;
            positions[vertex] = triangles[i].A.Position;
            positions[vertex + 1] = triangles[i].B.Position;
            positions[vertex + 2] = triangles[i].C.Position;
        }

        for (uint i = 0; i < (uint)indices.Length; i++)
        {
            indices[i] = i;
        }

        device.UploadBufferData<Vector3>(vertexBuffer, positions);
        device.UploadBufferData<uint>(indexBuffer, indices);
    }

    private static void PackTriangle(Span<Vector4> data, in RayTriangle triangle, in PathMaterial material) =>
        PathTrianglePacking.PackTriangle(data, in triangle, in material);

    private static void ValidateOpaqueTriangle(in RayTriangle triangle, int triangleIndex)
    {
        if (triangle.Surface.Alpha != 1f || triangle.Surface.AlphaCutoff != 0f || triangle.Surface.Texture is not null ||
            triangle.A.Color.W != 1f || triangle.B.Color.W != 1f || triangle.C.Color.W != 1f)
        {
            throw new NotSupportedException($"Path tracing requires opaque triangle {triangleIndex}.");
        }

        if (triangle.A.Color != triangle.B.Color || triangle.A.Color != triangle.C.Color)
        {
            throw new NotSupportedException($"Path tracing requires constant vertex colors on triangle {triangleIndex}.");
        }
    }

    private static void ValidateMaterial(in PathMaterial material, int triangleIndex)
    {
        if (!IsFinite(material.BaseColor) || !IsFinite(material.Emission) ||
            material.BaseColor.X < 0f || material.BaseColor.Y < 0f || material.BaseColor.Z < 0f ||
            material.Emission.X < 0f || material.Emission.Y < 0f || material.Emission.Z < 0f ||
            !float.IsFinite(material.Metallic) || material.Metallic is < 0f or > 1f ||
            !float.IsFinite(material.Roughness) || material.Roughness is < 0f or > 1f)
        {
            throw new ArgumentException($"Triangle {triangleIndex} has invalid path-tracing material values.");
        }
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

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
        if (_unusedCacheClaims.IsValid)
        {
            _device.DestroyBuffer(_unusedCacheClaims);
        }
        if (_dataBuffer.IsValid)
        {
            _device.DestroyBuffer(_dataBuffer);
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
