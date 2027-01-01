using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Reload;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Materials;

namespace Aibou.Rendering.Dispatch;

/// <summary>
/// Shared draw-encoding, deformation lookup, mesh/texture upload resolution, frustum culling,
/// and root-constant / geometry-binding helper used by all geometry, shadow, outline, and RSM pass dispatchers.
/// </summary>
internal sealed class DrawBatchEncoder
{
    private const uint NormalTextureBindingSlot = 4;
    private const uint MetalRoughTextureBindingSlot = 5;
    private const uint EmissiveTextureBindingSlot = 6;
    private const uint RampTextureBindingSlot = 7;
    private const uint IlmTextureBindingSlot = 8;
    private const uint SdfFaceTextureBindingSlot = 9;
    internal const uint Custom0TextureBindingSlot = 10;

    private readonly RendererSubsystem _renderer;
    private readonly IRHIDevice _device;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly GpuResourceUploader _uploader;
    private readonly BonePaletteAllocator _bones;
    private readonly int _maxDrawsPerFrame;
    private readonly MeshFirstUsePolicy _meshFirstUse;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    private int _frameDrawCursor;

    internal BonePaletteAllocator Bones => _bones;

    internal DrawBatchEncoder(
        RendererSubsystem renderer,
        IRHIDevice device,
        IContentManager? content,
        IDeformationProvider? deformationProvider,
        GpuResourceUploader uploader,
        BonePaletteAllocator bones,
        int maxDrawsPerFrame,
        MeshFirstUsePolicy meshFirstUse)
    {
        _renderer = renderer;
        _device = device;
        _content = content;
        _deformationProvider = deformationProvider;
        _uploader = uploader;
        _bones = bones;
        _maxDrawsPerFrame = maxDrawsPerFrame;
        _meshFirstUse = meshFirstUse;
    }

    internal void BeginFrame() => _frameDrawCursor = 0;

    internal bool TryConsumeDrawSlot()
    {
        if (_frameDrawCursor >= _maxDrawsPerFrame)
        {
            _renderer.DrawsDroppedLastFrame++;
            return false;
        }

        _frameDrawCursor++;
        return true;
    }

    internal void RecordDrawCall(bool isShadow = false)
    {
        if (isShadow)
        {
            _renderer.ShadowDrawsLastFrame++;
        }

        _renderer.DrawCallsLastFrame++;
    }

