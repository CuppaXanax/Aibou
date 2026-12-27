using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Core;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

namespace Aibou.Rendering.Dispatch;

/// <summary>
/// Dispatches cascaded sun shadow maps, local shadow atlas tiles, and reflective shadow map (RSM) GI passes.
/// </summary>
internal sealed class ShadowPassDispatcher
{
    private readonly RendererSubsystem _renderer;
    private readonly IRhiDevice _device;
    private readonly IContentManager? _content;
    private readonly FrameObjectUploader _frameUploader;
    private readonly DrawBatchEncoder _encoder;
    private readonly VirtualGeometrySceneDraw _virtualGeometry;
    private readonly LocalShadowAtlasCache _localShadowAtlasCache = new();

    private MaterialRegistry? MaterialRegistry => _renderer.Materials;
    private ShaderLibrary? ShaderLibrary => _renderer.ShaderLibrary;
    private LightingFrameBuilder LightingBuilder => _renderer.LightingBuilder;
    private ref LightingConstantBlock LightingBlock => ref _renderer.LightingBlock;

    internal ShadowPassDispatcher(
        RendererSubsystem renderer,
        IRhiDevice device,
        IContentManager? content,
        FrameObjectUploader frameUploader,
        DrawBatchEncoder encoder,
        VirtualGeometrySceneDraw virtualGeometry)
    {
        _renderer = renderer;
        _device = device;
        _content = content;
        _frameUploader = frameUploader;
        _encoder = encoder;
        _virtualGeometry = virtualGeometry;
    }

    internal void ExecuteLocalShadowDraws(
        RenderGraphContext ctx,
        RhiTextureHandle localShadowAtlas,
        RhiTextureHandle previousLocalShadowAtlas,
        uint atlasSize,
        bool cacheEnabled,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, localShadowAtlas);

        int activeCount = LightingBuilder.ActiveLocalShadowCount;
        uint normalizedAtlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(atlasSize);
        int signature = 0;
        bool cacheEligible = cacheEnabled && !useCustomMainOverride &&
            TryBuildLocalShadowSignature(ctx, normalizedAtlasSize, out signature);
        bool cacheHit = _localShadowAtlasCache.TryReuse(
            signature, cacheEligible, localShadowAtlas, previousLocalShadowAtlas);
        if (cacheHit)
        {
            _renderer.LocalShadowCacheHits++;
            return;
        }

        cmd.ClearDepthStencil(localShadowAtlas, 1.0f, 0);
        _renderer.LocalShadowRedraws++;
        if (activeCount <= 0 || _content is null)
        {
            if (cacheEligible)
            {
                _localShadowAtlasCache.MarkRendered(signature, localShadowAtlas, previousLocalShadowAtlas);
            }
            return;
        }

