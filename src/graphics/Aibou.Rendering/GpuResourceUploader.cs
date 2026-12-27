using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Reload;
using Aibou.RHI;

namespace Aibou.Rendering;

internal sealed class GpuResourceUploader : IDisposable
{
    private const int SkinRecordWords = 2;
    private const int SkinRecordBytes = SkinRecordWords * sizeof(uint);
    private const int MorphDeltaBytes = 4 * sizeof(float);
    private readonly record struct GpuTextureRecord(RHITextureHandle Handle, uint Version, long ResidentBytes);
    private readonly record struct RetiredBuffer(RHIBufferHandle Handle, long ResidentBytes);
    private readonly record struct RetiredTexture(RHITextureHandle Handle, long ResidentBytes);

    private readonly IRHIDevice _device;
    private readonly IContentManager? _content;
    private readonly Dictionary<uint, GpuMeshRecord> _meshCache = new();
    private readonly Dictionary<(uint Id, bool Mips, bool Srgb), GpuTextureRecord> _textureCache = new();
    private readonly List<RetiredBuffer> _retiredBuffers = [];
    private readonly List<RetiredTexture> _retiredTextures = [];
    private RHIBufferHandle _zeroMorphDeltaBuffer;
    private RHIBufferHandle _zeroSkinStreamBuffer;
    private long _residentBytes;
    private long _residentResources;

    internal Dictionary<uint, GpuMeshRecord> MeshCache => _meshCache;
    internal RHIBufferHandle ZeroMorphDeltaBuffer => _zeroMorphDeltaBuffer;
    internal RHIBufferHandle ZeroSkinStreamBuffer => _zeroSkinStreamBuffer;
    internal long ResidentBytes => _residentBytes;
    internal long ResidentResources => _residentResources;
    internal bool TryGetTextureHandle((uint Id, bool Mips, bool Srgb) key, out RHITextureHandle handle)
    {
        if (_textureCache.TryGetValue(key, out GpuTextureRecord record))
        {
            handle = record.Handle;
            return true;
        }
        handle = RHITextureHandle.Invalid;
        return false;
    }
    internal GpuResourceUploader(IRHIDevice device, IContentManager? content)
    {
        _device = device;
        _content = content;
    }

    internal void Initialize()
    {
        _zeroMorphDeltaBuffer = _device.CreateBuffer(new RHIBufferDesc(
            MorphDeltaBytes, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
            RHIHeapType.Default, StructureStrideBytes: MorphDeltaBytes, DebugName: "ZeroMorphDelta"));
        try
        {
            _device.UploadBufferData(_zeroMorphDeltaBuffer, new Vector4[1]);
            _zeroSkinStreamBuffer = _device.CreateBuffer(new RHIBufferDesc(
                SkinRecordBytes, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default, StructureStrideBytes: SkinRecordBytes, DebugName: "ZeroSkinInfluence"));
            _device.UploadBufferData(_zeroSkinStreamBuffer, new uint[SkinRecordWords]);
            AddResident(MorphDeltaBytes + SkinRecordBytes, 2);
        }
        catch (Exception uploadFailure)
        {
            List<Exception>? cleanupFailures = null;
            if (_zeroSkinStreamBuffer.IsValid)
            {
                AddFailure(ref cleanupFailures, TryReleaseBuffer(_zeroSkinStreamBuffer, SkinRecordBytes, alreadyCounted: false));
                _zeroSkinStreamBuffer = RHIBufferHandle.Invalid;
            }
            if (_zeroMorphDeltaBuffer.IsValid)
            {
                AddFailure(ref cleanupFailures, TryReleaseBuffer(_zeroMorphDeltaBuffer, MorphDeltaBytes, alreadyCounted: false));
                _zeroMorphDeltaBuffer = RHIBufferHandle.Invalid;
            }
            if (cleanupFailures is not null)
            {
                cleanupFailures.Insert(0, uploadFailure);
                throw new AggregateException("Zero skinning buffers could not be initialized and cleaned up.", cleanupFailures);
            }
            throw;
        }
    }

    internal bool EnsureMeshUploaded(uint id, AibouMesh mesh) => EnsureMeshUploadedCore(id, mesh);
    internal bool TryGetUploadedMesh(uint id, out GpuMeshRecord mesh)
    {
        if (_meshCache.TryGetValue(id, out mesh) && mesh.Uploaded)
        {
            return true;
        }

        mesh = default;
        return false;
    }

