using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.RHI;

namespace Aibou.Rendering.Reference;

/// <summary>Progressive, single-owner reference renderer. GPU sampling runs between device frames.</summary>
public sealed class PathTracer : IDisposable
{
    private readonly PathCamera.Prepared _camera;
    private readonly int _width;
    private readonly int _height;
    private readonly int _maxBounces;
    private readonly uint _seed;
    private readonly CpuPathIntegrator? _cpu;
    private readonly GpuPathIntegrator? _gpu;
    private readonly RaySegment[] _rays;
    private readonly uint[] _seeds;
    private readonly Vector3[] _samples;
    private readonly PathLayers[] _aovSamples;
    private bool _disposed;

    /// <summary>Creates a CPU reference renderer with no graphics device dependency.</summary>
    public PathTracer(PathScene scene, PathCamera camera, int width, int height, int maxBounces = 4, uint seed = 1)
        : this(scene, camera, width, height, maxBounces, seed, null, null)
    {
    }

    /// <summary>Requires native inline ray queries. Compilation and missing archive errors never fall back.</summary>
    public PathTracer(IRHIDevice device, IShaderCompiler compiler, PathScene scene, PathCamera camera,
        int width, int height, int maxBounces = 4, uint seed = 1)
        : this(scene, camera, width, height, maxBounces, seed,
            device ?? throw new ArgumentNullException(nameof(device)),
            compiler ?? throw new ArgumentNullException(nameof(compiler)))
    {
    }

