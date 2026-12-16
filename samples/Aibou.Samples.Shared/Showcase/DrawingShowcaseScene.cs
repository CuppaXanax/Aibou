using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rhi;
using Aibou.Rhi.Materials;
using Aibou.Surfaces;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>Animated renderer-neutral vector artwork presented on a live 3D panel.</summary>
public sealed class DrawingShowcaseScene : IShowcaseScene
{
    private const int SurfaceWidth = 640;
    private const int SurfaceHeight = 400;
    private readonly List<uint> _instances = [];
    private readonly SoftwareDrawingDevice _drawing = new();
    private SoftwareDrawingSurface? _surface;
    private SurfaceGpuUploader? _surfaceUploader;
    private RhiTextureHandle _surfaceTexture;
    private MaterialInstance? _panelMaterial;
    private DrawingDisplayList? _ornament;
    private DrawingPath? _animatedPath;
    private DrawingPathMeasurer? _pathMeasurer;
    private DrawingGlyphRun? _headline;
    private DrawingGlyphRun? _footer;
    private byte[]? _staticPixels;
    private float _time;
    private bool _initialized;

    private const int StrokeBandX = 20;
    private const int StrokeBandY = 85;
    private const int StrokeBandWidth = 600;
    private const int StrokeBandHeight = 188;

