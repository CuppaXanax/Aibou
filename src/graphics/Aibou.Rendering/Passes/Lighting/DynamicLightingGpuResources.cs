using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Reference;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Rays;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class DynamicLightingGpuResources : IDisposable
{
    private const uint VertexStride = 3u * sizeof(float);
    private const uint MaximumHistorySamples = 32u;
    private const int HistoryBufferCount = 2;
    private const int CameraDataVectorCount = 16;
    private readonly IRhiDevice _device;
    private readonly IRhiRayTracingCapability? _rayTracing;
    private readonly GpuRadianceCacheResources _radianceCache;
    private readonly Vector4[] _cameraData = new Vector4[checked((int)CameraDataVectorCount)];
    private readonly RhiBufferHandle[] _cameraBuffers = new RhiBufferHandle[RendererResourceSet.FrameSlotCount];
    private Vector4[] _lightDataScratch = [];
    private Vector4[] _uploadDataScratch = [];
    private Vector3[] _positionsScratch = [];
    private uint[] _indicesScratch = [];
    private RhiBufferHandle _vertices;
    private RhiBufferHandle _indices;
    private RhiBufferHandle _data;
    private RhiBufferHandle _bvhData;
    private int _bvhVectorCapacity;
    private DynamicLightingRenderer? _owner;
    private PathScene? _scene;
    private Vector4[] _staticSceneData = [];
    private int _dataVectorCapacity;
    private readonly RhiTextureHandle[] _historyColor = new RhiTextureHandle[HistoryBufferCount];
    private readonly RhiTextureHandle[] _historyGeometry = new RhiTextureHandle[HistoryBufferCount];
    private readonly RhiResourceState[] _historyStates = new RhiResourceState[HistoryBufferCount];
    private RhiAccelerationStructureHandle _blas;
    private RhiAccelerationStructureHandle _tlas;
    private ulong _sceneRevision = ulong.MaxValue;
    private ulong _geometryRevision = ulong.MaxValue;
    private uint _triangleCount;
    private uint _emitterCount;
    private uint _bvhNodeCount;
    private uint _historyCount;
    private uint _width;
    private uint _height;
    private ulong _sceneDataBytes;
    private ulong _geometryBufferBytes;
    private ulong _bvhBufferBytes;
    private ulong _cameraBufferBytes;
    private ulong _historyTextureBytes;
    private Matrix4x4 _previousViewProjection;
    private uint _historyIndex;

    internal DynamicLightingGpuResources(IRhiDevice device, IRhiRayTracingCapability? rayTracing)
    {
        _device = device;
        _rayTracing = rayTracing;
        _radianceCache = new GpuRadianceCacheResources(device);
    }

    internal uint TlasIndex => _rayTracing is { } rayTracing && _tlas.IsValid
        ? rayTracing.GetAccelerationStructureSrvIndex(_tlas)
        : 0u;
    internal uint BvhDataIndex => _bvhData.IsValid ? _device.GetBindlessIndex(_bvhData).Index : 0u;
    internal uint DataIndex => _device.GetBindlessIndex(_data).Index;
    internal uint PointCount { get; private set; }
    internal uint PointDataOffset { get; private set; }
    internal uint SpotCount { get; private set; }
    internal uint SpotDataOffset { get; private set; }
    internal uint HistoryColorIndex => _device.GetBindlessIndex(_historyColor[_historyIndex]).Index;
    internal uint HistoryGeometryIndex => _device.GetBindlessIndex(_historyGeometry[_historyIndex]).Index;
    internal uint HistoryColorOutputIndex => _device.GetBindlessUavIndex(_historyColor[1u - _historyIndex]).Index;
    internal uint HistoryGeometryOutputIndex => _device.GetBindlessUavIndex(_historyGeometry[1u - _historyIndex]).Index;
    internal uint HistoryCount => _historyCount;
    internal ulong ExplicitResidentBytes =>
        _sceneDataBytes + _geometryBufferBytes + _bvhBufferBytes + _cameraBufferBytes + _historyTextureBytes + _radianceCache.ResidentBytes;

    internal void EnsureScene(
        RenderGraphContext context,
        DynamicLightingRenderer owner,
        PathScene scene,
        ReadOnlySpan<PointLight> points,
        ReadOnlySpan<SpotLight> spots,
        ulong revision,
        ulong geometryRevision)
    {
        if (ReferenceEquals(_owner, owner) && ReferenceEquals(_scene, scene) &&
            _sceneRevision == revision)
        {
            return;
        }

        bool ownerOrSceneChanged = !ReferenceEquals(_owner, owner) || !ReferenceEquals(_scene, scene);
        bool geometryChanged = ownerOrSceneChanged || _geometryRevision != geometryRevision;
        _radianceCache.EnsureAllocated();
        // Invalidate the GPU radiance cache on any scene, lighting, emissive, or geometry revision change
        // so stale pre-edit indirect radiance is cleared deterministically on the GPU resolve pass.
        _radianceCache.Invalidate();

        ReadOnlySpan<RayTriangle> triangles = scene.Triangles;
        PointCount = checked((uint)points.Length);
        SpotCount = checked((uint)spots.Length);
        uint triangleCount = checked((uint)triangles.Length);
        _triangleCount = triangleCount;
        _emitterCount = checked((uint)scene.Emitters.Length);
        PointDataOffset = checked(triangleCount * 9u + (uint)scene.Emitters.Length);
        SpotDataOffset = checked(PointDataOffset + (uint)points.Length * 2u);
        int staticDataCount = checked((int)PointDataOffset);
        int dataCount = Math.Max(checked((int)SpotDataOffset + spots.Length * 4), 1);
        bool canUpdateLightsOnly = !geometryChanged && _data.IsValid && dataCount == _dataVectorCapacity;
        if (_staticSceneData.Length < staticDataCount)
        {
            _staticSceneData = new Vector4[staticDataCount];
        }

        bool buildHardwareGeometry = geometryChanged && _rayTracing is not null;
        int vertexCount = checked(triangles.Length * 3);
        if (buildHardwareGeometry)
        {
            if (_positionsScratch.Length < vertexCount)
            {
                _positionsScratch = new Vector3[vertexCount];
            }

            if (_indicesScratch.Length < vertexCount)
            {
                _indicesScratch = new uint[vertexCount];
            }
        }

        Span<Vector3> positions = buildHardwareGeometry ? _positionsScratch.AsSpan(0, vertexCount) : default;
        Span<uint> indices = buildHardwareGeometry ? _indicesScratch.AsSpan(0, vertexCount) : default;
        Vector4[] bvhData = geometryChanged && _rayTracing is null
            ? BuildBvhData(triangles)
            : [];

        if (geometryChanged)
        {
            for (int i = 0; i < triangles.Length; i++)
            {
                RayTriangle triangle = triangles[i];
                triangle.Validate();
                if (triangle.Surface.Alpha != 1f || triangle.Surface.AlphaCutoff != 0f ||
                    triangle.Surface.Texture is not null ||
                    triangle.A.Color.W != 1f || triangle.B.Color.W != 1f || triangle.C.Color.W != 1f ||
                    triangle.A.Color != triangle.B.Color || triangle.A.Color != triangle.C.Color)
                {
                    throw new NotSupportedException(
                        $"GPU dynamic transport requires opaque triangles with constant vertex color; triangle {i} is unsupported.");
                }

                PathMaterial material = scene.Material(i);
                ValidateMaterial(material, i);
                PackTriangle(_staticSceneData.AsSpan(i * 9, 9), triangle, material);
                if (buildHardwareGeometry)
                {
                    int vertex = i * 3;
                    positions[vertex] = triangle.A.Position;
                    positions[vertex + 1] = triangle.B.Position;
                    positions[vertex + 2] = triangle.C.Position;
                    indices[vertex] = (uint)vertex;
                    indices[vertex + 1] = (uint)vertex + 1u;
                    indices[vertex + 2] = (uint)vertex + 2u;
                }
            }

            ReadOnlySpan<int> emitters = scene.Emitters;
            for (int i = 0; i < emitters.Length; i++)
            {
                _staticSceneData[triangles.Length * 9 + i] = new Vector4(emitters[i], 0f, 0f, 0f);
            }
        }

        if (canUpdateLightsOnly)
        {
            int lightDataCount = Math.Max(dataCount - staticDataCount, 0);
            if (_lightDataScratch.Length != lightDataCount)
            {
                _lightDataScratch = new Vector4[lightDataCount];
            }

            Span<Vector4> lightData = _lightDataScratch;
            WriteLightData(lightData, points, spots);
            if (lightData.Length > 0)
            {
                _device.UploadBufferData<Vector4>(
                    _data, lightData, checked((ulong)staticDataCount * sizeof(float) * 4UL));
            }
        }
        else
        {
            if (_uploadDataScratch.Length < dataCount)
            {
                _uploadDataScratch = new Vector4[dataCount];
            }

            Span<Vector4> data = _uploadDataScratch.AsSpan(0, dataCount);
            _staticSceneData.AsSpan(0, staticDataCount).CopyTo(data);
            WriteLightData(data.Slice(staticDataCount), points, spots);
            if (!_data.IsValid || _dataVectorCapacity < dataCount)
            {
                DestroySceneData();
                _data = _device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)dataCount * 16UL),
                    RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default,
                    16u,
                    "DynamicLightingSceneData"));
                _dataVectorCapacity = dataCount;
                _sceneDataBytes = checked((ulong)dataCount * 16UL);
            }

            _device.UploadBufferData<Vector4>(_data, data);
        }

        EnsureCameraBuffers();

        if (geometryChanged && _rayTracing is null && bvhData.Length > 0)
        {
            if (!_bvhData.IsValid || _bvhVectorCapacity < bvhData.Length)
            {
                if (_bvhData.IsValid)
                {
                    _device.DestroyBuffer(_bvhData);
                }

                _bvhData = _device.CreateBuffer(new RhiBufferDesc(
                    checked((ulong)bvhData.Length * 16UL),
                    RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                    RhiHeapType.Default,
                    16u,
                    "DynamicLightingBvh"));
                _bvhVectorCapacity = bvhData.Length;
                _bvhBufferBytes = checked((ulong)bvhData.Length * 16UL);
            }

            _bvhNodeCount = checked((uint)(bvhData.Length / 3));
            _device.UploadBufferData<Vector4>(_bvhData, bvhData);
        }
        else if (geometryChanged && buildHardwareGeometry && triangles.Length > 0 &&
            _rayTracing is { } rayTracing)
        {
            DestroyGeometryResources();
            _vertices = _device.CreateBuffer(new RhiBufferDesc(
                checked((ulong)positions.Length * VertexStride),
                RhiBufferUsage.Vertex,
                DebugName: "DynamicLightingVertices"));
            _indices = _device.CreateBuffer(new RhiBufferDesc(
                checked((ulong)indices.Length * sizeof(uint)),
                RhiBufferUsage.Index,
                DebugName: "DynamicLightingIndices"));
            _geometryBufferBytes = checked((ulong)positions.Length * VertexStride +
                (ulong)indices.Length * sizeof(uint));
            _device.UploadBufferData<Vector3>(_vertices, positions);
            _device.UploadBufferData<uint>(_indices, indices);
            _blas = rayTracing.CreateBottomLevelAS(
                _vertices, checked((uint)positions.Length), VertexStride, _indices, checked((uint)indices.Length));
            _tlas = rayTracing.CreateTopLevelAS(1u);
            RhiRayTracingInstance instance = new()
            {
                Transform = Matrix4x4.Identity,
                InstanceId = 0u,
                InstanceMask = byte.MaxValue,
                BlasHandle = _blas
            };
            rayTracing.UpdateTopLevelAS(context.CommandList, _tlas,
                MemoryMarshal.CreateReadOnlySpan(ref instance, 1));
        }
        else if (geometryChanged && buildHardwareGeometry && _rayTracing is { } emptySceneRayTracing)
        {
            DestroyGeometryResources();
            _tlas = emptySceneRayTracing.CreateTopLevelAS(1u);
        }

        _sceneRevision = revision;
        _geometryRevision = geometryRevision;
        _owner = owner;
        _scene = scene;
        _historyCount = 0;

        void WriteLightData(Span<Vector4> destination, ReadOnlySpan<PointLight> pointLights,
            ReadOnlySpan<SpotLight> spotLights)
        {
            for (int i = 0; i < pointLights.Length; i++)
            {
                PointLight light = pointLights[i];
                int offset = i * 2;
                destination[offset] = new Vector4(light.Position, light.Range);
                destination[offset + 1] = new Vector4(light.Color, light.Intensity);
            }
            for (int i = 0; i < spotLights.Length; i++)
            {
                SpotLight light = spotLights[i];
                int offset = checked(pointLights.Length * 2 + i * 4);
                destination[offset] = new Vector4(light.Position, light.Range);
                destination[offset + 1] = new Vector4(light.Direction, light.InnerCosAngle);
                destination[offset + 2] = new Vector4(light.Color, light.Intensity);
                destination[offset + 3] = new Vector4(light.OuterCosAngle, light.SourceRadiusMeters, 0f, 0f);
            }
        }
    }

    internal bool EnsureHistory(RenderGraphContext context)
    {
        if (_historyColor[0].IsValid && _width == context.RenderWidth && _height == context.RenderHeight)
        {
            return false;
        }

        DestroyHistoryResources();
        _width = context.RenderWidth;
        _height = context.RenderHeight;
        for (int i = 0; i < HistoryBufferCount; i++)
        {
            _historyColor[i] = _device.CreateTexture(new RhiTextureDesc(
                _width, _height, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.UnorderedAccess,
                DebugName: $"DynamicLightingHistoryColor{i}"));
            _historyGeometry[i] = _device.CreateTexture(new RhiTextureDesc(
                _width, _height, RhiFormat.R32G32B32A32_Float,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.UnorderedAccess,
                DebugName: $"DynamicLightingHistoryGeometry{i}"));
            _historyStates[i] = RhiResourceState.Common;
        }
        _historyIndex = 0;
        _historyCount = 0;
        _historyTextureBytes = checked((ulong)_width * _height * HistoryBufferCount *
            (sizeof(ushort) * 4UL + sizeof(float) * 4UL));
        return true;
    }

    internal DynamicPathTraceConstants BuildConstants(
        DynamicLightingRenderer lighting,
        in CameraState sourceCamera,
        bool cut,
        uint frameSeed,
        uint frameIndex,
        uint debugMode = 0u)
    {
        CameraState camera = sourceCamera;
        camera.ShiftOrigin(lighting.SnapshotOffset);
        camera.ViewportWidth = _width;
        camera.ViewportHeight = _height;
        Matrix4x4 view = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up);
        Matrix4x4 viewProjection = view * camera.CreateProjectionMatrix((float)_width / _height);
        if (!Matrix4x4.Invert(viewProjection, out Matrix4x4 inverseViewProjection))
        {
            throw new ArgumentException("The dynamic lighting camera view-projection matrix must be invertible.", nameof(sourceCamera));
        }

        if (cut)
        {
            _historyCount = 0;
        }
        bool stableView = !cut && _historyCount > 0u &&
            _previousViewProjection == viewProjection && _triangleCount > 0u;

        Vector3 forward = camera.Target - camera.Position;
        forward = forward.LengthSquared() > 1e-8f ? Vector3.Normalize(forward) : -Vector3.UnitZ;
        Matrix4x4 previousViewProjection = _historyCount == 0 ? viewProjection : _previousViewProjection;
        StoreMatrix(_cameraData.AsSpan(0, 4), inverseViewProjection);
        _cameraData[4] = new Vector4(camera.Position, camera.NearPlane);
        _cameraData[5] = new Vector4(forward, camera.FarPlane);
        StoreMatrix(_cameraData.AsSpan(6, 4), previousViewProjection);
        StoreMatrix(_cameraData.AsSpan(10, 4), viewProjection);
        if (lighting.SunLight is { } sun &&
            DynamicLightSampler.TryEvaluateSun(sun, out Vector3 sunToward, out Vector3 sunIrradiance))
        {
            _cameraData[14] = new Vector4(sunToward, 1f);
            _cameraData[15] = new Vector4(sunIrradiance, debugMode);
        }
        else
        {
            _cameraData[14] = Vector4.Zero;
            _cameraData[15] = new Vector4(0f, 0f, 0f, debugMode);
        }
        int cameraBufferSlot = (int)(frameIndex % (uint)_cameraBuffers.Length);
        RhiBufferHandle cameraBuffer = _cameraBuffers[cameraBufferSlot];
        _device.UploadBufferData<Vector4>(cameraBuffer, _cameraData);
        return new DynamicPathTraceConstants
        {
            Width = _width,
            Height = _height,
            TlasIndex = _tlas.IsValid ? TlasIndex : 0u,
            ResultIndex = 0u,
            DataIndex = DataIndex,
            BvhDataIndex = BvhDataIndex,
            BvhNodeCount = _bvhNodeCount,
            TriangleCount = _triangleCount,
            EmitterCount = _emitterCount,
            MaxBounces = 4u,
            Environment = new Vector4(lighting.CurrentScene?.Environment ?? Vector3.Zero, 1f),
            CameraDriven = 1u,
            HistoryColorOutputUavIndex = HistoryColorOutputIndex,
            HistoryGeometryOutputUavIndex = HistoryGeometryOutputIndex,
            HistoryCount = _historyCount,
            PointCount = PointCount,
            HistoryColorIndex = HistoryColorIndex,
            SpotCount = SpotCount,
            HistoryGeometryIndex = HistoryGeometryIndex,
            FrameSeed = frameSeed,
            IsOrthographic = camera.ProjectionType == CameraProjectionType.Orthographic ? 1u : 0u,
            NormalDepthIndex = 0u,
            CameraDataIndex = _device.GetBindlessIndex(cameraBuffer).Index,
            AlternateSampling = stableView ? 1u : 0u,
            RadianceCacheReadIndex = cut ? GpuRadianceCacheResources.InvalidDescriptorIndex : _radianceCache.ReadSnapshotSrvIndex,
            RadianceCacheStagingIndex = _radianceCache.StagingUavIndex
        };
    }

    internal RhiBufferHandle RadianceCacheClaimsBuffer => _radianceCache.ClaimsBuffer;

    internal void PrepareRadianceCacheForTrace(IRhiCommandList commandList, bool cut)
    {
        if (cut)
        {
            _radianceCache.Invalidate();
        }

        _radianceCache.PrepareForTrace(commandList);
    }

    internal void PrepareRadianceCacheForResolve(IRhiCommandList commandList) =>
        _radianceCache.PrepareForResolve(commandList);

    internal Shaders.RadianceCacheResolveShader.ConstantsData BuildRadianceCacheResolveConstants(uint frameNumber) =>
        new()
        {
            PrevSnapshotIndex = _radianceCache.ResolvePrevSrvIndex,
            NextSnapshotIndex = _radianceCache.ResolveNextUavIndex,
            StagingIndex = _radianceCache.StagingSrvIndex,
            FrameNumber = frameNumber,
            ClearMode = _radianceCache.ResolveClearMode
        };

    internal void CompleteRadianceCacheResolve(IRhiCommandList commandList) =>
        _radianceCache.CompleteResolve(commandList);

    internal uint HistoryColorWriteSrvIndex => _device.GetBindlessIndex(_historyColor[1u - _historyIndex]).Index;
    internal uint HistoryGeometryWriteSrvIndex => _device.GetBindlessIndex(_historyGeometry[1u - _historyIndex]).Index;

    internal void TransitionOutputForDenoise(IRhiCommandList commandList)
    {
        uint writeIndex = 1u - _historyIndex;
        if (_historyStates[writeIndex] == RhiResourceState.ShaderResource)
        {
            return;
        }

        Span<RhiResourceBarrier> barriers =
        [
            RhiResourceBarrier.Transition(_historyColor[writeIndex], _historyStates[writeIndex], RhiResourceState.ShaderResource),
            RhiResourceBarrier.Transition(_historyGeometry[writeIndex], _historyStates[writeIndex], RhiResourceState.ShaderResource)
        ];
        _historyStates[writeIndex] = RhiResourceState.ShaderResource;
        commandList.ResourceBarrier(barriers);
    }

    internal void TransitionHistoryIfNeeded(IRhiCommandList commandList)
    {
        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[HistoryBufferCount * 2];
        int barrierCount = 0;
        for (uint i = 0; i < HistoryBufferCount; i++)
        {
            RhiResourceState targetState = i == _historyIndex
                ? RhiResourceState.ShaderResource
                : RhiResourceState.UnorderedAccess;
            if (_historyStates[i] == targetState)
            {
                continue;
            }

            barriers[barrierCount++] = RhiResourceBarrier.Transition(
                _historyColor[i], _historyStates[i], targetState);
            barriers[barrierCount++] = RhiResourceBarrier.Transition(
                _historyGeometry[i], _historyStates[i], targetState);
            _historyStates[i] = targetState;
        }

        if (barrierCount > 0)
        {
            commandList.ResourceBarrier(barriers[..barrierCount]);
        }
    }

    internal void CompleteFrame(DynamicLightingRenderer lighting, in CameraState sourceCamera)
    {
        CameraState camera = sourceCamera;
        camera.ShiftOrigin(lighting.SnapshotOffset);
        Matrix4x4 view = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up);
        _previousViewProjection = view * camera.CreateProjectionMatrix((float)_width / _height);
        _historyIndex = 1u - _historyIndex;
        _historyCount = Math.Min(_historyCount + 1u, MaximumHistorySamples - 1u);
    }

    private void DestroySceneData()
    {
        if (_data.IsValid)
        {
            _device.DestroyBuffer(_data);
            _data = RhiBufferHandle.Invalid;
        }
        _sceneDataBytes = 0;
        _dataVectorCapacity = 0;
    }

    private void DestroyGeometryResources()
    {
        if (_tlas.IsValid && _rayTracing is { } rayTracing)
        {
            rayTracing.DestroyAccelerationStructure(_tlas);
            _tlas = RhiAccelerationStructureHandle.Invalid;
        }
        if (_blas.IsValid && _rayTracing is { } blasRayTracing)
        {
            blasRayTracing.DestroyAccelerationStructure(_blas);
            _blas = RhiAccelerationStructureHandle.Invalid;
        }
        if (_indices.IsValid)
        {
            _device.DestroyBuffer(_indices);
            _indices = RhiBufferHandle.Invalid;
        }
        if (_vertices.IsValid)
        {
            _device.DestroyBuffer(_vertices);
            _vertices = RhiBufferHandle.Invalid;
        }
        _geometryBufferBytes = 0;
        if (_bvhData.IsValid)
        {
            _device.DestroyBuffer(_bvhData);
            _bvhData = RhiBufferHandle.Invalid;
        }
        _bvhVectorCapacity = 0;
        _bvhBufferBytes = 0;
        _bvhNodeCount = 0;
    }

    internal static Vector4[] BuildBvhData(ReadOnlySpan<RayTriangle> triangles)
    {
        if (triangles.IsEmpty)
        {
            return [];
        }

        RayTriangle[] triangleArray = triangles.ToArray();
        int[] primitiveOrder = new int[triangleArray.Length];
        Vector3[] centroids = new Vector3[triangleArray.Length];
        for (int i = 0; i < triangleArray.Length; i++)
        {
            primitiveOrder[i] = i;
            RayTriangle triangle = triangleArray[i];
            centroids[i] = (triangle.A.Position + triangle.B.Position + triangle.C.Position) / 3f;
        }

        var comparer = new TriangleCentroidComparer(centroids);
        List<Vector4> nodes = new(checked(triangleArray.Length * 6 - 3));
        BuildNode(0, primitiveOrder.Length);
        return nodes.ToArray();

        int BuildNode(int start, int count)
        {
            int nodeIndex = nodes.Count / 3;
            int dataOffset = nodes.Count;
            nodes.Add(default);
            nodes.Add(default);
            nodes.Add(default);

            Vector3 boundsMin = new(float.PositiveInfinity);
            Vector3 boundsMax = new(float.NegativeInfinity);
            Vector3 centroidMin = new(float.PositiveInfinity);
            Vector3 centroidMax = new(float.NegativeInfinity);
            for (int i = start; i < start + count; i++)
            {
                int primitiveIndex = primitiveOrder[i];
                RayTriangle triangle = triangleArray[primitiveIndex];
                boundsMin = Vector3.Min(boundsMin, Vector3.Min(
                    triangle.A.Position, Vector3.Min(triangle.B.Position, triangle.C.Position)));
                boundsMax = Vector3.Max(boundsMax, Vector3.Max(
                    triangle.A.Position, Vector3.Max(triangle.B.Position, triangle.C.Position)));
                centroidMin = Vector3.Min(centroidMin, centroids[primitiveIndex]);
                centroidMax = Vector3.Max(centroidMax, centroids[primitiveIndex]);
            }
            boundsMin -= new Vector3(1e-5f);
            boundsMax += new Vector3(1e-5f);
            nodes[dataOffset] = new Vector4(boundsMin, 0f);
            nodes[dataOffset + 1] = new Vector4(boundsMax, 0f);

            if (count == 1)
            {
                nodes[dataOffset + 2] = EncodeBvhMetadata(
                    checked((uint)primitiveOrder[start]), isLeaf: true, checked((uint)(nodeIndex + 1)));
                return nodeIndex;
            }

            Vector3 extent = centroidMax - centroidMin;
            comparer.Axis = extent.X >= extent.Y && extent.X >= extent.Z
                ? 0
                : extent.Y >= extent.Z ? 1 : 2;
            Array.Sort(primitiveOrder, start, count, comparer);
            BuildNode(start, count / 2);
            BuildNode(start + count / 2, count - count / 2);
            int escapeNode = nodes.Count / 3;
            nodes[dataOffset + 2] = EncodeBvhMetadata(
                0u, isLeaf: false, checked((uint)escapeNode));
            return nodeIndex;
        }
    }

    internal static Vector4 EncodeBvhMetadata(uint primitiveIndex, bool isLeaf, uint escapeNode) =>
        new(
            BitConverter.UInt32BitsToSingle(primitiveIndex),
            isLeaf ? 1f : 0f,
            BitConverter.UInt32BitsToSingle(escapeNode),
            0f);

    internal static uint DecodeBvhIndex(float encodedIndex) => BitConverter.SingleToUInt32Bits(encodedIndex);

    internal static uint NextBvhNodeOnMiss(uint nodeIndex, float encodedEscapeNode, uint nodeCount)
    {
        uint escapeNode = DecodeBvhIndex(encodedEscapeNode);
        return escapeNode > nodeIndex && escapeNode <= nodeCount
            ? escapeNode
            : Math.Min(nodeIndex + 1u, nodeCount);
    }

    private sealed class TriangleCentroidComparer(Vector3[] centroids) : IComparer<int>
    {
        internal int Axis { get; set; }

        public int Compare(int left, int right)
        {
            float leftValue = Axis switch
            {
                0 => centroids[left].X,
                1 => centroids[left].Y,
                _ => centroids[left].Z
            };
            float rightValue = Axis switch
            {
                0 => centroids[right].X,
                1 => centroids[right].Y,
                _ => centroids[right].Z
            };
            return leftValue.CompareTo(rightValue);
        }
    }

    private void DestroyHistoryResources()
    {
        for (int i = 0; i < HistoryBufferCount; i++)
        {
            if (_historyColor[i].IsValid)
            {
                _device.DestroyTexture(_historyColor[i]);
                _historyColor[i] = RhiTextureHandle.Invalid;
            }
            if (_historyGeometry[i].IsValid)
            {
                _device.DestroyTexture(_historyGeometry[i]);
                _historyGeometry[i] = RhiTextureHandle.Invalid;
            }

            _historyStates[i] = RhiResourceState.Common;
        }
        _historyIndex = 0;
        _historyTextureBytes = 0;
    }

    private void EnsureCameraBuffers()
    {
        for (int i = 0; i < _cameraBuffers.Length; i++)
        {
            if (_cameraBuffers[i].IsValid)
            {
                continue;
            }

            _cameraBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                checked((ulong)_cameraData.Length * 4UL * sizeof(float)),
                RhiBufferUsage.ShaderResource,
                RhiHeapType.Upload,
                16u,
                $"DynamicLightingCameraData{i}"));
            _cameraBufferBytes = checked(_cameraBufferBytes + (ulong)_cameraData.Length * 4UL * sizeof(float));
        }
    }

    private static void PackTriangle(Span<Vector4> data, in RayTriangle triangle, in PathMaterial material)
    {
        data[0] = new Vector4(triangle.A.Position, triangle.Surface.TwoSided ? 1f : 0f);
        data[1] = new Vector4(triangle.B.Position, material.Metallic);
        data[2] = new Vector4(triangle.C.Position, material.Roughness);
        data[3] = new Vector4(triangle.A.Normal, 0f);
        data[4] = new Vector4(triangle.B.Normal, 0f);
        data[5] = new Vector4(triangle.C.Normal, 0f);
        data[6] = new Vector4(material.BaseColor, 0f);
        data[7] = new Vector4(material.Emission, 0f);
        data[8] = new Vector4(triangle.A.Color.X, triangle.A.Color.Y, triangle.A.Color.Z, 0f);
    }

    internal static void StoreMatrix(Span<Vector4> vectors, Matrix4x4 matrix)
    {
        vectors[0] = new Vector4(matrix.M11, matrix.M12, matrix.M13, matrix.M14);
        vectors[1] = new Vector4(matrix.M21, matrix.M22, matrix.M23, matrix.M24);
        vectors[2] = new Vector4(matrix.M31, matrix.M32, matrix.M33, matrix.M34);
        vectors[3] = new Vector4(matrix.M41, matrix.M42, matrix.M43, matrix.M44);
    }

    private static void ValidateMaterial(PathMaterial material, int triangleIndex)
    {
        if (!float.IsFinite(material.BaseColor.X + material.BaseColor.Y + material.BaseColor.Z) ||
            !float.IsFinite(material.Emission.X + material.Emission.Y + material.Emission.Z) ||
            !float.IsFinite(material.Metallic) || !float.IsFinite(material.Roughness))
        {
            throw new ArgumentException($"Triangle {triangleIndex} has non-finite path material values.");
        }
    }

    public void Dispose()
    {
        DestroyGeometryResources();
        DestroySceneData();
        DestroyHistoryResources();
        _radianceCache.Dispose();
        for (int i = 0; i < _cameraBuffers.Length; i++)
        {
            if (_cameraBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_cameraBuffers[i]);
                _cameraBuffers[i] = RhiBufferHandle.Invalid;
            }
        }
    }
}
