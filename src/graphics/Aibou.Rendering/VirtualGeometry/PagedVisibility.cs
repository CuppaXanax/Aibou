using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.VirtualGeometry;

internal sealed class PagedVisibility : IDisposable
{
    private const int RootWords = 20;
    private const int RgbaBytes = 4;
    private readonly IRHIDevice _device;
    private readonly VirtualGeometryMesh _mesh;
    private readonly VirtualGeometryPagePool _pool;
    private readonly RHIBufferHandle[] _buffers = new RHIBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly Vector4[] _packed;
    private readonly int[] _uploadedPages;
    private readonly Vector4[] _uploadedBaseColors;
    private readonly int _cornersPerPage;
    private readonly RHIPipelineHandle _raster;
    private readonly byte[] _resolveVertexShader;
    private readonly byte[] _resolvePixelShader;
    private RHIPipelineHandle _resolve;

    internal long GeometryBufferBytes => (long)_packed.Length * 16 * _pool.MaxResidentPages * _buffers.Length;
    internal int UploadedBytes { get; private set; }
    internal int SubmittedTriangles { get; private set; }

    internal PagedVisibility(IRHIDevice device, IShaderCompiler compiler, VirtualGeometryMesh mesh, VirtualGeometryPagePool pool)
    {
        _device = device;
        _mesh = mesh;
        _pool = pool;
        _cornersPerPage = checked((int)(pool.PageTable.Pages.Max(p => p.IndexByteCount) / sizeof(uint)));
        long corners = (long)_cornersPerPage * pool.MaxResidentPages;
        if (corners is <= 0 or > 3 * 4194303)
        {
            throw new ArgumentOutOfRangeException(nameof(pool), "The visibility payload supports 1 to 4194303 triangles.");
        }
        _packed = new Vector4[_cornersPerPage * 2];
        _uploadedPages = new int[pool.MaxResidentPages * _buffers.Length];
        Array.Fill(_uploadedPages, -1);
        _uploadedBaseColors = new Vector4[_uploadedPages.Length];
        Array.Fill(_uploadedBaseColors, new Vector4(float.NaN));
        var module = PagedVisibilityShader.Module;
        var vs = module.CompileShader(device, compiler, PagedVisibilityShader.Entries.PageVS);
        var ps = module.CompileShader(device, compiler, PagedVisibilityShader.Entries.PagePS);
        var resolveVs = module.CompileShader(device, compiler, PagedVisibilityShader.Entries.ShadeVS);
        var resolvePs = module.CompileShader(device, compiler, PagedVisibilityShader.Entries.ShadePS);
        _resolveVertexShader = resolveVs.Bytecode;
        _resolvePixelShader = resolvePs.Bytecode;
        try
        {
            _raster = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs.Bytecode, PixelShaderBytecode = ps.Bytecode,
                VertexEntryPoint = "PageVS", PixelEntryPoint = "PagePS",
                ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
                DepthTargetFormat = RHIFormat.D32_Float, DepthMode = RHIDepthMode.ReadWriteLessEqual,
                BindingModel = RHIBindingModel.Post, CullMode = RHICullMode.None
            });
            _resolve = CreateResolvePipeline();
            for (int i = 0; i < _buffers.Length; i++)
            {
                _buffers[i] = device.CreateBuffer(new RHIBufferDesc((ulong)corners * 32,
                    RHIBufferUsage.ShaderResource, RHIHeapType.Upload, 16, "ResidentGeometry"));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void RebuildOutputPipeline()
    {
        RHIPipelineHandle oldResolve = _resolve;
        _resolve = CreateResolvePipeline();
        if (oldResolve.IsValid)
        {
            _device.DestroyPipeline(oldResolve);
        }
    }

    private RHIPipelineHandle CreateResolvePipeline() =>
        _device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = _resolveVertexShader,
            PixelShaderBytecode = _resolvePixelShader,
            VertexEntryPoint = "ShadeVS",
            PixelEntryPoint = "ShadePS",
            ColorTargetFormats = [_device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            BindingModel = RHIBindingModel.Post,
            CullMode = RHICullMode.None
        });