    internal bool TryGetMeshAsset(AssetHandle<AibouMesh> handle, out AibouMesh? mesh)
    {
        if (_content is not null)
        {
            return _content.TryGetMesh(handle, out mesh) && mesh is not null;
        }

        mesh = null;
        return false;
    }

    internal bool TryGetCurrentUploadedMesh(uint id, out GpuMeshRecord mesh)
    {
        if (TryGetUploadedMesh(id, out mesh) && mesh.Version == GetCurrentMeshVersion(id))
        {
            return true;
        }

        mesh = default;
        return false;
    }

    internal RHITextureHandle EnsureTextureUploaded(AssetHandle<AibouTexture> handle,
        bool generateMips = true, bool colorTexture = true) =>
        EnsureTextureUploadedCore(handle, generateMips, colorTexture);

    /// <summary>
    /// Ensures a CPU texture loaded through <see cref="IContentManager"/> is uploaded to the GPU and returns a <see cref="Sprites.SpriteTexture"/> descriptor.
    /// </summary>
    /// <param name="handle">The content texture asset handle.</param>
    /// <param name="generateMips">Whether to generate mips; sprite atlases default to level zero only.</param>
    /// <returns>A valid <see cref="Sprites.SpriteTexture"/> if the texture exists; otherwise <see cref="Sprites.SpriteTexture.Invalid"/>.</returns>
    internal Sprites.SpriteTexture GetOrUploadTexture(AssetHandle<AibouTexture> handle, bool generateMips = false)
    {
        RHITextureHandle gpuTex = EnsureTextureUploaded(handle, generateMips);
        if (!gpuTex.IsValid || _content is null)
        {
            return Sprites.SpriteTexture.Invalid;
        }

        if (_content.TryGetTexture(handle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            return new Sprites.SpriteTexture(gpuTex, cpuTex.Width, cpuTex.Height);
        }
        return Sprites.SpriteTexture.Invalid;
    }

    private bool EnsureMeshUploadedCore(uint meshId, AibouMesh mesh)
    {
        uint currentVersion = GetCurrentMeshVersion(meshId);

        bool hasExisting = _meshCache.TryGetValue(meshId, out var existing);
        if (hasExisting && existing.Uploaded && existing.Version == currentVersion)
        {
            return true;
        }

        mesh.ValidateSkinInfluences();
        uint morphTargetCount = (uint)mesh.MorphTargets.Length;
        if (_device.ShaderTarget.IsWgsl && (long)morphTargetCount * mesh.Vertices.Length > (128 * 1024 * 1024) / 32)
        {
            throw new InvalidOperationException($"Mesh '{mesh.Name}' exceeds WebGPU's 128 MiB morph delta binding budget. Split the primitive before upload.");
        }
        uint vertexStride = (uint)Unsafe.SizeOf<AibouVertex>();
        long vertexBytes = (long)mesh.Vertices.Length * vertexStride;
        long indexBytes = (long)mesh.Indices.Length * sizeof(uint);
        long morphBytes = 0;
        long normalBytes = mesh.Vertices.Length > 0 ? (long)mesh.Vertices.Length * 16 : 0;
        long influenceBytes = mesh.SkinInfluenceRanges.Length == 0 ? 0
            : checked((mesh.Vertices.LongLength + mesh.SkinInfluences.LongLength) * SkinRecordBytes);
        RHIBufferHandle vb = RHIBufferHandle.Invalid;
        RHIBufferHandle ib = RHIBufferHandle.Invalid;
        RHIBufferHandle morphBuffer = _zeroMorphDeltaBuffer;
        RHIBufferHandle normalBuffer = _zeroMorphDeltaBuffer;
        RHIBufferHandle influenceBuffer = _zeroSkinStreamBuffer;
        try
        {
            vb = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)vertexBytes,
                RHIBufferUsage.Vertex | RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                StructureStrideBytes: vertexStride,
                DebugName: $"VB_{mesh.Name}"));
            _device.UploadBufferData<AibouVertex>(vb, mesh.Vertices);

            ib = _device.CreateBuffer(new RHIBufferDesc(
                (ulong)indexBytes,
                RHIBufferUsage.Index | RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                RHIHeapType.Default,
                StructureStrideBytes: sizeof(uint),
                DebugName: $"IB_{mesh.Name}"));
            _device.UploadBufferData<uint>(ib, mesh.Indices);