    private PathTracer(PathScene scene, PathCamera camera, int width, int height, int maxBounces, uint seed,
        IRHIDevice? device, IShaderCompiler? compiler)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBounces, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBounces, 64);
        int count = PathFilm.ValidateDimensions(width, height);
        _camera = camera.Prepare(width, height);
        _width = width;
        _height = height;
        _maxBounces = maxBounces;
        _seed = seed;
        var hash = new PathFingerprint();
        hash.Add(2u); // Transport revision: bump when sampling or shading changes.
        hash.Add(scene.Fingerprint);
        hash.Add(camera.Fingerprint());
        hash.Add((uint)width);
        hash.Add((uint)height);
        hash.Add((uint)maxBounces);
        hash.Add(seed);
        hash.Add(device is null ? 0u : 1u);
        Fingerprint = hash.Value;

        if (device is null)
        {
            _rays = [];
            _seeds = [];
            _samples = [];
            _aovSamples = [];
            _cpu = new CpuPathIntegrator(scene);
            return;
        }

        var caps = device.Capabilities;
        if (!caps.SupportsRayTracing || device is not IRHIRayTracingCapability || caps.BindlessTier < 1 ||
            caps.ShaderModelMajor < 6 || (caps.ShaderModelMajor == 6 && caps.ShaderModelMinor < 6))
        {
            throw new NotSupportedException($"{device.BackendName} requires bindless SM 6.6 inline ray queries for GPU path tracing.");
        }

        if (scene.Triangles.IsEmpty)
        {
            throw new NotSupportedException("GPU path tracing requires nonempty geometry.");
        }

        _rays = new RaySegment[count];
        _seeds = new uint[count];
        _samples = new Vector3[count];
        _aovSamples = new PathLayers[count];
        _gpu = new GpuPathIntegrator(device, compiler!, scene, width, height);
    }

    /// <summary>Gets the resume key for this scene, camera and sampling configuration.</summary>
    public ulong Fingerprint { get; }

    /// <summary>Creates an empty scene-linear accumulation buffer for this renderer.</summary>
    public PathFilm CreateFilm() => new(_width, _height, Fingerprint);

    /// <summary>Adds one sample per pixel, or only unconverged pixels when tolerances are positive. Returns the number sampled.</summary>
    public int RenderSample(PathFilm film, int minimum = 16, int maximum = int.MaxValue,
        float relativeError = 0f, float absoluteError = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(film);
        if (film.Fingerprint != Fingerprint || film.Width != _width || film.Height != _height)
        {
            throw new ArgumentException("Film does not match this render.", nameof(film));
        }

        bool adaptive = relativeError != 0f || absoluteError != 0f;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        int active = 0;
        for (int i = 0; i < film.Pixels.Length; i++)
        {
            int sample = film.SampleCount(i);
            if (adaptive ? !film.NeedsSample(i, minimum, maximum, relativeError, absoluteError) : sample >= maximum)
            {
                if (_gpu is not null)
                {
                    _rays[i] = default;
                }

                continue;
            }

            RaySegment ray = Generate(i, sample, out uint pathSeed);
            if (_cpu is not null)
            {
                Vector3 radiance = _cpu.Trace(in ray, pathSeed, _maxBounces, 0, 0, 0, out PathLayers layers);
                film.AddSample(i, radiance, layers);
            }
            else
            {
                _rays[i] = ray;
                _seeds[i] = pathSeed;
            }

            active++;
        }

        if (_gpu is not null && active != 0)
        {
            _gpu.Render(_rays, _seeds, _samples, _aovSamples, _maxBounces);
            for (int i = 0; i < _rays.Length; i++)
            {
                if (_rays[i].MaxDistance > 0f)
                {
                    film.AddSample(i, _samples[i], _aovSamples[i]);
                }
            }
        }

        return active;
    }

    private RaySegment Generate(int i, int sample, out uint pathSeed)
    {
        uint key = PathRandom.Mix(_seed ^ PathRandom.Mix((uint)i) ^ unchecked((uint)sample * 0x9e3779b9u));
        pathSeed = PathRandom.Mix(key ^ 0xd1b54a35u) >> 8;
        return _camera.Generate(i % _width, i / _width,
            PathRandom.Value(key, 0), PathRandom.Value(key, 1), PathRandom.Value(key, 2),
            PathRandom.Value(key, 3), PathRandom.Value(key, 4));
    }

    /// <summary>
    /// Renders a tightly packed CPU tile using full-frame sample coordinates. Independent tiles can run
    /// concurrently on disjoint destinations. Keep the scene and tracer alive until all calls return.
    /// </summary>
    public void RenderTile(int x, int y, int width, int height, int samples, uint lightMaterial,
        uint maskFirst, uint maskLast, Span<PathLayers> destination)
        => AccumulateTile(x, y, width, height, 0, samples, lightMaterial, maskFirst, maskLast, destination);

    /// <summary>Continues the per-pixel averages in a CPU tile, adding samples in [previousSamples, totalSamples).
    /// Pass zero to start fresh. Otherwise the destination must contain the previous averages
    /// for this tracer, rectangle, light group and mask.</summary>
    public void AccumulateTile(int x, int y, int width, int height, int previousSamples, int totalSamples,
        uint lightMaterial, uint maskFirst, uint maskLast, Span<PathLayers> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cpu is null)
        {
            throw new NotSupportedException("Layered tile rendering requires the CPU reference integrator.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(previousSamples);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalSamples, previousSamples);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maskFirst, maskLast);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (x < 0 || x > _width - width || y < 0 || y > _height - height || destination.Length < width * height)
        {
            throw new ArgumentException("Tile rectangle or destination is outside the frame.");
        }
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                int index = (y + row) * _width + x + column;
                PathLayers sum = previousSamples == 0 ? default : destination[row * width + column];
                for (int sample = previousSamples; sample < totalSamples; sample++)
                {
                    var ray = Generate(index, sample, out uint seed);
                    Vector3 beauty = _cpu.Trace(ray, seed, _maxBounces, lightMaterial, maskFirst, maskLast, out var layer);
                    float weight = 1f / (sample + 1);
                    sum.Beauty += (beauty - sum.Beauty) * weight;
                    sum.LightGroup += (layer.LightGroup - sum.LightGroup) * weight;
                    sum.Albedo += (layer.Albedo - sum.Albedo) * weight;
                    sum.Normal += (layer.Normal - sum.Normal) * weight;
                    sum.Direct += (layer.Direct - sum.Direct) * weight;
                    sum.Indirect += (layer.Indirect - sum.Indirect) * weight;
                    sum.Depth += (layer.Depth - sum.Depth) * weight;
                    sum.Mask += (layer.Mask - sum.Mask) * weight;
                }
                destination[row * width + column] = sum;
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _cpu?.Dispose();
            _gpu?.Dispose();
        }
    }
}