    internal bool TryResolveDeformation(
        in RenderInstance inst,
        out uint boneCount,
        out ulong boneByteOffset,
        out float morph0)
    {
        boneCount = 0;
        boneByteOffset = 0;
        morph0 = 0f;

        if (!inst.Deformation.IsValid || _deformationProvider is null ||
            !_deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
        {
            return true;
        }

        boneCount = (uint)defData.CurrentBoneMatrices.Length;
        if (boneCount > 0)
        {
            boneByteOffset = _bones.GetBonePaletteOffset(inst.Deformation, in defData);
            if (boneByteOffset == ulong.MaxValue)
            {
                _bones.DropDraw();
                _renderer.DrawsDroppedLastFrame++;
                return false;
            }
        }

        if (!defData.CurrentMorphWeights.IsEmpty)
        {
            morph0 = defData.CurrentMorphWeights[0];
        }

        return true;
    }

    internal void WriteDrawConstants(IRHICommandList cmd, in DrawConstantBlock dcb)
    {
        DrawConstantBlock copy = dcb;
        MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref copy, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
    }

    internal void WriteFallbackConstants(IRHICommandList cmd, in DrawRootConstants rc)
    {
        PackFallbackConstants(in rc, _rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch);
    }

    internal static void PackFallbackConstants(in DrawRootConstants constants, Span<uint> destination)
    {
        if (destination.Length < 40)
        {
            throw new ArgumentException("Fallback root constants require a 40-DWORD destination.", nameof(destination));
        }

        Span<uint> fullConstants = destination[..40];
        fullConstants.Clear();
        DrawRootConstants copy = constants;
        MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref copy, 1)).CopyTo(fullConstants);
    }

    internal bool TryGetPreSkinnedVertexBuffer(
        in RenderInstance inst,
        MaterialInstance? material,
        out RHIBufferHandle vertexBuffer,
        out uint byteOffset)
    {
        if (RequiresVertexModifier(material) || material?.Template.Shader.HasEvaluator == true)
        {
            vertexBuffer = RHIBufferHandle.Invalid;
            byteOffset = 0;
            return false;
        }

        var cache = _renderer.SkinCache;
        if (cache is not null && cache.TryGetCachedVertexBuffer(inst.Deformation, inst.Mesh.Id, out vertexBuffer, out byteOffset))
        {
            return true;
        }

        vertexBuffer = RHIBufferHandle.Invalid;
        byteOffset = 0;
        return false;
    }

    internal void BindSkinningAndGeometryAndDraw(
        IRHICommandList cmd,
        in GpuMeshRecord gpuMesh,
        ulong boneByteOffset,
        bool bindSmoothedNormals,
        uint indexStart,
        uint indexCount,
        uint instanceCount,
        RHIBufferHandle vertexBufferOverride = default,
        uint vertexBufferByteOffset = 0)
    {
        cmd.SetShaderResourceBuffer(2, _bones.CurrentBuffer, boneByteOffset);
        cmd.SetShaderResourceBuffer(3, _bones.PreviousBuffer, boneByteOffset);
        cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.SkinInfluences, gpuMesh.SkinInfluenceBuffer);
        if (bindSmoothedNormals)
        {
            cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
        }

        RHIBufferHandle vb = vertexBufferOverride.IsValid ? vertexBufferOverride : gpuMesh.VertexBuffer;
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<AibouVertex>(), vertexBufferByteOffset);
        cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RHIFormat.R32_UInt);
        cmd.DrawIndexedInstanced(indexCount, instanceCount, indexStart, 0, 0);
    }

    internal void BindVirtualGeometryAndDraw(
        IRHICommandList cmd,
        RHIBufferHandle vertexBuffer,
        RHIBufferHandle indexBuffer,
        uint indexStart,
        uint indexCount,
        RHIBufferHandle morphDeltaBuffer = default,
        RHIBufferHandle skinInfluenceBuffer = default)
    {
        cmd.SetShaderResourceBuffer(2, _bones.CurrentBuffer);
        cmd.SetShaderResourceBuffer(3, _bones.PreviousBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas,
            morphDeltaBuffer.IsValid ? morphDeltaBuffer : _uploader.ZeroMorphDeltaBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.SkinInfluences,
            skinInfluenceBuffer.IsValid ? skinInfluenceBuffer : _uploader.ZeroSkinStreamBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, _uploader.ZeroMorphDeltaBuffer);
        cmd.SetVertexBuffer(0, vertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
        cmd.SetIndexBuffer(indexBuffer, RHIFormat.R32_UInt);
        cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);
    }

    internal void BindSkinningAndGeometry(
        IRHICommandList cmd,
        in GpuMeshRecord gpuMesh,
        ulong boneByteOffset,
        bool bindSmoothedNormals,
        RHIBufferHandle vertexBufferOverride = default,
        uint vertexBufferByteOffset = 0)
    {
        cmd.SetShaderResourceBuffer(2, _bones.CurrentBuffer, boneByteOffset);
        cmd.SetShaderResourceBuffer(3, _bones.PreviousBuffer, boneByteOffset);
        cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
        cmd.SetShaderResourceBuffer(RootSlots.SkinInfluences, gpuMesh.SkinInfluenceBuffer);
        if (bindSmoothedNormals)
        {
            cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
        }

        RHIBufferHandle vb = vertexBufferOverride.IsValid ? vertexBufferOverride : gpuMesh.VertexBuffer;
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<AibouVertex>(), vertexBufferByteOffset);
        cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RHIFormat.R32_UInt);
    }

    // Bindless backends ignore fixed texture bindings; explicit-binding backends use slots 0 and 4-10.
    internal static void BindMaterialTextures(IRHICommandList cmd, MaterialInstance matInst)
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

    internal void EnsureMaterialTexturesBound(MaterialInstance matInst)
    {
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.BaseColor, matInst.BaseColorTexture);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Normal, matInst.NormalTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Emissive, matInst.EmissiveTexture);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.MetalRough, matInst.MetalRoughTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Ramp, matInst.RampTexture, generateMips: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Ilm, matInst.IlmTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.SdfFace, matInst.SdfFaceTexture, colorTexture: false);
        EnsureMaterialTextureSlotBound(matInst, MaterialTextureSlot.Custom0, matInst.Custom0Texture,
            colorTexture: matInst.PrincipledMode != CharacterSurfaceKind.Layered);
    }

    internal bool TryGetOrUploadMesh(AssetHandle<AibouMesh> handle, AibouMesh mesh, out GpuMeshRecord gpuMesh)
    {
        bool checkVersion = _content is not null &&
            (HotReloadFeature.IsSupported || _content is ContentManager { HasGeneratedMeshUpdates: true });
        if (checkVersion
                ? _uploader.TryGetCurrentUploadedMesh(handle.Id, out gpuMesh)
                : _uploader.TryGetUploadedMesh(handle.Id, out gpuMesh))
        {
            return true;
        }

        if (_meshFirstUse == MeshFirstUsePolicy.QueuedOnly)
        {
            gpuMesh = default;
            return false;
        }

        _uploader.EnsureMeshUploaded(handle.Id, mesh);
        return checkVersion
            ? _uploader.TryGetCurrentUploadedMesh(handle.Id, out gpuMesh)
            : _uploader.TryGetUploadedMesh(handle.Id, out gpuMesh);
    }

    internal void SetMainRenderTargets(
        IRHICommandList cmd,
        RHITextureHandle hdrColor,
        RHITextureHandle motionVectors,
        RHITextureHandle indirectColor,
        RHITextureHandle normalDepth,
        RHITextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        _mrtScratch[1] = motionVectors;
        _mrtScratch[2] = indirectColor;
        _mrtScratch[3] = normalDepth;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 4), depth);
    }

    internal void SetTransparentRenderTargets(IRHICommandList cmd, RHITextureHandle hdrColor, RHITextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1), depth);
    }

    internal void SetRsmRenderTargets(
        IRHICommandList cmd,
        RHITextureHandle rsmAlbedo,
        RHITextureHandle rsmNormal,
        RHITextureHandle rsmPosition,
        RHITextureHandle rsmDepth)
    {
        _mrtScratch[0] = rsmAlbedo;
        _mrtScratch[1] = rsmNormal;
        _mrtScratch[2] = rsmPosition;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 3), rsmDepth);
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

    internal static bool IntersectsMesh(
        in FrustumPlanes frustum,
        AibouMesh mesh,
        in RenderInstance inst,
        MaterialInstance? material)
    {
        return IntersectsBounds(in frustum, ComputeWorldBounds(mesh, in inst, material));
    }

    internal static bool IntersectsBounds(in FrustumPlanes frustum, Vector4 sphere) =>
        sphere.W < 0f || frustum.IntersectsSphere(new Vector3(sphere.X, sphere.Y, sphere.Z), sphere.W);

    internal static Vector4 ComputeWorldBounds(AibouMesh mesh, in RenderInstance inst, MaterialInstance? material)
    {
        Vector3 center = Vector3.Transform(mesh.Bounds.Center, inst.WorldMatrix);
        float localRadius = GetExpandedLocalBoundsRadius(mesh, in inst, material);
        if (localRadius <= 0f)
        {
            return new Vector4(center, -1f);
        }

        float scale = RequiresVertexModifier(material)
            ? GetConservativeWorldScale(in inst.WorldMatrix)
            : ComputeMaxAxisScale(in inst.WorldMatrix);
        float margin = material is not null ? material.Params.Npr.W * scale : 0f;
        float worldRadius = localRadius * scale + margin;
        return new Vector4(center, float.IsFinite(worldRadius) && worldRadius >= 0f ? worldRadius : -1f);
    }

    internal static float GetExpandedLocalBoundsRadius(
        AibouMesh mesh,
        in RenderInstance inst,
        MaterialInstance? material)
    {
        float radius = mesh.Bounds.Extents.Length();
        float maxDisplacement = material?.Template.Shader.MaxDisplacement ?? 0f;
        if (!float.IsFinite(maxDisplacement))
        {
            return float.PositiveInfinity;
        }

        // Bone transforms have no per-instance bound here, so a displaced skinned mesh must not be frustum-culled.
        if (maxDisplacement > 0f && inst.Deformation.IsValid)
        {
            return float.PositiveInfinity;
        }

        radius += System.Math.Max(0f, maxDisplacement);
        if (radius <= 0f)
        {
            return radius;
        }

        if (inst.Deformation.IsValid || mesh.MorphTargets.Length > 0)
        {
            radius *= 1.25f;
        }

        return radius;
    }

    internal static bool RequiresVertexModifier(MaterialInstance? material) =>
        material is not null && material.Template.Shader.MaxDisplacement > 0f;

    internal static bool RequiresMaterialSurface(MaterialInstance? material) =>
        material is not null &&
        (material.Template.Shader.MaxDisplacement > 0f ||
         material.Template.Shader.HasCoverage ||
         material.Template.Shader.HasEvaluator ||
         material.Template.Shader.HasLightEvaluator || material.Template.Shader.HasSurfaceLighting);

    internal static float GetWorldScale(in Matrix4x4 matrix) => ComputeMaxAxisScale(in matrix);

    internal static float GetConservativeWorldScale(in Matrix4x4 matrix) =>
        MathF.Sqrt(
            matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12 + matrix.M13 * matrix.M13 +
            matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22 + matrix.M23 * matrix.M23 +
            matrix.M31 * matrix.M31 + matrix.M32 * matrix.M32 + matrix.M33 * matrix.M33);

    private void EnsureMaterialTextureSlotBound(
        MaterialInstance matInst,
        MaterialTextureSlot slot,
        RHITextureHandle boundHandle,
        bool generateMips = true,
        bool colorTexture = true)
    {
        var texHandle = matInst.GetAssetTexture(slot);
        if (!texHandle.IsValid)
        {
            return;
        }

        uint currentVersion = HotReloadFeature.IsSupported && _content is not null
            ? _content.GetTextureVersion(texHandle)
            : 1u;
        if (currentVersion == 0u)
        {
            currentVersion = 1u;
        }

        if (boundHandle.IsValid && (!HotReloadFeature.IsSupported || matInst.GetBoundTextureVersion(slot) == currentVersion))
        {
            return;
        }

        var tex = _uploader.EnsureTextureUploaded(texHandle, generateMips, colorTexture);
        if (tex.IsValid)
        {
            matInst.SetTexture(slot, tex, _device.GetBindlessIndex(tex).Index);
            matInst.SetBoundTextureVersion(slot, currentVersion);
        }
    }

    private static float ComputeMaxAxisScale(in Matrix4x4 m)
    {
        float sx = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
        float sy = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
        float sz = MathF.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
        return System.Math.Max(sx, System.Math.Max(sy, sz));
    }
}