            if (morphTargetCount > 0 && mesh.Vertices.Length > 0)
            {
                Vector4[] deltas = MorphDeltaBufferBuilder.Pack(mesh);
                morphBytes = deltas.LongLength * Unsafe.SizeOf<Vector4>();
                morphBuffer = _device.CreateBuffer(new RHIBufferDesc(
                    (ulong)morphBytes,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default, StructureStrideBytes: 16, DebugName: $"Morph_{mesh.Name}"));
                _device.UploadBufferData(morphBuffer, deltas);
            }

            if (normalBytes > 0)
            {
                Vector3[] normals = mesh.SmoothedNormals.Length == mesh.Vertices.Length
                    ? mesh.SmoothedNormals
                    : GeometryPreprocessor.ComputeSmoothedNormals(mesh);
                var packedNormals = new Vector4[normals.Length];
                for (int i = 0; i < normals.Length; i++)
                {
                    packedNormals[i] = new Vector4(normals[i], 0f);
                }

                normalBuffer = _device.CreateBuffer(new RHIBufferDesc(
                    (ulong)normalBytes,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default, StructureStrideBytes: 16, DebugName: $"OutlineNormals_{mesh.Name}"));
                _device.UploadBufferData(normalBuffer, packedNormals);
            }
            if (influenceBytes > 0)
            {
                var packedSkinData = new uint[checked((int)(influenceBytes / sizeof(uint)))];
                for (int vertexIndex = 0; vertexIndex < mesh.SkinInfluenceRanges.Length; vertexIndex++)
                {
                    AibouSkinInfluenceRange range = mesh.SkinInfluenceRanges[vertexIndex];
                    packedSkinData[vertexIndex * SkinRecordWords] = range.Offset;
                    packedSkinData[vertexIndex * SkinRecordWords + 1] = range.Count;
                }
                int influenceWordOffset = mesh.Vertices.Length * SkinRecordWords;
                for (int influenceIndex = 0; influenceIndex < mesh.SkinInfluences.Length; influenceIndex++)
                {
                    AibouSkinInfluence influence = mesh.SkinInfluences[influenceIndex];
                    int wordOffset = influenceWordOffset + influenceIndex * SkinRecordWords;
                    packedSkinData[wordOffset] = influence.BoneIndex;
                    packedSkinData[wordOffset + 1] = BitConverter.SingleToUInt32Bits(influence.Weight);
                }
                influenceBuffer = _device.CreateBuffer(new RHIBufferDesc(
                    (ulong)influenceBytes,
                    RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst,
                    RHIHeapType.Default, StructureStrideBytes: sizeof(uint),
                    DebugName: $"SkinInfluenceData_{mesh.Name}"));
                _device.UploadBufferData<uint>(influenceBuffer, packedSkinData);
            }
        }
        catch (Exception uploadFailure)
        {
            List<Exception>? cleanupFailures = null;
            AddFailure(ref cleanupFailures, TryReleaseBuffer(vb, vertexBytes, alreadyCounted: false));
            AddFailure(ref cleanupFailures, TryReleaseBuffer(ib, indexBytes, alreadyCounted: false));
            if (morphBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref cleanupFailures, TryReleaseBuffer(morphBuffer, morphBytes, alreadyCounted: false));
            }

            if (normalBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref cleanupFailures, TryReleaseBuffer(normalBuffer, normalBytes, alreadyCounted: false));
            }
            if (influenceBuffer != _zeroSkinStreamBuffer)
            {
                AddFailure(ref cleanupFailures, TryReleaseBuffer(influenceBuffer, influenceBytes, alreadyCounted: false));
            }

            if (cleanupFailures is not null)
            {
                cleanupFailures.Insert(0, uploadFailure);
                throw new AggregateException("Mesh upload and cleanup both failed.", cleanupFailures);
            }
            throw;
        }

        long meshResidentBytes = checked(vertexBytes + indexBytes + morphBytes + normalBytes + influenceBytes);
        long meshResourceCount = 2 + (morphBytes > 0 ? 1 : 0) + (normalBytes > 0 ? 1 : 0)
            + (influenceBytes > 0 ? 1 : 0);
        var uploaded = new GpuMeshRecord
        {
            VertexBuffer = vb,
            IndexBuffer = ib,
            MorphDeltaBuffer = morphBuffer,
            SmoothedNormalBuffer = normalBuffer,
            SkinInfluenceBuffer = influenceBuffer,
            MorphTargetCount = morphTargetCount,
            MorphVertexCount = (uint)mesh.Vertices.Length,
            VertexCount = (uint)mesh.Vertices.Length,
            IndexCount = (uint)mesh.Indices.Length,
            Version = currentVersion,
            Uploaded = true,
            ResidentBytes = meshResidentBytes,
            VertexBytes = vertexBytes,
            IndexBytes = indexBytes,
            MorphDeltaBytes = morphBytes,
            SmoothedNormalBytes = normalBytes,
            SkinInfluenceBytes = influenceBytes
        };
        _meshCache[meshId] = uploaded;
        AddResident(meshResidentBytes, meshResourceCount);
        _content?.ReportGpuResidency(new GpuUploadTicket(meshId, AssetKind.Mesh, currentVersion), meshResidentBytes, true);

        if (hasExisting && existing.Uploaded)
        {
            List<Exception>? releaseFailures = null;
            AddFailure(ref releaseFailures, TryReleaseBuffer(existing.VertexBuffer, existing.VertexBytes, alreadyCounted: true));
            AddFailure(ref releaseFailures, TryReleaseBuffer(existing.IndexBuffer, existing.IndexBytes, alreadyCounted: true));
            if (existing.MorphDeltaBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref releaseFailures, TryReleaseBuffer(existing.MorphDeltaBuffer, existing.MorphDeltaBytes, alreadyCounted: true));
            }

            if (existing.SmoothedNormalBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref releaseFailures, TryReleaseBuffer(existing.SmoothedNormalBuffer, existing.SmoothedNormalBytes, alreadyCounted: true));
            }
            if (existing.SkinInfluenceBuffer != _zeroSkinStreamBuffer)
            {
                AddFailure(ref releaseFailures, TryReleaseBuffer(existing.SkinInfluenceBuffer, existing.SkinInfluenceBytes, alreadyCounted: true));
            }

            if (releaseFailures is not null)
            {
                throw new AggregateException("Mesh cache replacement succeeded but old GPU buffers could not all be released.", releaseFailures);
            }
        }
        return true;
    }

    private RHITextureHandle EnsureTextureUploadedCore(AssetHandle<AibouTexture> texHandle, bool generateMips = true, bool colorTexture = true)
    {
        if (!texHandle.IsValid || _content is null)
        {
            return RHITextureHandle.Invalid;
        }

        if (_content.TryGetTexture(texHandle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            uint currentVersion = _content.GetTextureVersion(texHandle);
            if (currentVersion == 0u)
            {
                currentVersion = 1u;
            }

            bool mips = generateMips && (cpuTex.GenerateMips || cpuTex.MipLevels.Length > 1);
            bool srgb = colorTexture && cpuTex.IsSrgb;
            var cacheKey = (texHandle.Id, mips, srgb);
            bool hasExisting = _textureCache.TryGetValue(cacheKey, out var cached);
            if (hasExisting && cached.Version == currentVersion)
            {
                return cached.Handle;
            }

            uint mipLevels = cpuTex.MipLevels.Length > 0
                ? (mips ? (uint)cpuTex.MipLevels.Length : 1u)
                : mips ? (uint)(System.Numerics.BitOperations.Log2(System.Math.Max(cpuTex.Width, cpuTex.Height)) + 1) : 1u;
            long textureResidentBytes = cpuTex.MipLevels.Length > 0
                ? cpuTex.MipLevels.Take((int)mipLevels).Sum(static mip => (long)mip.Data.Length)
                : TextureResidentBytes(cpuTex.Width, cpuTex.Height, mipLevels);
            RHITextureHandle gpuTex = RHITextureHandle.Invalid;
            ReadOnlySpan<byte> pixels = cpuTex.RgbaPixels;
            uint width = cpuTex.Width;
            uint height = cpuTex.Height;
            RetroTexturePolicy retroPolicy = (_content as ContentManager)?.RetroTexturePolicy ?? RetroTexturePolicy.None;
            bool preserveCoverage = cpuTex.MipLevels.Length == 0 && mipLevels > 1 && cpuTex.PreserveAlphaCoverage && cpuTex.AlphaCoverageCutoff > 0f &&
                cpuTex.AlphaCoverageCutoff <= 1f && HasNonOpaqueAlpha(pixels);
            float cutoff = cpuTex.AlphaCoverageCutoff * 255f;
            float baseCoverage = preserveCoverage ? AlphaCoverage(pixels, cutoff, 1f) : 0f;
            try
            {
                gpuTex = _device.CreateTexture(new RHITextureDesc(
                    cpuTex.Width, cpuTex.Height,
                    ToRHIFormat(cpuTex.Format),
                    RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                    MipLevels: mipLevels,
                    DebugName: cpuTex.Name));
                if (cpuTex.MipLevels.Length > 0)
                {
                    for (uint mip = 0; mip < mipLevels; mip++)
                    {
                        AibouTextureMip level = cpuTex.MipLevels[mip];
                        if (IsBlockCompressed(cpuTex.Format))
                        {
                            _device.UploadCompressedTextureMip(gpuTex, level.Data, level.Width, level.Height, mip);
                        }
                        else
                        {
                            _device.UploadTextureMip(gpuTex, level.Data, level.Width, level.Height, mip);
                        }
                    }
                }
                else
                {
                    for (uint mip = 0; mip < mipLevels; mip++)
                    {
                        _device.UploadTextureMip(gpuTex, pixels, width, height, mip);
                        if (mip + 1 == mipLevels)
                        {
                            break;
                        }

                        uint nextWidth = System.Math.Max(width >> 1, 1u);
                        uint nextHeight = System.Math.Max(height >> 1, 1u);
                        byte[] next = new byte[checked((int)(nextWidth * nextHeight * 4))];
                        for (uint y = 0; y < nextHeight; y++)
                        {
                            for (uint x = 0; x < nextWidth; x++)
                            {
                                for (int channel = 0; channel < 4; channel++)
                                {
                                    float sum = 0f;
                                    for (uint dy = 0; dy < 2; dy++)
                                    {
                                        for (uint dx = 0; dx < 2; dx++)
                                        {
                                            uint sx = System.Math.Min(x * 2 + dx, width - 1);
                                            uint sy = System.Math.Min(y * 2 + dy, height - 1);
                                            byte sample = pixels[checked((int)((sy * width + sx) * 4 + (uint)channel))];
                                            sum += srgb && channel < 3 ? SrgbToLinear(sample) : sample;
                                        }
                                    }

                                    next[checked((int)((y * nextWidth + x) * 4 + (uint)channel))] =
                                        srgb && channel < 3 ? LinearToSrgb(sum * 0.25f) : (byte)((sum + 2f) * 0.25f);
                                }
                            }
                        }
                        if (preserveCoverage)
                        {
                            PreserveMipAlphaCoverage(next, cutoff, baseCoverage);
                        }

                        if (retroPolicy != RetroTexturePolicy.None)
                        {
                            RetroTextureQuantizer.QuantizeRgb555(next, (int)nextWidth,
                                retroPolicy == RetroTexturePolicy.Rgb555Dithered,
                                retroPolicy is RetroTexturePolicy.Rgb555Stp1BitAlpha or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips);
                        }

                        pixels = next;
                        width = nextWidth;
                        height = nextHeight;
                    }
                }
            }
            catch (Exception uploadFailure)
            {
                Exception? cleanupFailure = TryReleaseTexture(gpuTex, textureResidentBytes, alreadyCounted: false);
                if (cleanupFailure is not null)
                {
                    throw new AggregateException("Texture upload and cleanup both failed.", uploadFailure, cleanupFailure);
                }

                throw;
            }

            var uploaded = new GpuTextureRecord(gpuTex, currentVersion, textureResidentBytes);
            _textureCache[cacheKey] = uploaded;
            AddResident(textureResidentBytes);
            // A reload replaces variants lazily. Older variants still occupy GPU memory.
            long assetBytes = 0;
            for (int variant = 0; variant < 4; variant++)
            {
                if (_textureCache.TryGetValue((texHandle.Id, (variant & 1) != 0, (variant & 2) != 0), out var record))
                {
                    assetBytes += record.ResidentBytes;
                }
            }
            _content.ReportGpuResidency(new GpuUploadTicket(texHandle.Id, AssetKind.Texture, currentVersion), assetBytes, true);
            if (hasExisting)
            {
                Exception? releaseFailure = TryReleaseTexture(cached.Handle, cached.ResidentBytes, alreadyCounted: true);
                if (releaseFailure is not null)
                {
                    throw new AggregateException("Texture cache replacement succeeded but the previous GPU texture could not be released.", releaseFailure);
                }
            }
            return gpuTex;
        }
        return RHITextureHandle.Invalid;
    }

    internal static RHIFormat ToRHIFormat(AibouTextureFormat format) => format switch
    {
        AibouTextureFormat.Rgba8Unorm => RHIFormat.R8G8B8A8_UNorm,
        AibouTextureFormat.Rgba8Srgb => RHIFormat.R8G8B8A8_UNorm_Srgb,
        AibouTextureFormat.Bc4Unorm => RHIFormat.BC4_UNorm,
        AibouTextureFormat.Bc5Unorm => RHIFormat.BC5_UNorm,
        AibouTextureFormat.Bc7Unorm => RHIFormat.BC7_UNorm,
        AibouTextureFormat.Bc7Srgb => RHIFormat.BC7_UNorm_Srgb,
        AibouTextureFormat.Etc2 => RHIFormat.ETC2_R8G8B8A8_UNorm,
        AibouTextureFormat.Astc => RHIFormat.ASTC_4x4_UNorm,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    internal static bool IsBlockCompressed(AibouTextureFormat format) =>
        format is AibouTextureFormat.Bc4Unorm or AibouTextureFormat.Bc5Unorm or
            AibouTextureFormat.Bc7Unorm or AibouTextureFormat.Bc7Srgb or
            AibouTextureFormat.Etc2 or AibouTextureFormat.Astc;

    private static void AddFailure(ref List<Exception>? failures, Exception? failure)
    {
        if (failure is null)
        {
            return;
        }

        failures ??= [];
        failures.Add(failure);
    }

    private uint GetCurrentMeshVersion(uint meshId)
    {
        uint version = _content is not null ? _content.GetMeshVersion(new AssetHandle<AibouMesh>(meshId)) : 1u;
        return version == 0u ? 1u : version;
    }

    private void AddResident(long bytes, long resources = 1)
    {
        _residentBytes = checked(_residentBytes + bytes);
        _residentResources = checked(_residentResources + resources);
    }

    private void RemoveResident(long bytes, long resources = 1)
    {
        _residentBytes -= bytes;
        _residentResources -= resources;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Failed GPU releases are retained for retry and reported to the caller.")]
    private Exception? TryReleaseBuffer(RHIBufferHandle handle, long bytes, bool alreadyCounted)
    {
        if (!handle.IsValid)
        {
            return null;
        }

        try
        {
            _device.DestroyBuffer(handle);
            if (alreadyCounted)
            {
                RemoveResident(bytes);
            }

            return null;
        }
        catch (Exception ex)
        {
            _retiredBuffers.Add(new RetiredBuffer(handle, bytes));
            if (!alreadyCounted)
            {
                AddResident(bytes);
            }

            return ex;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Failed GPU releases are retained for retry and reported to the caller.")]
    private Exception? TryReleaseTexture(RHITextureHandle handle, long bytes, bool alreadyCounted)
    {
        if (!handle.IsValid)
        {
            return null;
        }

        try
        {
            _device.DestroyTexture(handle);
            if (alreadyCounted)
            {
                RemoveResident(bytes);
            }

            return null;
        }
        catch (Exception ex)
        {
            _retiredTextures.Add(new RetiredTexture(handle, bytes));
            if (!alreadyCounted)
            {
                AddResident(bytes);
            }

            return ex;
        }
    }

    private static float SrgbToLinear(byte value)
    {
        float c = value / 255f;
        return c <= 0.04045f ? c / 12.92f : System.MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    private static byte LinearToSrgb(float value)
    {
        float c = value <= 0.0031308f ? value * 12.92f : 1.055f * System.MathF.Pow(value, 1f / 2.4f) - 0.055f;
        return (byte)System.Math.Clamp((int)System.MathF.Round(c * 255f), 0, 255);
    }

    private static long TextureResidentBytes(uint width, uint height, uint mipLevels)
    {
        long bytes = 0;
        for (uint mip = 0; mip < mipLevels; mip++)
        {
            bytes = checked(bytes + (long)System.Math.Max(width >> (int)mip, 1u) *
                System.Math.Max(height >> (int)mip, 1u) * 4);
        }
        return bytes;
    }

    private static bool HasNonOpaqueAlpha(ReadOnlySpan<byte> pixels)
    {
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255)
            {
                return true;
            }
        }

        return false;
    }

    private static float AlphaCoverage(ReadOnlySpan<byte> pixels, float cutoff, float scale)
    {
        int covered = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (System.MathF.Min(255f, pixels[i] * scale) >= cutoff)
            {
                covered++;
            }
        }

        return (float)covered / (pixels.Length / 4);
    }

    private static void PreserveMipAlphaCoverage(Span<byte> pixels, float cutoff, float target)
    {
        float low = 0.5f;
        float high = 4f;
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (AlphaCoverage(pixels, cutoff, mid) < target)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }
        float lowCoverage = AlphaCoverage(pixels, cutoff, low);
        float highCoverage = AlphaCoverage(pixels, cutoff, high);
        float scale = target > 0f && lowCoverage == 0f && highCoverage > 0f ||
            System.MathF.Abs(highCoverage - target) <= System.MathF.Abs(lowCoverage - target) ? high : low;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)System.Math.Clamp((int)System.MathF.Round(pixels[i] * scale), 0, 255);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "GPU teardown attempts every resource release, retains failures for retry, and reports them together.")]
    public void Dispose()
    {
        List<Exception>? failures = null;
        for (int i = _retiredBuffers.Count - 1; i >= 0; i--)
        {
            RetiredBuffer retired = _retiredBuffers[i];
            try
            {
                _device.DestroyBuffer(retired.Handle);
                RemoveResident(retired.ResidentBytes);
                _retiredBuffers.RemoveAt(i);
            }
            catch (Exception ex) { AddFailure(ref failures, ex); }
        }
        for (int i = _retiredTextures.Count - 1; i >= 0; i--)
        {
            RetiredTexture retired = _retiredTextures[i];
            try
            {
                _device.DestroyTexture(retired.Handle);
                RemoveResident(retired.ResidentBytes);
                _retiredTextures.RemoveAt(i);
            }
            catch (Exception ex) { AddFailure(ref failures, ex); }
        }

        foreach (var pair in _meshCache)
        {
            GpuMeshRecord mesh = pair.Value;
            _content?.ReportGpuResidency(new GpuUploadTicket(pair.Key, AssetKind.Mesh, mesh.Version), 0, false);
            AddFailure(ref failures, TryReleaseBuffer(mesh.VertexBuffer, mesh.VertexBytes, alreadyCounted: true));
            AddFailure(ref failures, TryReleaseBuffer(mesh.IndexBuffer, mesh.IndexBytes, alreadyCounted: true));
            if (mesh.MorphDeltaBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref failures, TryReleaseBuffer(mesh.MorphDeltaBuffer, mesh.MorphDeltaBytes, alreadyCounted: true));
            }

            if (mesh.SmoothedNormalBuffer != _zeroMorphDeltaBuffer)
            {
                AddFailure(ref failures, TryReleaseBuffer(mesh.SmoothedNormalBuffer, mesh.SmoothedNormalBytes, alreadyCounted: true));
            }
            if (mesh.SkinInfluenceBuffer != _zeroSkinStreamBuffer)
            {
                AddFailure(ref failures, TryReleaseBuffer(mesh.SkinInfluenceBuffer, mesh.SkinInfluenceBytes, alreadyCounted: true));
            }
        }
        _meshCache.Clear();
        foreach (var pair in _textureCache)
        {
            _content?.ReportGpuResidency(new GpuUploadTicket(pair.Key.Id, AssetKind.Texture, pair.Value.Version), 0, false);
            AddFailure(ref failures, TryReleaseTexture(pair.Value.Handle, pair.Value.ResidentBytes, alreadyCounted: true));
        }
        _textureCache.Clear();
        if (_zeroMorphDeltaBuffer.IsValid)
        {
            RHIBufferHandle zeroBuffer = _zeroMorphDeltaBuffer;
            _zeroMorphDeltaBuffer = RHIBufferHandle.Invalid;
            AddFailure(ref failures, TryReleaseBuffer(zeroBuffer, MorphDeltaBytes, alreadyCounted: true));
        }
        if (_zeroSkinStreamBuffer.IsValid)
        {
            RHIBufferHandle zeroBuffer = _zeroSkinStreamBuffer;
            _zeroSkinStreamBuffer = RHIBufferHandle.Invalid;
            AddFailure(ref failures, TryReleaseBuffer(zeroBuffer, SkinRecordBytes, alreadyCounted: true));
        }
        if (failures is not null)
        {
            throw new AggregateException("One or more GPU resources could not be released.", failures);
        }
    }
}
