using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal sealed class GpuResourceUploader : IDisposable
{
    private readonly record struct GpuTextureRecord(RhiTextureHandle Handle, uint Version, long ResidentBytes);

    private readonly IRhiDevice _device;
    private readonly IContentManager? _content;
    private readonly Dictionary<uint, GpuMeshRecord> _meshCache = new();
    private readonly Dictionary<(uint Id, bool Mips, bool Srgb), GpuTextureRecord> _textureCache = new();
    private RhiBufferHandle _zeroMorphDeltaBuffer;
    private long _residentBytes;
    private long _residentResources;

    internal Dictionary<uint, GpuMeshRecord> MeshCache => _meshCache;
    internal RhiBufferHandle ZeroMorphDeltaBuffer => _zeroMorphDeltaBuffer;
    internal long ResidentBytes => _residentBytes;
    internal long ResidentResources => _residentResources;
    internal GpuResourceUploader(IRhiDevice device, IContentManager? content)
    {
        _device = device;
        _content = content;
    }

    internal void Initialize()
    {
        _zeroMorphDeltaBuffer = _device.CreateBuffer(new RhiBufferDesc(
            16, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
            RhiHeapType.Default, StructureStrideBytes: 16, DebugName: "ZeroMorphDelta"));
        _device.UploadBufferData(_zeroMorphDeltaBuffer, new Vector4[1]);
        _residentBytes += 16;
        _residentResources++;
    }

    internal bool EnsureMeshUploaded(uint id, AibouMesh mesh) => EnsureMeshUploadedCore(id, mesh);
    internal RhiTextureHandle EnsureTextureUploaded(AssetHandle<AibouTexture> handle,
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
        RhiTextureHandle gpuTex = EnsureTextureUploaded(handle, generateMips);
        if (!gpuTex.IsValid || _content is null) return Sprites.SpriteTexture.Invalid;
        if (_content.TryGetTexture(handle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            return new Sprites.SpriteTexture(gpuTex, cpuTex.Width, cpuTex.Height);
        }
        return Sprites.SpriteTexture.Invalid;
    }

    private bool EnsureMeshUploadedCore(uint meshId, AibouMesh mesh)
    {
        uint currentVersion = _content is not null ? _content.GetMeshVersion(new AssetHandle<AibouMesh>(meshId)) : 1u;
        if (currentVersion == 0u) currentVersion = 1u;

        bool hasExisting = _meshCache.TryGetValue(meshId, out var existing);
        if (hasExisting && existing.Uploaded && existing.Version == currentVersion)
            return true;

        uint vertexStride = (uint)Unsafe.SizeOf<AibouVertex>();
        var vb = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Vertices.Length * (int)vertexStride),
            RhiBufferUsage.Vertex | RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            StructureStrideBytes: vertexStride,
            DebugName: $"VB_{mesh.Name}"));
        _device.UploadBufferData<AibouVertex>(vb, mesh.Vertices);

        var ib = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Indices.Length * sizeof(uint)),
            RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"IB_{mesh.Name}"));
        _device.UploadBufferData<uint>(ib, mesh.Indices);

        uint morphTargetCount = (uint)mesh.MorphTargets.Length;
        RhiBufferHandle morphBuffer = _zeroMorphDeltaBuffer;
        if (morphTargetCount > 0 && mesh.Vertices.Length > 0)
        {
            Vector4[] deltas = MorphDeltaBufferBuilder.Pack(mesh);
            morphBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(deltas.Length * Unsafe.SizeOf<Vector4>()),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: 16, DebugName: $"Morph_{mesh.Name}"));
            _device.UploadBufferData(morphBuffer, deltas);
        }
        RhiBufferHandle normalBuffer = _zeroMorphDeltaBuffer;
        if (mesh.Vertices.Length > 0)
        {
            Vector3[] normals = GeometryPreprocessor.ComputeSmoothedNormals(mesh);
            var packedNormals = new Vector4[normals.Length];
            for (int i = 0; i < normals.Length; i++)
                packedNormals[i] = new Vector4(normals[i], 0f);
            normalBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(packedNormals.Length * Unsafe.SizeOf<Vector4>()),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: 16, DebugName: $"OutlineNormals_{mesh.Name}"));
            _device.UploadBufferData(normalBuffer, packedNormals);
        }

        if (hasExisting && existing.Uploaded)
        {
            if (existing.VertexBuffer.IsValid) _device.DestroyBuffer(existing.VertexBuffer);
            if (existing.IndexBuffer.IsValid) _device.DestroyBuffer(existing.IndexBuffer);
            if (existing.MorphDeltaBuffer.IsValid && existing.MorphDeltaBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(existing.MorphDeltaBuffer);
            if (existing.SmoothedNormalBuffer.IsValid && existing.SmoothedNormalBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(existing.SmoothedNormalBuffer);
            _residentBytes -= existing.ResidentBytes;
            _residentResources -= CountMeshBuffers(existing);
        }

        long meshResidentBytes = checked((long)mesh.Vertices.Length * vertexStride +
            (long)mesh.Indices.Length * sizeof(uint) +
            (morphTargetCount > 0 && mesh.Vertices.Length > 0 ? (long)morphTargetCount * mesh.Vertices.Length * 16 : 0) +
            (mesh.Vertices.Length > 0 ? (long)mesh.Vertices.Length * 16 : 0));
        long meshResourceCount = 2 +
            (morphTargetCount > 0 && mesh.Vertices.Length > 0 ? 1 : 0) +
            (mesh.Vertices.Length > 0 ? 1 : 0);
        _residentBytes = checked(_residentBytes + meshResidentBytes);
        _residentResources += meshResourceCount;
        _meshCache[meshId] = new GpuMeshRecord
        {
            VertexBuffer = vb,
            IndexBuffer = ib,
            MorphDeltaBuffer = morphBuffer,
            SmoothedNormalBuffer = normalBuffer,
            MorphTargetCount = morphTargetCount,
            MorphVertexCount = (uint)mesh.Vertices.Length,
            VertexCount = (uint)mesh.Vertices.Length,
            IndexCount = (uint)mesh.Indices.Length,
            Version = currentVersion,
            Uploaded = true,
            ResidentBytes = meshResidentBytes
        };
        return true;
    }

    private RhiTextureHandle EnsureTextureUploadedCore(AssetHandle<AibouTexture> texHandle, bool generateMips = true, bool colorTexture = true)
    {
        if (!texHandle.IsValid || _content is null) return RhiTextureHandle.Invalid;
        if (_content.TryGetTexture(texHandle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            uint currentVersion = _content.GetTextureVersion(texHandle);
            if (currentVersion == 0u) currentVersion = 1u;
            bool mips = generateMips && cpuTex.GenerateMips;
            bool srgb = colorTexture && cpuTex.IsSrgb;
            var cacheKey = (texHandle.Id, mips, srgb);
            bool hasExisting = _textureCache.TryGetValue(cacheKey, out var cached);
            if (hasExisting && cached.Version == currentVersion)
                return cached.Handle;
            uint mipLevels = mips ? (uint)(System.Numerics.BitOperations.Log2(System.Math.Max(cpuTex.Width, cpuTex.Height)) + 1) : 1u;
            RhiTextureHandle gpuTex = _device.CreateTexture(new RhiTextureDesc(
                cpuTex.Width, cpuTex.Height,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
                MipLevels: mipLevels,
                DebugName: cpuTex.Name));
            ReadOnlySpan<byte> pixels = cpuTex.RgbaPixels;
            uint width = cpuTex.Width;
            uint height = cpuTex.Height;
            RetroTexturePolicy retroPolicy = (_content as ContentManager)?.RetroTexturePolicy ?? RetroTexturePolicy.None;
            bool preserveCoverage = mipLevels > 1 && cpuTex.PreserveAlphaCoverage && cpuTex.AlphaCoverageCutoff > 0f &&
                cpuTex.AlphaCoverageCutoff <= 1f && HasNonOpaqueAlpha(pixels);
            float cutoff = cpuTex.AlphaCoverageCutoff * 255f;
            float baseCoverage = preserveCoverage ? AlphaCoverage(pixels, cutoff, 1f) : 0f;
            for (uint mip = 0; mip < mipLevels; mip++)
            {
                _device.UploadTextureMip(gpuTex, pixels, width, height, mip);
                if (mip + 1 == mipLevels) break;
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
                                for (uint dx = 0; dx < 2; dx++)
                                {
                                    uint sx = System.Math.Min(x * 2 + dx, width - 1);
                                    uint sy = System.Math.Min(y * 2 + dy, height - 1);
                                    byte sample = pixels[checked((int)((sy * width + sx) * 4 + (uint)channel))];
                                    sum += srgb && channel < 3 ? SrgbToLinear(sample) : sample;
                                }
                            next[checked((int)((y * nextWidth + x) * 4 + (uint)channel))] =
                                srgb && channel < 3 ? LinearToSrgb(sum * 0.25f) : (byte)((sum + 2f) * 0.25f);
                        }
                    }
                }
                if (preserveCoverage)
                    PreserveMipAlphaCoverage(next, cutoff, baseCoverage);
                if (retroPolicy != RetroTexturePolicy.None)
                    RetroTextureQuantizer.QuantizeRgb555(next, (int)nextWidth,
                        retroPolicy == RetroTexturePolicy.Rgb555Dithered,
                        retroPolicy is RetroTexturePolicy.Rgb555Stp1BitAlpha or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips);
                pixels = next;
                width = nextWidth;
                height = nextHeight;
            }
            if (hasExisting && cached.Handle.IsValid)
            {
                _device.DestroyTexture(cached.Handle);
                _residentBytes -= cached.ResidentBytes;
            }
            long textureResidentBytes = TextureResidentBytes(cpuTex.Width, cpuTex.Height, mipLevels);
            _textureCache[cacheKey] = new GpuTextureRecord(gpuTex, currentVersion, textureResidentBytes);
            _residentBytes = checked(_residentBytes + textureResidentBytes);
            if (!hasExisting) _residentResources++;
            return gpuTex;
        }
        return RhiTextureHandle.Invalid;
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

    private long CountMeshBuffers(in GpuMeshRecord mesh) =>
        2 + (mesh.MorphDeltaBuffer.IsValid && mesh.MorphDeltaBuffer != _zeroMorphDeltaBuffer ? 1 : 0) +
        (mesh.SmoothedNormalBuffer.IsValid && mesh.SmoothedNormalBuffer != _zeroMorphDeltaBuffer ? 1 : 0);

    private static bool HasNonOpaqueAlpha(ReadOnlySpan<byte> pixels)
    {
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) return true;
        return false;
    }

    private static float AlphaCoverage(ReadOnlySpan<byte> pixels, float cutoff, float scale)
    {
        int covered = 0;
        for (int i = 3; i < pixels.Length; i += 4)
            if (System.MathF.Min(255f, pixels[i] * scale) >= cutoff) covered++;
        return (float)covered / (pixels.Length / 4);
    }

    private static void PreserveMipAlphaCoverage(Span<byte> pixels, float cutoff, float target)
    {
        float low = 0.5f;
        float high = 4f;
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (AlphaCoverage(pixels, cutoff, mid) < target) low = mid;
            else high = mid;
        }
        float lowCoverage = AlphaCoverage(pixels, cutoff, low);
        float highCoverage = AlphaCoverage(pixels, cutoff, high);
        float scale = target > 0f && lowCoverage == 0f && highCoverage > 0f ||
            System.MathF.Abs(highCoverage - target) <= System.MathF.Abs(lowCoverage - target) ? high : low;
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = (byte)System.Math.Clamp((int)System.MathF.Round(pixels[i] * scale), 0, 255);
    }

    public void Dispose()
    {
        foreach (var kv in _meshCache)
        {
            _device.DestroyBuffer(kv.Value.VertexBuffer);
            _device.DestroyBuffer(kv.Value.IndexBuffer);
            if (kv.Value.MorphDeltaBuffer.IsValid && kv.Value.MorphDeltaBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(kv.Value.MorphDeltaBuffer);
            if (kv.Value.SmoothedNormalBuffer.IsValid && kv.Value.SmoothedNormalBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(kv.Value.SmoothedNormalBuffer);
        }
        _meshCache.Clear();
        if (_zeroMorphDeltaBuffer.IsValid) _device.DestroyBuffer(_zeroMorphDeltaBuffer);
        foreach (var kv in _textureCache) _device.DestroyTexture(kv.Value.Handle);
        _textureCache.Clear();
        _residentBytes = 0;
        _residentResources = 0;
    }
}
