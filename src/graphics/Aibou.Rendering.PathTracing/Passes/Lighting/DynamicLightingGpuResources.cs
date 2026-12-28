using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Reference;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class DynamicLightingGpuResources : IDisposable
{
    private const uint VertexStride = 3u * sizeof(float);
    private const uint MaximumHistorySamples = 32u;
    private const int HistoryBufferCount = 2;
    private const int HybridDenoiseBufferCount = 2;
    private const int CameraDataVectorCount = 17;
    private HybridLightingBudget? _budget;
    private RHITextureHandle _continuations;
    private RHIResourceState _queueState;
    private readonly IRHIDevice _device;
    private readonly IRHIRayTracingCapability? _rayTracing;
    private readonly GpuRadianceCacheResources _radianceCache;
    private readonly PathTextureSet _textures;
    private readonly List<PathLight> _lights = [];
    private readonly List<LightProfile> _profiles = [];
    private readonly Vector4[] _cameraData = new Vector4[checked((int)CameraDataVectorCount)];
    private readonly RHIBufferHandle[] _cameraBuffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private Vector4[] _lightDataScratch = [];
    private Vector4[] _uploadDataScratch = [];
    private Vector3[] _positionsScratch = [];
    private uint[] _indicesScratch = [];
    private RHIBufferHandle _vertices;
    private RHIBufferHandle _indices;
    private RHIBufferHandle _data;
    private RHIBufferHandle _bvhData;
    private int _bvhVectorCapacity;
    private DynamicLightingRenderer? _owner;
    private PathScene? _scene;
    private Vector4[] _staticSceneData = [];
    private Vector4[] _bvhNodes = [];
    private uint _previousPositionOffset;
    private ulong _historyRevision;
    private int _dataVectorCapacity;
    private readonly RHITextureHandle[] _historyColor = new RHITextureHandle[HistoryBufferCount];
    private readonly RHITextureHandle[] _historyGeometry = new RHITextureHandle[HistoryBufferCount];
    private readonly RHITextureHandle[] _filter = new RHITextureHandle[HistoryBufferCount];
    private readonly RHITextureHandle[] _hybridDenoise = new RHITextureHandle[HybridDenoiseBufferCount];
    private readonly RHIResourceState[] _filterStates = new RHIResourceState[HistoryBufferCount];
    private readonly RHIResourceState[] _hybridDenoiseStates = new RHIResourceState[HybridDenoiseBufferCount];
    private readonly RHIResourceState[] _historyStates = new RHIResourceState[HistoryBufferCount];
    private RHIAccelerationStructureHandle _blas;
    private RHIAccelerationStructureHandle _tlas;
    private ulong _sceneRevision = ulong.MaxValue;
    private ulong _geometryRevision = ulong.MaxValue;
    private uint _triangleCount;
    private uint _emitterCount;
    private uint _emitterOffset;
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
    private Matrix4x4 _currentViewProjection;
    private uint _historyIndex;

    internal DynamicLightingGpuResources(IRHIDevice device, IRHIRayTracingCapability? rayTracing)
    {
        _device = device;
        _rayTracing = rayTracing;
        _radianceCache = new GpuRadianceCacheResources(device);
        _textures = new PathTextureSet(device);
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
        _sceneDataBytes + _geometryBufferBytes + _bvhBufferBytes + _cameraBufferBytes + _historyTextureBytes + _radianceCache.ResidentBytes +
        _textures.ResidentBytes;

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
        bool motion = geometryChanged && !ownerOrSceneChanged && _historyRevision == owner.HistoryRevision &&
            _triangleCount > 0 && _triangleCount == scene.Triangles.Length;
        bool hybrid = context.Renderer.Options.HybridLighting is not null;
        _radianceCache.EnsureAllocated();
        if (geometryChanged)
        {
            _radianceCache.Invalidate();
        }
        if (!motion)
        {
            _radianceCache.Invalidate();
            _historyCount = 0;
        }

        ReadOnlySpan<RayTriangle> triangles = scene.Triangles;
        PointCount = checked((uint)points.Length);
        SpotCount = checked((uint)spots.Length);
        uint triangleCount = checked((uint)triangles.Length);
        _triangleCount = triangleCount;
        _emitterCount = checked((uint)scene.Emitters.Length);
        _emitterOffset = checked((uint)PathSceneData.EmitterOffset(scene));
        PointDataOffset = checked((uint)PathSceneData.VectorCount(scene));
        SpotDataOffset = checked(PointDataOffset + PointCount * PathLightModule.LightStride);
        int profileOffset = checked((int)(SpotDataOffset + SpotCount * PathLightModule.LightStride));
        CollectLights(points, spots);
        int staticDataCount = checked((int)PointDataOffset);
        int dataCount = Math.Max(checked(profileOffset + _profiles.Count * PathLight.ProfileVectors), 1);
        // Raster motion vectors already include the previous pose for hybrid receivers.
        _previousPositionOffset = motion && !hybrid ? checked((uint)dataCount) : 0u;
        if (_previousPositionOffset != 0u)
        {
            dataCount = checked(dataCount + triangles.Length * 3);
            if (_uploadDataScratch.Length < dataCount)
            {
                _uploadDataScratch = new Vector4[dataCount];
            }
            for (int i = 0; i < triangles.Length; i++)
            {
                _staticSceneData.AsSpan(i * (int)PathSurfaceModule.TriangleStride, 3)
                    .CopyTo(_uploadDataScratch.AsSpan((int)_previousPositionOffset + i * 3, 3));
            }
        }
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
        if (geometryChanged && _rayTracing is null)
        {
            if (motion)
            {
                RefitBvhData(_bvhNodes, triangles);
                owner.ReportGpuRefit();
            }
            else
            {
                _bvhNodes = BuildBvhData(triangles);
            }
        }
        Vector4[] bvhData = _bvhNodes;

        if (geometryChanged)
        {
            if (!motion)
            {
                PathSceneData.Validate(scene);
                PathSceneData.WriteMaterials(_staticSceneData, scene, _textures, context.Renderer.Uploader);
                _textures.Trim(scene.MaterialEntries);
            }
            PathSceneData.WriteTriangles(_staticSceneData, scene);
            for (int i = 0; buildHardwareGeometry && i < triangles.Length; i++)
            {
                ref readonly RayTriangle triangle = ref triangles[i];
                int vertex = i * 3;
                positions[vertex] = triangle.A.Position;
                positions[vertex + 1] = triangle.B.Position;
                positions[vertex + 2] = triangle.C.Position;
                indices[vertex] = (uint)vertex;
                indices[vertex + 1] = (uint)vertex + 1u;
                indices[vertex + 2] = (uint)vertex + 2u;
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
            WriteLightData(lightData, profileOffset);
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
            WriteLightData(data.Slice(staticDataCount), profileOffset);
            if (!_data.IsValid || _dataVectorCapacity < dataCount)
            {
                DestroySceneData();
                _data = _device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)dataCount * 16UL),
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default,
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

                _bvhData = _device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)bvhData.Length * 16UL),
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default,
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
            if (motion && rayTracing is IRHIRayTracingRefitCapability refit && _blas.IsValid)
            {
                _device.UploadBufferData<Vector3>(_vertices, positions);
                refit.RefitBottomLevelAS(context.CommandList, _blas, _vertices, checked((uint)positions.Length), VertexStride);
                owner.ReportGpuRefit();
            }
            else
            {
                DestroyGeometryResources();
                _vertices = _device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)positions.Length * VertexStride),
                    RHIBufferUsage.Vertex,
                    DebugName: "DynamicLightingVertices"));
                _indices = _device.CreateBuffer(new RHIBufferDesc(
                    checked((ulong)indices.Length * sizeof(uint)),
                    RHIBufferUsage.Index,
                    DebugName: "DynamicLightingIndices"));
                _geometryBufferBytes = checked((ulong)positions.Length * VertexStride +
                    (ulong)indices.Length * sizeof(uint));
                _device.UploadBufferData<Vector3>(_vertices, positions);
                _device.UploadBufferData<uint>(_indices, indices);
                _blas = rayTracing.CreateBottomLevelAS(
                    _vertices, checked((uint)positions.Length), VertexStride, _indices, checked((uint)indices.Length));
                _tlas = rayTracing.CreateTopLevelAS(1u);
            }
            RHIRayTracingInstance instance = new()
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
        _historyRevision = owner.HistoryRevision;

        void WriteLightData(Span<Vector4> destination, int firstProfile)
        {
            const int stride = (int)PathLightModule.LightStride;
            for (int i = 0; i < _lights.Count; i++)
            {
                PathLight light = _lights[i];
                light.Pack(destination.Slice(i * stride, stride), ProfileSlot(light.Cookie), ProfileSlot(light.Ies));
            }
            for (int i = 0; i < _profiles.Count; i++)
            {
                PathLight.PackProfile(destination[(_lights.Count * stride + i * PathLight.ProfileVectors)..], _profiles[i]);
            }

            int ProfileSlot(LightProfile? profile) =>
                profile is null ? 0 : checked(firstProfile + _profiles.IndexOf(profile) * PathLight.ProfileVectors);
        }
    }

    private void CollectLights(ReadOnlySpan<PointLight> points, ReadOnlySpan<SpotLight> spots)
    {
        _lights.Clear();
        _profiles.Clear();
        foreach (ref readonly PointLight point in points)
        {
            Add(PathLight.From(in point));
        }
        foreach (ref readonly SpotLight spot in spots)
        {
            Add(PathLight.From(in spot));
        }

        void Add(in PathLight light)
        {
            _lights.Add(light);
            AddProfile(light.Cookie);
            AddProfile(light.Ies);
        }

        void AddProfile(LightProfile? profile)
        {
            if (profile is not null && !_profiles.Contains(profile))
            {
                _profiles.Add(profile);
            }
        }
    }

    internal bool EnsureHistory(RenderGraphContext context)
    {
        var budget = context.Renderer.Options.HybridLighting;
        uint width = budget?.Width ?? context.RenderWidth;
        uint height = budget?.Height ?? context.RenderHeight;
        if (_historyColor[0].IsValid && _width == width && _height == height && _budget == budget &&
            _cameraData[16].X == context.RenderWidth && _cameraData[16].Y == context.RenderHeight)
        {
            return false;
        }

        DestroyHistoryResources();
        _budget = budget;
        _width = width;
        _height = height;
        _cameraData[16] = new Vector4(context.RenderWidth, context.RenderHeight, budget?.Candidates ?? 0, budget?.RefreshPeriod ?? 0);
        for (int i = 0; i < HistoryBufferCount; i++)
        {
            _historyColor[i] = _device.CreateTexture(new RHITextureDesc(
                _width, _height, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess,
                DebugName: $"DynamicLightingHistoryColor{i}"));
            _historyGeometry[i] = _device.CreateTexture(new RHITextureDesc(
                _width, _height, RHIFormat.R32G32B32A32_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess,
                DebugName: $"DynamicLightingHistoryGeometry{i}"));
            _historyStates[i] = RHIResourceState.Common;
        }
        _historyIndex = 0;
        _historyCount = 0;
        _historyTextureBytes = checked((ulong)_width * _height * HistoryBufferCount *
            (sizeof(ushort) * 4UL + sizeof(float) * 4UL));
        if (budget is { Bounces: > 1 })
        {
            _continuations = _device.CreateTexture(new RHITextureDesc(
                checked(_width * 3), _height, RHIFormat.R32G32B32A32_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess, DebugName: "HybridContinuationQueue"));
            _queueState = RHIResourceState.Common;
            _historyTextureBytes += (ulong)_width * _height * 48;
        }
        if (budget is not null)
        {
            for (int i = 0; i < _filter.Length; i++)
            {
                _filter[i] = _device.CreateTexture(new RHITextureDesc(
                    _width, _height, RHIFormat.R16G16B16A16_Float,
                    RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess,
                    DebugName: $"HybridReservoir{i}"));
                _filterStates[i] = RHIResourceState.Common;
            }
            _historyTextureBytes += (ulong)_width * _height * HistoryBufferCount * sizeof(ushort) * 4UL;

            for (int i = 0; i < _hybridDenoise.Length; i++)
            {
                _hybridDenoise[i] = _device.CreateTexture(new RHITextureDesc(
                    _width, _height, RHIFormat.R16G16B16A16_Float,
                    RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess,
                    DebugName: $"HybridGiDenoise{i}"));
                _hybridDenoiseStates[i] = RHIResourceState.Common;
            }
            _historyTextureBytes += (ulong)_width * _height * HybridDenoiseBufferCount * 8UL;
        }
        return true;
    }

    internal void PrepareWave(IRHICommandList commands, ref DynamicPathTraceConstants constants, uint wave)
    {
        constants.PreviousPositionOffset = wave;
        if (wave > 0u)
        {
            _radianceCache.PrepareForNextTraceWave(commands);
        }
        if (wave == 0)
        {
            constants.RadianceCacheReadIndex = FilterDescriptor(commands, (int)_historyIndex, false);
            constants.RadianceCacheStagingIndex = FilterDescriptor(commands, (int)(1u - _historyIndex), true);
        }

        if (_continuations.IsValid)
        {
            const RHIResourceState uav = RHIResourceState.UnorderedAccess;
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(_continuations, _queueState, uav),
                RHIResourceBarrier.Transition(_historyColor[1u - _historyIndex], uav, uav)
            ]);
            _queueState = uav;
            constants.ResultIndex = _device.GetBindlessUavIndex(_continuations).Index;
        }
    }

    internal uint HybridDenoiseDescriptor(IRHICommandList commands, int index, bool write)
    {
        RHITextureHandle texture = _hybridDenoise[index];
        RHIResourceState target = write ? RHIResourceState.UnorderedAccess : RHIResourceState.ShaderResource;
        if (_hybridDenoiseStates[index] != target)
        {
            commands.ResourceBarrier([RHIResourceBarrier.Transition(texture, _hybridDenoiseStates[index], target)]);
            _hybridDenoiseStates[index] = target;
        }
        return write ? _device.GetBindlessUavIndex(texture).Index : _device.GetBindlessIndex(texture).Index;
    }

    internal DynamicPathTraceConstants BuildConstants(
        DynamicLightingRenderer lighting,
        in CameraState sourceCamera,
        bool cut,
        uint frameIndex,
        uint debugMode = 0u)
    {
        CameraState camera = sourceCamera;
        camera.ShiftOrigin(lighting.SnapshotOffset);
        camera.ViewportWidth = (uint)_cameraData[16].X;
        camera.ViewportHeight = (uint)_cameraData[16].Y;
        Matrix4x4 view = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up);
        // Ray and raster samples must cover the same subpixel for depth tests and TAA reconstruction.
        Matrix4x4 projection = camera.JitterOffset != Vector2.Zero
            ? camera.ProjectionMatrix : camera.CreateProjectionMatrix((float)camera.ViewportWidth / camera.ViewportHeight);
        Matrix4x4 viewProjection = view * projection;
        _currentViewProjection = viewProjection;
        if (!Matrix4x4.Invert(viewProjection, out Matrix4x4 inverseViewProjection))
        {
            throw new ArgumentException("The dynamic lighting camera view-projection matrix must be invertible.", nameof(sourceCamera));
        }

        if (cut)
        {
            _historyCount = 0;
        }
        bool stableView = !cut && _previousPositionOffset == 0u && _historyCount > 0u &&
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
            _cameraData[14] = new Vector4(sunToward, sun.CastsShadows ? 1f : 2f);
            _cameraData[15] = new Vector4(sunIrradiance, debugMode);
        }
        else
        {
            _cameraData[14] = Vector4.Zero;
            _cameraData[15] = new Vector4(0f, 0f, 0f, debugMode);
        }
        int cameraBufferSlot = (int)(frameIndex % (uint)_cameraBuffers.Length);
        RHIBufferHandle cameraBuffer = _cameraBuffers[cameraBufferSlot];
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
            EmitterOffset = _emitterOffset,
            PreviousPositionOffset = _previousPositionOffset,
            MaxBounces = _budget?.Bounces ?? 4u,
            Environment = new Vector4(lighting.CurrentScene?.Environment ?? Vector3.Zero, 1f),
            CameraDriven = 1u,
            HistoryColorOutputUavIndex = HistoryColorOutputIndex,
            HistoryGeometryOutputUavIndex = HistoryGeometryOutputIndex,
            HistoryCount = _historyCount,
            PointCount = PointCount,
            HistoryColorIndex = HistoryColorIndex,
            SpotCount = SpotCount,
            HistoryGeometryIndex = HistoryGeometryIndex,
            FrameNumber = frameIndex,
            IsOrthographic = camera.ProjectionType == CameraProjectionType.Orthographic ? 1u : 0u,
            NormalDepthIndex = 0u,
            CameraDataIndex = _device.GetBindlessIndex(cameraBuffer).Index,
            AlternateSampling = stableView ? 1u : 0u,
            RadianceCacheReadIndex = cut ? GpuRadianceCacheResources.InvalidDescriptorIndex : _radianceCache.ReadSnapshotSrvIndex,
            RadianceCacheStagingIndex = _radianceCache.StagingUavIndex,
            WorldRadianceCacheReadIndex = cut ? GpuRadianceCacheResources.InvalidDescriptorIndex : _radianceCache.ReadSnapshotSrvIndex,
            WorldRadianceCacheStagingIndex = _radianceCache.StagingUavIndex
        };
    }

    internal RHIBufferHandle RadianceCacheClaimsBuffer => _radianceCache.ClaimsBuffer;

    internal void PrepareRadianceCacheForTrace(IRHICommandList commandList, bool cut)
    {
        if (cut)
        {
            _radianceCache.Invalidate();
        }

        _radianceCache.PrepareForTrace(commandList);
    }

    internal void PrepareRadianceCacheForResolve(IRHICommandList commandList) =>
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

    internal void CompleteRadianceCacheResolve(IRHICommandList commandList) =>
        _radianceCache.CompleteResolve(commandList);

    internal uint HistoryColorWriteSrvIndex => _device.GetBindlessIndex(_historyColor[1u - _historyIndex]).Index;
    internal uint HistoryGeometryWriteSrvIndex => _device.GetBindlessIndex(_historyGeometry[1u - _historyIndex]).Index;

    internal uint FilterDescriptor(IRHICommandList commands, int index, bool write)
    {
        RHITextureHandle texture = _filter[index];
        var target = write ? RHIResourceState.UnorderedAccess : RHIResourceState.ShaderResource;
        if (_filterStates[index] != target)
        {
            commands.ResourceBarrier([RHIResourceBarrier.Transition(texture, _filterStates[index], target)]);
            _filterStates[index] = target;
        }
        return write ? _device.GetBindlessUavIndex(texture).Index : _device.GetBindlessIndex(texture).Index;
    }

    internal void TransitionOutputForDenoise(IRHICommandList commandList)
    {
        uint writeIndex = 1u - _historyIndex;
        if (_historyStates[writeIndex] == RHIResourceState.ShaderResource)
        {
            return;
        }

        Span<RHIResourceBarrier> barriers =
        [
            RHIResourceBarrier.Transition(_historyColor[writeIndex], _historyStates[writeIndex], RHIResourceState.ShaderResource),
            RHIResourceBarrier.Transition(_historyGeometry[writeIndex], _historyStates[writeIndex], RHIResourceState.ShaderResource)
        ];
        _historyStates[writeIndex] = RHIResourceState.ShaderResource;
        commandList.ResourceBarrier(barriers);
    }

    internal void TransitionHistoryIfNeeded(IRHICommandList commandList)
    {
        Span<RHIResourceBarrier> barriers = stackalloc RHIResourceBarrier[HistoryBufferCount * 2];
        int barrierCount = 0;
        for (uint i = 0; i < HistoryBufferCount; i++)
        {
            RHIResourceState targetState = i == _historyIndex
                ? RHIResourceState.ShaderResource
                : RHIResourceState.UnorderedAccess;
            if (_historyStates[i] == targetState)
            {
                continue;
            }

            barriers[barrierCount++] = RHIResourceBarrier.Transition(
                _historyColor[i], _historyStates[i], targetState);
            barriers[barrierCount++] = RHIResourceBarrier.Transition(
                _historyGeometry[i], _historyStates[i], targetState);
            _historyStates[i] = targetState;
        }

        if (barrierCount > 0)
        {
            commandList.ResourceBarrier(barriers[..barrierCount]);
        }
    }

    internal void CompleteFrame(DynamicLightingRenderer lighting)
    {
        _previousViewProjection = _currentViewProjection;
        _historyIndex = 1u - _historyIndex;
        _historyCount = Math.Min(_historyCount + 1u, MaximumHistorySamples - 1u);
        lighting.ReportHistoryFrames(_historyCount);
        _previousPositionOffset = 0;
    }

    private void DestroySceneData()
    {
        if (_data.IsValid)
        {
            _device.DestroyBuffer(_data);
            _data = RHIBufferHandle.Invalid;
        }
        _sceneDataBytes = 0;
        _dataVectorCapacity = 0;
    }

    private void DestroyGeometryResources()
    {
        if (_tlas.IsValid && _rayTracing is { } rayTracing)
        {
            rayTracing.DestroyAccelerationStructure(_tlas);
            _tlas = RHIAccelerationStructureHandle.Invalid;
        }
        if (_blas.IsValid && _rayTracing is { } blasRayTracing)
        {
            blasRayTracing.DestroyAccelerationStructure(_blas);
            _blas = RHIAccelerationStructureHandle.Invalid;
        }
        if (_indices.IsValid)
        {
            _device.DestroyBuffer(_indices);
            _indices = RHIBufferHandle.Invalid;
        }
        if (_vertices.IsValid)
        {
            _device.DestroyBuffer(_vertices);
            _vertices = RHIBufferHandle.Invalid;
        }
        _geometryBufferBytes = 0;
        if (_bvhData.IsValid)
        {
            _device.DestroyBuffer(_bvhData);
            _bvhData = RHIBufferHandle.Invalid;
        }
        _bvhVectorCapacity = 0;
        _bvhBufferBytes = 0;
        _bvhNodeCount = 0;
    }

    internal static void RefitBvhData(Span<Vector4> nodes, ReadOnlySpan<RayTriangle> triangles)
    {
        // Preorder layout: the left child's escape index is the right child. Reverse order visits children first.
        for (int i = nodes.Length - 3; i >= 0; i -= 3)
        {
            Vector4 metadata = nodes[i + 2];
            if (metadata.Y != 0f)
            {
                ref readonly var t = ref triangles[(int)DecodeBvhIndex(metadata.X)];
                Vector3 padding = new(1e-5f);
                nodes[i] = new Vector4(Vector3.Min(t.A.Position, Vector3.Min(t.B.Position, t.C.Position)) - padding, 0f);
                nodes[i + 1] = new Vector4(Vector3.Max(t.A.Position, Vector3.Max(t.B.Position, t.C.Position)) + padding, 0f);
            }
            else
            {
                int left = i + 3;
                int right = (int)DecodeBvhIndex(nodes[left + 2].Z) * 3;
                nodes[i] = Vector4.Min(nodes[left], nodes[right]);
                nodes[i + 1] = Vector4.Max(nodes[left + 1], nodes[right + 1]);
            }
        }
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
        if (_continuations.IsValid)
        {
            _device.DestroyTexture(_continuations);
            _continuations = RHITextureHandle.Invalid;
        }
        _queueState = RHIResourceState.Common;
        for (int i = 0; i < HistoryBufferCount; i++)
        {
            if (_filter[i].IsValid)
            {
                _device.DestroyTexture(_filter[i]);
                _filter[i] = RHITextureHandle.Invalid;
            }
            if (_historyColor[i].IsValid)
            {
                _device.DestroyTexture(_historyColor[i]);
                _historyColor[i] = RHITextureHandle.Invalid;
            }
            if (_historyGeometry[i].IsValid)
            {
                _device.DestroyTexture(_historyGeometry[i]);
                _historyGeometry[i] = RHITextureHandle.Invalid;
            }

            _historyStates[i] = RHIResourceState.Common;
            _filterStates[i] = RHIResourceState.Common;
        }
        for (int i = 0; i < _hybridDenoise.Length; i++)
        {
            if (_hybridDenoise[i].IsValid)
            {
                _device.DestroyTexture(_hybridDenoise[i]);
                _hybridDenoise[i] = RHITextureHandle.Invalid;
            }
            _hybridDenoiseStates[i] = RHIResourceState.Common;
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

            _cameraBuffers[i] = _device.CreateBuffer(new RHIBufferDesc(
                checked((ulong)_cameraData.Length * 4UL * sizeof(float)),
                RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload,
                16u,
                $"DynamicLightingCameraData{i}"));
            _cameraBufferBytes = checked(_cameraBufferBytes + (ulong)_cameraData.Length * 4UL * sizeof(float));
        }
    }

    internal static void StoreMatrix(Span<Vector4> vectors, Matrix4x4 matrix)
    {
        vectors[0] = new Vector4(matrix.M11, matrix.M12, matrix.M13, matrix.M14);
        vectors[1] = new Vector4(matrix.M21, matrix.M22, matrix.M23, matrix.M24);
        vectors[2] = new Vector4(matrix.M31, matrix.M32, matrix.M33, matrix.M34);
        vectors[3] = new Vector4(matrix.M41, matrix.M42, matrix.M43, matrix.M44);
    }

    public void Dispose()
    {
        DestroyGeometryResources();
        DestroySceneData();
        DestroyHistoryResources();
        _radianceCache.Dispose();
        _textures.Dispose();
        for (int i = 0; i < _cameraBuffers.Length; i++)
        {
            if (_cameraBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_cameraBuffers[i]);
                _cameraBuffers[i] = RHIBufferHandle.Invalid;
            }
        }
    }
}
