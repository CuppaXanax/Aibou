using System.Numerics;
using System.Text;
using System.Text.Json;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.RHI;

namespace PackagedSdkReplay;

public static class StandardScene
{
    public const string SceneId = "r12-standard-light-probe-v1";
    public const int Width = 128;
    public const int Height = 128;
    public const int FrameSamples = 60;

    private static readonly double[] FrameSubmissionSamples = new double[FrameSamples];
    private static RenderScene? _scene;
    private static int _frameSampleCount;

    public static void Initialize(RendererSubsystem renderer, IContentManager content)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(content);
        ValidateOptions(renderer.Options);

        RenderScene scene = renderer.Scene;
        scene.Camera = new CameraState
        {
            Position = new Vector3(0, 0, 3),
            Target = Vector3.Zero,
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3,
            NearPlane = 0.1f,
            FarPlane = 100,
            ViewportWidth = Width,
            ViewportHeight = Height
        };
        scene.Camera.UpdateMatrices(0, enableJitter: false);
        scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 0.2f,
            CastsShadows = false
        };
        scene.Sky.SkyIntensity = 0;
        scene.Sky.IblIntensity = 0;

        static AibouVertex Vertex(float x, float y) => new()
        {
            Position = new Vector3(x, y, 0),
            Normal = Vector3.UnitZ,
            Tangent = new Vector4(1, 0, 0, 1),
            TexCoord = new Vector2((x + 1) * 0.5f, (1 - y) * 0.5f)
        };

        AssetHandle<AibouMesh> mesh = content.RegisterMesh(new AibouMesh
        {
            Name = "R12 Standard lit card",
            Vertices =
            [
                Vertex(-1, -1), Vertex(1, -1), Vertex(1, 1), Vertex(-1, 1)
            ],
            Indices = [0, 1, 2, 0, 2, 3],
            Bounds = new BoundingBox(new Vector3(-1, -1, -0.01f), new Vector3(1, 1, 0.01f))
        });
        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "R12 Standard warm PBR",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = new Dictionary<string, Vector4>(StringComparer.OrdinalIgnoreCase)
            {
                ["baseColor"] = new Vector4(0.8f, 0.28f, 0.08f, 1)
            },
            Scalars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                ["metallic"] = 0,
                ["roughness"] = 0.7f
            }
        });
        scene.AddInstance(mesh, material, Matrix4x4.Identity);
        _scene = scene;
        ResetFrameSubmissionSamples();
    }

    public static void SetChangedLighting(bool changed)
    {
        RenderScene scene = _scene ?? throw new InvalidOperationException("Standard scene has not been initialized.");
        scene.SunLight.Intensity = changed ? 1.2f : 0.2f;
    }

    public static void ResetFrameSubmissionSamples() => _frameSampleCount = 0;

    public static void RecordFrameSubmission(double milliseconds)
    {
        if (_frameSampleCount == FrameSamples)
        {
            return;
        }
        if (!double.IsFinite(milliseconds) || milliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        }
        FrameSubmissionSamples[_frameSampleCount++] = milliseconds;
    }

    public static string GetFrameSubmissionJson()
    {
        int count = _frameSampleCount;
        double[] samples = FrameSubmissionSamples.AsSpan(0, count).ToArray();
        Array.Sort(samples);
        double total = 0;
        foreach (double sample in samples)
        {
            total += sample;
        }
        int p95Index = count == 0 ? 0 : Math.Clamp((int)Math.Ceiling(count * 0.95) - 1, 0, count - 1);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("unit", "ms");
            writer.WriteNumber("frameCount", count);
            writer.WriteNumber("mean", count == 0 ? 0 : total / count);
            writer.WriteNumber("p95", count == 0 ? 0 : samples[p95Index]);
            writer.WriteString("scope", "host.Tick CPU submission wall time; GPU completion excluded");
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static string GetProfileJson(RendererSubsystem renderer, ShaderVariantArchive archive, long archiveBytes)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(archive);
        ValidateOptions(renderer.Options);
        Dictionary<string, string> rendererOptions =
            archive.Metadata.RendererOptions.ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);
        ValidatePackagedOptions(rendererOptions);
        string[] passes = renderer.RenderGraphPasses
            .Select(static pass => pass.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (!passes.Contains("MainGeometryPass", StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"Standard acceptance rejected: MainGeometryPass is unavailable on {renderer.RHIDevice.BackendName}.");
        }
        string[] rayPasses = passes
            .Where(static pass => pass.Contains("RayTraced", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (rayPasses.Length != 0)
        {
            throw new InvalidOperationException(
                $"Standard acceptance rejected: ray-traced passes were selected: {string.Join(", ", rayPasses)}.");
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("sceneId", SceneId);
            writer.WriteNumber("width", Width);
            writer.WriteNumber("height", Height);
            writer.WriteString("backend", renderer.RHIDevice.BackendName);
            writer.WriteString("shaderFormat", archive.Format);
            writer.WriteBoolean("packagedArchive", archive.IsPackaged);
            writer.WriteNumber("archiveBytes", archiveBytes);
            writer.WriteNumber("variantCount", archive.VariantIdentities.Count);
            writer.WriteStartObject("rendererOptions");
            foreach ((string name, string value) in rendererOptions.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteString(name, value);
            }
            writer.WriteEndObject();
            writer.WriteStartArray("passes");
            foreach (string pass in passes)
            {
                writer.WriteStringValue(pass);
            }
            writer.WriteEndArray();
            writer.WriteStartArray("selectedFeatures");
            writer.WriteStringValue("standard-3d-pass-stack");
            writer.WriteStringValue("opaque-pbr-material");
            writer.WriteStringValue("directional-light-edit");
            writer.WriteEndArray();
            writer.WriteStartObject("nonRayTracing");
            writer.WriteBoolean("enableRayQueries", renderer.Options.EnableRayQueries);
            writer.WriteBoolean("enablePathTracing", renderer.Options.EnablePathTracing);
            writer.WriteBoolean("enableRayTracedShadows", renderer.Options.EnableRayTracedShadows);
            writer.WriteBoolean("enableRayTracedReflections", renderer.Options.EnableRayTracedReflections);
            writer.WriteStartArray("rayTracedPasses");
            foreach (string pass in rayPasses)
            {
                writer.WriteStringValue(pass);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void ValidateOptions(RendererOptions options)
    {
        if (!options.UseDefault3DPasses ||
            options.EnableSky ||
            options.EnableSsao ||
            options.EnableProbeGi ||
            options.EnableRayQueries ||
            options.EnablePathTracing ||
            options.EnableRayTracedShadows ||
            options.EnableRayTracedReflections ||
            options.MaxShadowedSpotLights != 0 ||
            options.MaxShadowedPointLights != 0)
        {
            throw new InvalidOperationException("Standard acceptance rejected: runtime renderer options differ from the non-RT fixture profile.");
        }
    }

    private static void ValidatePackagedOptions(IReadOnlyDictionary<string, string> options)
    {
        static void Require(IReadOnlyDictionary<string, string> values, string key, string expected)
        {
            if (!values.TryGetValue(key, out string? actual) || actual != expected)
            {
                throw new InvalidOperationException(
                    $"Standard acceptance rejected: cooked renderer option '{key}' was '{actual ?? "<missing>"}', expected '{expected}'.");
            }
        }

        Require(options, "useDefault3DPasses", "true");
        Require(options, "enableSky", "false");
        Require(options, "enableSsao", "false");
        Require(options, "enableProbeGi", "false");
        Require(options, "maxShadowedSpotLights", "0");
        Require(options, "enableRayTracedShadows", "false");
        Require(options, "enableRayTracedReflections", "false");
        if (options.GetValueOrDefault("enableRayQueries") == "true" ||
            options.GetValueOrDefault("enablePathTracing") == "true")
        {
            throw new InvalidOperationException("Standard acceptance rejected: cooked profile enables a ray-tracing feature.");
        }
    }
}