    internal void Draw(RenderGraphContext ctx, VirtualizedGeometryPass pass, RHITextureHandle visibility,
        RHITextureHandle depth, RHITextureHandle output, uint width, uint height)
    {
        CameraState camera = ctx.Scene.Camera;
        var origin = ctx.Scene.Origin;
        var anchor = pass.MeshOrigin;
        camera.ShiftOrigin(new Vector3((float)(origin.X - anchor.X), (float)(origin.Y - anchor.Y), (float)(origin.Z - anchor.Z)));
        var frustum = FrustumPlanes.FromViewProjection(camera.ViewProjectionMatrix);
        _pool.UpdateStreaming(camera.Position, pass.ErrorThreshold, MathF.Abs(camera.ProjectionMatrix.M22) * height * 0.5f,
            camera.ProjectionType == CameraProjectionType.Orthographic, frustum);
        pass.TextureCache?.UpdateStreaming();
        pass.ShadowCache?.Update();
        int frame = (int)(ctx.FrameIndex % (ulong)_buffers.Length);
        var buffer = _buffers[frame];
        UploadPages(pass, frame);
        _pool.MarkUploaded();

        Span<uint> constants = stackalloc uint[RootWords];
        Matrix4x4 matrix = Matrix4x4.Transpose(camera.ViewProjectionMatrix);
        MemoryMarshal.Write(MemoryMarshal.AsBytes(constants), in matrix);
        constants[16] = _device.GetBindlessIndex(buffer).Index;
        constants[17] = _device.GetBindlessIndex(visibility).Index;
        constants[18] = pass.VisualizationMode;
        var cmd = ctx.CommandList;
        Span<RHIResourceBarrier> barrier = stackalloc RHIResourceBarrier[1];
        barrier[0] = RHIResourceBarrier.Transition(visibility, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        cmd.ResourceBarrier(barrier);
        cmd.SetRenderTargets([visibility], depth);
        cmd.ClearDepthStencil(depth, 1f, 0);
        cmd.ClearRenderTarget(visibility, new Color4(0, 0, 0, 0));
        cmd.SetViewport(new RHIViewport(0, 0, width, height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(_raster);
        DrawVisible(cmd, frustum, constants);
        barrier[0] = RHIResourceBarrier.Transition(visibility, RHIResourceState.RenderTarget, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(barrier);
        cmd.SetRenderTargets([output]);
        cmd.SetPipeline(_resolve);
        constants[19] = (uint)(_cornersPerPage * _pool.MaxResidentPages / 3);
        cmd.SetRootConstants(0, constants);
        cmd.DrawInstanced(3);
    }

    private void DrawVisible(IRHICommandList cmd, in FrustumPlanes frustum, Span<uint> constants)
    {
        SubmittedTriangles = 0;
        foreach (var page in _pool.PageTable.Pages)
        {
            int slot = _pool.Slot(page.PageId);
            if (slot < 0)
            {
                continue;
            }
            uint cursor = (uint)(slot * _cornersPerPage);
            uint run = 0;
            for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
            {
                ref readonly var cluster = ref _mesh.Clusters[i];
                if (_pool.IsClusterSelected(i) && frustum.IntersectsSphere(cluster.BoundsCenter, cluster.BoundsRadius))
                {
                    run += cluster.TriangleCount * 3;
                    SubmittedTriangles += (int)cluster.TriangleCount;
                }
                else if (run != 0)
                {
                    DrawRun(cmd, constants, cursor - run, run);
                    run = 0;
                }
                cursor += cluster.TriangleCount * 3;
            }
            if (run != 0)
            {
                DrawRun(cmd, constants, cursor - run, run);
            }
        }
    }

    private static void DrawRun(IRHICommandList cmd, Span<uint> constants, uint first, uint count)
    {
        // Shader vertex IDs are not consistently relative to the first vertex across targets.
        constants[19] = first;
        cmd.SetRootConstants(0, constants);
        cmd.DrawInstanced(count);
    }

    private void UploadPages(VirtualizedGeometryPass pass, int frame)
    {
        Span<Vector2> uv = stackalloc Vector2[1];
        Span<byte> rgba = stackalloc byte[RgbaBytes];
        UploadedBytes = 0;
        foreach (var page in _pool.PageTable.Pages)
        {
            int slot = _pool.Slot(page.PageId);
            if (slot < 0)
            {
                continue;
            }
            int index = frame * _pool.MaxResidentPages + slot;
            bool tintChanged = _uploadedBaseColors[index] != pass.BaseColor;
            bool dynamic = _pool.HasSelectedClusterInPage(page) &&
                (pass.TextureCache is not null || pass.ShadowCache is not null || pass.DebugClusterColors || tintChanged);
            if (!dynamic && _uploadedPages[index] == page.PageId)
            {
                continue;
            }
            int count = 0;
            for (uint i = page.FirstCluster; i < page.FirstCluster + page.ClusterCount; i++)
            {
                ref readonly var cluster = ref _mesh.Clusters[i];
                bool clusterDynamic = dynamic && _pool.IsClusterSelected(i);
                for (uint j = 0; j < cluster.TriangleCount * 3; j++)
                {
                    ref readonly var vertex = ref _mesh.Vertices[_mesh.Indices[cluster.IndexOffset + j]];
                    Vector4 color = ResolveVertexColor(vertex.Color);
                    if (clusterDynamic && pass.DebugClusterColors)
                    {
                        color = new Vector4(
                            ((i + 1) * 2654435761u & 255) / 255f,
                            ((i + 1) * 2654435761u >> 8 & 255) / 255f,
                            ((i + 1) * 2654435761u >> 16 & 255) / 255f,
                            1f);
                    }
                    else
                    {
                        color *= pass.BaseColor;
                        if (clusterDynamic && pass.TextureCache is { } cache)
                        {
                            uv[0] = vertex.TexCoord;
                            cache.SampleClusterUvsToRgba8(uv, rgba,
                                Math.Min(cache.MipCount - 1, (int)cluster.LodLevel));
                            color *= new Vector4(rgba[0], rgba[1], rgba[2], byte.MaxValue) / byte.MaxValue;
                        }
                    }
                    float light = clusterDynamic && pass.ShadowCache?.GetVisibility(vertex.Position).IsVisible == false ? 0 : 1;
                    _packed[count++] = new Vector4(vertex.Position, light);
                    uint tint = (uint)(ToUnorm8(color.X) | ToUnorm8(color.Y) << 8 | ToUnorm8(color.Z) << 16);
                    _packed[count++] = new Vector4(vertex.Normal, tint);
                }
            }
            _device.UploadBufferData<Vector4>(_buffers[frame], _packed.AsSpan(0, count), (ulong)slot * (ulong)_cornersPerPage * 32);
            _uploadedPages[index] = dynamic ? -1 : (int)page.PageId;
            _uploadedBaseColors[index] = pass.BaseColor;
            UploadedBytes += count * 16;
        }
    }

    private static uint ToUnorm8(float value) =>
        (uint)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0f, 1f) * byte.MaxValue), 0, byte.MaxValue);

    private static Vector4 ResolveVertexColor(Vector4 color) => color == Vector4.Zero ? Vector4.One : color;

    public void Dispose()
    {
        foreach (var buffer in _buffers)
        {
            if (buffer.IsValid)
            {
                _device.DestroyBuffer(buffer);
            }
        }
        if (_raster.IsValid)
        {
            _device.DestroyPipeline(_raster);
        }
        if (_resolve.IsValid)
        {
            _device.DestroyPipeline(_resolve);
        }
    }
}