    public string Id => "drawing-showcase";
    public string DisplayName => "2D Drawing on 3D";
    public int ActiveEntityCount => _instances.Count;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx);
        _time = 0;
        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.0f;
        scene.BloomIntensity = 0.18f;
        scene.Sky.IblIntensity = 0.55f;
        scene.SunLight.CastsShadows = false;
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.4f, -0.75f, -0.5f));
        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;

        _surface = new SoftwareDrawingSurface(_drawing, new SurfaceId(607), "DrawingShowcase", SurfaceWidth, SurfaceHeight);
        _surfaceUploader = new SurfaceGpuUploader(ctx.Renderer.RhiDevice);
        _surface.Render(DrawStaticArtwork);
        _surfaceTexture = _surfaceUploader.Sync(_surface);
        _staticPixels = _surface.ReadRgba8Pixels().ToArray();
        _panelMaterial!.SetTexture(MaterialTextureSlot.BaseColor, _surfaceTexture,
            ctx.Renderer.RhiDevice.GetBindlessIndex(_surfaceTexture).Index);

        var screen = ctx.Content.RegisterMesh(CreatePanelMesh());
        var stand = ctx.Content.RegisterMesh(ShowcaseMeshFactory.CreateCylinderMesh("DrawingShowcaseStand", 0.16f, 1.0f));
        var baseMesh = ctx.Content.RegisterMesh(ShowcaseMeshFactory.CreateCylinderMesh("DrawingShowcaseBase", 0.9f, 0.16f));
        var standMat = ctx.Content.RegisterMaterial(new AibouMaterial
        {
            Name = "DrawingShowcaseMetal",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.10f, 0.14f, 0.22f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.78f, [MaterialParameterNames.Roughness] = 0.24f }
        });
        var screenWorld = Matrix4x4.CreateTranslation(0, 2.25f, 0);
        var standWorld = Matrix4x4.CreateTranslation(0, 0.78f, 0);
        var baseWorld = Matrix4x4.CreateTranslation(0, 0.16f, 0);
        _instances.Add(scene.AddInstance(screen, _panelMaterialHandle, in screenWorld));
        _instances.Add(scene.AddInstance(stand, standMat, in standWorld));
        _instances.Add(scene.AddInstance(baseMesh, standMat, in baseWorld));
        ctx.SetCameraPreset(new Vector3(0, 1.8f, 0), yaw: 0.35f, pitch: 0.18f, distance: 7.8f);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (ctx.Paused)
        {
            return;
        }

        _time += dt;
        if (_surface is null || _surfaceUploader is null)
        {
            return;
        }

        RestoreStrokeBand();
        _surface.MarkDirty(new SurfaceDirtyRect(StrokeBandX, StrokeBandY, StrokeBandWidth, StrokeBandHeight));
        _surface.Invalidate();
        _surface.Render(DrawAnimatedStroke);
        _surfaceUploader.Sync(_surface);
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx) => _time += 0.45f;

    public void Exit(ShowcaseContext ctx)
    {
        foreach (uint instance in _instances)
        {
            ctx.Renderer.Scene.RemoveInstance(instance);
        }

        _instances.Clear();
        _surface?.Dispose();
        _surface = null;
        _surfaceUploader?.Dispose();
        _surfaceUploader = null;
        _staticPixels = null;
        _surfaceTexture = default;
        ctx.Renderer.Scene.PointLightCount = 0;
        ctx.Renderer.Scene.SpotLightCount = 0;
    }

    private AssetHandle<AibouMaterial> _panelMaterialHandle;

    private void EnsureAssets(ShowcaseContext ctx)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        _animatedPath = new DrawingPathBuilder()
            .MoveTo(new Vector2(30, 230))
            .CubicTo(new Vector2(130, 75), new Vector2(210, 350), new Vector2(310, 190))
            .CubicTo(new Vector2(405, 35), new Vector2(480, 330), new Vector2(610, 125))
            .Build();
        _pathMeasurer = new DrawingPathMeasurer(_animatedPath, 0.75f);

        DrawingPath flower = new DrawingPathBuilder()
            .MoveTo(new Vector2(0, -42))
            .CubicTo(new Vector2(15, -20), new Vector2(38, -22), new Vector2(42, 0))
            .CubicTo(new Vector2(18, 8), new Vector2(16, 30), new Vector2(0, 42))
            .CubicTo(new Vector2(-14, 22), new Vector2(-38, 20), new Vector2(-42, 0))
            .CubicTo(new Vector2(-18, -8), new Vector2(-16, -30), new Vector2(0, -42))
            .Close().Build();
        _ornament = new DrawingDisplayListBuilder()
            .Save().Translate(540, 78).Rotate(0.18f)
            .FillPath(flower, DrawingBrush.RadialGradient(Vector2.Zero, 48,
            [
                new DrawingGradientStop(0, new DrawingColor(0.95f, 0.92f, 1f, 1f)),
                new DrawingGradientStop(1, new DrawingColor(0.24f, 0.52f, 1f, 0.08f))
            ]))
            .Restore().Build();

        VectorBuiltinFontFace font = new();
        _headline = new BasicDrawingTextShaper().Shape("AIBOU DRAWING 2D",
            new DrawingTextStyle(font, 30, new DrawingColor(0.88f, 0.96f, 1f))
            { LetterSpacing = 1.5f });
        _footer = new BasicDrawingTextShaper().Shape(
            "BEZIER  /  GRADIENT  /  DISPLAY LIST  /  LIVE GPU UPLOAD",
            new DrawingTextStyle(font, 11, DrawingColor.White) { LetterSpacing = 1.3f });

        var panelMat = new AibouMaterial
        {
            Name = "DrawingShowcasePanel",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = Vector4.One,
                [MaterialParameterNames.Emissive] = new Vector4(0.12f, 0.18f, 0.3f, 1f)
            }
        };
        _panelMaterialHandle = ctx.Content.RegisterMaterial(panelMat);
        _panelMaterial = ctx.Renderer.Materials?.Resolve(_panelMaterialHandle, panelMat)
            ?? throw new InvalidOperationException("The Drawing showcase requires the renderer's material registry.");
    }

    private void DrawStaticArtwork(IDrawingCanvas canvas)
    {
        canvas.Clear(new DrawingColor(0.025f, 0.04f, 0.085f));
        canvas.FillRect(new DrawingRect(0, 0, SurfaceWidth, SurfaceHeight),
            DrawingBrush.LinearGradient(new Vector2(0, 0), new Vector2(0, SurfaceHeight),
            [
                new DrawingGradientStop(0, new DrawingColor(0.06f, 0.12f, 0.25f)),
                new DrawingGradientStop(1, new DrawingColor(0.015f, 0.025f, 0.065f))
            ]));

        canvas.Save();
        canvas.ClipRect(new DrawingRect(16, 16, SurfaceWidth - 32, SurfaceHeight - 32));
        canvas.PushLayer(new DrawingLayerDesc(0.72f, DrawingBlendMode.Additive));
        for (int i = 0; i < 5; i++)
        {
            float y = 92 + i * 44;
            canvas.DrawLine(new Vector2(22, y), new Vector2(618, y),
                DrawingBrush.Solid(new DrawingColor(0.12f, 0.55f, 0.95f, 0.20f)),
                new DrawingStrokeStyle(1));
        }
        canvas.PopLayer();
        canvas.Restore();

        canvas.DrawDisplayList(_ornament!);
        canvas.FillEllipse(new DrawingEllipse(new Vector2(62, 322), 11, 11),
            DrawingBrush.RadialGradient(new Vector2(58, 318), 18,
            [
                new DrawingGradientStop(0, new DrawingColor(0.55f, 1f, 0.83f)),
                new DrawingGradientStop(1, new DrawingColor(0.1f, 0.5f, 0.85f, 0.1f))
            ]));
        canvas.DrawGlyphRun(_headline!, new Vector2(94, 313),
            DrawingBrush.Solid(new DrawingColor(0.89f, 0.95f, 1f)));
        canvas.DrawLine(new Vector2(94, 340), new Vector2(520, 340),
            DrawingBrush.Solid(new DrawingColor(0.3f, 0.67f, 1f, 0.75f)),
            new DrawingStrokeStyle(2));
        canvas.DrawGlyphRun(_footer!,
            new Vector2(95, 366), DrawingBrush.Solid(new DrawingColor(0.49f, 0.66f, 0.84f)));
    }

    private void RestoreStrokeBand()
    {
        byte[] staticPixels = _staticPixels!;
        Span<byte> pixels = _surface!.WriteRgba8Pixels();
        int stride = SurfaceWidth * 4;
        int rowLength = StrokeBandWidth * 4;
        for (int y = StrokeBandY; y < StrokeBandY + StrokeBandHeight; y++)
        {
            int offset = y * stride + StrokeBandX * 4;
            staticPixels.AsSpan(offset, rowLength).CopyTo(pixels.Slice(offset, rowLength));
        }
    }

    private void DrawAnimatedStroke(IDrawingCanvas canvas)
    {
        float progress = 0.08f + (0.5f + 0.5f * MathF.Sin(_time * 1.25f)) * 0.84f;
        DrawingPath trim = _pathMeasurer!.Trim(0, _pathMeasurer.TotalLength * progress);
        canvas.Opacity = 0.94f;
        canvas.ClipRect(new DrawingRect(StrokeBandX, StrokeBandY, StrokeBandWidth, StrokeBandHeight));
        canvas.StrokePath(trim,
            DrawingBrush.LinearGradient(new Vector2(25, 190), new Vector2(610, 130),
            [
                new DrawingGradientStop(0, new DrawingColor(0.15f, 0.8f, 1f)),
                new DrawingGradientStop(0.52f, new DrawingColor(0.65f, 0.42f, 1f)),
                new DrawingGradientStop(1, new DrawingColor(1f, 0.37f, 0.72f))
            ]),
            new DrawingStrokeStyle(7, DrawingLineCap.Round, DrawingLineJoin.Bevel));
    }

    private static AibouMesh CreatePanelMesh()
    {
        const float halfWidth = 1.9f;
        const float halfHeight = 1.18f;
        AibouVertex[] vertices =
        [
            new() { Position = new(-halfWidth, -halfHeight, 0), Normal = Vector3.UnitZ, TexCoord = new(0, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(halfWidth, -halfHeight, 0), Normal = Vector3.UnitZ, TexCoord = new(1, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(halfWidth, halfHeight, 0), Normal = Vector3.UnitZ, TexCoord = new(1, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One },
            new() { Position = new(-halfWidth, halfHeight, 0), Normal = Vector3.UnitZ, TexCoord = new(0, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One }
        ];
        return GeometryPreprocessor.BuildLodsAndMeshlets("DrawingShowcasePanel", vertices, [0, 1, 2, 0, 2, 3]);
    }
}
