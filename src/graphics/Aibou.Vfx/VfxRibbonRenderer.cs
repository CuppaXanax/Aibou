using System.Numerics;
using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>Uploads camera-facing trail geometry and draws it with a generated pure-C# ribbon shader.</summary>
public sealed class VfxRibbonRenderer : IDisposable
{
    private readonly IRhiDevice _device;
    private readonly RibbonVertex[] _vertices;
    private readonly uint[] _indices;
    private RhiBufferHandle _vertexBuffer;
    private RhiBufferHandle _indexBuffer;
    private RhiTextureHandle _whiteTexture;

    /// <summary>Creates reusable GPU storage for the given maximum trail point count.</summary>
    public VfxRibbonRenderer(IRhiDevice device, int maxPoints)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 2);
        _device = device;
        _vertices = new RibbonVertex[checked(maxPoints * 2)];
        _indices = new uint[checked((maxPoints - 1) * 6)];
        RhiBufferUsage usage = RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst;
        _vertexBuffer = device.CreateBuffer(new RhiBufferDesc((ulong)_vertices.Length * 48UL, usage,
            RhiHeapType.Upload, 48, "VfxRibbonVertices"));
        try
        {
            _indexBuffer = device.CreateBuffer(new RhiBufferDesc((ulong)_indices.Length * sizeof(uint), usage,
                RhiHeapType.Upload, sizeof(uint), "VfxRibbonIndices"));
            _whiteTexture = device.CreateTexture(new RhiTextureDesc(1, 1, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: "VfxRibbonWhite"));
            device.UploadTexture2D(_whiteTexture, [255, 255, 255, 255], 1, 1);
        }
        catch
        {
            if (_whiteTexture.IsValid)
            {
                device.DestroyTexture(_whiteTexture);
                _whiteTexture = default;
            }
            if (_indexBuffer.IsValid)
            {
                device.DestroyBuffer(_indexBuffer);
                _indexBuffer = default;
            }
            if (_vertexBuffer.IsValid)
            {
                device.DestroyBuffer(_vertexBuffer);
            }
            _vertexBuffer = default;
            throw;
        }
    }

    /// <summary>Maximum number of points uploaded by this renderer.</summary>
    public int MaxPoints => _vertices.Length / 2;

    /// <summary>Builds and draws the active trail; returns false when fewer than two points are available.</summary>
    public bool Draw(IRhiCommandList commands, RibbonTrail trail, RhiPipelineHandle pipeline,
        in Matrix4x4 viewProjection, Vector3 cameraPosition, VfxSceneLighting sceneLighting,
        int segmentStep = 1, RhiTextureHandle texture = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(trail);
        ObjectDisposedException.ThrowIf(!_vertexBuffer.IsValid || !_indexBuffer.IsValid, this);
        trail.BuildMesh(cameraPosition, _vertices, _indices, out int vertexCount, out int indexCount, segmentStep);
        if (indexCount == 0)
        {
            return false;
        }

        _device.UploadBufferData(_vertexBuffer, _vertices.AsSpan(0, vertexCount));
        _device.UploadBufferData(_indexBuffer, _indices.AsSpan(0, indexCount));
        ref readonly Matrix4x4 m = ref viewProjection;
        var camera = new VfxRibbonShader.Camera
        {
            X = new Float4(m.M11, m.M21, m.M31, m.M41),
            Y = new Float4(m.M12, m.M22, m.M32, m.M42),
            Z = new Float4(m.M13, m.M23, m.M33, m.M43),
            W = new Float4(m.M14, m.M24, m.M34, m.M44)
        };
        commands.SetPipeline(pipeline);
        VfxRibbonShader.Bindings.SetView(commands, in camera);
        VfxRibbonShader.Bindings.SetVertices(commands, _vertexBuffer);
        VfxRibbonShader.Bindings.SetIndices(commands, _indexBuffer);
        VfxSceneLighting scene = sceneLighting;
        var lighting = new VfxRibbonShader.Lighting
        {
            SunDirection = Pack(scene.SunDirection),
            SunColor = Pack(scene.SunColor),
            Ambient = Pack(scene.Ambient),
            TextureEnabled = texture.IsValid ? 1u : 0u
        };
        VfxRibbonShader.Bindings.SetLights(commands, in lighting);
        commands.SetShaderTexture(0, 4, texture.IsValid ? texture : _whiteTexture);
        commands.SetShaderSampler(0, 5, RhiBindingSamplerType.Filtering);
        commands.DrawInstanced((uint)indexCount);
        return true;
    }

    private static Float4 Pack(Vector3 value) => new(new Float3(value.X, value.Y, value.Z), 0f);

    /// <summary>Releases the vertex and index storage after recorded GPU use completes.</summary>
    public void Dispose()
    {
        if (_vertexBuffer.IsValid)
        {
            _device.DestroyBuffer(_vertexBuffer);
            _vertexBuffer = default;
        }
        if (_indexBuffer.IsValid)
        {
            _device.DestroyBuffer(_indexBuffer);
            _indexBuffer = default;
        }
        if (_whiteTexture.IsValid)
        {
            _device.DestroyTexture(_whiteTexture);
            _whiteTexture = default;
        }
    }
}
