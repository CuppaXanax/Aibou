using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace Aibou.Rendering.Dynamic;

/// <summary>One view's dynamic lighting, world-space probe cache and screen history. Output is scene-linear RGB.</summary>
public sealed class DynamicLightingRenderer : IDisposable
{
    private readonly int _lightSamples;
    private readonly RadianceProbeCache _probes;
    private readonly HybridReflections _reflections;
    private readonly DynamicHistory _history;
    private readonly Vector3[] _pixels;
    private readonly Vector3[] _indirect;
    private readonly Vector3[] _shaded;
    private readonly RayHit[] _hits;
    private readonly Vector4[] _packed;
    private DynamicWorld? _world;
    private Vector3 _snapshotOffset;
    private ulong _revision;
    private ulong _frame;
    private bool _disposed;

    /// <summary>Allocates reusable ray, lighting and reconstruction storage for one view.</summary>
    public DynamicLightingRenderer(int width, int height, int lightSamples = 8, int probeRays = 16,
        int probeCapacity = 4096, float probeSpacing = 0.2f, int historyFrames = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lightSamples);
        Width = width;
        Height = height;
        _lightSamples = lightSamples;
        int count = checked(width * height);
        _packed = new Vector4[checked(count * 2)];
        _pixels = new Vector3[count];
        _indirect = new Vector3[count];
        _shaded = new Vector3[count];
        _hits = new RayHit[count];
        _probes = new RadianceProbeCache(probeCapacity, probeSpacing, probeRays);
        _reflections = new HybridReflections(width, height);
        _history = new DynamicHistory(width, height, historyFrames);
    }

    /// <summary>Lighting grid width in pixels.</summary>
    public int Width { get; }
    /// <summary>Lighting grid height in pixels.</summary>
    public int Height { get; }
    /// <summary>Resolved scene-linear RGB, top row first. Overwritten on the next render.</summary>
    public ReadOnlySpan<Vector3> Pixels => _pixels;
    /// <summary>Diffuse probe contribution before reflection, transmission and screen history.</summary>
    public ReadOnlySpan<Vector3> Indirect => _indirect;
    /// <summary>Probes created or refined last frame.</summary>
    public int ProbeUpdates { get; private set; }
    /// <summary>Visible surface probe reuses last frame, including refinements.</summary>
    public int ProbeHits { get; private set; }
    /// <summary>Valid reprojections last frame, before reactive weighting.</summary>
    public int HistoryAccepted => _history.Accepted;
    /// <summary>Surface pixels without a valid reprojection last frame.</summary>
    public int HistoryRejected => _history.Rejected;
    /// <summary>Reflections resolved from the current screen last frame.</summary>
    public int ScreenHits => _reflections.ScreenHits;
    /// <summary>Non-planar reflections resolved by scene traversal last frame.</summary>
    public int TracedHits => _reflections.TracedHits;
    /// <summary>Planar rays that intersected scene geometry last frame.</summary>
    public int PlanarHits => _reflections.PlanarHits;
    /// <summary>Reflections that fell back to the environment last frame.</summary>
    public int ReflectionMisses => _reflections.Misses;
    internal ReadOnlySpan<Vector4> Packed => _packed;

    /// <summary>Publishes a new geometry/light revision. Call on edits, not on camera motion.</summary>
    public void SetScene(PathScene scene, PointLight[]? points = null, SpotLight[]? spots = null,
        DynamicSurface[]? surfaces = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var next = new DynamicWorld(scene, points ?? [], spots ?? [], surfaces);
        _world?.Dispose();
        _world = next;
        _snapshotOffset = Vector3.Zero;
        _revision++;
    }

    // Keep the immutable ray scene and its probes in the coordinates used at extraction.
    internal void ShiftOrigin(Vector3 localShiftDelta) => _snapshotOffset -= localShiftDelta;

    /// <summary>Traces a pinhole view. A cut discards screen history without flushing world probes.</summary>
    public void Render(CameraState camera, bool cut = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var world = _world ?? throw new InvalidOperationException("SetScene is required before rendering dynamic lighting.");
        camera.ShiftOrigin(_snapshotOffset);
        camera.ViewportWidth = (uint)Width;
        camera.ViewportHeight = (uint)Height;
        var rays = new PathCamera(camera).Prepare(Width, Height);
        Vector3 forward = Vector3.Normalize(camera.Target - camera.Position);
        int priorHits = _probes.Hits;
        int priorUpdates = _probes.Updates;
        _probes.BeginFrame(_revision, ++_frame);
        _history.BeginFrame(camera, _revision, cut);
        _reflections.BeginFrame(camera);
        uint frameSeed = unchecked((uint)_frame * 0x9E3779B9u);
        for (int i = 0; i < _hits.Length; i++)
        {
            var ray = rays.Generate(i % Width, i / Width, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f);
            if (!world.Rays.Trace(ray, out RayHit hit))
            {
                _hits[i] = default;
                _shaded[i] = _pixels[i] = world.Scene.Environment;
                _indirect[i] = default;
                _packed[2 * i] = _packed[2 * i + 1] = default;
                continue;
            }
            _hits[i] = hit;
            PathMaterial material = world.Material(hit);
            DynamicSurface surface = world.Surface(hit.MaterialId);
            _indirect[i] = material.Metallic == 1f ? Vector3.Zero : _probes.Gather(world, hit);
            _shaded[i] = material.Emission + _indirect[i] + world.Lights.Direct(world.Rays, hit,
                -ray.Direction, frameSeed ^ (uint)i, _lightSamples, ReflectionWeight(surface, material));
        }

        // Screen reflections must see a complete, immutable first pass, never the previous scanline's reflections.
        for (int i = 0; i < _hits.Length; i++)
        {
            ref readonly RayHit hit = ref _hits[i];
            if (hit.Distance <= 0f)
            {
                continue;
            }
            Vector3 view = camera.ProjectionType == CameraProjectionType.Orthographic
                ? -forward : Vector3.Normalize(camera.Position - hit.Position);
            DynamicSurface surface = world.Surface(hit.MaterialId);
            PathMaterial material = world.Material(hit);
            Vector3 color = _shaded[i];
            uint seed = frameSeed ^ (uint)i ^ 0xA511E9B3u;
            bool transparent = surface.Opacity < 1f;
            float gloss = ReflectionWeight(surface, material);
            float reactivity = 0f;
            if (transparent)
            {
                color = DynamicTransmission.Resolve(world, hit, view, color, seed, 8);
                reactivity = 1f;
            }
            else if (gloss > 0f)
            {
                Vector3 incident = _reflections.Sample(world, hit, view, _hits, _shaded, seed, surface.Planar);
                Vector3 albedo = material.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z);
                Vector3 f0 = Vector3.Lerp(new Vector3(0.04f), albedo, material.Metallic);
                float grazing = MathF.Pow(1f - Math.Clamp(MathF.Abs(Vector3.Dot(hit.Normal, view)), 0f, 1f), 5f);
                color += incident * Vector3.Lerp(f0, Vector3.One, grazing) * gloss;
                reactivity = gloss;
            }

            _pixels[i] = _history.Resolve(i, hit, color, reactivity);
            _packed[2 * i] = new Vector4(_pixels[i], Vector3.Dot(hit.Position - camera.Position, forward));
            _packed[2 * i + 1] = new Vector4(hit.Normal, transparent ? 2f : 1f);
        }
        _history.EndFrame();
        ProbeHits = _probes.Hits - priorHits;
        ProbeUpdates = _probes.Updates - priorUpdates;
    }

    private static float ReflectionWeight(DynamicSurface surface, PathMaterial material)
    {
        if (surface.Opacity < 1f)
        {
            return 0f;
        }
        if (surface.Planar)
        {
            return 1f;
        }
        return material.Metallic > 0f || material.Roughness < 0.4f ? 1f - material.Roughness : 0f;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _world?.Dispose();
        _world = null;
        _disposed = true;
    }
}
