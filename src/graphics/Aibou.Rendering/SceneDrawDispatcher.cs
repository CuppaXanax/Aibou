using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Reload;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

namespace Aibou.Rendering;

internal sealed class SceneDrawDispatcher : IDisposable
{
    private readonly RendererSubsystem _renderer;
    private readonly IRhiDevice _device;
    private readonly RendererOptions _options;
    private readonly RenderScene Scene;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly GpuResourceUploader _uploader;
    private readonly BonePaletteAllocator _bones;
    private readonly int _maxDrawsPerFrame;
    private readonly TransparentDrawSortKey[] _transparentSortScratch;
    private readonly ObjectStageSortKey[] _stageSortScratch;
    private readonly ObjectDataBlock[] _objectDataStaging;
    private readonly uint[] _instanceObjectIndices;
    private int _stagedInstanceCount;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];
    private readonly RhiBufferHandle[] _frameCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _lightingCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _objectBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _localLightBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _localShadowBuffers = new RhiBufferHandle[3];
    private RhiBufferHandle _clusterAabbsBuffer;
    private RhiBufferHandle _lightGridBuffer;
    private RhiBufferHandle _lightIndexListBuffer;
    private const ulong FrameCbStride = 512;
    private const int MaxViewsPerFrame = 256;
    private const ulong LightingCbStride = 1024;
    private const uint LocalLightsExplicitSrvSlot = 13;
    private const uint LightGridExplicitSrvSlot = 14;
    private const uint LightIndexListExplicitSrvSlot = 15;
    private const uint LocalShadowDataExplicitSrvSlot = 16;
    private const uint LocalShadowAtlasTextureSlot = 14;
    private int _frameDrawCursor;
    private int _frameViewCursor;
    private int _currentFrameSlot;
    internal bool ClusteredLightingReady { get; set; }
    internal RhiBufferHandle CurrentLocalLightsBuffer => _localLightBuffers[_currentFrameSlot];
    internal RhiBufferHandle ClusterAabbsBuffer => _clusterAabbsBuffer;
    internal RhiBufferHandle LightGridBuffer => _lightGridBuffer;
    internal RhiBufferHandle LightIndexListBuffer => _lightIndexListBuffer;
    private bool _useCustomMainOverride;
    private MainGeometryPass? _mainPass;
    private ShadowMapPass? _shadowPass;
    private ReflectiveShadowMapPass? _rsmPass;
    private RhiPipelineHandle MainOverridePipeline => _mainPass?.MainPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle MainOverrideStencilPipeline => _mainPass?.MainStencilPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle ShadowOverridePipeline => _shadowPass?.ShadowPipeline ?? RhiPipelineHandle.Invalid;
    private RhiPipelineHandle RsmOverridePipeline => _rsmPass?.RsmPipeline ?? RhiPipelineHandle.Invalid;
    internal void AttachPass(IRenderPass pass)
    {
        switch (pass)
        {
            case MainGeometryPass main: _mainPass = main; break;
            case ShadowMapPass shadow: _shadowPass = shadow; break;
            case ReflectiveShadowMapPass rsm: _rsmPass = rsm; break;
        }
    }
    private MaterialRegistry? _materialRegistry => _renderer.Materials;
    private ShaderLibrary? _shaderLibrary => _renderer.ShaderLibrary;
    private LightingFrameBuilder _lightingBuilder => _renderer.LightingBuilder;
    private ref LightingConstantBlock _lightingBlock => ref _renderer.LightingBlock;
    private int DrawCallsLastFrame { get => _renderer.DrawCallsLastFrame; set => _renderer.DrawCallsLastFrame = value; }
    private int ShadowDrawsLastFrame { get => _renderer.ShadowDrawsLastFrame; set => _renderer.ShadowDrawsLastFrame = value; }
    private int DrawsDroppedLastFrame { get => _renderer.DrawsDroppedLastFrame; set => _renderer.DrawsDroppedLastFrame = value; }
    private const int MaxBonesPerUpload = BonePaletteAllocator.MaxBonesPerUpload;
    private const uint NormalTextureBindingSlot = 4;
    private const uint MetalRoughTextureBindingSlot = 5;
    private const uint EmissiveTextureBindingSlot = 6;
    private const uint RampTextureBindingSlot = 7;
    private const uint IlmTextureBindingSlot = 8;
    private const uint SdfFaceTextureBindingSlot = 9;
    private const uint Custom0TextureBindingSlot = 10;
    private Dictionary<uint, GpuMeshRecord> _meshCache => _uploader.MeshCache;

    internal SceneDrawDispatcher(RendererSubsystem renderer, IRhiDevice device, RendererOptions options,
        RenderScene scene, IContentManager? content, IDeformationProvider? deformationProvider,
        GpuResourceUploader uploader, BonePaletteAllocator bones, int maxDrawsPerFrame)
    {
        _renderer = renderer;
        _device = device;
        _options = options;
        Scene = scene;
        _content = content;
        _deformationProvider = deformationProvider;
        _uploader = uploader;
        _bones = bones;
        _maxDrawsPerFrame = maxDrawsPerFrame;
        _transparentSortScratch = new TransparentDrawSortKey[options.UseDefault3DPasses
            ? System.Math.Max(64, options.MaxSceneInstances) : 1];
        int objectCapacity = options.UseDefault3DPasses ? System.Math.Max(1, options.MaxSceneInstances) : 1;
        _stageSortScratch = new ObjectStageSortKey[objectCapacity];
        _objectDataStaging = new ObjectDataBlock[objectCapacity];
        _instanceObjectIndices = new uint[objectCapacity];
    }

    internal RhiBufferHandle LightingConstantBuffer => _lightingCbSlots[_currentFrameSlot];
    internal void Initialize()
    {
        ulong objectStride = (ulong)Unsafe.SizeOf<ObjectDataBlock>();
        ulong objectBufferBytes = objectStride * (ulong)_objectDataStaging.Length;
        uint localLightStride = (uint)Unsafe.SizeOf<LocalLightGpuData>();
        ulong localLightBytes = (ulong)localLightStride * RenderScene.MaxLocalLights;
        uint localShadowStride = (uint)Unsafe.SizeOf<LocalShadowGpuData>();
        ulong localShadowBytes = (ulong)localShadowStride * ClusterMath.MaxLocalShadowSlots;
        for (int i = 0; i < 3; i++)
        {
            _frameCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                FrameCbStride * MaxViewsPerFrame,
                RhiBufferUsage.Constant, RhiHeapType.Upload, DebugName: $"FrameCB_{i}"));
            _lightingCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                LightingCbStride, RhiBufferUsage.Constant, RhiHeapType.Upload, DebugName: $"LightingCB_{i}"));
            _objectBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                objectBufferBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: (uint)objectStride, DebugName: $"ObjectData_{i}"));
            _localLightBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                localLightBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: localLightStride, DebugName: $"LocalLights_{i}"));
            _localShadowBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                localShadowBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: localShadowStride, DebugName: $"LocalShadowData_{i}"));
        }

        if (_device.Capabilities.ShaderModelMajor >= 6)
        {
            _clusterAabbsBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)ClusterMath.TotalClusters * 32UL,
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource,
                RhiHeapType.Default,
                StructureStrideBytes: 32u,
                DebugName: "ClusterAabbs"));
            _lightGridBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)ClusterMath.TotalClusters * 8UL,
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource,
                RhiHeapType.Default,
                StructureStrideBytes: 8u,
                DebugName: "LightGrid"));
            _lightIndexListBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)ClusterMath.TotalClusters * ClusterMath.MaxLightsPerCluster * 4UL,
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource,
                RhiHeapType.Default,
                StructureStrideBytes: 4u,
                DebugName: "LightIndexList"));
        }
    }
    internal void BeginFrame(int slot)
    {
        _currentFrameSlot = slot;
        _frameDrawCursor = 0;
        _frameViewCursor = 0;
        _stagedInstanceCount = 0;
        ClusteredLightingReady = false;
    }
    internal void UploadClusterLightingBuffers()
    {
        int slot = _currentFrameSlot;
        var lightBuf = _localLightBuffers[slot];
        if (lightBuf.IsValid && _lightingBuilder.LocalLightCount > 0)
        {
            _device.UploadBufferData<LocalLightGpuData>(
                lightBuf,
                _lightingBuilder.LocalLightStaging.AsSpan(0, _lightingBuilder.LocalLightCount));
        }

        var shadowBuf = _localShadowBuffers[slot];
        if (shadowBuf.IsValid && _lightingBuilder.ActiveLocalShadowCount > 0)
        {
            _device.UploadBufferData<LocalShadowGpuData>(
                shadowBuf,
                _lightingBuilder.LocalShadowStaging.AsSpan(0, _lightingBuilder.ActiveLocalShadowCount));
        }

        _lightingBlock.ClusterBuffers = new UInt4(
            lightBuf.IsValid ? _device.GetBindlessIndex(lightBuf).Index : uint.MaxValue,
            _lightGridBuffer.IsValid ? _device.GetBindlessIndex(_lightGridBuffer).Index : uint.MaxValue,
            _lightIndexListBuffer.IsValid ? _device.GetBindlessIndex(_lightIndexListBuffer).Index : uint.MaxValue,
            shadowBuf.IsValid ? _device.GetBindlessIndex(shadowBuf).Index : uint.MaxValue);
    }
    internal void UploadLightingConstants()
    {
        var cb = LightingConstantBuffer;
        if (cb.IsValid) _device.UploadBufferData(cb, MemoryMarshal.CreateReadOnlySpan(ref _lightingBlock, 1));
    }
    internal void PrepareFrameObjects(RenderScene scene)
    {
        _stagedInstanceCount = 0;
        if (_content is null) return;
        var objectBuf = _objectBuffers[_currentFrameSlot];
        if (!objectBuf.IsValid) return;

        var instances = scene.GetInstancesSpan();
        int stageCount = 0;
        int limit = System.Math.Min(instances.Length, _objectDataStaging.Length);

        for (int i = 0; i < limit; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;

            MaterialInstance? matInst = null;
            if (_content.TryGetMaterial(inst.Material, out var mat) && mat is not null)
                matInst = _materialRegistry?.Resolve(inst.Material, mat);

            byte staticGroup = (!inst.Deformation.IsValid &&
                mesh.MorphTargets.Length == 0 &&
                matInst is not null &&
                matInst.RenderState.BlendMode == RhiBlendMode.Opaque)
                ? (byte)0
                : (byte)1;

            _stageSortScratch[stageCount++] = new ObjectStageSortKey(i, inst.Mesh.Id, inst.Material.Id, staticGroup);
        }

        if (stageCount > 1)
        {
            MemoryExtensions.Sort(_stageSortScratch.AsSpan(0, stageCount), default(ObjectStageSortKeyComparer));
        }

        _stagedInstanceCount = stageCount;

        for (int s = 0; s < stageCount; s++)
        {
            int i = _stageSortScratch[s].InstanceIndex;
            ref readonly var inst = ref instances[i];
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;

            MaterialInstance? matInst = null;
            if (_content.TryGetMaterial(inst.Material, out var mat) && mat is not null)
                matInst = _materialRegistry?.Resolve(inst.Material, mat);

            float morph0 = 0f;
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
            DeformationFrameData defData = default;
            bool hasDeform = inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out defData);
            if (hasDeform)
            {
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
                if (!morphCurr.IsEmpty) morph0 = morphCurr[0];
            }

            ref ObjectDataBlock obj = ref _objectDataStaging[s];
            obj = default;
            obj.World = Matrix4x4.Transpose(inst.WorldMatrix);
            obj.PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix);
            if (matInst is not null)
                obj.MaterialCustom = matInst.CustomData;

            uint morphTargetCount = (uint)mesh.MorphTargets.Length;
            if (morphTargetCount > 0)
                RendererSubsystem.SetMorphWeights(ref obj, morphCurr, morphPrev, morph0, morphTargetCount);

            Vector3 faceLight = inst.FaceLightDirectionOverride;
            obj.FaceLightDirection = faceLight.LengthSquared() > 1e-8f
                ? new Vector4(Vector3.Normalize(faceLight), 0f) : Vector4.Zero;
            obj.DepthRimParams = matInst is not null
                ? new Vector4(matInst.DepthRimWidth, matInst.DepthRimThreshold,
                    matInst.HairShadowOffset, matInst.HairShadowStrength)
                : Vector4.Zero;
            obj.HairOverlayParams = matInst is not null
                ? new Vector4(matInst.MaxHairShadowDistance > 0f ? matInst.MaxHairShadowDistance : 0.15f,
                    matInst.ThroughHairAlpha, matInst.EyeOcclusionBias, 0f)
                : new Vector4(0.15f, 0.5f, 0.015f, 0f);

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
                    right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, headWorld));
            }
            obj.HeadForward = new Vector4(forward, 0f);
            obj.HeadRight = new Vector4(right, 0f);
            if (matInst is not null)
            {
                obj.HairSpecColor = new Vector4(matInst.HairSpecColor, matInst.OutlineLightingMix);
                obj.OutlineColor = matInst.OutlineColor is Vector3 ink
                    ? new Vector4(ink, 1f) : Vector4.Zero;
            }

            _instanceObjectIndices[i] = (uint)s;
        }

        if (stageCount > 0)
        {
            _device.UploadBufferData<ObjectDataBlock>(objectBuf, _objectDataStaging.AsSpan(0, stageCount));
        }
    }
    public void Dispose()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_frameCbSlots[i].IsValid) _device.DestroyBuffer(_frameCbSlots[i]);
            if (_lightingCbSlots[i].IsValid) _device.DestroyBuffer(_lightingCbSlots[i]);
            if (_objectBuffers[i].IsValid) _device.DestroyBuffer(_objectBuffers[i]);
            if (_localLightBuffers[i].IsValid) _device.DestroyBuffer(_localLightBuffers[i]);
            if (_localShadowBuffers[i].IsValid) _device.DestroyBuffer(_localShadowBuffers[i]);
        }

        if (_clusterAabbsBuffer.IsValid) _device.DestroyBuffer(_clusterAabbsBuffer);
        if (_lightGridBuffer.IsValid) _device.DestroyBuffer(_lightGridBuffer);
        if (_lightIndexListBuffer.IsValid) _device.DestroyBuffer(_lightIndexListBuffer);
    }
    private FrameConstantBlock BuildViewConstants(
        in Matrix4x4 viewProj, in Matrix4x4 prevViewProj, in Matrix4x4 lightViewProj,
        Vector3 cameraPos, in DirectionalLight sun, Vector4 localLightCounts, RhiViewport viewport)
    {
        return new FrameConstantBlock
        {
            ViewProj = viewProj,
            PrevViewProj = prevViewProj,
            LightViewProj = lightViewProj,
            CameraPos = new Vector4(cameraPos, 1f),
            LightDir = new Vector4(sun.Direction, 0f),
            LightColor = new Vector4(sun.Color, sun.Intensity),
            LocalLightCounts = localLightCounts,
            ScreenParams = new Vector4(1f / _options.RenderWidth, 1f / _options.RenderHeight,
                _options.RenderWidth, _options.RenderHeight),
            VertexSnapResolution = new Vector4(Scene.VertexSnapResolution, 0f, 0f),
            ViewportRect = viewport.Width > 0f && viewport.Height > 0f
                ? new Vector4(viewport.X, viewport.Y, viewport.Width, viewport.Height)
                : new Vector4(0f, 0f, _options.RenderWidth, _options.RenderHeight),
            FogParams = new Vector4(Scene.FogStart, Scene.FogEnd, 0f, 0f),
            FogColor = new Vector4(Scene.FogColor, 0f)
        };
    }
    private ulong UploadViewConstants(in FrameConstantBlock fcb)
    {
        int viewSlot = _frameViewCursor < MaxViewsPerFrame ? _frameViewCursor++ : MaxViewsPerFrame - 1;
        ulong cbOffset = (ulong)viewSlot * FrameCbStride;
        FrameConstantBlock copy = fcb;
        _device.UploadBufferData(_frameCbSlots[_currentFrameSlot], MemoryMarshal.CreateReadOnlySpan(ref copy, 1), cbOffset);
        return cbOffset;
    }

    // Bindless backends ignore fixed texture bindings; explicit-binding backends use slots 0 and 4-10.
    private static void BindMaterialTextures(IRhiCommandList cmd, MaterialInstance matInst)
    {
        cmd.SetTexture(0, matInst.BaseColorTexture);
        cmd.SetTexture(NormalTextureBindingSlot, matInst.NormalTexture);
        cmd.SetTexture(MetalRoughTextureBindingSlot, matInst.MetalRoughTexture);
        cmd.SetTexture(EmissiveTextureBindingSlot, matInst.EmissiveTexture);
        cmd.SetTexture(RampTextureBindingSlot, matInst.RampTexture);
        cmd.SetTexture(IlmTextureBindingSlot, matInst.IlmTexture);
        cmd.SetTexture(SdfFaceTextureBindingSlot, matInst.SdfFaceTexture);
        cmd.SetTexture(Custom0TextureBindingSlot, matInst.Custom0Texture);
    }

    private void EnsureMaterialTexturesBound(MaterialInstance matInst)
    {
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.BaseColor, matInst.BaseColorTexture);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Normal, matInst.NormalTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Emissive, matInst.EmissiveTexture);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.MetalRough, matInst.MetalRoughTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Ramp, matInst.RampTexture, generateMips: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Ilm, matInst.IlmTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.SdfFace, matInst.SdfFaceTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Custom0, matInst.Custom0Texture);
    }

    private void EnsureMaterialTextureSlotBound(
        MaterialInstance matInst,
        MaterialTextureSlot slot,
        RhiTextureHandle boundHandle,
        bool generateMips = true,
        bool colorTexture = true)
    {
        var texHandle = matInst.GetAssetTexture(slot);
        if (!texHandle.IsValid) return;

        uint currentVersion = HotReloadFeature.IsSupported && _content is not null
            ? _content.GetTextureVersion(texHandle)
            : 1u;
        if (currentVersion == 0u) currentVersion = 1u;

        if (boundHandle.IsValid && (!HotReloadFeature.IsSupported || matInst.GetBoundTextureVersion(slot) == currentVersion))
            return;

        var tex = _uploader.EnsureTextureUploaded(texHandle, generateMips, colorTexture);
        if (tex.IsValid)
        {
            matInst.SetTexture(slot, tex, _device.GetBindlessIndex(tex).Index);
            matInst.SetBoundTextureVersion(slot, currentVersion);
        }
    }

    private GpuMeshRecord GetOrUploadMesh(AssetHandle<AibouMesh> handle, AibouMesh mesh)
    {
        uint meshVersion = HotReloadFeature.IsSupported && _content is not null
            ? _content.GetMeshVersion(handle)
            : 1u;
        if (meshVersion == 0u) meshVersion = 1u;

        if (!_meshCache.TryGetValue(handle.Id, out var gpuMesh) ||
            (HotReloadFeature.IsSupported && gpuMesh.Version != meshVersion))
        {
            _uploader.EnsureMeshUploaded(handle.Id, mesh);
            gpuMesh = _meshCache[handle.Id];
        }

        return gpuMesh;
    }

    internal bool HasTransparentDrawsInScene(RenderScene scene)
    {
        if (_content is null || _materialRegistry is null) return false;
        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            if (matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
                return true;
        }
        return false;
    }

    internal bool HasVisibleEyesThroughHairOverlay(RenderScene scene) =>
        HasOptInMaterial(scene, MaterialDrawFlags.EyesThroughHairOverlay, opaqueOnly: false);

    internal bool HasHairShadowCasters(RenderScene scene) =>
        HasOptInMaterial(scene, MaterialDrawFlags.HairShadowCaster);

    internal bool HasOutlines(RenderScene scene)
    {
        if (_content is null || _materialRegistry is null) return false;
        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active || inst.ViewMask == 0) continue;
            if (!_content.TryGetMaterial(inst.Material, out var material) || material is null) continue;
            var mat = _materialRegistry.Resolve(inst.Material, material);
            if (mat.RenderState.BlendMode == RhiBlendMode.Opaque && mat.Params.Npr.W > 0.0001f)
                return true;
        }
        return false;
    }

    private bool HasOptInMaterial(RenderScene scene, MaterialDrawFlags flag, bool opaqueOnly = true)
    {
        if (_content is null || _materialRegistry is null) return false;
        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active || inst.ViewMask == 0) continue;
            if (!_content.TryGetMaterial(inst.Material, out var material) || material is null) continue;
            var mat = _materialRegistry.Resolve(inst.Material, material);
            if ((!opaqueOnly || mat.RenderState.BlendMode == RhiBlendMode.Opaque) &&
                (mat.DrawFlags & (uint)flag) != 0)
                return true;
        }
        return false;
    }

    internal void SetTransparentRenderTargets(IRhiCommandList cmd, RhiTextureHandle hdrColor, RhiTextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1), depth);
    }

    internal void ExecuteSceneDraws(RenderGraphContext ctx, bool shadowOnly)
    {
        var view = RenderView.FromCamera(in ctx.Scene.Camera);
        ExecuteViewDraws(ctx, in view, viewBit: uint.MaxValue, shadowOnly: shadowOnly);
    }

    internal void ExecuteViewDraws(RenderGraphContext ctx, in RenderView view, uint viewBit, bool shadowOnly, bool depthPrePass = false, bool hairShadowOnly = false, bool excludeHairDepth = false, bool hairOnly = false)
    {
        var cmd = ctx.CommandList;
        bool useStencil = !shadowOnly && (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var objectBuf = _objectBuffers[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;

        var instances = ctx.Scene.GetInstancesSpan();
        if (_content is null) return;

        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in view.ViewProj);
        bool noMotion = (view.Flags & RenderViewFlags.NoMotionVectors) != 0;
        int localLightTotal = shadowOnly ? 0 : _lightingBuilder.LocalLightCount;
        bool useClustered = !shadowOnly && ShouldUseClusteredForView(ctx, in view);
        ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
            Matrix4x4.Transpose(view.ViewProj),
            Matrix4x4.Transpose(view.PrevViewProj),
            Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
            view.Position,
            in ctx.Scene.SunLight,
            new Vector4(localLightTotal, noMotion ? 1f : 0f, (float)ctx.TotalTimeSeconds, useClustered ? 1f : 0f),
            view.Viewport));
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        bool graphicsRootBound = false;

        if (_useCustomMainOverride && !depthPrePass)
        {
            activePipeline = shadowOnly ? ShadowOverridePipeline : (useStencil ? MainOverrideStencilPipeline : MainOverridePipeline);
            cmd.SetPipeline(activePipeline);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
            cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[slot]);
            cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
            graphicsRootBound = true;
        }

        bool hasPendingBatch = false;
        uint batchMeshId = 0;
        uint batchMaterialId = 0;
        RhiPipelineHandle batchPipeline = RhiPipelineHandle.Invalid;
        uint batchIndexStart = 0;
        uint batchIndexCount = 0;
        uint batchStartObjIdx = 0;
        uint batchCount = 0;
        GpuMeshRecord batchGpuMesh = default;
        MaterialInstance? batchMatInst = null;
        bool batchHasStencil = false;
        byte batchStencilRef = 0;

        for (int s = 0; s < _stagedInstanceCount; s++)
        {
            int i = _stageSortScratch[s].InstanceIndex;
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!shadowOnly && ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0)) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            if (hairShadowOnly && (matInst is null || !matInst.CastsHairShadow)) continue;
            bool isHair = matInst is not null &&
                (matInst.CastsHairShadow || matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetWrite);
            if ((excludeHairDepth && isHair) || (hairOnly && !isHair)) continue;
            if (!shadowOnly && matInst is not null && matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                // AlphaBlend / Additive materials are rendered in TransparentForwardPass.
                continue;
            }
            if (!IntersectsMesh(in frustum, mesh, in inst, matInst)) continue;

            var gpuMesh = GetOrUploadMesh(inst.Mesh, mesh);

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                inst.LastSelectedLod = lodIdx;
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        _bones.DropDraw();
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            uint objIdx = _instanceObjectIndices[i];
            uint activeMorphCount = _objectDataStaging[objIdx].ActiveMorphCount;

            RhiTextureHandle boundTex = RhiTextureHandle.Invalid;
            RhiPipelineHandle pipeline = activePipeline;
            bool hasStencil = false;
            byte stencilRef = 0;
            if (matInst is not null)
            {
                if (!shadowOnly || (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0)
                {
                    EnsureMaterialTexturesBound(matInst);
                    boundTex = matInst.BaseColorTexture;
                }

                if ((!_useCustomMainOverride || depthPrePass) && _shaderLibrary is not null)
                {
                    ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                    if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                    if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                    ShaderPassId passId = depthPrePass ? ShaderPassId.DepthPrePass
                        : shadowOnly ? ShaderPassId.ShadowCaster : ShaderPassId.ForwardMain;
                    byte targetLayout = depthPrePass ? PipelineVariantCache.TargetLayoutDepthPrePass : shadowOnly
                        ? PipelineVariantCache.TargetLayoutShadowCaster
                        : PipelineVariantCache.TargetLayoutForwardMain;

                    var state = depthPrePass
                        ? RenderStateKey.Create(matInst.RenderState.CullMode, RhiBlendMode.Opaque,
                            RhiDepthMode.ReadWriteLessEqual,
                            useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled)
                        : useStencil
                        ? RenderStateKey.Create(
                            matInst.RenderState.CullMode,
                            matInst.RenderState.BlendMode,
                            matInst.RenderState.DepthMode,
                            RenderStateKey.StencilPresetTestEqual,
                            matInst.RenderState.ColorWriteEnabled,
                            matInst.RenderState.Topology)
                        : matInst.RenderState;

                    if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
                    {
                        hasStencil = true;
                        stencilRef = useStencil ? view.StencilRef : matInst.StencilRef;
                    }

                    var psoKey = new PipelineVariantKey(
                        matInst.Template.Shader.Id,
                        passId,
                        targetLayout,
                        state,
                        matInst.GetPermutationKey(passId, drawFlags));

                    pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                }
            }

            bool canBatch = _stageSortScratch[s].StaticGroup == 0
                && matInst is not null
                && boneCount == 0
                && gpuMesh.MorphTargetCount == 0
                && (!_useCustomMainOverride || depthPrePass);

            if (canBatch)
            {
                if (hasPendingBatch
                    && batchMeshId == inst.Mesh.Id
                    && batchMaterialId == inst.Material.Id
                    && batchPipeline == pipeline
                    && batchIndexStart == indexStart
                    && batchIndexCount == indexCount
                    && objIdx == batchStartObjIdx + batchCount)
                {
                    batchCount++;
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushViewBatch(cmd, frameCb, viewCbOffset, slot, objectBuf, currBoneBuf, prevBoneBuf, shadowOnly,
                        ref activePipeline, ref graphicsRootBound,
                        batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                        batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                }

                hasPendingBatch = true;
                batchMeshId = inst.Mesh.Id;
                batchMaterialId = inst.Material.Id;
                batchPipeline = pipeline;
                batchIndexStart = indexStart;
                batchIndexCount = indexCount;
                batchStartObjIdx = objIdx;
                batchCount = 1;
                batchGpuMesh = gpuMesh;
                batchMatInst = matInst;
                batchHasStencil = hasStencil;
                batchStencilRef = stencilRef;
                continue;
            }

            if (hasPendingBatch)
            {
                FlushViewBatch(cmd, frameCb, viewCbOffset, slot, objectBuf, currBoneBuf, prevBoneBuf, shadowOnly,
                    ref activePipeline, ref graphicsRootBound,
                    batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                hasPendingBatch = false;
            }

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            _frameDrawCursor++;
            if (matInst is not null)
            {
                if (hasStencil)
                    cmd.SetStencilReference(stencilRef);

                if ((!_useCustomMainOverride || depthPrePass) && _shaderLibrary is not null && pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                    if (!graphicsRootBound)
                    {
                        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[slot]);
                        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
                        graphicsRootBound = true;
                    }
                }

                var dcb = new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = matInst.DrawFlags,
                        Reserved = activeMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                };
                MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            }
            else
            {
                _content.TryGetMaterialFallback(inst.Material, out var fallback);
                var rc = new DrawRootConstants
                {
                    BaseColor = fallback.BaseColor,
                    ShadeColor = fallback.ShadeColor,
                    MaterialParams = fallback.MaterialParams,
                    MToonParams = new Vector4(fallback.MToonParams, morph0, boneCount),
                    RimColor = new Vector4(fallback.RimColor.X, fallback.RimColor.Y, fallback.RimColor.Z, fallback.AlphaCutoff),
                    BaseColorTexIdx = uint.MaxValue
                };
                MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            }

            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
            if (!shadowOnly)
            {
                if (matInst is not null)
                {
                    BindMaterialTextures(cmd, matInst);
                }
                else
                {
                    cmd.SetTexture(0, boundTex);
                }
            }
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

            DrawCallsLastFrame++;
        }

        if (hasPendingBatch)
        {
            FlushViewBatch(cmd, frameCb, viewCbOffset, slot, objectBuf, currBoneBuf, prevBoneBuf, shadowOnly,
                ref activePipeline, ref graphicsRootBound,
                batchPipeline, batchHasStencil, batchStencilRef, batchMatInst!, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
    }

    private void FlushViewBatch(
        IRhiCommandList cmd,
        RhiBufferHandle frameCb,
        ulong viewCbOffset,
        int slot,
        RhiBufferHandle objectBuf,
        RhiBufferHandle currBoneBuf,
        RhiBufferHandle prevBoneBuf,
        bool shadowOnly,
        ref RhiPipelineHandle activePipeline,
        ref bool graphicsRootBound,
        RhiPipelineHandle pipeline,
        bool hasStencil,
        byte stencilRef,
        MaterialInstance matInst,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount)
    {
        if (_frameDrawCursor >= _maxDrawsPerFrame)
        {
            DrawsDroppedLastFrame++;
            return;
        }

        _frameDrawCursor++;
        if (hasStencil)
            cmd.SetStencilReference(stencilRef);

        if (_shaderLibrary is not null && pipeline != activePipeline)
        {
            cmd.SetPipeline(pipeline);
            activePipeline = pipeline;
            if (!graphicsRootBound)
            {
                cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[slot]);
                cmd.SetShaderResourceBuffer(RootSlots.ObjectData, objectBuf);
                graphicsRootBound = true;
            }
        }

        var dcb = new DrawConstantBlock
        {
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                DrawFlags = matInst.DrawFlags,
                Reserved = 0,
                MorphTargetCount = 0,
                MorphVertexCount = 0,
                ObjectIndex = startObjectIndex
            }
        };
        MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));

        cmd.SetShaderResourceBuffer(2, currBoneBuf, 0);
        cmd.SetShaderResourceBuffer(3, prevBoneBuf, 0);
        cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
        if (!shadowOnly)
        {
            BindMaterialTextures(cmd, matInst);
        }
        cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
        cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
        cmd.DrawIndexedInstanced(indexCount, instanceCount, indexStart, 0, 0);

        DrawCallsLastFrame++;
    }

    private void SetTransparentStencil(RenderGraphContext ctx, in RenderView view)
    {
        if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;

        var cmd = ctx.CommandList;
        bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }
    }

    internal void ExecuteOutlineDraws(RenderGraphContext ctx, RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors, RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth, RhiTextureHandle depth)
        {
            if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;
            var cmd = ctx.CommandList;
            _mrtScratch[0] = hdrColor;
            _mrtScratch[1] = motionVectors;
            _mrtScratch[2] = indirectColor;
            _mrtScratch[3] = normalDepth;
            cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 4), depth);
            var instances = ctx.Scene.GetInstancesSpan();
            int viewCount = System.Math.Max(1, ctx.Scene.ViewCount);
            RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
            int slot = _currentFrameSlot;
            var frameCb = _frameCbSlots[slot];
            cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _objectBuffers[slot]);
            for (int v = 0; v < viewCount; v++)
            {
                RenderView view = ctx.Scene.ViewCount == 0
                    ? RenderView.FromCamera(in ctx.Scene.Camera) : ctx.Scene.Views[v];
                RhiViewport viewport = view.Viewport.Width > 0 && view.Viewport.Height > 0
                    ? view.Viewport : new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight);
                cmd.SetViewport(in viewport);
                cmd.SetScissor(new RhiScissorRect((int)viewport.X, (int)viewport.Y,
                    (int)(viewport.X + viewport.Width), (int)(viewport.Y + viewport.Height)));
                ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
                    Matrix4x4.Transpose(view.ViewProj),
                    Matrix4x4.Transpose(view.PrevViewProj),
                    Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                    view.Position,
                    in ctx.Scene.SunLight,
                    new Vector4(0f,
                        (view.Flags & RenderViewFlags.NoMotionVectors) != 0 ? 1f : 0f,
                        (float)ctx.TotalTimeSeconds, 0f),
                    view.Viewport));
                cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
                uint viewBit = 1u << v;
                uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
                for (int i = 0; i < instances.Length; i++)
                {
                    ref readonly RenderInstance inst = ref instances[i];
                    if (!inst.Active || (inst.ViewMask & viewBit & cullMask) == 0) continue;
                    if (!_content.TryGetMaterial(inst.Material, out AibouMaterial? material) || material is null) continue;
                    MaterialInstance mat = _materialRegistry.Resolve(inst.Material, material);
                    if (mat.RenderState.BlendMode != RhiBlendMode.Opaque || mat.Params.Npr.W <= 0.0001f) continue;
                    EnsureMaterialTexturesBound(mat);
                    if (!_content.TryGetMesh(inst.Mesh, out AibouMesh? mesh) || mesh is null) continue;
                    if (_frameDrawCursor >= _maxDrawsPerFrame) { DrawsDroppedLastFrame++; continue; }
                    GpuMeshRecord gpuMesh = GetOrUploadMesh(inst.Mesh, mesh);

                    uint indexStart = 0;
                    uint indexCount = (uint)mesh.Indices.Length;
                    if (mesh.Lods.Length > 0)
                    {
                        int lod = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                        indexStart = mesh.Lods[lod].IndexOffset;
                        indexCount = mesh.Lods[lod].IndexCount;
                    }
                    uint boneCount = 0;
                    float morph0 = 0f;
                    ulong boneOffset = 0;
                    if (inst.Deformation.IsValid && _deformationProvider is not null &&
                        _deformationProvider.TryGetDeformation(inst.Deformation, out var deform))
                    {
                        boneCount = (uint)System.Math.Min(deform.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                        if (boneCount > 0)
                        {
                            boneOffset = _bones.GetBonePaletteOffset(inst.Deformation, in deform);
                            if (boneOffset == ulong.MaxValue)
                            {
                                _bones.DropDraw();
                                DrawsDroppedLastFrame++;
                                continue;
                            }
                        }
                        if (!deform.CurrentMorphWeights.IsEmpty) morph0 = deform.CurrentMorphWeights[0];
                    }
                    _frameDrawCursor++;
                    uint objIdx = _instanceObjectIndices[i];
                    uint activeMorphCount = _objectDataStaging[objIdx].ActiveMorphCount;

                    ShaderFeatureFlags features = ShaderFeatureFlags.None;
                    if (boneCount > 0) features |= ShaderFeatureFlags.Skinned;
                    if (gpuMesh.MorphTargetCount > 0) features |= ShaderFeatureFlags.Morph;
                    if ((mat.Features & ShaderFeatureFlags.AlphaTest) != 0)
                        features |= ShaderFeatureFlags.AlphaTest;
                    var state = RenderStateKey.Create(RhiCullMode.Front, RhiBlendMode.Opaque,
                        RhiDepthMode.ReadWriteLessEqual);
                    ShaderAsset? outlineAsset = mat.Template.Shader.GetPass(ShaderPassId.Outline) is not null
                        ? mat.Template.Shader
                        : _shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
                    if (outlineAsset is null) continue;
                    var permutation = ShaderPermutationKey.Normalize(features, mat.Template.ShadingModel,
                        outlineAsset.SupportedFeatures, ShaderPassId.Outline);
                    var key = new PipelineVariantKey(outlineAsset.Id, ShaderPassId.Outline,
                        PipelineVariantCache.TargetLayoutOutline, state,
                        permutation);
                    RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in key);
                    if (pipeline != activePipeline) { cmd.SetPipeline(pipeline); activePipeline = pipeline; }
                    var draw = new DrawConstantBlock
                    {
                        Material = mat.Params,
                        Draw = new DrawGpuParams
                        {
                            BoneCount = boneCount, Morph0 = morph0, DrawFlags = mat.DrawFlags,
                            Reserved = activeMorphCount,
                            MorphTargetCount = gpuMesh.MorphTargetCount,
                            MorphVertexCount = gpuMesh.MorphVertexCount,
                            ObjectIndex = objIdx
                        }
                    };
                    MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref draw, 1))
                        .CopyTo(_rootConstScratch);
                    cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
                    cmd.SetShaderResourceBuffer(2, _bones.CurrentBuffer, boneOffset);
                    cmd.SetShaderResourceBuffer(3, _bones.PreviousBuffer, boneOffset);
                    cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
                    cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
                    BindMaterialTextures(cmd, mat);
                    cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
                    cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
                    cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);
                    DrawCallsLastFrame++;
                }
            }
        }

    internal void ExecuteTransparentDraws(RenderGraphContext ctx, in RenderView view, uint viewBit)
    {
        if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;
        var cmd = ctx.CommandList;
        SetTransparentStencil(ctx, in view);
        bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        var instances = ctx.Scene.GetInstancesSpan();
        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        int sortCount = 0;

        for (int i = 0; i < instances.Length && sortCount < _transparentSortScratch.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active) continue;
            if ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            if (matInst.RenderState.BlendMode == RhiBlendMode.Opaque) continue;

            Vector3 worldPos = inst.WorldMatrix.Translation;
            float distSq = Vector3.DistanceSquared(view.Position, worldPos);
            _transparentSortScratch[sortCount++] = new TransparentDrawSortKey(i, distSq);
        }

        if (sortCount == 0) return;

        MemoryExtensions.Sort(_transparentSortScratch.AsSpan(0, sortCount), default(TransparentDrawSortKeyComparer));

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;
        bool useClustered = ShouldUseClusteredForView(ctx, in view);
        ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
            Matrix4x4.Transpose(view.ViewProj),
            Matrix4x4.Transpose(view.PrevViewProj),
            Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
            view.Position,
            in ctx.Scene.SunLight,
            new Vector4(_lightingBuilder.LocalLightCount, 1f, (float)ctx.TotalTimeSeconds, useClustered ? 1f : 0f),
            view.Viewport));
        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _objectBuffers[slot]);
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

        for (int sIdx = 0; sIdx < sortCount; sIdx++)
        {
            int idx = _transparentSortScratch[sIdx].InstanceIndex;
            ref var inst = ref instances[idx];
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            var gpuMesh = GetOrUploadMesh(inst.Mesh, mesh);

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                inst.LastSelectedLod = lodIdx;
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        _bones.DropDraw();
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            EnsureMaterialTexturesBound(matInst);

            _frameDrawCursor++;
            uint objIdx = _instanceObjectIndices[idx];
            uint activeMorphCount = _objectDataStaging[objIdx].ActiveMorphCount;

            ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
            if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
            if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

            var state = useStencil
                ? RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    matInst.RenderState.BlendMode,
                    RhiDepthMode.ReadOnlyLessEqual,
                    RenderStateKey.StencilPresetTestEqual,
                    colorWrite: true,
                    topology: matInst.RenderState.Topology)
                : matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetDisabled
                    ? RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        matInst.RenderState.BlendMode,
                        RhiDepthMode.ReadOnlyLessEqual,
                        colorWrite: true,
                        topology: matInst.RenderState.Topology)
                    : matInst.RenderState;

            if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
                cmd.SetStencilReference(useStencil ? view.StencilRef : matInst.StencilRef);

            var psoKey = new PipelineVariantKey(
                matInst.Template.Shader.Id,
                ShaderPassId.Transparent,
                PipelineVariantCache.TargetLayoutTransparent,
                state,
                matInst.GetPermutationKey(ShaderPassId.Transparent, drawFlags));

            RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
            if (pipeline != activePipeline)
            {
                cmd.SetPipeline(pipeline);
                activePipeline = pipeline;
            }

            var dcb = new DrawConstantBlock
            {
                Material = matInst.Params,
                Draw = new DrawGpuParams
                {
                    BoneCount = boneCount,
                    Morph0 = morph0,
                    DrawFlags = matInst.DrawFlags,
                    Reserved = activeMorphCount,
                    MorphTargetCount = gpuMesh.MorphTargetCount,
                    MorphVertexCount = gpuMesh.MorphVertexCount,
                    ObjectIndex = objIdx
                }
            };
            MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);

            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            BindMaterialTextures(cmd, matInst);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

            DrawCallsLastFrame++;
        }
    }

    private bool ShouldUseClusteredForView(RenderGraphContext ctx, in RenderView view) =>
        _options.EnableClusteredLighting &&
        ClusteredLightingReady &&
        (view.Flags & RenderViewFlags.ObliqueProjection) == 0 &&
        view.ViewProj == ctx.Scene.Camera.ViewProjectionMatrix;

    internal void BindMainLightingResources(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default, RhiTextureHandle localShadowAtlas = default)
    {
        _lightingBlock.TexIndices = new UInt4(
            shadow.IsValid ? _device.GetBindlessIndex(shadow).Index : uint.MaxValue,
            ibl.IsValid ? _device.GetBindlessIndex(ibl).Index : uint.MaxValue,
            gi.IsValid ? _device.GetBindlessIndex(gi).Index : uint.MaxValue,
            _lightingBlock.TexIndices.W);
        _lightingBlock.SceneDepthTex = new UInt4(
            sceneDepthCopy.IsValid ? _device.GetBindlessIndex(sceneDepthCopy).Index : uint.MaxValue,
            hairShadowMask.IsValid ? _device.GetBindlessIndex(hairShadowMask).Index : uint.MaxValue,
            sceneDepthNoHair.IsValid ? _device.GetBindlessIndex(sceneDepthNoHair).Index : uint.MaxValue, 0u);
        _lightingBlock.LocalShadowTex = new UInt4(
            localShadowAtlas.IsValid ? _device.GetBindlessIndex(localShadowAtlas).Index : uint.MaxValue, 0u, 0u, 0u);
        UploadLightingConstants();
        BindMainLightingTextures(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair, localShadowAtlas);
    }

    internal void BindMainLightingTextures(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default, RhiTextureHandle localShadowAtlas = default)
    {
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        if (shadow.IsValid) cmd.SetTexture(1, shadow);
        if (ibl.IsValid) cmd.SetTexture(2, ibl);
        if (gi.IsValid) cmd.SetTexture(3, gi);
        cmd.SetTexture(11, sceneDepthCopy);
        cmd.SetTexture(12, hairShadowMask);
        cmd.SetTexture(13, sceneDepthNoHair);
        cmd.SetTexture(LocalShadowAtlasTextureSlot, localShadowAtlas);

        if (_device.Capabilities.BindlessTier < 2)
        {
            int slot = _currentFrameSlot;
            if (_localLightBuffers[slot].IsValid)
                cmd.SetShaderResourceBuffer(LocalLightsExplicitSrvSlot, _localLightBuffers[slot]);
            if (_lightGridBuffer.IsValid)
                cmd.SetShaderResourceBuffer(LightGridExplicitSrvSlot, _lightGridBuffer);
            if (_lightIndexListBuffer.IsValid)
                cmd.SetShaderResourceBuffer(LightIndexListExplicitSrvSlot, _lightIndexListBuffer);
            if (_localShadowBuffers[slot].IsValid)
                cmd.SetShaderResourceBuffer(LocalShadowDataExplicitSrvSlot, _localShadowBuffers[slot]);
        }
    }

    internal void ExecuteLocalShadowDraws(RenderGraphContext ctx, RhiTextureHandle localShadowAtlas, uint atlasSize)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, localShadowAtlas);
        cmd.ClearDepthStencil(localShadowAtlas, 1.0f, 0);

        int activeCount = _lightingBuilder.ActiveLocalShadowCount;
        if (activeCount <= 0 || _content is null) return;

        uint normalizedAtlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(atlasSize);
        uint tileSize = normalizedAtlasSize / 4u;
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (_useCustomMainOverride)
        {
            activePipeline = ShadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _objectBuffers[slot]);

        for (int s = 0; s < activeCount; s++)
        {
            uint ox = (uint)(s & 3) * tileSize;
            uint oy = (uint)(s >> 2) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 spotVp = _lightingBuilder.LocalShadowViewProj[s];
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in spotVp);
            Matrix4x4 transposedVp = Matrix4x4.Transpose(spotVp);
            ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default));
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, currBoneBuf, prevBoneBuf, ref activePipeline);
        }
    }

    internal void ExecuteShadowCascadeDraws(RenderGraphContext ctx, RhiTextureHandle shadowDepth, uint tileSize)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, shadowDepth);
        cmd.ClearDepthStencil(shadowDepth, 1.0f, 0);

        if (!ctx.Scene.SunLight.CastsShadows || _content is null) return;

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (_useCustomMainOverride)
        {
            activePipeline = ShadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _objectBuffers[slot]);

        ref readonly var cascades = ref _lightingBuilder.Cascades;
        for (int c = 0; c < 4; c++)
        {
            uint ox = (uint)(c & 1) * tileSize;
            uint oy = (uint)(c >> 1) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 cascadeVp = c switch
            {
                0 => cascades.ViewProj0,
                1 => cascades.ViewProj1,
                2 => cascades.ViewProj2,
                _ => cascades.ViewProj3
            };
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in cascadeVp);
            Matrix4x4 transposedVp = Matrix4x4.Transpose(cascadeVp);
            ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default));
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, currBoneBuf, prevBoneBuf, ref activePipeline);
        }
    }

    private void ExecuteShadowFrustumDraws(
        RenderGraphContext ctx,
        IRhiCommandList cmd,
        Span<RenderInstance> instances,
        in FrustumPlanes frustum,
        RhiBufferHandle currBoneBuf,
        RhiBufferHandle prevBoneBuf,
        ref RhiPipelineHandle activePipeline)
    {
        if (_content is null) return;

        bool hasPendingBatch = false;
        uint batchMeshId = 0;
        uint batchMaterialId = 0;
        RhiPipelineHandle batchPipeline = RhiPipelineHandle.Invalid;
        uint batchIndexStart = 0;
        uint batchIndexCount = 0;
        uint batchStartObjIdx = 0;
        uint batchCount = 0;
        GpuMeshRecord batchGpuMesh = default;
        MaterialInstance? batchMatInst = null;
        bool batchAlphaTest = false;

        for (int s = 0; s < _stagedInstanceCount; s++)
        {
            int i = _stageSortScratch[s].InstanceIndex;
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            if (!IntersectsMesh(in frustum, mesh, in inst, null)) continue;

            var gpuMesh = GetOrUploadMesh(inst.Mesh, mesh);

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        _bones.DropDraw();
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            bool alphaTest = matInst is not null && (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
            if (alphaTest && matInst is not null)
            {
                EnsureMaterialTexturesBound(matInst);
            }

            uint objIdx = _instanceObjectIndices[i];
            uint activeMorphCount = _objectDataStaging[objIdx].ActiveMorphCount;

            RhiPipelineHandle pipeline = activePipeline;
            if (matInst is not null && !_useCustomMainOverride && _shaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                var shadowState = RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    RhiBlendMode.Opaque,
                    RhiDepthMode.ReadWriteLessEqual);

                var psoKey = new PipelineVariantKey(
                    matInst.Template.Shader.Id,
                    ShaderPassId.ShadowCaster,
                    PipelineVariantCache.TargetLayoutShadowCaster,
                    shadowState,
                    matInst.GetPermutationKey(ShaderPassId.ShadowCaster, drawFlags));

                pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
            }

            bool canBatch = _stageSortScratch[s].StaticGroup == 0
                && matInst is not null
                && !_useCustomMainOverride
                && _shaderLibrary is not null
                && boneCount == 0
                && gpuMesh.MorphTargetCount == 0;

            if (canBatch)
            {
                if (hasPendingBatch
                    && batchMeshId == inst.Mesh.Id
                    && batchMaterialId == inst.Material.Id
                    && batchPipeline == pipeline
                    && batchIndexStart == indexStart
                    && batchIndexCount == indexCount
                    && objIdx == batchStartObjIdx + batchCount)
                {
                    batchCount++;
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushShadowBatch(cmd, currBoneBuf, prevBoneBuf, ref activePipeline,
                        batchPipeline, batchMatInst!, batchAlphaTest, batchGpuMesh,
                        batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                }

                hasPendingBatch = true;
                batchMeshId = inst.Mesh.Id;
                batchMaterialId = inst.Material.Id;
                batchPipeline = pipeline;
                batchIndexStart = indexStart;
                batchIndexCount = indexCount;
                batchStartObjIdx = objIdx;
                batchCount = 1;
                batchGpuMesh = gpuMesh;
                batchMatInst = matInst;
                batchAlphaTest = alphaTest;
                continue;
            }

            if (hasPendingBatch)
            {
                FlushShadowBatch(cmd, currBoneBuf, prevBoneBuf, ref activePipeline,
                    batchPipeline, batchMatInst!, batchAlphaTest, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                hasPendingBatch = false;
            }

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            _frameDrawCursor++;
            if (matInst is not null && !_useCustomMainOverride && _shaderLibrary is not null)
            {
                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                var dcb = new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount, Morph0 = morph0,
                        Reserved = activeMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                };
                MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
                if (alphaTest)
                {
                    cmd.SetTexture(0, matInst.BaseColorTexture);
                }
            }
            else
            {
                var rc = new DrawRootConstants
                {
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    BaseColorTexIdx = uint.MaxValue
                };
                MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            }

            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

            ShadowDrawsLastFrame++;
            DrawCallsLastFrame++;
        }

        if (hasPendingBatch)
        {
            FlushShadowBatch(cmd, currBoneBuf, prevBoneBuf, ref activePipeline,
                batchPipeline, batchMatInst!, batchAlphaTest, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
    }

    private void FlushShadowBatch(
        IRhiCommandList cmd,
        RhiBufferHandle currBoneBuf,
        RhiBufferHandle prevBoneBuf,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance matInst,
        bool alphaTest,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount)
    {
        if (_frameDrawCursor >= _maxDrawsPerFrame)
        {
            DrawsDroppedLastFrame++;
            return;
        }

        _frameDrawCursor++;
        if (pipeline != activePipeline)
        {
            cmd.SetPipeline(pipeline);
            activePipeline = pipeline;
        }

        var dcb = new DrawConstantBlock
        {
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                Reserved = 0,
                MorphTargetCount = 0,
                MorphVertexCount = 0,
                ObjectIndex = startObjectIndex
            }
        };
        MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
        if (alphaTest)
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }

        cmd.SetShaderResourceBuffer(2, currBoneBuf, 0);
        cmd.SetShaderResourceBuffer(3, prevBoneBuf, 0);
        cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
        cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
        cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
        cmd.DrawIndexedInstanced(indexCount, instanceCount, indexStart, 0, 0);

        ShadowDrawsLastFrame++;
        DrawCallsLastFrame++;
    }

    internal void ExecuteRsmDraws(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle rsmDepth,
        uint size)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = rsmAlbedo;
        _mrtScratch[1] = rsmNormal;
        _mrtScratch[2] = rsmPosition;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 3), rsmDepth);
        cmd.ClearRenderTarget(rsmAlbedo, Color4.Transparent);
        cmd.ClearRenderTarget(rsmNormal, Color4.Transparent);
        cmd.ClearRenderTarget(rsmPosition, Color4.Transparent);
        cmd.ClearDepthStencil(rsmDepth, 1.0f, 0);
        cmd.SetViewport(new RhiViewport(0, 0, size, size));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));

        _lightingBlock.RsmTexIndices = new UInt4(
            _device.GetBindlessIndex(rsmAlbedo).Index,
            _device.GetBindlessIndex(rsmNormal).Index,
            _device.GetBindlessIndex(rsmPosition).Index,
            size);
        UploadLightingConstants();

        if (_content is null) return;

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (_useCustomMainOverride)
        {
            activePipeline = RsmOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;
        var instances = ctx.Scene.GetInstancesSpan();
        Matrix4x4 rsmVp = _lightingBuilder.RsmViewProj;
        FrustumPlanes rsmFrustum = FrustumPlanes.FromViewProjection(in rsmVp);
        Matrix4x4 rsmVpT = Matrix4x4.Transpose(rsmVp);
        ulong viewCbOffset = UploadViewConstants(BuildViewConstants(
            default, default, rsmVpT, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default));
        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _objectBuffers[slot]);

        for (int i = 0; i < instances.Length; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            if (!IntersectsMesh(in rsmFrustum, mesh, in inst, null)) continue;
            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            var gpuMesh = GetOrUploadMesh(inst.Mesh, mesh);

            (uint indexStart, uint indexCount) = SelectRsmLodRange(mesh);
            uint boneCount = 0;
            float morph0 = 0f;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        _bones.DropDraw();
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            if (matInst is not null)
            {
                EnsureMaterialTexturesBound(matInst);
            }

            _frameDrawCursor++;
            uint objIdx = _instanceObjectIndices[i];
            uint activeMorphCount = _objectDataStaging[objIdx].ActiveMorphCount;

            RhiTextureHandle boundTex = matInst?.BaseColorTexture ?? RhiTextureHandle.Invalid;
            if (matInst is not null && !_useCustomMainOverride && _shaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                var rsmState = RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    RhiBlendMode.Opaque,
                    RhiDepthMode.ReadWriteLessEqual);

                var psoKey = new PipelineVariantKey(
                    matInst.Template.Shader.Id,
                    ShaderPassId.RsmCaster,
                    PipelineVariantCache.TargetLayoutRsmCaster,
                    rsmState,
                    matInst.GetPermutationKey(ShaderPassId.RsmCaster, drawFlags));

                RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                var dcb = new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount, Morph0 = morph0,
                        Reserved = activeMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                };
                MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            }
            else
            {
                uint baseTexBindless = boundTex.IsValid ? _device.GetBindlessIndex(boundTex).Index : uint.MaxValue;
                _content.TryGetMaterialFallback(inst.Material, out var fallback);
                var rc = new DrawRootConstants
                {
                    BaseColor = fallback.BaseColor,
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    RimColor = new Vector4(0f, 0f, 0f, fallback.AlphaCutoff),
                    BaseColorTexIdx = baseTexBindless
                };
                MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            }

            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetTexture(0, boundTex);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);
            DrawCallsLastFrame++;
        }
    }

    internal static (uint IndexStart, uint IndexCount) SelectRsmLodRange(AibouMesh mesh)
    {
        if (mesh.Lods.Length > 0)
        {
            var lod = mesh.Lods[^1];
            return (lod.IndexOffset, lod.IndexCount);
        }
        return (0u, (uint)mesh.Indices.Length);
    }

    internal static bool IntersectsMesh(in FrustumPlanes frustum, AibouMesh mesh,
        in RenderInstance inst, MaterialInstance? material)
    {
        // Meshes without bounds are common in synthetic scenes; never reject them.
        float radius = mesh.Bounds.Extents.Length();
        if (radius <= 0f) return true;
        float scale = ComputeMaxAxisScale(in inst.WorldMatrix);
        float margin = material is not null ? material.Params.Npr.W * scale : 0f;
        if (inst.Deformation.IsValid || mesh.MorphTargets.Length > 0)
            radius *= 1.25f;
        Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
        return frustum.IntersectsSphere(center, radius * scale + margin);
    }

    private static float ComputeMaxAxisScale(in Matrix4x4 m)
    {
        float sx = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
        float sy = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
        float sz = MathF.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
        return System.Math.Max(sx, System.Math.Max(sy, sz));
    }

    internal void SetMainRenderTargets(
        IRhiCommandList cmd,
        RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        _mrtScratch[1] = motionVectors;
        _mrtScratch[2] = indirectColor;
        _mrtScratch[3] = normalDepth;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 4), depth);
    }

    internal void ConfigureMainOverride(string? source)
    {
        _useCustomMainOverride = source is not null;
        if (_useCustomMainOverride || _shaderLibrary is null) return;
        ShaderAsset? std = _shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
        if (std is null) return;
        var defaultState = RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
        ReadOnlySpan<PipelineVariantKey> warmupKeys =
        [
            new PipelineVariantKey(std.Id, ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr)),
            new PipelineVariantKey(std.Id, ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr))
        ];
        _shaderLibrary.Pipelines.Warmup(warmupKeys);
    }

    private readonly struct ObjectStageSortKey(int instanceIndex, uint meshId, uint materialId, byte staticGroup)
    {
        public readonly int InstanceIndex = instanceIndex;
        public readonly uint MeshId = meshId;
        public readonly uint MaterialId = materialId;
        public readonly byte StaticGroup = staticGroup;
    }

    private readonly struct ObjectStageSortKeyComparer : IComparer<ObjectStageSortKey>
    {
        public int Compare(ObjectStageSortKey a, ObjectStageSortKey b)
        {
            int c = a.StaticGroup.CompareTo(b.StaticGroup);
            if (c != 0) return c;
            c = a.MeshId.CompareTo(b.MeshId);
            if (c != 0) return c;
            c = a.MaterialId.CompareTo(b.MaterialId);
            if (c != 0) return c;
            return a.InstanceIndex.CompareTo(b.InstanceIndex);
        }
    }
}
