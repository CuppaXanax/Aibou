using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;

namespace Aibou.Rendering.Dispatch;

/// <summary>
/// Owns per-frame ring-buffered GPU constant and structured buffers (view constants, lighting constants,
/// sorted <see cref="ObjectDataBlock"/> staging, local lights, and clustered lighting buffers).
/// </summary>
internal sealed class FrameObjectUploader : IDisposable
{
    private const ulong FrameCbStride = 512;
    internal const int MaxViewsPerFrame = RenderScene.MaxViews;
    private const int ViewConstantCategoryCount = 8;
    private const int ViewConstantSlotsPerCategory = RenderScene.MaxViews * 2;
    private const int ViewFrameCbCapacity = ViewConstantSlotsPerCategory * ViewConstantCategoryCount * (ScreenViewCollection.MaxViews + 1);
    private const ulong LightingCbStride = 1024;
    private const uint LocalLightsExplicitSrvSlot = 13;
    private const uint LightGridExplicitSrvSlot = 14;
    private const uint ClusterLightIndexExplicitSrvSlot = 15;
    private const uint LocalShadowDataExplicitSrvSlot = 16;
    private const uint LightProfileExplicitSrvSlot = 18;
    private const uint LocalShadowAtlasTextureSlot = 14;
    private const uint BakedLightmapTextureSlot = 15;

    private const byte StageFlagOpaque = 1 << 0;
    private const byte StageFlagHair = 1 << 1;
    private const byte StageFlagHairShadow = 1 << 2;
    private const byte StageFlagOutline = 1 << 3;
    private const byte StageFlagTransparent = 1 << 4;
    private const byte StageFlagEyesOverlay = 1 << 5;

    private readonly RendererSubsystem _renderer;
    private readonly IRHIDevice _device;
    private readonly int _frameCbCapacity;
    private bool _simplePoints;
    internal bool HasOnlySimplePointLights => _simplePoints;
    private readonly int _localShadowSlotBudget;
    private readonly RendererOptions _options;
    private readonly RenderScene _scene;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly BonePaletteAllocator _bones;
    private readonly LightProfileGpuBuffer _lightProfiles;

    private readonly ObjectStageSortKey[] _stageSortScratch;
    private readonly Vector4[] _stageBounds;
    private int _denseOrderLength;
    private readonly ResolvedStageData[] _resolvedStageScratch;
    private readonly byte[] _lodScratch;
    private ObjectDataBlock[] _objectDataStaging;
    private readonly int[] _objectCapacities = new int[RendererResourceSet.FrameSlotCount];
    private readonly uint[] _instanceObjectIndices;
    private readonly uint[] _virtualGeometryObjectIndices;
    private int _stagedInstanceCount;
    private int _opaqueStagedCount;
    private byte _sceneStageFlagsMask;
    private bool _hasPotentialGpuVisibilityDraws;

    private readonly RHIBufferHandle[] _frameCbSlots = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly RHIBufferHandle[] _lightingCbSlots = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private int _objectRecordCount;
    private readonly RHIBufferHandle[] _objectBuffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private RHITextureHandle _bakedLightmapTexture;
    private Baking.BakedLightmap? _uploadedBakedLightmap;
    private int _uploadedBakedLightmapWidth;
    private int _uploadedBakedLightmapHeight;
    private Half[] _bakedLightmapUploadScratch = [];
    private readonly RHIBufferHandle[] _localLightBuffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly RHIBufferHandle[] _localShadowBuffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private RHIBufferHandle _clusterAabbsBuffer;
    private RHIBufferHandle _lightGridBuffer;
    private RHIBufferHandle _clusterLightIndexBuffer;

    private int _frameViewCursor;
    private int _currentFrameSlot;
    private int _currentViewIndex = -1;

    internal bool ClusteredLightingReady { get; set; }
    internal int CurrentFrameSlot => _currentFrameSlot;
    internal int StagedInstanceCount => _stagedInstanceCount;
    internal int OpaqueStagedCount => _opaqueStagedCount;
    internal bool HasStagedTransparent => (_sceneStageFlagsMask & StageFlagTransparent) != 0;
    internal bool HasStagedHairShadow => (_sceneStageFlagsMask & StageFlagHairShadow) != 0;
    internal bool HasStagedOutline => (_sceneStageFlagsMask & StageFlagOutline) != 0;
    internal bool HasStagedEyesOverlay => (_sceneStageFlagsMask & StageFlagEyesOverlay) != 0;
    internal bool HasPotentialGpuVisibilityDraws => _hasPotentialGpuVisibilityDraws;
    internal RHIBufferHandle CurrentFrameCb => _frameCbSlots[_currentFrameSlot];
    internal RHIBufferHandle LightingConstantBuffer => _lightingCbSlots[_currentFrameSlot];
    internal ulong LightingConstantBufferOffset => _currentViewIndex >= 0
        ? (ulong)(_currentViewIndex + 1) * LightingCbStride
        : 0;
    internal RHIBufferHandle CurrentObjectBuffer => _objectBuffers[_currentFrameSlot];
    internal RHIBufferHandle CurrentLocalLightsBuffer => _localLightBuffers[_currentFrameSlot];
    internal RHIBufferHandle ClusterAabbsBuffer => _clusterAabbsBuffer;
    internal RHIBufferHandle LightGridBuffer => _lightGridBuffer;
    internal RHIBufferHandle ClusterLightIndexBuffer => _clusterLightIndexBuffer;

    private ulong _raySurfaceFrame = ulong.MaxValue;
    private int _raySurfaceView;
    private ulong _raySurfaceOffset;

    private MaterialRegistry? MaterialRegistry => _renderer.Materials;
    private LightingFrameBuilder LightingBuilder => _renderer.LightingBuilder;
    private ref LightingConstantBlock LightingBlock => ref _renderer.LightingBlock;

    internal FrameObjectUploader(
        RendererSubsystem renderer,
        IRHIDevice device,
        RendererOptions options,
        RenderScene scene,
        IContentManager? content,
        IDeformationProvider? deformationProvider,
        BonePaletteAllocator bones)
    {
        _renderer = renderer;
        _device = device;
        _localShadowSlotBudget = options.LocalShadowSlotBudget;
        _frameCbCapacity = ViewFrameCbCapacity + _localShadowSlotBudget;
        _options = options;
        _scene = scene;
        _content = content;
        _deformationProvider = deformationProvider;
        _bones = bones;
        _lightProfiles = new LightProfileGpuBuffer(device);

        int objectCapacity = options.UseDefault3DPasses
            ? System.Math.Max(1, options.MaxSceneInstances + scene.VirtualGeometryInstanceCapacity)
            : 1;
        _stageSortScratch = new ObjectStageSortKey[objectCapacity];
        _stageBounds = new Vector4[objectCapacity];
        _resolvedStageScratch = new ResolvedStageData[objectCapacity];
        _lodScratch = new byte[objectCapacity];
        _objectDataStaging = new ObjectDataBlock[objectCapacity];
        _instanceObjectIndices = new uint[objectCapacity];
        _virtualGeometryObjectIndices = new uint[scene.VirtualGeometryInstanceCapacity];
    }