        uint tileSize = System.Math.Max(1u, normalizedAtlasSize / (uint)LightingBuilder.LocalShadowGridSize);
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = shadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        for (int s = 0; s < activeCount; s++)
        {
            uint ox = (uint)(s % LightingBuilder.LocalShadowGridSize) * tileSize;
            uint oy = (uint)(s / LightingBuilder.LocalShadowGridSize) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 tileVp = LightingBuilder.LocalShadowViewProj[s];
            FrustumPlanes frustum = FrustumPlanes.FromViewProjection(in tileVp);
            Matrix4x4 transposedVp = Matrix4x4.Transpose(tileVp);
            ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
                ctx.RenderWidth, ctx.RenderHeight),
                FrameObjectUploader.GetLocalShadowViewConstantSlot(
                    ctx.ViewIndex, (int)s, _renderer.Options.LocalShadowSlotBudget));
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, -1, useCustomMainOverride,
                shadowOverridePipeline, ref activePipeline);
        }

        if (cacheEligible)
        {
            _localShadowAtlasCache.MarkRendered(signature, localShadowAtlas, previousLocalShadowAtlas);
        }
    }

    private bool TryBuildLocalShadowSignature(RenderGraphContext ctx, uint atlasSize, out int signature)
    {
        signature = 0;
        if (ctx.Scene.ActiveVirtualGeometryInstanceCount != 0 ||
            _content is null ||
            ShaderLibrary?.FindByName(ShaderLibrary.StandardTemplateName) is not { } standardShader)
        {
            return false;
        }

        var hash = new HashCode();
        hash.Add(atlasSize);
        hash.Add(LightingBuilder.LocalShadowGridSize);
        hash.Add(ShaderLibrary.Pipelines.Generation);
        hash.Add(ctx.ViewIndex);
        hash.Add(ctx.CullMask);
        hash.Add(ctx.RenderWidth);
        hash.Add(ctx.RenderHeight);
        hash.Add(ctx.Scene.ViewCount);
        AddCameraSignature(ref hash, in ctx.Scene.Camera);
        for (int view = 0; view < ctx.Scene.ViewCount; view++)
        {
            AddViewSignature(ref hash, in ctx.Scene.Views[view]);
        }

        hash.Add(ctx.Scene.PointLightCount);
        for (int light = 0; light < ctx.Scene.PointLightCount; light++)
        {
            AddPointLightSignature(ref hash, in ctx.Scene.PointLights[light]);
        }
        hash.Add(ctx.Scene.SpotLightCount);
        for (int light = 0; light < ctx.Scene.SpotLightCount; light++)
        {
            AddSpotLightSignature(ref hash, in ctx.Scene.SpotLights[light]);
        }
        hash.Add(ctx.Scene.AreaLightCount);
        for (int light = 0; light < ctx.Scene.AreaLightCount; light++)
        {
            AddAreaLightSignature(ref hash, in ctx.Scene.AreaLights[light]);
        }

        int activeCount = LightingBuilder.ActiveLocalShadowCount;
        hash.Add(activeCount);
        for (int slot = 0; slot < activeCount; slot++)
        {
            AddMatrixSignature(ref hash, in LightingBuilder.LocalShadowStaging[slot].ViewProj);
            AddVector4Signature(ref hash, in LightingBuilder.LocalShadowStaging[slot].AtlasRect);
            AddVector4Signature(ref hash, in LightingBuilder.LocalShadowStaging[slot].DepthParams);
            AddMatrixSignature(ref hash, in LightingBuilder.LocalShadowViewProj[slot]);
        }

        int opaqueCount = _frameUploader.OpaqueStagedCount;
        hash.Add(opaqueCount);
        Span<RenderInstance> instances = ctx.Scene.GetInstancesSpan();
        for (int staged = 0; staged < opaqueCount; staged++)
        {
            int index = _frameUploader.GetStagedInstanceIndex(staged);
            ref var instance = ref instances[index];
            if (!instance.Active || _frameUploader.GetStagedStaticGroup(staged) != 0 ||
                instance.Deformation.IsValid ||
                !_content.TryGetMesh(instance.Mesh, out var mesh) || mesh is null ||
                mesh.MorphTargets.Length != 0 || mesh.SkinInfluences.Length != 0 || mesh.SkinInfluenceRanges.Length != 0)
            {
                return false;
            }

            ref readonly var resolved = ref _frameUploader.GetStagedResolved(index);
            MaterialInstance? material = resolved.Material;
            if (material is null && _content.TryGetMaterial(instance.Material, out var fallback) && fallback is not null)
            {
                material = MaterialRegistry?.Resolve(instance.Material, fallback);
            }

            if (material is null ||
                material.Template.Shader.Id != standardShader.Id ||
                material.Template.Shader.HasCoverage ||
                (material.Features & ShaderFeatureFlags.AlphaTest) != 0)
            {
                return false;
            }

            hash.Add(instance.Id);
            hash.Add(instance.Mesh.Id);
            hash.Add(instance.Mesh.Generation);
            hash.Add(instance.Material.Id);
            hash.Add(instance.Material.Generation);
            AddMatrixSignature(ref hash, in instance.WorldMatrix);
            hash.Add(instance.ViewMask);
            hash.Add(instance.LightLinkMask);
            hash.Add(_frameUploader.GetStagedLod(staged));
            hash.Add(_content.GetMeshVersion(instance.Mesh));
            hash.Add(_content.GetMaterialVersion(instance.Material));
            hash.Add(RuntimeHelpers.GetHashCode(material));
            hash.Add(material.Version);
            hash.Add(material.RenderState.GetHashCode());
            hash.Add(material.Features);
            AddMaterialParamsSignature(ref hash, in material.Params);
            for (int custom = 0; custom < 4; custom++)
            {
                AddVector4Signature(ref hash, in material.CustomData[custom]);
            }
            hash.Add(material.DrawFlags);
            for (int textureSlot = 0; textureSlot <= (int)MaterialTextureSlot.Custom0; textureSlot++)
            {
                var slot = (MaterialTextureSlot)textureSlot;
                hash.Add(material.GetAssetTexture(slot));
                hash.Add(material.GetBoundTextureVersion(slot));
            }
        }

        signature = hash.ToHashCode();
        return true;
    }

    private static void AddCameraSignature(ref HashCode hash, in CameraState camera)
    {
        AddVector3Signature(ref hash, in camera.Position);
        AddVector3Signature(ref hash, in camera.Target);
        AddVector3Signature(ref hash, in camera.Up);
        hash.Add(camera.FovYRadians);
        hash.Add(camera.Lens.HasValue);
        if (camera.Lens is { } lens)
        {
            hash.Add(lens.FocalLengthMillimeters);
            hash.Add(lens.SensorWidthMillimeters);
            hash.Add(lens.SensorHeightMillimeters);
        }
        hash.Add(camera.SensorFit);
        hash.Add(camera.ProjectionType);
        AddVector2Signature(ref hash, in camera.LensShift);
        hash.Add(camera.OrthographicHeight);
        hash.Add(camera.NearPlane);
        hash.Add(camera.FarPlane);
        hash.Add(camera.ViewportWidth);
        hash.Add(camera.ViewportHeight);
        AddVector2Signature(ref hash, in camera.JitterOffset);
        hash.Add(camera.ProjectionJitterPixels.HasValue);
        if (camera.ProjectionJitterPixels is { } jitter)
        {
            AddVector2Signature(ref hash, in jitter);
        }
        AddVector2Signature(ref hash, in camera.PreviousJitterOffset);
        AddMatrixSignature(ref hash, in camera.ViewMatrix);
        AddMatrixSignature(ref hash, in camera.ProjectionMatrix);
        AddMatrixSignature(ref hash, in camera.UnjitteredProjectionMatrix);
        AddMatrixSignature(ref hash, in camera.ViewProjectionMatrix);
        AddMatrixSignature(ref hash, in camera.UnjitteredViewProjectionMatrix);
        AddMatrixSignature(ref hash, in camera.PreviousViewProjectionMatrix);
        AddMatrixSignature(ref hash, in camera.PreviousUnjitteredViewProjectionMatrix);
    }

    private static void AddViewSignature(ref HashCode hash, in RenderView view)
    {
        AddMatrixSignature(ref hash, in view.View);
        AddMatrixSignature(ref hash, in view.Proj);
        AddMatrixSignature(ref hash, in view.ViewProj);
        AddMatrixSignature(ref hash, in view.UnjitteredViewProj);
        AddVector2Signature(ref hash, in view.CullingJitterMarginNdc);
        AddMatrixSignature(ref hash, in view.PrevViewProj);
        AddVector3Signature(ref hash, in view.Position);
        hash.Add(view.Viewport.X);
        hash.Add(view.Viewport.Y);
        hash.Add(view.Viewport.Width);
        hash.Add(view.Viewport.Height);
        hash.Add(view.Viewport.MinDepth);
        hash.Add(view.Viewport.MaxDepth);
        hash.Add(view.StencilRef);
        hash.Add(view.CullMask);
        hash.Add(view.Flags);
        AddVector3Signature(ref hash, in view.ViewBounds.Min);
        AddVector3Signature(ref hash, in view.ViewBounds.Max);
    }

    private static void AddPointLightSignature(ref HashCode hash, in PointLight light)
    {
        AddVector3Signature(ref hash, in light.Position);
        hash.Add(light.Range);
        AddVector3Signature(ref hash, in light.Color);
        hash.Add(light.Intensity);
        hash.Add(light.PhotometryMode);
        hash.Add(light.ColorTemperatureKelvin);
        hash.Add(light.SourceRadiusMeters);
        hash.Add(light.UseRangeAttenuation);
        hash.Add(light.CastShadows);
        hash.Add(light.ShadowBias);
        hash.Add(light.LightLinkMask);
        hash.Add(light.IesProfile is null ? 0 : RuntimeHelpers.GetHashCode(light.IesProfile));
    }

    private static void AddSpotLightSignature(ref HashCode hash, in SpotLight light)
    {
        AddVector3Signature(ref hash, in light.Position);
        hash.Add(light.Range);
        AddVector3Signature(ref hash, in light.Direction);
        hash.Add(light.InnerCosAngle);
        AddVector3Signature(ref hash, in light.Color);
        hash.Add(light.Intensity);
        hash.Add(light.PhotometryMode);
        hash.Add(light.ColorTemperatureKelvin);
        hash.Add(light.SourceRadiusMeters);
        hash.Add(light.UseRangeAttenuation);
        hash.Add(light.OuterCosAngle);
        hash.Add(light.CastShadows);
        hash.Add(light.ShadowBias);
        hash.Add(light.LightLinkMask);
        hash.Add(light.Cookie is null ? 0 : RuntimeHelpers.GetHashCode(light.Cookie));
        hash.Add(light.IesProfile is null ? 0 : RuntimeHelpers.GetHashCode(light.IesProfile));
    }

    private static void AddAreaLightSignature(ref HashCode hash, in AreaLight light)
    {
        AddVector3Signature(ref hash, in light.Position);
        hash.Add(light.Orientation);
        hash.Add(light.Shape);
        hash.Add(light.WidthMeters);
        hash.Add(light.HeightMeters);
        hash.Add(light.RadiusMeters);
        hash.Add(light.LengthMeters);
        hash.Add(light.RadianceNits);
        hash.Add(light.Range);
        AddVector3Signature(ref hash, in light.Color);
        hash.Add(light.ColorTemperatureKelvin);
        hash.Add(light.TwoSided);
        hash.Add(light.CastShadows);
        hash.Add(light.MinimumDistanceMeters);
        hash.Add(light.SampleCount);
        hash.Add(light.LightLinkMask);
    }

    private static void AddMaterialParamsSignature(ref HashCode hash, in MaterialGpuParams parameters)
    {
        AddVector4Signature(ref hash, in parameters.BaseColor);
        AddVector4Signature(ref hash, in parameters.EmissiveCutoff);
        AddVector4Signature(ref hash, in parameters.Surface);
        AddVector4Signature(ref hash, in parameters.Npr);
        AddVector4Signature(ref hash, in parameters.ShadeColor);
        AddVector4Signature(ref hash, in parameters.RimColor);
        hash.Add(parameters.BaseTex);
        hash.Add(parameters.NormalTex);
        hash.Add(parameters.EmissiveTex);
        hash.Add(parameters.MetalRoughTex);
        hash.Add(parameters.RampTex);
        hash.Add(parameters.IlmTex);
        hash.Add(parameters.SdfFaceTex);
        hash.Add(parameters.CustomTex0);
    }

    private static void AddMatrixSignature(ref HashCode hash, in Matrix4x4 value)
    {
        hash.Add(value);
    }

    private static void AddVector2Signature(ref HashCode hash, in Vector2 value)
    {
        hash.Add(value.X);
        hash.Add(value.Y);
    }

    private static void AddVector3Signature(ref HashCode hash, in Vector3 value)
    {
        hash.Add(value.X);
        hash.Add(value.Y);
        hash.Add(value.Z);
    }

    private static void AddVector4Signature(ref HashCode hash, in Vector4 value)
    {
        hash.Add(value.X);
        hash.Add(value.Y);
        hash.Add(value.Z);
        hash.Add(value.W);
    }

    internal void ExecuteShadowCascadeDraws(
        RenderGraphContext ctx,
        RhiTextureHandle shadowDepth,
        uint tileSize,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, shadowDepth);
        cmd.ClearDepthStencil(shadowDepth, 1.0f, 0);

        if (!ctx.Scene.SunLight.CastsShadows || _content is null)
        {
            return;
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = shadowOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

        ref readonly var cascades = ref LightingBuilder.Cascades;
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
            ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
                default, default, transposedVp, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
                ctx.RenderWidth, ctx.RenderHeight),
                ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 1, c + 4) : -1);
            cmd.SetConstantBuffer(1, frameCb, viewCbOffset);

            ExecuteShadowFrustumDraws(ctx, cmd, instances, in frustum, c, useCustomMainOverride,
                shadowOverridePipeline, ref activePipeline);
        }
    }

    internal void ExecuteRsmDraws(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle rsmDepth,
        uint size,
        bool useCustomMainOverride,
        RhiPipelineHandle rsmOverridePipeline)
    {
        var cmd = ctx.CommandList;
        _encoder.SetRsmRenderTargets(cmd, rsmAlbedo, rsmNormal, rsmPosition, rsmDepth);
        cmd.ClearRenderTarget(rsmAlbedo, Color4.Transparent);
        cmd.ClearRenderTarget(rsmNormal, Color4.Transparent);
        cmd.ClearRenderTarget(rsmPosition, Color4.Transparent);
        cmd.ClearDepthStencil(rsmDepth, 1.0f, 0);
        cmd.SetViewport(new RhiViewport(0, 0, size, size));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));

        LightingBlock.RsmTexIndices = new UInt4(
            _device.GetBindlessIndex(rsmAlbedo).Index,
            _device.GetBindlessIndex(rsmNormal).Index,
            _device.GetBindlessIndex(rsmPosition).Index,
            size);
        _frameUploader.UploadLightingConstants();

        if (_content is null)
        {
            return;
        }

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (useCustomMainOverride)
        {
            activePipeline = rsmOverridePipeline;
            cmd.SetPipeline(activePipeline);
        }

        cmd.SetConstantBuffer(RootSlots.LightingCb, _frameUploader.LightingConstantBuffer, _frameUploader.LightingConstantBufferOffset);
        var frameCb = _frameUploader.CurrentFrameCb;
        var instances = ctx.Scene.GetInstancesSpan();
        Matrix4x4 rsmVp = LightingBuilder.RsmViewProj;
        FrustumPlanes rsmFrustum = FrustumPlanes.FromViewProjection(in rsmVp);
        Matrix4x4 rsmVpT = Matrix4x4.Transpose(rsmVp);
        ulong viewCbOffset = _frameUploader.UploadViewConstants(_frameUploader.BuildViewConstants(
            default, default, rsmVpT, Vector3.Zero, in ctx.Scene.SunLight, Vector4.Zero, default,
            ctx.RenderWidth, ctx.RenderHeight),
            ctx.ViewIndex >= 0 ? FrameObjectUploader.GetViewConstantSlot(ctx.ViewIndex, 7, 0) : -1);
        cmd.SetConstantBuffer(1, frameCb, viewCbOffset);
        cmd.SetShaderResourceBuffer(RootSlots.ObjectData, _frameUploader.CurrentObjectBuffer);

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
        int stagedCount = _frameUploader.OpaqueStagedCount;
        for (int s = 0; s < stagedCount; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref var inst = ref instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null)
            {
                continue;
            }

            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null)
            {
                continue;
            }

            MaterialInstance? matInst = MaterialRegistry?.Resolve(inst.Material, mat);
            if (matInst is not null && matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                continue;
            }

            bool useOverrideForDraw = useCustomMainOverride &&
                !DrawBatchEncoder.RequiresMaterialSurface(matInst);
            if (useCustomMainOverride && !useOverrideForDraw && ShaderLibrary is null)
            {
                continue;
            }

            if (!DrawBatchEncoder.IntersectsMesh(in rsmFrustum, mesh, in inst, matInst))
            {
                continue;
            }

            bool preSkinned = _encoder.TryGetPreSkinnedVertexBuffer(in inst, matInst, out RhiBufferHandle cachedVb, out uint cachedVbOffset);
            uint boneCount = 0;
            ulong boneByteOffset = 0;
            float morph0 = 0f;
            if (!preSkinned && !_encoder.TryResolveDeformation(in inst, out boneCount, out boneByteOffset, out morph0))
            {
                continue;
            }

            if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out var gpuMesh))
            {
                continue;
            }

            (uint indexStart, uint indexCount) = DrawBatchEncoder.SelectRsmLodRange(mesh);

            if (matInst is not null)
            {
                _encoder.EnsureMaterialTexturesBound(matInst);
            }

            uint objIdx = _frameUploader.GetObjectIndex(i);
            uint activeMorphCount = _frameUploader.GetActiveMorphCount(objIdx);
            RhiTextureHandle boundTex = matInst?.BaseColorTexture ?? RhiTextureHandle.Invalid;

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Skinned;
                }

                if (!preSkinned && gpuMesh.MorphTargetCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Morph;
                }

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

                RhiPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in psoKey);

                bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                    && !preSkinned
                    && !useOverrideForDraw;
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
                        FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                            batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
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
                    continue;
                }

                if (hasPendingBatch)
                {
                    FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                        batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                    hasPendingBatch = false;
                }
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Skinned;
                }

                if (!preSkinned && gpuMesh.MorphTargetCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Morph;
                }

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
                RhiPipelineHandle pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = matInst.DrawFlags,
                        Reserved = preSkinned ? 0u : activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = preSkinned ? 0u : gpuMesh.MorphTargetCount,
                        MorphVertexCount = preSkinned ? 0u : gpuMesh.MorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
            }
            else
            {
                if (useOverrideForDraw && rsmOverridePipeline != activePipeline)
                {
                    cmd.SetPipeline(rsmOverridePipeline);
                    activePipeline = rsmOverridePipeline;
                }

                uint baseTexBindless = boundTex.IsValid ? _device.GetBindlessIndex(boundTex).Index : uint.MaxValue;
                _content.TryGetMaterialFallback(inst.Material, out var fallback);
                _encoder.WriteFallbackConstants(cmd, new DrawRootConstants
                {
                    BaseColor = fallback.BaseColor,
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    RimColor = new Vector4(0f, 0f, 0f, fallback.AlphaCutoff),
                    BaseColorTexIdx = baseTexBindless
                });
            }

            if (matInst is not null && matInst.Template.Shader.HasCoverage)
            {
                DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
            }
            else
            {
                cmd.SetTexture(0, boundTex);
            }
            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, matInst is not null && !useOverrideForDraw && ShaderLibrary is not null ? 0UL : boneByteOffset,
                bindSmoothedNormals: false, indexStart, indexCount, instanceCount: 1,
                vertexBufferOverride: preSkinned ? cachedVb : default,
                vertexBufferByteOffset: preSkinned ? cachedVbOffset : 0);
            _encoder.RecordDrawCall();
        }

        if (hasPendingBatch)
        {
            FlushRsmBatch(cmd, ref activePipeline, batchPipeline, batchMatInst!,
                batchGpuMesh, batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
    }

    private void FlushRsmBatch(
        IRhiCommandList cmd,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance matInst,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount)
    {
        if (!_encoder.TryConsumeDrawSlot())
        {
            return;
        }

        if (pipeline != activePipeline)
        {
            cmd.SetPipeline(pipeline);
            activePipeline = pipeline;
        }

        _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
        {
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                DrawFlags = matInst.DrawFlags,
                Reserved = 0,
                MorphTargetCount = gpuMesh.MorphTargetCount,
                MorphVertexCount = gpuMesh.MorphVertexCount,
                ObjectIndex = startObjectIndex
            }
        });
        if (matInst.Template.Shader.HasCoverage)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
        }
        else
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }
        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0UL, bindSmoothedNormals: false,
            indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall();
    }

    private void ExecuteShadowFrustumDraws(
        RenderGraphContext ctx,
        IRhiCommandList cmd,
        Span<RenderInstance> instances,
        in FrustumPlanes frustum,
        int cascadeIndex,
        bool useCustomMainOverride,
        RhiPipelineHandle shadowOverridePipeline,
        ref RhiPipelineHandle activePipeline)
    {
        if (_content is null)
        {
            return;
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
        bool batchAlphaTest = false;
        bool batchHasCoverage = false;

        int opaqueCount = _frameUploader.OpaqueStagedCount;
        uint cachedMeshId = 0;
        GpuMeshRecord cachedGpuMesh = default;
        uint cachedPsoMeshId = 0;
        uint cachedPsoMatId = 0;
        ShaderFeatureFlags cachedPsoFlags = (ShaderFeatureFlags)uint.MaxValue;
        RhiPipelineHandle cachedPso = RhiPipelineHandle.Invalid;
        uint cachedTexMatId = 0;

        for (int s = 0; s < opaqueCount; s++)
        {
            int i = _frameUploader.GetStagedInstanceIndex(s);
            ref var inst = ref instances[i];
            if (!inst.Active || (ctx.ViewIndex >= 0 && (inst.ViewMask & ctx.CullMask) == 0))
            {
                continue;
            }

            ref readonly var resolved = ref _frameUploader.GetStagedResolved(i);
            if (!resolved.IsOpaque)
            {
                continue;
            }

            var mesh = resolved.Mesh;
            MaterialInstance? matInst = resolved.Material;
            if (matInst is null &&
                _content.TryGetMaterial(inst.Material, out var fallbackMat) &&
                fallbackMat is not null)
            {
                matInst = MaterialRegistry?.Resolve(inst.Material, fallbackMat);
            }

            bool useOverrideForDraw = useCustomMainOverride &&
                !DrawBatchEncoder.RequiresMaterialSurface(matInst);
            if (useCustomMainOverride && !useOverrideForDraw && ShaderLibrary is null)
            {
                continue;
            }

            Vector4 bounds = matInst == resolved.Material
                ? _frameUploader.GetStagedBounds(s)
                : DrawBatchEncoder.ComputeWorldBounds(mesh, in inst, matInst);
            if (!DrawBatchEncoder.IntersectsBounds(in frustum, bounds))
            {
                continue;
            }

            if (inst.Mesh.Id != cachedMeshId)
            {
                if (!_encoder.TryGetOrUploadMesh(inst.Mesh, mesh, out cachedGpuMesh))
                {
                    continue;
                }

                cachedMeshId = inst.Mesh.Id;
            }
            var gpuMesh = cachedGpuMesh;

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = cascadeIndex >= 2
                    ? mesh.Lods.Length - 1
                    : _frameUploader.GetStagedLod(s);
                if (cascadeIndex == 1)
                {
                    lodIdx = System.Math.Min(mesh.Lods.Length - 1, lodIdx + cascadeIndex);
                }

                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            bool preSkinned = _encoder.TryGetPreSkinnedVertexBuffer(in inst, matInst, out RhiBufferHandle cachedVb, out uint cachedVbOffset);
            uint boneCount = 0;
            ulong boneByteOffset = 0;
            float morph0 = 0f;
            if (!preSkinned && !_encoder.TryResolveDeformation(in inst, out boneCount, out boneByteOffset, out morph0))
            {
                continue;
            }

            uint effectiveMorphTargetCount = preSkinned ? 0u : gpuMesh.MorphTargetCount;
            uint effectiveMorphVertexCount = preSkinned ? 0u : gpuMesh.MorphVertexCount;

            bool alphaTest = matInst is not null && (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
            bool hasCoverage = matInst?.Template.Shader.HasCoverage == true;
            if ((alphaTest || hasCoverage) && matInst is not null && inst.Material.Id != cachedTexMatId)
            {
                _encoder.EnsureMaterialTexturesBound(matInst);
                cachedTexMatId = inst.Material.Id;
            }

            uint objIdx = _frameUploader.GetObjectIndex(i);
            uint activeMorphCount = preSkinned ? 0u : _frameUploader.GetActiveMorphCount(objIdx);

            RhiPipelineHandle pipeline = useOverrideForDraw ? shadowOverridePipeline : activePipeline;
            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Skinned;
                }

                if (effectiveMorphTargetCount > 0)
                {
                    drawFlags |= ShaderFeatureFlags.Morph;
                }

                if (inst.Material.Id == cachedPsoMatId && inst.Mesh.Id == cachedPsoMeshId && drawFlags == cachedPsoFlags)
                {
                    pipeline = cachedPso;
                }
                else
                {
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

                    pipeline = ShaderLibrary.Pipelines.Get(in psoKey);
                    cachedPsoMeshId = inst.Mesh.Id;
                    cachedPsoMatId = inst.Material.Id;
                    cachedPsoFlags = drawFlags;
                    cachedPso = pipeline;
                }
            }

            bool canBatch = _frameUploader.GetStagedStaticGroup(s) <= 1
                && matInst is not null
                && !preSkinned
                && !useOverrideForDraw
                && ShaderLibrary is not null;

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
                    FlushShadowBatch(cmd, ref activePipeline,
                        batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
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
                batchHasCoverage = hasCoverage;
                continue;
            }

            if (hasPendingBatch)
            {
                FlushShadowBatch(cmd, ref activePipeline,
                    batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
                    batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
                hasPendingBatch = false;
            }

            if (!_encoder.TryConsumeDrawSlot())
            {
                continue;
            }

            if (matInst is not null && !useOverrideForDraw && ShaderLibrary is not null)
            {
                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        Reserved = activeMorphCount,
                        Padding1 = preSkinned ? 1u : 0u,
                        MorphTargetCount = effectiveMorphTargetCount,
                        MorphVertexCount = effectiveMorphVertexCount,
                        ObjectIndex = objIdx
                    }
                });
                if (alphaTest)
                {
                    cmd.SetTexture(0, matInst.BaseColorTexture);
                }
                if (hasCoverage)
                {
                    DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
                }
            }
            else
            {
                if (useOverrideForDraw && shadowOverridePipeline != activePipeline)
                {
                    cmd.SetPipeline(shadowOverridePipeline);
                    activePipeline = shadowOverridePipeline;
                }

                _encoder.WriteFallbackConstants(cmd, new DrawRootConstants
                {
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    BaseColorTexIdx = uint.MaxValue
                });
            }

            _encoder.BindSkinningAndGeometryAndDraw(
                cmd, in gpuMesh, matInst is not null && !useOverrideForDraw && ShaderLibrary is not null ? 0UL : boneByteOffset, bindSmoothedNormals: false, indexStart, indexCount, instanceCount: 1,
                vertexBufferOverride: cachedVb, vertexBufferByteOffset: cachedVbOffset);
            _encoder.RecordDrawCall(isShadow: true);
        }

        if (hasPendingBatch)
        {
            FlushShadowBatch(cmd, ref activePipeline,
                batchPipeline, batchMatInst!, batchAlphaTest, batchHasCoverage, batchGpuMesh,
                batchIndexStart, batchIndexCount, batchStartObjIdx, batchCount);
        }
        _virtualGeometry.DrawShadowFrustum(ctx, cmd, in frustum);
        activePipeline = RhiPipelineHandle.Invalid;
    }

    private void FlushShadowBatch(
        IRhiCommandList cmd,
        ref RhiPipelineHandle activePipeline,
        RhiPipelineHandle pipeline,
        MaterialInstance matInst,
        bool alphaTest,
        bool hasCoverage,
        GpuMeshRecord gpuMesh,
        uint indexStart,
        uint indexCount,
        uint startObjectIndex,
        uint instanceCount)
    {
        if (!_encoder.TryConsumeDrawSlot())
        {
            return;
        }

        if (pipeline != activePipeline)
        {
            cmd.SetPipeline(pipeline);
            activePipeline = pipeline;
        }

        _encoder.WriteDrawConstants(cmd, new DrawConstantBlock
        {
            Material = matInst.Params,
            Draw = new DrawGpuParams
            {
                BoneCount = 0,
                Morph0 = 0f,
                Reserved = 0,
                MorphTargetCount = gpuMesh.MorphTargetCount,
                MorphVertexCount = gpuMesh.MorphVertexCount,
                ObjectIndex = startObjectIndex
            }
        });
        if (alphaTest)
        {
            cmd.SetTexture(0, matInst.BaseColorTexture);
        }
        if (hasCoverage)
        {
            DrawBatchEncoder.BindMaterialTextures(cmd, matInst);
        }

        _encoder.BindSkinningAndGeometryAndDraw(
            cmd, in gpuMesh, boneByteOffset: 0, bindSmoothedNormals: false, indexStart, indexCount, instanceCount);
        _encoder.RecordDrawCall(isShadow: true);
    }
}
