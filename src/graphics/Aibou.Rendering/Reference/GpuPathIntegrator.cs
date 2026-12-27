using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>Runs synchronous batched reference path tracing through a flattened hardware ray-tracing scene.</summary>
internal sealed class GpuPathIntegrator : IDisposable
{
    private const uint VertexStride = 3u * sizeof(float);
    private const uint GroupSize = 8u;
    private const int RootConstantWordCount = 36;
    private const int BarrierCapacity = 2;
    private const uint ComputeUav0 = 5u;
    private const uint ComputeUav1 = 6u;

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
        public uint EmitterOffset;
        public uint PreviousPositionOffset;
        public uint MotionIndex;
        public uint WorldRadianceCacheReadIndex;
        public uint WorldRadianceCacheStagingIndex;
        public uint Padding0;
        public uint Padding1;
    }

    private readonly IRHIDevice _device;
    private readonly IRHIRayTracingCapability _rayTracing;
    private readonly RayTriangle[] _triangles;
    private readonly Vector4[] _data;
    private readonly uint[] _rootConstantScratch = new uint[RootConstantWordCount];
    private readonly Half[] _readback;
    private readonly Vector4[] _aovReadback;
    private readonly RHIResourceBarrier[] _barrier = new RHIResourceBarrier[BarrierCapacity];
    private readonly uint _width;
    private readonly uint _height;
    private readonly int _pixelCount;
    private readonly uint _triangleCount;
    private readonly uint _emitterCount;
    private readonly int _emitterOffset;
    private readonly int _inputDataOffset;
    private readonly PathTextureSet _textures;
    private readonly Vector3 _environment;
    private readonly RHIBufferHandle _vertexBuffer;
    private readonly RHIBufferHandle _indexBuffer;
    private readonly RHIBufferHandle _dataBuffer;
    private readonly RHIBufferHandle _unusedCacheClaims;
    private readonly RHIBufferHandle _aovOutputBuffer;
    private readonly RHIBufferHandle _aovReadbackBuffer;
    private readonly ulong _aovBufferBytes;
    private readonly RHITextureHandle _resultTexture;
    private readonly RHIPipelineHandle _pipeline;
    private readonly RHIAccelerationStructureHandle _tlas;
    private readonly RHIAccelerationStructureHandle _blas;
    private bool _disposed;

    internal GpuPathIntegrator(IRHIDevice device, IShaderCompiler compiler, PathScene scene, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(scene);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The output dimensions must be positive.");
        }

        if (!device.Capabilities.SupportsRayTracing || device is not IRHIRayTracingCapability rayTracing)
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
        _emitterOffset = PathSceneData.EmitterOffset(scene);
        _inputDataOffset = PathSceneData.VectorCount(scene);
        _data = new Vector4[checked(_inputDataOffset + _pixelCount * 3)];
        _readback = new Half[checked(_pixelCount * 4)];
        _aovReadback = new Vector4[checked(_pixelCount * 5)];
        _aovBufferBytes = checked((ulong)_aovReadback.Length * (ulong)Marshal.SizeOf<Vector4>());

        if (!float.IsFinite(_environment.X) || !float.IsFinite(_environment.Y) || !float.IsFinite(_environment.Z))
        {
            throw new ArgumentException("The environment color must be finite.", nameof(scene));
        }

        PathSceneData.Validate(scene);
        PathSceneData.WriteTriangles(_data, scene);
        _textures = new PathTextureSet(device);

        RHIBufferHandle vertexBuffer = RHIBufferHandle.Invalid;
        RHIBufferHandle indexBuffer = RHIBufferHandle.Invalid;
        RHIBufferHandle dataBuffer = RHIBufferHandle.Invalid;
        RHIBufferHandle unusedCacheClaims = RHIBufferHandle.Invalid;
        RHIBufferHandle aovOutputBuffer = RHIBufferHandle.Invalid;
        RHIBufferHandle aovReadbackBuffer = RHIBufferHandle.Invalid;
        RHITextureHandle resultTexture = RHITextureHandle.Invalid;
        RHIPipelineHandle pipeline = RHIPipelineHandle.Invalid;
        RHIAccelerationStructureHandle tlas = RHIAccelerationStructureHandle.Invalid;
        RHIAccelerationStructureHandle blas = RHIAccelerationStructureHandle.Invalid;
        try
        {
            ShaderCompileResult compute = PathTraceShader.Module.CompileShader(
                device,
                compiler,
                PathTraceShader.Entries.PathTraceCS,
                "AibouPathTraceCS",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["AIBOU_RAY_QUERY"] = "1",
                    ["AIBOU_PATH_AOVS"] = "1"
                });
            pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
            {
                ComputeShaderBytecode = compute.Bytecode,
                EntryPoint = "PathTraceCS",
                RootConstant32BitCount = RootConstantWordCount,
                DebugName = "AibouPathTraceCSO"
            });

            resultTexture = device.CreateTexture(new RHITextureDesc(
                _width,
                _height,
                RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.UnorderedAccess | RHITextureUsage.CopySrc,
                DebugName: "AibouPathTraceResult"));
            dataBuffer = device.CreateBuffer(new RHIBufferDesc(
                checked((ulong)_data.Length * 16UL),
                RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                16u,
                "AibouPathTraceData"));
            PathSceneData.WriteMaterials(_data, scene, _textures, uploader: null);
            device.UploadBufferData<Vector4>(dataBuffer, _data.AsSpan(0, _inputDataOffset));
            // Reference rays disable the cache via constants, but the shared shader
            // still statically uses u0 and requires a valid descriptor.
            unusedCacheClaims = device.CreateBuffer(new RHIBufferDesc(
                sizeof(uint), RHIBufferUsage.UnorderedAccess, RHIHeapType.Default,
                sizeof(uint), "AibouPathTraceUnusedCacheClaims"));
            aovOutputBuffer = device.CreateBuffer(new RHIBufferDesc(
                _aovBufferBytes,
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc,
                RHIHeapType.Default,
                (uint)Marshal.SizeOf<Vector4>(),
                "AibouPathTraceAovs"));
            aovReadbackBuffer = device.CreateBuffer(new RHIBufferDesc(
                _aovBufferBytes,
                RHIBufferUsage.CopyDst,
                RHIHeapType.Readback,
                DebugName: "AibouPathTraceAovReadback"));

            tlas = rayTracing.CreateTopLevelAS(1u);
            if (_triangles.Length > 0)
            {
                uint vertexCount = checked(_triangleCount * 3u);
                vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)vertexCount * VertexStride),
                    RHIBufferUsage.Vertex,
                    DebugName: "AibouPathTraceVertices"));
                indexBuffer = device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)vertexCount * sizeof(uint)),
                    RHIBufferUsage.Index,
                    DebugName: "AibouPathTraceIndices"));
                UploadGeometry(device, _triangles, vertexBuffer, indexBuffer);
                blas = rayTracing.CreateBottomLevelAS(vertexBuffer, vertexCount, VertexStride, indexBuffer, vertexCount);
                BuildTlas(tlas, blas);
            }

            _vertexBuffer = vertexBuffer;
            _indexBuffer = indexBuffer;
            _dataBuffer = dataBuffer;
            _unusedCacheClaims = unusedCacheClaims;
            _aovOutputBuffer = aovOutputBuffer;
            _aovReadbackBuffer = aovReadbackBuffer;
            _resultTexture = resultTexture;
            _pipeline = pipeline;
            _tlas = tlas;
            _blas = blas;
        }
        catch
        {
            _textures.Dispose();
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
            if (aovReadbackBuffer.IsValid)
            {
                device.DestroyBuffer(aovReadbackBuffer);
            }
            if (aovOutputBuffer.IsValid)
            {
                device.DestroyBuffer(aovOutputBuffer);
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

    internal void Render(
        ReadOnlySpan<RaySegment> rays,
        ReadOnlySpan<uint> seeds,
        Span<Vector3> output,
        Span<PathLayers> aovs,
        int maxBounces)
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
        if (aovs.Length != _pixelCount)
        {
            throw new ArgumentException("The AOV output length must match the configured dimensions.", nameof(aovs));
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
            EmitterOffset = (uint)_emitterOffset,
            MaxBounces = checked((uint)maxBounces),
            Environment = new Vector4(_environment, 1f),
            RadianceCacheReadIndex = uint.MaxValue,
            RadianceCacheStagingIndex = uint.MaxValue,
            WorldRadianceCacheReadIndex = uint.MaxValue,
            WorldRadianceCacheStagingIndex = uint.MaxValue
        };
        MemoryMarshal.Cast<RootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstantScratch);

        _device.BeginFrame();
        try
        {
            IRHICommandList commandList = _device.AcquireCommandList();
            _barrier[0] = RHIResourceBarrier.Transition(
                _resultTexture,
                RHIResourceState.Common,
                RHIResourceState.UnorderedAccess);
            _barrier[1] = RHIResourceBarrier.Transition(
                _aovOutputBuffer,
                RHIResourceState.Common,
                RHIResourceState.UnorderedAccess);
            commandList.ResourceBarrier(_barrier);
            commandList.SetPipeline(_pipeline);
            commandList.SetRootConstants(0u, _rootConstantScratch);
            commandList.SetUnorderedAccessBuffer(ComputeUav0, _unusedCacheClaims);
            commandList.SetUnorderedAccessBuffer(ComputeUav1, _aovOutputBuffer);
            commandList.Dispatch(
                (_width + GroupSize - 1u) / GroupSize,
                (_height + GroupSize - 1u) / GroupSize,
                1u);
            _barrier[0] = RHIResourceBarrier.Transition(
                _resultTexture,
                RHIResourceState.UnorderedAccess,
                RHIResourceState.Common);
            _barrier[1] = RHIResourceBarrier.Transition(
                _aovOutputBuffer,
                RHIResourceState.UnorderedAccess,
                RHIResourceState.CopySource);
            commandList.ResourceBarrier(_barrier);
            commandList.CopyBuffer(_aovReadbackBuffer, 0, _aovOutputBuffer, 0, _aovBufferBytes);
            commandList.BarrierBufferForHostRead(_aovReadbackBuffer);
            _barrier[0] = RHIResourceBarrier.Transition(
                _aovOutputBuffer,
                RHIResourceState.CopySource,
                RHIResourceState.Common);
            commandList.ResourceBarrier(_barrier.AsSpan(0, 1));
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
        _device.WaitIdle();
        if (!_device.TryCopyReadbackBuffer(_aovReadbackBuffer, MemoryMarshal.AsBytes(_aovReadback.AsSpan())))
        {
            throw new InvalidOperationException("The backend could not read back the path-tracing AOV buffer.");
        }

        for (int i = 0; i < _pixelCount; i++)
        {
            int rgba = i * 4;
            output[i] = rays[i].MaxDistance == 0f
                ? Vector3.Zero
                : new Vector3((float)_readback[rgba], (float)_readback[rgba + 1], (float)_readback[rgba + 2]);
            int aov = i * 5;
            aovs[i] = new PathLayers
            {
                Beauty = output[i],
                Albedo = new Vector3(_aovReadback[aov].X, _aovReadback[aov].Y, _aovReadback[aov].Z),
                Normal = new Vector3(_aovReadback[aov + 1].X, _aovReadback[aov + 1].Y, _aovReadback[aov + 1].Z),
                Direct = new Vector3(_aovReadback[aov + 2].X, _aovReadback[aov + 2].Y, _aovReadback[aov + 2].Z),
                Indirect = new Vector3(_aovReadback[aov + 3].X, _aovReadback[aov + 3].Y, _aovReadback[aov + 3].Z),
                Depth = _aovReadback[aov + 4].X
            };
        }
    }

    private void BuildTlas(RHIAccelerationStructureHandle tlas, RHIAccelerationStructureHandle blas)
    {
        _device.BeginFrame();
        try
        {
            IRHICommandList commandList = _device.AcquireCommandList();
            RHIRayTracingInstance instance = new()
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
        IRHIDevice device,
        RayTriangle[] triangles,
        RHIBufferHandle vertexBuffer,
        RHIBufferHandle indexBuffer)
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

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _textures.Dispose();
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
        if (_aovReadbackBuffer.IsValid)
        {
            _device.DestroyBuffer(_aovReadbackBuffer);
        }
        if (_aovOutputBuffer.IsValid)
        {
            _device.DestroyBuffer(_aovOutputBuffer);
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