    internal void Initialize()
    {
        EnsureLocalShadowSlotBudgetUnchanged();
        uint localLightStride = (uint)Unsafe.SizeOf<LocalLightGpuData>();
        ulong localLightBytes = (ulong)localLightStride * RenderScene.MaxLocalLights;
        uint localShadowStride = (uint)Unsafe.SizeOf<LocalShadowGpuData>();
        ulong localShadowBytes = (ulong)localShadowStride * (uint)_localShadowSlotBudget;

        for (int i = 0; i < _objectBuffers.Length; i++)
        {
            _frameCbSlots[i] = _device.CreateBuffer(new RHIBufferDesc(
                FrameCbStride * (ulong)_frameCbCapacity,
                RHIBufferUsage.Constant, RHIHeapType.Upload, DebugName: $"FrameCB_{i}"));
            _lightingCbSlots[i] = _device.CreateBuffer(new RHIBufferDesc(
                LightingCbStride * (ScreenViewCollection.MaxViews + 1), RHIBufferUsage.Constant, RHIHeapType.Upload, DebugName: $"LightingCB_{i}"));
            EnsureObjectBuffer(i, _objectDataStaging.Length);
            _localLightBuffers[i] = _device.CreateBuffer(new RHIBufferDesc(
                localLightBytes, RHIBufferUsage.ShaderResource, RHIHeapType.Upload,
                StructureStrideBytes: localLightStride, DebugName: $"LocalLights_{i}"));
            _localShadowBuffers[i] = _device.CreateBuffer(new RHIBufferDesc(
                localShadowBytes, RHIBufferUsage.ShaderResource, RHIHeapType.Upload,
                StructureStrideBytes: localShadowStride, DebugName: $"LocalShadowData_{i}"));
        }

        if (_renderer.EffectiveCapabilities.ShaderModelMajor >= 6)
        {
            _clusterAabbsBuffer = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)ClusterMath.TotalClusters * 32UL,
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource,
                RHIHeapType.Default,
                StructureStrideBytes: 32u,
                DebugName: "ClusterAabbs"));
            _lightGridBuffer = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)ClusterMath.TotalClusters * 8UL,
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource,
                RHIHeapType.Default,
                StructureStrideBytes: 8u,
                DebugName: "LightGrid"));
            _clusterLightIndexBuffer = _device.CreateBuffer(new RHIBufferDesc(
                ClusterMath.PackedClusterLightIndexBufferBytes,
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource,
                RHIHeapType.Default,
                StructureStrideBytes: 4u,
                DebugName: "ClusterLightIndices"));
        }
    }

    internal void BeginFrame(int slot)
    {
        _currentFrameSlot = slot;
        _lightProfiles.BeginFrame();
        _currentViewIndex = -1;
        _frameViewCursor = 0;
        _stagedInstanceCount = 0;
        _opaqueStagedCount = 0;
        _sceneStageFlagsMask = 0;
        ClusteredLightingReady = false;
    }

    internal void SetViewIndex(int viewIndex) => _currentViewIndex = viewIndex;

    internal int GetStagedInstanceIndex(int stageSlot) => _stageSortScratch[stageSlot].InstanceIndex;
    internal Vector4 GetStagedBounds(int stageSlot) => _stageBounds[stageSlot];

    internal static int GetViewConstantSlot(int screenViewIndex, int category, int localViewIndex) =>
        (screenViewIndex + 1) * ViewConstantSlotsPerCategory * ViewConstantCategoryCount +
        category * ViewConstantSlotsPerCategory + localViewIndex;
    internal static int GetLocalShadowViewConstantSlot(int screenViewIndex, int localShadowSlot, int slotBudget)
    {
        if (screenViewIndex != -1)
        {
            throw new InvalidOperationException("Local shadow views use the shared BeforeViews constant-buffer region.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(localShadowSlot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(localShadowSlot, slotBudget);
        return ViewFrameCbCapacity + localShadowSlot;
    }
    internal byte GetStagedStaticGroup(int stageSlot) => _stageSortScratch[stageSlot].StaticGroup;
    internal byte GetStagedLod(int stageSlot) => _stageSortScratch[stageSlot].LodIdx;
    internal ref readonly ResolvedStageData GetStagedResolved(int instanceIndex) => ref _resolvedStageScratch[instanceIndex];
    internal byte GetInstanceLod(int instanceIndex) => _lodScratch[instanceIndex];
    internal uint GetObjectIndex(int instanceIndex) => _instanceObjectIndices[instanceIndex];
    internal uint GetVirtualGeometryObjectIndex(int instanceIndex) => _virtualGeometryObjectIndices[instanceIndex];
    internal uint GetActiveMorphCount(uint objectIndex) => _objectDataStaging[objectIndex].ActiveMorphCount;
    internal ref readonly ObjectDataBlock GetStagedObject(int stageSlot) => ref _objectDataStaging[stageSlot];
    internal ref readonly ObjectDataBlock GetObjectData(uint objectIndex) => ref _objectDataStaging[objectIndex];

    private void EnsureObjectBuffer(int slot, int required)
    {
        if (_objectCapacities[slot] >= required)
        {
            return;
        }

        uint stride = (uint)Unsafe.SizeOf<ObjectDataBlock>();
        var buffer = _device.CreateBuffer(new RHIBufferDesc(
            (ulong)_objectDataStaging.Length * stride, RHIBufferUsage.ShaderResource, RHIHeapType.Upload,
            StructureStrideBytes: stride, DebugName: $"ObjectData_{slot}"));
        if (_objectBuffers[slot].IsValid)
        {
            _device.DestroyBuffer(_objectBuffers[slot]);
        }
        _objectBuffers[slot] = buffer;
        _objectCapacities[slot] = _objectDataStaging.Length;
    }

    // Keep sorted base records contiguous. Optional payloads occupy trailing records of
    // the same t4 binding, including on backends with no additional storage-buffer slots.
    private static int AppendPage(ref ObjectDataBlock[] records, ref int recordCount)
    {
        if (recordCount == records.Length)
        {
            int maxRecords = (128 * 1024 * 1024) / Unsafe.SizeOf<ObjectDataBlock>();
            if (recordCount >= maxRecords)
            {
                throw new InvalidOperationException("Object data exceed the portable 128 MiB storage buffer binding limit.");
            }
            Array.Resize(ref records, System.Math.Min(maxRecords, records.Length * 2));
        }
        records[recordCount] = default;
        return recordCount++;
    }

    private static bool NeedsExtra(MaterialInstance? material, in RenderInstance instance, byte flags)
    {
        if (material is null)
        {
            return false;
        }
        return material.Template.ShadingModel == ShadingModelId.MToon ||
            (flags & (StageFlagOutline | StageFlagEyesOverlay)) != 0 ||
            material.PrincipledProfile.W < 0f || instance.HasCharacterLightControlsOverride ||
            !material.CharacterLightControls.IsNeutral || material.CharacterLightControls.IndirectScale != 1f;
    }

    internal static void StageMorphs(ref ObjectDataBlock[] records, int objectIndex, ref int recordCount,
        ReadOnlySpan<float> current, ReadOnlySpan<float> previous, int targetCount)
    {
        int pageIndex = objectIndex;
        int count = 0;
        int limit = System.Math.Min(targetCount, System.Math.Max(current.Length, previous.Length));
        for (int target = 0; target < limit; target++)
        {
            float weight = target < current.Length ? current[target] : 0f;
            float oldWeight = target < previous.Length ? previous[target] : weight;
            if (weight == 0f && oldWeight == 0f)
            {
                continue;
            }

            int lane = count & 7;
            if (lane == 0)
            {
                pageIndex = AppendPage(ref records, ref recordCount);
                if (count == 0)
                {
                    records[objectIndex].MorphPageBase = (uint)pageIndex;
                }
            }

            ref ObjectMorphBlock page = ref Unsafe.As<ObjectDataBlock, ObjectMorphBlock>(ref records[pageIndex]);
            Unsafe.Add(ref page.MorphIndices0.X, lane) = (uint)target;
            Unsafe.Add(ref page.MorphWeightsCurr0.X, lane) = weight;
            Unsafe.Add(ref page.MorphWeightsPrev0.X, lane) = oldWeight;
            count++;
        }
        records[objectIndex].ActiveMorphCount = (uint)count;
    }

    internal void UploadClusterLightingBuffers()
    {
        EnsureLocalShadowSlotBudgetUnchanged();
        int slot = _currentFrameSlot;
        RHIBufferHandle profileBuffer = _lightProfiles.PrepareFrame(
            slot,
            _scene,
            LightingBuilder.LocalLightStaging.AsSpan(0, LightingBuilder.LocalLightCount));
        _simplePoints = HasOnlySimplePoints(LightingBuilder.LocalLightStaging.AsSpan(0, LightingBuilder.LocalLightCount));
        LightingBlock.LocalShadowTex = new UInt4(
            LightingBlock.LocalShadowTex.X,
            profileBuffer.IsValid ? _device.GetBindlessIndex(profileBuffer).Index : uint.MaxValue,
            LightingBlock.LocalShadowTex.Z,
            LightingBlock.LocalShadowTex.W);

        var lightBuf = _localLightBuffers[slot];
        if (lightBuf.IsValid && LightingBuilder.LocalLightCount > 0)
        {
            _device.UploadBufferData<LocalLightGpuData>(
                lightBuf,
                LightingBuilder.LocalLightStaging.AsSpan(0, LightingBuilder.LocalLightCount));
        }

        var shadowBuf = _localShadowBuffers[slot];
        if (shadowBuf.IsValid && LightingBuilder.ActiveLocalShadowCount > 0)
        {
            _device.UploadBufferData<LocalShadowGpuData>(
                shadowBuf,
                LightingBuilder.LocalShadowStaging.AsSpan(0, LightingBuilder.ActiveLocalShadowCount));
        }

        // LightingFrameBuilder resets these indices every frame; the two upload buffers rotate with the frame slot.
        LightingBlock.ClusterBuffers = new UInt4(
            lightBuf.IsValid && LightingBuilder.LocalLightCount > 0 ? _device.GetBindlessIndex(lightBuf).Index : uint.MaxValue,
            _lightGridBuffer.IsValid ? _device.GetBindlessIndex(_lightGridBuffer).Index : uint.MaxValue,
            _clusterLightIndexBuffer.IsValid ? _device.GetBindlessIndex(_clusterLightIndexBuffer).Index : uint.MaxValue,
            shadowBuf.IsValid && LightingBuilder.ActiveLocalShadowCount > 0 ? _device.GetBindlessIndex(shadowBuf).Index : uint.MaxValue);
    }

    // Classify the entire list after assigning shadow slots and light profiles.
    internal static bool HasOnlySimplePoints(ReadOnlySpan<LocalLightGpuData> lights)
    {
        foreach (ref readonly var light in lights)
        {
            if (light.DirectionAndType.W != 0f || light.SpotAngles.Z >= 0f ||
                light.Controls != Vector4.Zero || light.ColorAndIntensity.W <= 0f)
            {
                return false;
            }
        }
        return true;
    }

    internal ShaderFeatureFlags ForwardFeatures(uint objectIndex, MaterialInstance material)
    {
        ShadingModelId model = material.Template.ShadingModel;
        if (model == ShadingModelId.Pbr && _objectDataStaging[objectIndex].ExtraIndex == 0)
        {
            return ShaderFeatureFlags.StandardPbr | (_simplePoints ? ShaderFeatureFlags.SimplePoints : 0);
        }
        if (model != ShadingModelId.MToon)
        {
            return ShaderFeatureFlags.None;
        }
        ShaderFeatureFlags flags = _simplePoints ? ShaderFeatureFlags.SimplePoints : 0;
        if (material.ToonLighting == MaterialToonLighting.Lit &&
            material.Params.RampTex == uint.MaxValue && material.Params.IlmTex == uint.MaxValue &&
            material.Params.SdfFaceTex == uint.MaxValue &&
            (material.DrawFlags & (uint)(MaterialDrawFlags.HairAnisotropicHighlight | MaterialDrawFlags.ToonLocalLights |
                MaterialDrawFlags.ReceiveHairShadow | MaterialDrawFlags.CrispRim)) == 0)
        {
            flags |= ShaderFeatureFlags.LitToon;
        }
        return flags;
    }

    // Amortize pyramid construction over a large population, and indirect submission over
    // dense batches. Sparse scenes instead get CPU frustum rejection and early depth testing.
    internal static bool ShouldCullOnGpu(int candidates, int batches) =>
        candidates >= 1024 && batches > 0 && candidates / batches >= 128;

    private void EnsureLocalShadowSlotBudgetUnchanged() =>
        ValidateLocalShadowSlotBudget(_localShadowSlotBudget, _options.LocalShadowSlotBudget);

    internal static void ValidateLocalShadowSlotBudget(int allocatedBudget, int currentBudget)
    {
        if (currentBudget != allocatedBudget)
        {
            throw new InvalidOperationException(
                $"LocalShadowSlotBudget changed from {allocatedBudget} after frame buffers were sized; recreate the renderer to change the shadow budget.");
        }
    }

    internal void UploadLightingConstants()
    {
        var cb = LightingConstantBuffer;
        if (cb.IsValid)
        {
            _device.UploadBufferData(cb, MemoryMarshal.CreateReadOnlySpan(ref LightingBlock, 1), LightingConstantBufferOffset);
        }
    }

    internal void PrepareFrameObjects(RenderScene scene)
    {
        _stagedInstanceCount = 0;
        _hasPotentialGpuVisibilityDraws = false;
        if (_content is null)
        {
            _bones.FlushUploads();
            return;
        }
        var objectBuf = _objectBuffers[_currentFrameSlot];
        if (!objectBuf.IsValid)
        {
            _bones.FlushUploads();
            return;
        }

        var instances = scene.GetInstancesSpan();
        int stageCount = 0;
        int limit = System.Math.Min(instances.Length, _stageSortScratch.Length);

        byte sceneMask = 0;
        uint lastMeshId = 0;
        AibouMesh? lastMesh = null;
        uint lastMatId = 0;
        MaterialInstance? lastMatInst = null;

        // A dense previous frame supplies a complete permutation, not cached visibility.
        // Rebuild every key in that order and sort only when the order changed.
        bool reuseOrder = _denseOrderLength == limit;
        _denseOrderLength = 0;
        bool sorted = true;
        var comparer = default(ObjectStageSortKeyComparer);
        for (int slot = 0; slot < limit; slot++)
        {
            int i = reuseOrder ? _stageSortScratch[slot].InstanceIndex : slot;
            ref readonly var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            AibouMesh? mesh;
            if (inst.Mesh.Id == lastMeshId && lastMesh is not null)
            {
                mesh = lastMesh;
            }
            else
            {
                if (!_content.TryGetMesh(inst.Mesh, out mesh) || mesh is null)
                {
                    continue;
                }

                lastMeshId = inst.Mesh.Id;
                lastMesh = mesh;
            }

            MaterialInstance? matInst;
            if (inst.Material.Id == lastMatId && lastMatId != 0)
            {
                matInst = lastMatInst;
            }
            else
            {
                matInst = null;
                if (_content.TryGetMaterial(inst.Material, out var mat) && mat is not null)
                {
                    matInst = MaterialRegistry?.Resolve(inst.Material, mat);
                }

                lastMatId = inst.Material.Id;
                lastMatInst = matInst;
            }

            // Group 0 = unskinned opaque, Group 1 = skinned/morphed opaque (both auto-instanced by Mesh+Material), Group 2 = transparent
            bool isOpaque = inst.DrawDomain == default && (matInst is null || matInst.RenderState.BlendMode == RHIBlendMode.Opaque);
            byte batchGroup = !isOpaque
                ? (byte)2
                : (!inst.Deformation.IsValid && mesh.MorphTargets.Length == 0 ? (byte)0 : (byte)1);
            byte flags = isOpaque ? StageFlagOpaque : StageFlagTransparent;
            if (matInst is not null)
            {
                if (matInst.CastsHairShadow)
                {
                    flags |= StageFlagHairShadow | StageFlagHair;
                }
                else if (matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetWrite)
                {
                    flags |= StageFlagHair;
                }

                if (isOpaque && matInst.Params.Npr.W > 0.0001f)
                {
                    flags |= StageFlagOutline;
                }

                if ((matInst.DrawFlags & (uint)MaterialDrawFlags.EyesThroughHairOverlay) != 0)
                {
                    flags |= StageFlagEyesOverlay;
                }
            }
            sceneMask |= flags;

            int selectedLod = mesh.Lods.Length > 0
                ? RenderScene.SelectLod(mesh, inst.WorldMatrix, scene.Camera, inst.LodBias)
                : 0;
            byte lodIdx = (byte)System.Math.Clamp(selectedLod, 0, byte.MaxValue);
            _resolvedStageScratch[i] = new ResolvedStageData(mesh, matInst, flags);
            _lodScratch[i] = lodIdx;
            var key = new ObjectStageSortKey(i, inst.Mesh.Id, inst.Material.Id, batchGroup, lodIdx);
            if (sorted && stageCount > 0 && comparer.Compare(_stageSortScratch[stageCount - 1], key) > 0)
            {
                sorted = false;
            }
            _stageSortScratch[stageCount++] = key;
        }

        if (!sorted)
        {
            MemoryExtensions.Sort(_stageSortScratch.AsSpan(0, stageCount), comparer);
        }
        _denseOrderLength = stageCount == limit ? limit : 0;

        _stagedInstanceCount = stageCount;
        _sceneStageFlagsMask = sceneMask;
        int opaqueEnd = stageCount;
        for (int s = stageCount - 1; s >= 0; s--)
        {
            if (_stageSortScratch[s].StaticGroup < 2)
            {
                opaqueEnd = s + 1;
                break;
            }
            if (s == 0)
            {
                opaqueEnd = 0;
            }
        }
        _opaqueStagedCount = opaqueEnd;

        int visibilityCandidates = 0;
        int visibilityBatches = 0;
        int recordCount = stageCount;
        MaterialInstance? sharedToonMaterial = null;
        int sharedToonPage = 0;
        for (int s = 0; s < stageCount; s++)
        {
            int i = _stageSortScratch[s].InstanceIndex;
            ref var inst = ref instances[i];
            ResolvedStageData resolved = _resolvedStageScratch[i];
            AibouMesh mesh = resolved.Mesh;
            MaterialInstance? matInst = resolved.Material;
            ref readonly var key = ref _stageSortScratch[s];
            if (key.StaticGroup == 0 && matInst is not null && mesh.Indices.Length > 0 &&
                matInst.Template.Shader.UsesVisibilityRemapVertexFactory && !DrawBatchEncoder.RequiresVertexModifier(matInst))
            {
                visibilityCandidates++;
                if (s == 0 || _stageSortScratch[s - 1].MaterialId != key.MaterialId ||
                    _stageSortScratch[s - 1].MeshId != key.MeshId || _stageSortScratch[s - 1].LodIdx != key.LodIdx)
                {
                    visibilityBatches++;
                }
            }
            _stageBounds[s] = DrawBatchEncoder.ComputeWorldBounds(mesh, in inst, matInst);
            inst.LastSelectedLod = _lodScratch[i];

            DeformationFrameData defData = default;
            bool hasDeform = inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out defData);
            _objectDataStaging[s] = default;
            if (hasDeform && mesh.MorphTargets.Length > 0)
            {
                StageMorphs(ref _objectDataStaging, s, ref recordCount, defData.CurrentMorphWeights,
                    defData.PreviousMorphWeights, mesh.MorphTargets.Length);
            }

            // Only SDF faces and through-hair eyes read the per-instance head axes in a toon page.
            bool shareToon = matInst is not null && matInst.Template.ShadingModel == ShadingModelId.MToon &&
                matInst.Params.SdfFaceTex == uint.MaxValue && (resolved.Flags & StageFlagEyesOverlay) == 0;
            bool reusePage = shareToon && ReferenceEquals(matInst, sharedToonMaterial);
            int extraIndex = reusePage ? sharedToonPage : NeedsExtra(matInst, in inst, resolved.Flags)
                ? AppendPage(ref _objectDataStaging, ref recordCount) : 0;
            ref ObjectDataBlock obj = ref _objectDataStaging[s];
            obj.World = Matrix4x4.Transpose(inst.WorldMatrix);
            obj.PrevWorld = Matrix4x4.Transpose(inst.HasMotionHistory ? inst.PreviousWorldMatrix : inst.WorldMatrix);
            obj.HasMotionHistory = inst.HasMotionHistory ? 1u : 0u;
            obj.MotionHistoryPadding2 = (inst.ReceiveBakedLightmap ? 1u : 0u) |
                (mesh.SkinInfluences.Length > 0 ? 2u : 0u) | (matInst?.PrincipledProfile.W == -10f ? 4u : 0u);
            obj.LightLinkMask = inst.LightLinkMask;
            if (hasDeform && defData.CurrentBoneMatrices.Length > 0)
            {
                ulong boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
                if (boneByteOffset != ulong.MaxValue)
                {
                    obj.BoneBaseIndex = (uint)(boneByteOffset / BonePaletteAllocator.BoneMatrixSizeBytes);
                    obj.BoneCount = (uint)defData.CurrentBoneMatrices.Length;
                }
                else
                {
                    // Don't let the cache turn palette exhaustion into a morph-only draw.
                    obj.BoneBaseIndex = uint.MaxValue;
                }
            }
            if (matInst is not null)
            {
                obj.MaterialCustom = matInst.CustomData;
            }
            obj.MaterialCustom = ResolveMaterialCustomData(obj.MaterialCustom, in inst);

            _instanceObjectIndices[i] = (uint)s;
            obj.ExtraIndex = (uint)extraIndex;
            if (extraIndex == 0 || reusePage)
            {
                continue;
            }
            if (shareToon)
            {
                sharedToonMaterial = matInst;
                sharedToonPage = extraIndex;
            }
            ref ObjectExtraBlock extra = ref Unsafe.As<ObjectDataBlock, ObjectExtraBlock>(ref _objectDataStaging[extraIndex]);
            Vector3 faceLight = inst.FaceLightDirectionOverride;
            extra.FaceLightDirection = faceLight.LengthSquared() > 1e-8f
                ? new Vector4(Vector3.Normalize(faceLight), 0f)
                : Vector4.Zero;
            extra.DepthRimParams = matInst is not null
                ? new Vector4(matInst.DepthRimWidth, matInst.DepthRimThreshold,
                    matInst.HairShadowOffset, matInst.HairShadowStrength)
                : Vector4.Zero;
            extra.HairOverlayParams = matInst is not null
                ? new Vector4(matInst.MaxHairShadowDistance > 0f ? matInst.MaxHairShadowDistance : 0.15f,
                    matInst.ThroughHairAlpha, matInst.EyeOcclusionBias, matInst.OutlineMinPixelWidth)
                : new Vector4(0.15f, 0.5f, 0.015f, 0f);
            if (matInst is not null)
            {
                if (matInst.Template.ShadingModel == ShadingModelId.Pbr)
                {
                    PackCharacterPbrObjectData(ref extra, matInst, in inst);
                }
                else
                {
                    ToonSubsurfaceSettings sss = matInst.Subsurface.Sanitized();
                    extra.ToonSubsurfaceColor = new Vector4(sss.ScatterColor, sss.Strength);
                    extra.ToonSubsurfaceParams = new Vector4(sss.Thickness, sss.Wrap, sss.Transmission, sss.TransmissionFocus);
                    extra.ToonSubsurfaceProfile = new Vector4(sss.RadiusMillimeters, sss.Falloff);
                    extra.ToonShadingParams = new Vector4(matInst.ToonUnlitExposure, matInst.ToonUnlitShade,
                        sss.EntryDepth, sss.TransmissionDistortion);
                }
            }
            else
            {
                extra.ToonShadingParams = new Vector4(1f, 0f, 0f, 0f);
            }

            Vector3 forward = inst.HeadForward == Vector3.Zero
                ? Vector3.TransformNormal(Vector3.UnitZ, inst.WorldMatrix) : inst.HeadForward;
            Vector3 right = inst.HeadRight == Vector3.Zero
                ? Vector3.TransformNormal(Vector3.UnitX, inst.WorldMatrix) : inst.HeadRight;
            if (inst.HeadForward == Vector3.Zero && mesh.HeadBoneIndex >= 0 &&
                hasDeform && mesh.HeadBoneIndex < defData.CurrentBoneMatrices.Length)
            {
                Matrix4x4 headWorld = defData.CurrentBoneMatrices[mesh.HeadBoneIndex] * inst.WorldMatrix;
                forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, headWorld));
                if (inst.HeadRight == Vector3.Zero)
                {
                    right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, headWorld));
                }
            }
            extra.HeadForward = new Vector4(forward, 0f);
            extra.HeadRight = new Vector4(right, 0f);
            if (matInst is not null)
            {
                if (matInst.Template.ShadingModel != ShadingModelId.Pbr)
                {
                    extra.HairSpecColor = new Vector4(matInst.HairSpecColor, matInst.OutlineLightingMix);
                }
                extra.OutlineColor = matInst.OutlineColor is Vector3 ink
                    ? new Vector4(ink, 1f) : Vector4.Zero;
            }

        }

        _hasPotentialGpuVisibilityDraws = visibilityCandidates > 0 &&
            (_options.EnableGpuSceneVisibility ?? (_options.EnableGpuSceneVisibilityReadback ||
                ShouldCullOnGpu(visibilityCandidates, visibilityBatches)));
        Array.Fill(_virtualGeometryObjectIndices, uint.MaxValue);
        var virtualInstances = scene.GetVirtualGeometryInstancesSpan();
        for (int i = 0; i < virtualInstances.Length; i++)
        {
            ref readonly VirtualGeometrySceneInstance instance = ref virtualInstances[i];
            if (!instance.Active)
            {
                continue;
            }
            MaterialInstance? material = null;
            if (_content.TryGetMaterial(instance.Material, out var assetMaterial) && assetMaterial is not null)
            {
                material = MaterialRegistry?.Resolve(instance.Material, assetMaterial);
            }

            int objectIndex = AppendPage(ref _objectDataStaging, ref recordCount);

            DeformationFrameData defData = default;
            bool hasDeform = instance.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(instance.Deformation, out defData);
            if (hasDeform && instance.Mesh.MorphTargets.Length > 0)
            {
                StageMorphs(ref _objectDataStaging, objectIndex, ref recordCount, defData.CurrentMorphWeights,
                    defData.PreviousMorphWeights, instance.Mesh.MorphTargets.Length);
            }

            int extraIndex = NeedsExtra(material, default, 0) ? AppendPage(ref _objectDataStaging, ref recordCount) : 0;
            ref ObjectDataBlock obj = ref _objectDataStaging[objectIndex];
            obj.World = Matrix4x4.Transpose(instance.WorldMatrix);
            obj.PrevWorld = Matrix4x4.Transpose(instance.HasMotionHistory
                ? instance.PreviousWorldMatrix : instance.WorldMatrix);
            obj.HasMotionHistory = instance.HasMotionHistory ? 1u : 0u;
            obj.LightLinkMask = instance.LightLinkMask;
            if (hasDeform && defData.CurrentBoneMatrices.Length > 0)
            {
                ulong boneByteOffset = _bones.GetBonePaletteOffset(instance.Deformation, in defData);
                if (boneByteOffset != ulong.MaxValue)
                {
                    obj.BoneBaseIndex = (uint)(boneByteOffset / BonePaletteAllocator.BoneMatrixSizeBytes);
                    obj.BoneCount = (uint)defData.CurrentBoneMatrices.Length;
                }
                else
                {
                    // Signal palette exhaustion so virtual geometry draw drops cleanly instead of drawing unskinned.
                    obj.BoneBaseIndex = uint.MaxValue;
                }
            }
            _virtualGeometryObjectIndices[i] = (uint)objectIndex;
            obj.MotionHistoryPadding2 = (instance.Mesh.SkinInfluences.Length > 0 ? 2u : 0u) |
                (material?.PrincipledProfile.W == -10f ? 4u : 0u);
            if (material is not null)
            {
                obj.MaterialCustom = material.CustomData;
            }
            if (extraIndex == 0)
            {
                continue;
            }
            obj.ExtraIndex = (uint)extraIndex;
            ref ObjectExtraBlock extra = ref Unsafe.As<ObjectDataBlock, ObjectExtraBlock>(ref _objectDataStaging[extraIndex]);
            if (material is not null)
            {
                extra.DepthRimParams = new Vector4(material.DepthRimWidth, material.DepthRimThreshold,
                    material.HairShadowOffset, material.HairShadowStrength);
                extra.HairOverlayParams = new Vector4(
                    material.MaxHairShadowDistance > 0f ? material.MaxHairShadowDistance : 0.15f,
                    material.ThroughHairAlpha, material.EyeOcclusionBias, material.OutlineMinPixelWidth);
                ToonSubsurfaceSettings sss = material.Subsurface.Sanitized();
                extra.ToonSubsurfaceColor = new Vector4(sss.ScatterColor, sss.Strength);
                extra.ToonSubsurfaceParams = new Vector4(sss.Thickness, sss.Wrap, sss.Transmission, sss.TransmissionFocus);
                extra.ToonSubsurfaceProfile = material.PrincipledProfile.W < 0f
                    ? material.PrincipledProfile : new Vector4(sss.RadiusMillimeters, sss.Falloff);
                extra.ToonShadingParams = new Vector4(material.ToonUnlitExposure, material.ToonUnlitShade,
                    sss.EntryDepth, sss.TransmissionDistortion);
                extra.HairSpecColor = new Vector4(material.HairSpecColor, material.OutlineLightingMix);
                extra.OutlineColor = material.OutlineColor is Vector3 outline
                    ? new Vector4(outline, 1f) : Vector4.Zero;
                if (material.PrincipledMode == CharacterSurfaceKind.Layered)
                {
                    PackCharacterPbrObjectData(ref extra, material, default);
                }
            }
            Vector3 headForward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, instance.WorldMatrix));
            Vector3 headRight = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, instance.WorldMatrix));
            if (instance.Mesh.HeadBoneIndex >= 0 &&
                hasDeform && instance.Mesh.HeadBoneIndex < defData.CurrentBoneMatrices.Length)
            {
                Matrix4x4 headWorld = defData.CurrentBoneMatrices[instance.Mesh.HeadBoneIndex] * instance.WorldMatrix;
                headForward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, headWorld));
                headRight = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, headWorld));
            }
            extra.HeadForward = new Vector4(headForward, 0f);
            extra.HeadRight = new Vector4(headRight, 0f);
        }

        if (recordCount > 0)
        {
            EnsureObjectBuffer(_currentFrameSlot, recordCount);
            _device.UploadBufferData<ObjectDataBlock>(CurrentObjectBuffer, _objectDataStaging.AsSpan(0, recordCount));
            _objectRecordCount = recordCount;
        }

        _bones.FlushUploads();
    }

    internal FrameConstantBlock BuildViewConstants(
        in Matrix4x4 viewProj, in Matrix4x4 prevViewProj, in Matrix4x4 lightViewProj,
        Vector3 cameraPos, in DirectionalLight sun, Vector4 localLightCounts, RHIViewport viewport,
        uint renderWidth, uint renderHeight)
    {
        var timeSample = new FrameTimeSample(
            _renderer.CurrentFrameTimeSeconds,
            _renderer.PreviousRenderedTimeSeconds,
            _renderer.CurrentFrameMotionHistoryAvailable);
        (Vector4 frameLocalLightCounts, Vector4 frameOptions) =
            BuildFrameParameterVectors(localLightCounts, in timeSample);
        frameOptions.Y = _renderer.PackReflectionRoughness ? 1f : 0f;
        var phase = WaterOpticsPhase.FromGlobalAnchor(_scene.Origin.X, _scene.Origin.Z);
        return new FrameConstantBlock
        {
            ViewProj = viewProj,
            PrevViewProj = prevViewProj,
            LightViewProj = lightViewProj,
            CameraPos = new Vector4(cameraPos, 1f),
            LightDir = new Vector4(sun.Direction, 0f),
            LightColor = new Vector4(
                sun.PhotometryMode == LightPhotometryMode.Physical
                    ? Photometry.ValidatePhysicalDirectional(
                        sun.Direction,
                        sun.Intensity,
                        sun.Color,
                        sun.ColorTemperatureKelvin)
                    : sun.Color,
                sun.Intensity),
            LocalLightCounts = frameLocalLightCounts,
            ScreenParams = new Vector4(1f / renderWidth, 1f / renderHeight, renderWidth, renderHeight),
            VertexSnapResolution = new Vector4(_scene.VertexSnapResolution, 0f, 0f),
            ViewportRect = viewport.Width > 0f && viewport.Height > 0f
                ? new Vector4(viewport.X, viewport.Y, viewport.Width, viewport.Height)
                : new Vector4(0f, 0f, renderWidth, renderHeight),
            FogParams = new Vector4(_scene.FogStart, _scene.FogEnd, phase.x, phase.y),
            FogColor = new Vector4(_scene.FogColor, 0f),
            FrameOptions = frameOptions
        };
    }

    internal static (Vector4 LocalLightCounts, Vector4 FrameOptions) BuildFrameParameterVectors(
        Vector4 localLightCounts, in FrameTimeSample timeSample) =>
        (new Vector4(
            localLightCounts.X,
            localLightCounts.Y > 0.5f || !timeSample.HasHistory ? 1f : 0f,
            timeSample.CurrentSeconds,
            timeSample.PreviousSeconds),
        new Vector4(localLightCounts.W, 0f, 0f, 0f));

    internal static MaterialCustomArray ResolveMaterialCustomData(
        MaterialCustomArray materialData, in RenderInstance instance)
    {
        for (int row = 0; row < 4; row++)
        {
            byte bit = (byte)(1 << row);
            if ((instance.MaterialCustomOverrideMask & bit) == 0)
            {
                continue;
            }

            if ((instance.MaterialCustomScalarOverrideMask & bit) != 0)
            {
                Vector4 resolved = materialData[row];
                resolved.X = instance.MaterialCustomOverrides[row].X;
                materialData[row] = resolved;
            }
            else
            {
                materialData[row] = instance.MaterialCustomOverrides[row];
            }
        }

        return materialData;
    }

    internal static void PackCharacterPbrObjectData(
        ref ObjectExtraBlock obj, MaterialInstance matInst, in RenderInstance inst)
    {
        // PBR and MToon are mutually exclusive; negative W in ToonSubsurfaceProfile tags PBR mode.
        obj.ToonSubsurfaceProfile = matInst.PrincipledProfile;

        CharacterLightControls controls = (inst.HasCharacterLightControlsOverride
            ? inst.CharacterLightControls
            : matInst.CharacterLightControls).Sanitized();
        obj.ToonShadingParams = new Vector4(controls.RimBoost, controls.BacklightBoost, controls.IndirectScale, 0f);
        obj.HairSpecColor = new Vector4(controls.RimColor, matInst.OutlineLightingMix);
        obj.ShadowTint = controls.PackShadowTintRgba8();

        switch (matInst.PrincipledMode)
        {
            case CharacterSurfaceKind.Layered:
            {
                PhysicalMaterialProfile p = matInst.PhysicalProfile;
                obj.ToonSubsurfaceColor = new Vector4(p.Absorption, p.FilmIor);
                obj.ToonSubsurfaceParams = new Vector4(p.Coat, p.CoatRoughness, p.CoatIor, p.Anisotropy);
                obj.DepthRimParams = new Vector4(p.Rotation, p.Transmission, p.Iridescence, p.Sheen);
                obj.FaceLightDirection = new Vector4(p.SheenColor, p.SheenRoughness);
                break;
            }
            case CharacterSurfaceKind.Skin:
            {
                SkinDiffusionProfile skin = matInst.SkinProfile.Sanitized();
                obj.ToonSubsurfaceColor = new Vector4(skin.ScatterColor, skin.ScatterStrength);
                obj.ToonSubsurfaceParams = new Vector4(
                    skin.DualLobeRoughness, skin.DualLobeWeight, skin.Transmission, skin.Falloff);
                obj.DepthRimParams = new Vector4(skin.DiffusionRadiusMillimeters, 0f);
                break;
            }
            case CharacterSurfaceKind.EyeCornea:
            {
                EyeOpticsProfile eye = matInst.EyeOptics.Sanitized();
                obj.ToonSubsurfaceColor = new Vector4(eye.IrisColor, eye.CorneaIor);
                obj.ToonSubsurfaceParams = new Vector4(
                    eye.IrisDepth, eye.LimbusDarkening, eye.CorneaRoughness, eye.CausticsStrength);
                break;
            }
            case CharacterSurfaceKind.HairFiber:
            {
                HairFiberProfile hair = matInst.HairFiber.Sanitized();
                obj.ToonSubsurfaceColor = new Vector4(hair.SecondaryTint, hair.CuticleShiftRadians);
                obj.ToonSubsurfaceParams = new Vector4(
                    hair.Transmission, hair.SelfShadowStrength, hair.LongitudinalRoughness, hair.AzimuthalRoughness);
                break;
            }
            case CharacterSurfaceKind.Fabric:
            {
                FabricMaterialProfile fabric = matInst.FabricProfile.Sanitized();
                obj.ToonSubsurfaceColor = new Vector4(fabric.SheenColor, fabric.SheenRoughness);
                obj.ToonSubsurfaceParams = new Vector4(fabric.SubsurfaceWrap, fabric.Transmission, 0f, 0f);
                break;
            }
            default:
                obj.ToonSubsurfaceColor = Vector4.Zero;
                obj.ToonSubsurfaceParams = Vector4.Zero;
                break;
        }
    }

    /// <summary>
    /// Binds the camera constants, lighting constants, and object records that forward surfaces read, for a compute pass
    /// that shades ray hits in the current view.
    /// </summary>
    internal void BindRaySurfaceConstants(RenderGraph.RenderGraphContext ctx)
    {
        ref readonly var camera = ref ctx.Scene.Camera;
        if (_raySurfaceFrame != ctx.FrameIndex || _raySurfaceView != ctx.ViewIndex)
        {
            Matrix4x4 viewProjection = Matrix4x4.Transpose(camera.ViewProjectionMatrix);
            _raySurfaceOffset = UploadViewConstants(BuildViewConstants(
                in viewProjection,
                in viewProjection,
                Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                camera.Position,
                in ctx.Scene.SunLight,
                // Ray surfaces have no previous pose, so the previous-time slot carries the last valid object record.
                new Vector4(LightingBuilder.LocalLightCount, 1f, (float)ctx.TotalTimeSeconds, Math.Max(_objectRecordCount - 1, 0)),
                default,
                ctx.RenderWidth,
                ctx.RenderHeight), ctx.ViewIndex >= 0 ? GetViewConstantSlot(ctx.ViewIndex, 3, 0) : -1);
            _raySurfaceFrame = ctx.FrameIndex;
            _raySurfaceView = ctx.ViewIndex;
        }

        ctx.CommandList.SetConstantBuffer(1, CurrentFrameCb, _raySurfaceOffset);
        ctx.CommandList.SetConstantBuffer(RootSlots.LightingCb, LightingConstantBuffer, LightingConstantBufferOffset);
        ctx.CommandList.SetShaderResourceBuffer(RootSlots.ObjectData, CurrentObjectBuffer);
    }

    internal ulong UploadViewConstants(in FrameConstantBlock fcb, int stableViewSlot = -1)
    {
        int viewSlot;
        if (stableViewSlot >= 0 && stableViewSlot < _frameCbCapacity)
        {
            viewSlot = stableViewSlot;
        }
        else if (_frameViewCursor < MaxViewsPerFrame)
        {
            viewSlot = _frameViewCursor++;
        }
        else
        {
            viewSlot = MaxViewsPerFrame - 1;
        }

        ulong cbOffset = (ulong)viewSlot * FrameCbStride;
        FrameConstantBlock copy = fcb;
        _device.UploadBufferData(_frameCbSlots[_currentFrameSlot], MemoryMarshal.CreateReadOnlySpan(ref copy, 1), cbOffset);
        return cbOffset;
    }

    internal RHITextureHandle EnsureBakedLightmapTexture(Baking.BakedLightmap? lightmap)
    {
        if (lightmap is null)
        {
            return RHITextureHandle.Invalid;
        }

        bool needsRecreate = !_bakedLightmapTexture.IsValid
            || _uploadedBakedLightmapWidth != lightmap.Width
            || _uploadedBakedLightmapHeight != lightmap.Height;
        if (!needsRecreate && ReferenceEquals(_uploadedBakedLightmap, lightmap))
        {
            return _bakedLightmapTexture;
        }

        if (needsRecreate)
        {
            if (_bakedLightmapTexture.IsValid)
            {
                _device.DestroyTexture(_bakedLightmapTexture);
            }

            _bakedLightmapTexture = _device.CreateTexture(new RHITextureDesc(
                (uint)lightmap.Width,
                (uint)lightmap.Height,
                RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.ShaderResource,
                DebugName: "BakedLightmap"));
            _uploadedBakedLightmapWidth = lightmap.Width;
            _uploadedBakedLightmapHeight = lightmap.Height;
        }

        int halfCount = checked(lightmap.Width * lightmap.Height * 4);
        if (_bakedLightmapUploadScratch.Length != halfCount)
        {
            _bakedLightmapUploadScratch = new Half[halfCount];
        }

        lightmap.PackRgba16F(_bakedLightmapUploadScratch);
        _device.UploadTexture2D(
            _bakedLightmapTexture,
            MemoryMarshal.AsBytes(_bakedLightmapUploadScratch.AsSpan()),
            (uint)lightmap.Width,
            (uint)lightmap.Height);
        _uploadedBakedLightmap = lightmap;
        return _bakedLightmapTexture;
    }

    internal void BindMainLightingResources(IRHICommandList cmd, RHITextureHandle shadow, RHITextureHandle ibl, RHITextureHandle gi,
        RHITextureHandle sceneDepthCopy = default, RHITextureHandle hairShadowMask = default,
        RHITextureHandle sceneDepthNoHair = default, RHITextureHandle localShadowAtlas = default,
        RHITextureHandle bakedLightmap = default)
    {
        LightingBlock.TexIndices = new UInt4(
            shadow.IsValid ? _device.GetBindlessIndex(shadow).Index : uint.MaxValue,
            ibl.IsValid ? _device.GetBindlessIndex(ibl).Index : uint.MaxValue,
            gi.IsValid ? _device.GetBindlessIndex(gi).Index : uint.MaxValue,
            LightingBlock.TexIndices.W);
        LightingBlock.SceneDepthTex = new UInt4(
            sceneDepthCopy.IsValid ? _device.GetBindlessIndex(sceneDepthCopy).Index : uint.MaxValue,
            hairShadowMask.IsValid ? _device.GetBindlessIndex(hairShadowMask).Index : uint.MaxValue,
            sceneDepthNoHair.IsValid ? _device.GetBindlessIndex(sceneDepthNoHair).Index : uint.MaxValue,
            bakedLightmap.IsValid ? _device.GetBindlessIndex(bakedLightmap).Index : uint.MaxValue);
        LightingBlock.LocalShadowTex = new UInt4(
            localShadowAtlas.IsValid ? _device.GetBindlessIndex(localShadowAtlas).Index : uint.MaxValue,
            LightingBlock.LocalShadowTex.Y,
            LightingBlock.LocalShadowTex.Z,
            LightingBlock.LocalShadowTex.W);
        UploadLightingConstants();
        BindMainLightingTextures(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair, localShadowAtlas, bakedLightmap);
    }

    internal void BindMainLightingTextures(IRHICommandList cmd, RHITextureHandle shadow, RHITextureHandle ibl, RHITextureHandle gi,
        RHITextureHandle sceneDepthCopy = default, RHITextureHandle hairShadowMask = default,
        RHITextureHandle sceneDepthNoHair = default, RHITextureHandle localShadowAtlas = default,
        RHITextureHandle bakedLightmap = default)
    {
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot], LightingConstantBufferOffset);
        if (shadow.IsValid)
        {
            cmd.SetTexture(1, shadow);
        }

        if (ibl.IsValid)
        {
            cmd.SetTexture(2, ibl);
        }

        if (gi.IsValid)
        {
            cmd.SetTexture(3, gi);
        }

        cmd.SetTexture(11, sceneDepthCopy);
        cmd.SetTexture(12, hairShadowMask);
        cmd.SetTexture(13, sceneDepthNoHair);
        cmd.SetTexture(LocalShadowAtlasTextureSlot, localShadowAtlas);
        cmd.SetTexture(BakedLightmapTextureSlot, bakedLightmap);

        // Emulation limits feature selection, not the compiled shader's physical binding layout.
        if (_device.Capabilities.BindlessTier < 2)
        {
            int slot = _currentFrameSlot;
            if (_localLightBuffers[slot].IsValid)
            {
                cmd.SetShaderResourceBuffer(LocalLightsExplicitSrvSlot, _localLightBuffers[slot]);
            }

            if (_lightGridBuffer.IsValid)
            {
                cmd.SetShaderResourceBuffer(LightGridExplicitSrvSlot, _lightGridBuffer);
            }

            if (_clusterLightIndexBuffer.IsValid)
            {
                cmd.SetShaderResourceBuffer(ClusterLightIndexExplicitSrvSlot, _clusterLightIndexBuffer);
            }

            if (_localShadowBuffers[slot].IsValid)
            {
                cmd.SetShaderResourceBuffer(LocalShadowDataExplicitSrvSlot, _localShadowBuffers[slot]);
            }

            if (_lightProfiles.GetBuffer(slot).IsValid)
            {
                cmd.SetShaderResourceBuffer(LightProfileExplicitSrvSlot, _lightProfiles.GetBuffer(slot));
            }
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < _objectBuffers.Length; i++)
        {
            if (_frameCbSlots[i].IsValid)
            {
                _device.DestroyBuffer(_frameCbSlots[i]);
            }

            if (_lightingCbSlots[i].IsValid)
            {
                _device.DestroyBuffer(_lightingCbSlots[i]);
            }

            if (_objectBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_objectBuffers[i]);
            }

            if (_localLightBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_localLightBuffers[i]);
            }

            if (_localShadowBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_localShadowBuffers[i]);
            }
        }

        if (_clusterAabbsBuffer.IsValid)
        {
            _device.DestroyBuffer(_clusterAabbsBuffer);
        }

        if (_lightGridBuffer.IsValid)
        {
            _device.DestroyBuffer(_lightGridBuffer);
        }

        if (_clusterLightIndexBuffer.IsValid)
        {
            _device.DestroyBuffer(_clusterLightIndexBuffer);
        }

        if (_bakedLightmapTexture.IsValid)
        {
            _device.DestroyTexture(_bakedLightmapTexture);
            _bakedLightmapTexture = RHITextureHandle.Invalid;
            _uploadedBakedLightmap = null;
        }

        _lightProfiles.Dispose();
    }

    internal readonly struct ResolvedStageData(AibouMesh mesh, MaterialInstance? material, byte flags)
    {
        public readonly AibouMesh Mesh = mesh;
        public readonly MaterialInstance? Material = material;
        public readonly byte Flags = flags;

        public bool IsOpaque => (Flags & StageFlagOpaque) != 0;
        public bool IsHair => (Flags & StageFlagHair) != 0;
        public bool CastsHairShadow => (Flags & StageFlagHairShadow) != 0;
        public bool HasOutline => (Flags & StageFlagOutline) != 0;
        public bool IsTransparent => (Flags & StageFlagTransparent) != 0;
    }

    private readonly struct ObjectStageSortKey(
        int instanceIndex, uint meshId, uint materialId, byte staticGroup, byte lodIdx)
    {
        public readonly int InstanceIndex = instanceIndex;
        public readonly uint MeshId = meshId;
        public readonly uint MaterialId = materialId;
        public readonly byte StaticGroup = staticGroup;
        public readonly byte LodIdx = lodIdx;
    }

    private readonly struct ObjectStageSortKeyComparer : IComparer<ObjectStageSortKey>
    {
        public int Compare(ObjectStageSortKey a, ObjectStageSortKey b)
        {
            int c = a.StaticGroup.CompareTo(b.StaticGroup);
            if (c != 0)
            {
                return c;
            }

            c = a.MeshId.CompareTo(b.MeshId);
            if (c != 0)
            {
                return c;
            }

            c = a.MaterialId.CompareTo(b.MaterialId);
            if (c != 0)
            {
                return c;
            }

            c = a.LodIdx.CompareTo(b.LodIdx);
            if (c != 0)
            {
                return c;
            }

            return a.InstanceIndex.CompareTo(b.InstanceIndex);
        }
    }
}
