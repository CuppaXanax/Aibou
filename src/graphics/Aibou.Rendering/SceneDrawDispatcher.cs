using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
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
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];
    private readonly RhiBufferHandle[] _frameCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _lightingCbSlots = new RhiBufferHandle[3];
    private const ulong FrameCbStride = 1792;
    private const ulong LightingCbStride = 768;
    private int _frameDrawCursor;
    private int _currentFrameSlot;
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
    }

    internal RhiBufferHandle LightingConstantBuffer => _lightingCbSlots[_currentFrameSlot];
    internal void Initialize()
    {
        for (int i = 0; i < 3; i++)
        {
            _frameCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                FrameCbStride * (ulong)_maxDrawsPerFrame,
                RhiBufferUsage.Constant, RhiHeapType.Upload, DebugName: $"FrameCB_{i}"));
            _lightingCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                LightingCbStride, RhiBufferUsage.Constant, RhiHeapType.Upload, DebugName: $"LightingCB_{i}"));
        }
    }
    internal void BeginFrame(int slot)
    {
        _currentFrameSlot = slot;
        _frameDrawCursor = 0;
    }
    internal void UploadLightingConstants()
    {
        var cb = LightingConstantBuffer;
        if (cb.IsValid) _device.UploadBufferData(cb, MemoryMarshal.CreateReadOnlySpan(ref _lightingBlock, 1));
    }
    public void Dispose()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_frameCbSlots[i].IsValid) _device.DestroyBuffer(_frameCbSlots[i]);
            if (_lightingCbSlots[i].IsValid) _device.DestroyBuffer(_lightingCbSlots[i]);
        }
    }
    private void SetNprFrameConstants(ref FrameConstantUploadBlock block,
        in RenderInstance inst, AibouMesh mesh, MaterialInstance? material, RhiViewport viewport = default)
    {
        block.Frame.ScreenParams = new Vector4(1f / _options.RenderWidth, 1f / _options.RenderHeight,
            _options.RenderWidth, _options.RenderHeight);
        block.VertexSnapResolution = new Vector4(Scene.VertexSnapResolution, 0f, 0f);
        block.ViewportRect = viewport.Width > 0f && viewport.Height > 0f
            ? new Vector4(viewport.X, viewport.Y, viewport.Width, viewport.Height)
            : new Vector4(0f, 0f, _options.RenderWidth, _options.RenderHeight);
        Vector3 faceLight = inst.FaceLightDirectionOverride;
        block.FaceLightDirection = faceLight.LengthSquared() > 1e-8f
            ? new Vector4(Vector3.Normalize(faceLight), 0f) : Vector4.Zero;
        block.DepthRimParams = material is not null
            ? new Vector4(material.DepthRimWidth, material.DepthRimThreshold,
                material.HairShadowOffset, material.HairShadowStrength)
            : Vector4.Zero;
        block.HairOverlayParams = material is not null
            ? new Vector4(material.MaxHairShadowDistance > 0f ? material.MaxHairShadowDistance : 0.15f,
                material.ThroughHairAlpha, material.EyeOcclusionBias, 0f)
            : new Vector4(0.15f, 0.5f, 0.015f, 0f);
        block.FogParams = new Vector4(Scene.FogStart, Scene.FogEnd, 0f, 0f);
        block.FogColor = new Vector4(Scene.FogColor, 0f);
        Vector3 forward = inst.HeadForward == Vector3.Zero
            ? Vector3.TransformNormal(Vector3.UnitZ, inst.WorldMatrix) : inst.HeadForward;
        Vector3 right = inst.HeadRight == Vector3.Zero
            ? Vector3.TransformNormal(Vector3.UnitX, inst.WorldMatrix) : inst.HeadRight;
        if (inst.HeadForward == Vector3.Zero && mesh.HeadBoneIndex >= 0 &&
            inst.Deformation.IsValid && _deformationProvider is not null &&
            _deformationProvider.TryGetDeformation(inst.Deformation, out var deformation) &&
            mesh.HeadBoneIndex < deformation.CurrentBoneMatrices.Length)
        {
            Matrix4x4 headWorld = deformation.CurrentBoneMatrices[mesh.HeadBoneIndex] * inst.WorldMatrix;
            forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, headWorld));
            if (inst.HeadRight == Vector3.Zero)
                right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, headWorld));
        }
        block.HeadForward = new Vector4(forward, 0f);
        block.HeadRight = new Vector4(right, 0f);
        if (material is null) return;
        block.HairSpecColor = new Vector4(material.HairSpecColor, material.OutlineLightingMix);
        block.OutlineColor = material.OutlineColor is Vector3 ink
            ? new Vector4(ink, 1f) : Vector4.Zero;
    }

    // Bindless backends ignore fixed texture bindings; WebGPU uses slots 0 and 4-10.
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
        var baseColor = matInst.GetAssetTexture(MaterialTextureSlot.BaseColor);
        var normal = matInst.GetAssetTexture(MaterialTextureSlot.Normal);
        var emissive = matInst.GetAssetTexture(MaterialTextureSlot.Emissive);
        var metalRough = matInst.GetAssetTexture(MaterialTextureSlot.MetalRough);
        var ramp = matInst.GetAssetTexture(MaterialTextureSlot.Ramp);
        var ilm = matInst.GetAssetTexture(MaterialTextureSlot.Ilm);
        var sdfFace = matInst.GetAssetTexture(MaterialTextureSlot.SdfFace);
        var custom0 = matInst.GetAssetTexture(MaterialTextureSlot.Custom0);
        if (baseColor.IsValid && !matInst.BaseColorTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(baseColor);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.BaseColor, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (normal.IsValid && !matInst.NormalTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(normal, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Normal, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (emissive.IsValid && !matInst.EmissiveTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(emissive);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Emissive, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (metalRough.IsValid && !matInst.MetalRoughTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(metalRough, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.MetalRough, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (ramp.IsValid && !matInst.RampTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(ramp, generateMips: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Ramp, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (ilm.IsValid && !matInst.IlmTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(ilm, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Ilm, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (sdfFace.IsValid && !matInst.SdfFaceTexture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(sdfFace, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.SdfFace, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (custom0.IsValid && !matInst.Custom0Texture.IsValid)
        {
            var tex = _uploader.EnsureTextureUploaded(custom0);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Custom0, tex, _device.GetBindlessIndex(tex).Index);
        }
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

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;

        var instances = ctx.Scene.GetInstancesSpan();
        if (_content is null) return;

        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in view.ViewProj);
        bool noMotion = (view.Flags & RenderViewFlags.NoMotionVectors) != 0;
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

        if (_useCustomMainOverride && !depthPrePass)
        {
            activePipeline = shadowOnly ? ShadowOverridePipeline : (useStencil ? MainOverrideStencilPipeline : MainOverridePipeline);
            cmd.SetPipeline(activePipeline);
        }

        for (int i = 0; i < instances.Length; i++)
        {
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

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                _uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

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
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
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
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    ViewProj = Matrix4x4.Transpose(view.ViewProj),
                    PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                    LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                    World = Matrix4x4.Transpose(inst.WorldMatrix),
                    PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                    CameraPos = new Vector4(view.Position, 1f),
                    LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                    LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
                }
            };

            if (matInst is not null)
            {
                fcbUpload.MaterialCustom = matInst.CustomData;
            }
            RendererSubsystem.SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst, view.Viewport);

            int localLightTotal = 0;
            if (!shadowOnly)
            {
                int ptCount = System.Math.Min(ctx.Scene.PointLightCount, RenderScene.MaxLocalLights);
                for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
                {
                    ref readonly var pl = ref ctx.Scene.PointLights[p];
                    fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(pl.Position, pl.Range),
                        ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                        DirectionAndType = Vector4.Zero,
                        SpotAngles = Vector4.Zero
                    };
                }

                int spCount = System.Math.Min(ctx.Scene.SpotLightCount, RenderScene.MaxLocalLights);
                for (int s = 0; s < spCount && localLightTotal < RenderScene.MaxLocalLights; s++)
                {
                    ref readonly var sl = ref ctx.Scene.SpotLights[s];
                    fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(sl.Position, sl.Range),
                        ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                        DirectionAndType = new Vector4(sl.Direction, 1f),
                        SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
                    };
                }
            }
            fcbUpload.Frame.LocalLightCounts = new Vector4(localLightTotal, noMotion ? 1f : 0f, (float)ctx.TotalTimeSeconds, 0f);

            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

            RhiTextureHandle boundTex = RhiTextureHandle.Invalid;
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
                        cmd.SetStencilReference(useStencil ? view.StencilRef : matInst.StencilRef);

                    var psoKey = new PipelineVariantKey(
                        matInst.Template.Shader.Id,
                        passId,
                        targetLayout,
                        state,
                        matInst.GetPermutationKey(passId, drawFlags));

                    RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                    if (pipeline != activePipeline)
                    {
                        cmd.SetPipeline(pipeline);
                        activePipeline = pipeline;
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
                        Reserved = fcbUpload.ActiveMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount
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

            cmd.SetConstantBuffer(1, frameCb, cbOffset);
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
            for (int v = 0; v < viewCount; v++)
            {
                RenderView view = ctx.Scene.ViewCount == 0
                    ? RenderView.FromCamera(in ctx.Scene.Camera) : ctx.Scene.Views[v];
                RhiViewport viewport = view.Viewport.Width > 0 && view.Viewport.Height > 0
                    ? view.Viewport : new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight);
                cmd.SetViewport(in viewport);
                cmd.SetScissor(new RhiScissorRect((int)viewport.X, (int)viewport.Y,
                    (int)(viewport.X + viewport.Width), (int)(viewport.Y + viewport.Height)));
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
                    if (!_meshCache.TryGetValue(inst.Mesh.Id, out GpuMeshRecord gpuMesh))
                    {
                        _uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
                        gpuMesh = _meshCache[inst.Mesh.Id];
                    }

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
                    ReadOnlySpan<float> currWeights = default;
                    ReadOnlySpan<float> prevWeights = default;
                    int slot = _currentFrameSlot;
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
                        currWeights = deform.CurrentMorphWeights;
                        prevWeights = deform.PreviousMorphWeights;
                        if (!currWeights.IsEmpty) morph0 = currWeights[0];
                    }
                    var fcb = new FrameConstantUploadBlock
                    {
                        Frame = new FrameConstantBlock
                        {
                            ViewProj = Matrix4x4.Transpose(view.ViewProj),
                            PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                            World = Matrix4x4.Transpose(inst.WorldMatrix),
                            PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                            CameraPos = new Vector4(view.Position, 1f),
                            LocalLightCounts = new Vector4(0f,
                                (view.Flags & RenderViewFlags.NoMotionVectors) != 0 ? 1f : 0f,
                                (float)ctx.TotalTimeSeconds, 0f)
                        },
                        MaterialCustom = mat.CustomData
                    };
                    RendererSubsystem.SetMorphWeights(ref fcb, currWeights, prevWeights, morph0, gpuMesh.MorphTargetCount);
                    SetNprFrameConstants(ref fcb, in inst, mesh, mat, view.Viewport);
                    ulong cbOffset = (ulong)_frameDrawCursor++ * FrameCbStride;
                    _device.UploadBufferData(_frameCbSlots[slot], MemoryMarshal.CreateReadOnlySpan(ref fcb, 1), cbOffset);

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
                            Reserved = fcb.ActiveMorphCount,
                            MorphTargetCount = gpuMesh.MorphTargetCount,
                            MorphVertexCount = gpuMesh.MorphVertexCount
                        }
                    };
                    MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref draw, 1))
                        .CopyTo(_rootConstScratch);
                    cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
                    cmd.SetConstantBuffer(1, _frameCbSlots[slot], cbOffset);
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

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _bones.CurrentBuffer;
        var prevBoneBuf = _bones.PreviousBuffer;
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

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                _uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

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
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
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
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            EnsureMaterialTexturesBound(matInst);

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    ViewProj = Matrix4x4.Transpose(view.ViewProj),
                    PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                    LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                    World = Matrix4x4.Transpose(inst.WorldMatrix),
                    PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                    CameraPos = new Vector4(view.Position, 1f),
                    LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                    LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
                },
                MaterialCustom = matInst.CustomData
            };
            RendererSubsystem.SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst, view.Viewport);

            int localLightTotal = 0;
            int ptCount = System.Math.Min(ctx.Scene.PointLightCount, RenderScene.MaxLocalLights);
            for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
            {
                ref readonly var pl = ref ctx.Scene.PointLights[p];
                fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                {
                    PositionAndRange = new Vector4(pl.Position, pl.Range),
                    ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                    DirectionAndType = Vector4.Zero,
                    SpotAngles = Vector4.Zero
                };
            }
            int spCount = System.Math.Min(ctx.Scene.SpotLightCount, RenderScene.MaxLocalLights);
            for (int sp = 0; sp < spCount && localLightTotal < RenderScene.MaxLocalLights; sp++)
            {
                ref readonly var sl = ref ctx.Scene.SpotLights[sp];
                fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                {
                    PositionAndRange = new Vector4(sl.Position, sl.Range),
                    ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                    DirectionAndType = new Vector4(sl.Direction, 1f),
                    SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
                };
            }
            fcbUpload.Frame.LocalLightCounts = new Vector4(localLightTotal, 1f, (float)ctx.TotalTimeSeconds, 0f);

            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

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
                    Reserved = fcbUpload.ActiveMorphCount,
                    MorphTargetCount = gpuMesh.MorphTargetCount,
                    MorphVertexCount = gpuMesh.MorphVertexCount
                }
            };
            MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);

            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            cmd.SetConstantBuffer(1, frameCb, cbOffset);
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

    internal void BindMainLightingResources(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default)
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
        UploadLightingConstants();
        BindMainLightingTextures(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair);
    }

    internal void BindMainLightingTextures(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default)
    {
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        if (shadow.IsValid) cmd.SetTexture(1, shadow);
        if (ibl.IsValid) cmd.SetTexture(2, ibl);
        if (gi.IsValid) cmd.SetTexture(3, gi);
        cmd.SetTexture(11, sceneDepthCopy);
        cmd.SetTexture(12, hairShadowMask);
        cmd.SetTexture(13, sceneDepthNoHair);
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

            for (int i = 0; i < instances.Length; i++)
            {
                ref var inst = ref instances[i];
                if (!inst.Active) continue;
                if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
                if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

                if (!IntersectsMesh(in frustum, mesh, in inst, null)) continue;

                if (_frameDrawCursor >= _maxDrawsPerFrame)
                {
                    DrawsDroppedLastFrame++;
                    continue;
                }

                if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
                {
                    _uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
                    gpuMesh = _meshCache[inst.Mesh.Id];
                }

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
                ReadOnlySpan<float> morphCurr = default;
                ReadOnlySpan<float> morphPrev = default;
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
                    morphCurr = defData.CurrentMorphWeights;
                    morphPrev = defData.PreviousMorphWeights;
                }

                MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
                bool alphaTest = matInst is not null && (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
                if (alphaTest && matInst is not null)
                {
                    EnsureMaterialTexturesBound(matInst);
                }

                var fcbUpload = new FrameConstantUploadBlock
                {
                    Frame = new FrameConstantBlock
                    {
                        LightViewProj = transposedVp,
                        World = Matrix4x4.Transpose(inst.WorldMatrix)
                    }
                };
                if (matInst is not null)
                {
                    fcbUpload.MaterialCustom = matInst.CustomData;
                }
                RendererSubsystem.SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
                SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst);
                int drawSlot = _frameDrawCursor++;
                ulong cbOffset = (ulong)drawSlot * FrameCbStride;
                _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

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
                            Reserved = fcbUpload.ActiveMorphCount,
                            MorphTargetCount = gpuMesh.MorphTargetCount,
                            MorphVertexCount = gpuMesh.MorphVertexCount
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

                cmd.SetConstantBuffer(1, frameCb, cbOffset);
                cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
                cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
                cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
                cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
                cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
                cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

                ShadowDrawsLastFrame++;
                DrawCallsLastFrame++;
            }
        }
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
        Matrix4x4 rsmVpT = Matrix4x4.Transpose(_lightingBuilder.RsmViewProj);

        for (int i = 0; i < instances.Length; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                _uploader.EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            uint indexCount = (uint)mesh.Indices.Length;
            uint boneCount = 0;
            float morph0 = 0f;
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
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
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            if (matInst is not null)
            {
                EnsureMaterialTexturesBound(matInst);
            }

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    LightViewProj = rsmVpT,
                    World = Matrix4x4.Transpose(inst.WorldMatrix)
                }
            };
            if (matInst is not null)
            {
                fcbUpload.MaterialCustom = matInst.CustomData;
            }
            RendererSubsystem.SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst);
            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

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
                        Reserved = fcbUpload.ActiveMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount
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

            cmd.SetConstantBuffer(1, frameCb, cbOffset);
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetTexture(0, boundTex);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, 0, 0, 0);
            DrawCallsLastFrame++;
        }
    }

    private static float ComputeMaxAxisScale(in Matrix4x4 m)
    {
        float sx = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
        float sy = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
        float sz = MathF.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
        return System.Math.Max(sx, System.Math.Max(sy, sz));
    }

    private static bool IntersectsMesh(in FrustumPlanes frustum, AibouMesh mesh,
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
}
