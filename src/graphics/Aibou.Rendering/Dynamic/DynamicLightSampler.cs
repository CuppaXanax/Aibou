using System.Numerics;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Dynamic;

/// <summary>Importance-samples the path scene's emissive triangles and supported local lights.</summary>
internal sealed class DynamicLightSampler
{
    private const float SurfaceBias = 0.0001f;
    private const double Pi = Math.PI;
    private const uint SampleStride = 0x9e3779b9u;

    private readonly PathScene _scene;
    private readonly PointLight[] _points;
    private readonly SpotLight[] _spots;
    private readonly bool _hasSun;
    private readonly Vector3 _sunToward;
    private readonly Vector3 _sunIrradiance;
    private readonly LightEntry[] _entries;
    private readonly int[] _aliases;
    private readonly double[] _aliasThresholds;
    private readonly double[] _selectionProbabilities;
    private readonly double _totalPower;

    internal DynamicLightSampler(
        PathScene scene,
        ReadOnlySpan<PointLight> points,
        ReadOnlySpan<SpotLight> spots,
        DirectionalLight? sunLight = null)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _points = points.ToArray();
        _spots = spots.ToArray();
        ValidateLights(_points, _spots);
        if (sunLight is { } sun)
        {
            ValidateSunLight(sun);
            _hasSun = TryEvaluateSun(sun, out _sunToward, out _sunIrradiance);
        }

        ReadOnlySpan<int> emitters = scene.Emitters;
        _entries = new LightEntry[emitters.Length + _points.Length + _spots.Length];
        _aliases = new int[_entries.Length];
        _aliasThresholds = new double[_entries.Length];
        _selectionProbabilities = new double[_entries.Length];

        double totalPower = 0d;
        for (int i = 0; i < emitters.Length; i++)
        {
            ref readonly RayTriangle triangle = ref scene.Triangles[emitters[i]];
            PathMaterial material = scene.Material(emitters[i]);
            double area = TriangleArea(in triangle);
            double sidedness = triangle.Surface.TwoSided ? 2d : 1d;
            double power = Luminance(material.Emission) * area * Pi * sidedness;
            _entries[i] = new LightEntry(LightKind.Triangle, emitters[i], power);
            totalPower += power;
        }

        int entry = emitters.Length;
        for (int i = 0; i < _points.Length; i++, entry++)
        {
            PointLight light = _points[i];
            double power = Luminance(EvaluateLightColor(light.Color, light.PhotometryMode, light.Intensity)) *
                           light.Intensity * (4d * Pi);
            _entries[entry] = new LightEntry(LightKind.Point, i, power);
            totalPower += power;
        }

        for (int i = 0; i < _spots.Length; i++, entry++)
        {
            SpotLight light = _spots[i];
            double solidAngle = 2d * Pi * (1d - light.OuterCosAngle);
            double power = Luminance(EvaluateLightColor(light.Color, light.PhotometryMode, light.Intensity)) *
                           light.Intensity * solidAngle;
            _entries[entry] = new LightEntry(LightKind.Spot, i, power);
            totalPower += power;
        }

        _totalPower = totalPower;
        BuildAliasTable(totalPower);
    }

    /// <summary>Gets the number of emissive primitives and local-light sources in the table.</summary>
    internal int Count => _entries.Length;
    internal ReadOnlySpan<PointLight> Points => _points;
    internal ReadOnlySpan<SpotLight> Spots => _spots;

    /// <summary>Estimates reflected direct illumination only; surface emission is not added.</summary>
    internal Vector3 Direct(IRayScene rays, in RayHit hit, Vector3 view, uint seed, int samples, float reflectionWeight = 0f)
    {
        ArgumentNullException.ThrowIfNull(rays);
        ArgumentOutOfRangeException.ThrowIfNegative(samples);
        bool hasLocalOrEmissive = samples > 0 && _entries.Length > 0 && _totalPower > 0d;
        if (!hasLocalOrEmissive && !_hasSun)
        {
            return Vector3.Zero;
        }

        int materialIndex = _scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex);
        PathMaterial material = _scene.Material(materialIndex);
        Vector3 color = material.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z);
        Vector3 normal = NormalizeOrZero(hit.Normal);
        if (normal == Vector3.Zero)
        {
            normal = NormalizeOrZero(hit.GeometricNormal);
        }

        view = NormalizeOrZero(view);
        if (normal == Vector3.Zero || view == Vector3.Zero)
        {
            return Vector3.Zero;
        }

        if (Vector3.Dot(normal, view) < 0f)
        {
            normal = -normal;
        }

        Vector3 sunContribution = _hasSun
            ? SampleSun(rays, in hit, normal, view, color, material)
            : Vector3.Zero;

        if (!hasLocalOrEmissive)
        {
            return sunContribution;
        }

        Vector3 accumulated = Vector3.Zero;
        for (int sample = 0; sample < samples; sample++)
        {
            uint sampleSeed = PathRandom.Mix(seed ^ PathRandom.Mix(unchecked((uint)sample * SampleStride)));
            float select = PathRandom.Value(sampleSeed, 0u);
            float u = PathRandom.Value(sampleSeed, 1u);
            float v = PathRandom.Value(sampleSeed, 2u);
            int entryIndex = SelectEntry(select);
            double selectionProbability = _selectionProbabilities[entryIndex];
            if (!(selectionProbability > 0d))
            {
                continue;
            }

            LightEntry entry = _entries[entryIndex];
            Vector3 contribution = entry.Kind switch
            {
                LightKind.Triangle => SampleTriangle(rays, in hit, normal, view, color, material, entry.Index, selectionProbability, u, v, reflectionWeight),
                LightKind.Point => SamplePoint(rays, in hit, normal, view, color, material, _points[entry.Index], selectionProbability),
                LightKind.Spot => SampleSpot(rays, in hit, normal, view, color, material, _spots[entry.Index], selectionProbability),
                _ => Vector3.Zero
            };
            accumulated += contribution;
        }

        return sunContribution + accumulated / samples;
    }

    private Vector3 SampleSun(
        IRayScene rays,
        in RayHit hit,
        Vector3 normal,
        Vector3 view,
        Vector3 color,
        PathMaterial material)
    {
        float cosine = Vector3.Dot(normal, _sunToward);
        if (!(cosine > 0f))
        {
            return Vector3.Zero;
        }

        Float4 bsdf = EvaluateBsdf(normal, view, _sunToward, color, material);
        if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w))
        {
            return Vector3.Zero;
        }

        var shadowRay = new RaySegment(hit.Position + normal * SurfaceBias, _sunToward, SurfaceBias, float.MaxValue);
        if (rays.Occluded(in shadowRay))
        {
            return Vector3.Zero;
        }

        return _sunIrradiance * new Vector3(bsdf.x, bsdf.y, bsdf.z) * cosine;
    }

    internal static void ValidateSunLight(DirectionalLight sun)
    {
        if (!IsFinite(sun.Color) || sun.Color.X < 0f || sun.Color.Y < 0f || sun.Color.Z < 0f ||
            !(sun.Intensity >= 0f) || !float.IsFinite(sun.Intensity))
        {
            throw new ArgumentException("Directional light requires finite nonnegative color and intensity.", nameof(sun));
        }

        if (sun.Intensity > 0f && (!IsFinite(sun.Direction) || sun.Direction.LengthSquared() <= 1e-20f))
        {
            throw new ArgumentException("Directional light with positive intensity requires a finite non-zero direction.", nameof(sun));
        }
    }

    internal static bool TryEvaluateSun(DirectionalLight sun, out Vector3 sunToward, out Vector3 irradiance)
    {
        sunToward = default;
        irradiance = default;
        if (!(sun.Intensity > 0f) || !float.IsFinite(sun.Intensity))
        {
            return false;
        }

        Vector3 direction = NormalizeOrZero(sun.Direction);
        if (direction == Vector3.Zero)
        {
            return false;
        }

        sunToward = -direction;
        Vector3 color = sun.ColorTemperatureKelvin > 0f
            ? Photometry.KelvinToLinearRgb(sun.ColorTemperatureKelvin)
            : sun.Color;
        if (sun.PhotometryMode == LightPhotometryMode.Physical)
        {
            double lum = Luminance(color);
            if (!(lum > 0d))
            {
                return false;
            }
            color /= (float)lum;
        }

        irradiance = color * sun.Intensity;
        return irradiance.X > 0f || irradiance.Y > 0f || irradiance.Z > 0f;
    }

    private Vector3 SampleTriangle(
        IRayScene rays,
        in RayHit hit,
        Vector3 normal,
        Vector3 view,
        Vector3 color,
        PathMaterial material,
        int triangleIndex,
        double selectionProbability,
        float u,
        float v,
        float reflectionWeight)
    {
        ref readonly RayTriangle emitter = ref _scene.Triangles[triangleIndex];
        PathMaterial emitterMaterial = _scene.Material(triangleIndex);
        Vector3 edge1 = emitter.B.Position - emitter.A.Position;
        Vector3 edge2 = emitter.C.Position - emitter.A.Position;
        Vector3 cross = Vector3.Cross(edge1, edge2);
        float twiceArea = cross.Length();
        if (!(twiceArea > 0f) || !float.IsFinite(twiceArea))
        {
            return Vector3.Zero;
        }

        float sqrtU = MathF.Sqrt(u);
        Vector3 lightPosition =
            emitter.A.Position * (1f - sqrtU) +
            emitter.B.Position * (sqrtU * (1f - v)) +
            emitter.C.Position * (sqrtU * v);
        Vector3 delta = lightPosition - hit.Position;
        float distanceSquared = delta.LengthSquared();
        if (!(distanceSquared > 0f) || !float.IsFinite(distanceSquared))
        {
            return Vector3.Zero;
        }

        float distance = MathF.Sqrt(distanceSquared);
        Vector3 direction = delta / distance;
        float surfaceCosine = Vector3.Dot(normal, direction);
        if (!(surfaceCosine > 0f))
        {
            return Vector3.Zero;
        }

        Vector3 lightNormal = cross / twiceArea;
        float emitterCosine = Vector3.Dot(lightNormal, -direction);
        if (emitter.Surface.TwoSided)
        {
            emitterCosine = MathF.Abs(emitterCosine);
        }

        if (!(emitterCosine > 0f))
        {
            return Vector3.Zero;
        }

        float area = twiceArea * 0.5f;
        double lightPdf = selectionProbability * distanceSquared / (emitterCosine * area);
        if (!(lightPdf > 0d) || !double.IsFinite(lightPdf))
        {
            return Vector3.Zero;
        }

        Float4 bsdf = EvaluateBsdf(normal, view, direction, color, material);
        if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w))
        {
            return Vector3.Zero;
        }

        if (IsOccluded(rays, hit.Position, direction, distance))
        {
            return Vector3.Zero;
        }

        Vector3 brdf = new(bsdf.x, bsdf.y, bsdf.z);
        if (reflectionWeight > 0f)
        {
            // Only finite emitters can also be seen by the reflection ray. Split their specular lobe.
            float vDotH = Math.Clamp(Vector3.Dot(view, NormalizeOrZero(view + direction)), 0f, 1f);
            Vector3 f0 = Vector3.Lerp(new Vector3(0.04f), color, material.Metallic);
            Vector3 fresnel = Vector3.Lerp(f0, Vector3.One, MathF.Pow(1f - vDotH, 5f));
            Vector3 diffuse = color * (Vector3.One - fresnel) * ((1f - material.Metallic) / MathF.PI);
            brdf = Vector3.Lerp(brdf, diffuse, reflectionWeight);
        }
        return emitterMaterial.Emission * brdf *
            (float)(surfaceCosine / lightPdf);
    }

    private static Vector3 SamplePoint(
        IRayScene rays,
        in RayHit hit,
        Vector3 normal,
        Vector3 view,
        Vector3 color,
        PathMaterial material,
        PointLight light,
        double selectionProbability)
    {
        Vector3 delta = light.Position - hit.Position;
        float distance = delta.Length();
        if (!(distance > 0f) || !float.IsFinite(distance) || distance >= light.Range)
        {
            return Vector3.Zero;
        }

        Vector3 direction = delta / distance;
        float cosine = Vector3.Dot(normal, direction);
        if (!(cosine > 0f))
        {
            return Vector3.Zero;
        }

        float attenuation = EvaluateAttenuation(
            light.PhotometryMode,
            distance,
            light.Range,
            light.SourceRadiusMeters,
            light.UseRangeAttenuation);
        if (!(attenuation > 0f))
        {
            return Vector3.Zero;
        }

        Float4 bsdf = EvaluateBsdf(normal, view, direction, color, material);
        if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w))
        {
            return Vector3.Zero;
        }

        if (IsOccluded(rays, hit.Position, direction, distance))
        {
            return Vector3.Zero;
        }

        Vector3 radiance = EvaluateLightColor(light.Color, light.PhotometryMode, light.Intensity) *
                           (light.Intensity * attenuation);
        return radiance * new Vector3(bsdf.x, bsdf.y, bsdf.z) *
            (cosine / (float)selectionProbability);
    }

    private static Vector3 SampleSpot(
        IRayScene rays,
        in RayHit hit,
        Vector3 normal,
        Vector3 view,
        Vector3 color,
        PathMaterial material,
        SpotLight light,
        double selectionProbability)
    {
        Vector3 delta = light.Position - hit.Position;
        float distance = delta.Length();
        if (!(distance > 0f) || !float.IsFinite(distance) || distance >= light.Range)
        {
            return Vector3.Zero;
        }

        Vector3 direction = delta / distance;
        float cosine = Vector3.Dot(normal, direction);
        if (!(cosine > 0f))
        {
            return Vector3.Zero;
        }

        Vector3 spotDirection = NormalizeOrZero(light.Direction);
        if (spotDirection == Vector3.Zero)
        {
            return Vector3.Zero;
        }

        float coneCosine = Vector3.Dot(-direction, spotDirection);
        float cone = SmoothStep(light.OuterCosAngle, light.InnerCosAngle, coneCosine);
        if (!(cone > 0f))
        {
            return Vector3.Zero;
        }

        float attenuation = EvaluateAttenuation(
            light.PhotometryMode,
            distance,
            light.Range,
            light.SourceRadiusMeters,
            light.UseRangeAttenuation);
        if (!(attenuation > 0f))
        {
            return Vector3.Zero;
        }

        Float4 bsdf = EvaluateBsdf(normal, view, direction, color, material);
        if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w))
        {
            return Vector3.Zero;
        }

        if (IsOccluded(rays, hit.Position, direction, distance))
        {
            return Vector3.Zero;
        }

        Vector3 radiance = EvaluateLightColor(light.Color, light.PhotometryMode, light.Intensity) *
                           (light.Intensity * attenuation * cone);
        return radiance * new Vector3(bsdf.x, bsdf.y, bsdf.z) *
            (cosine / (float)selectionProbability);
    }

    private static Float4 EvaluateBsdf(
        Vector3 normal,
        Vector3 view,
        Vector3 direction,
        Vector3 color,
        PathMaterial material) =>
        PathBsdf.Evaluate(
            ToFloat3(normal),
            ToFloat3(view),
            ToFloat3(direction),
            ToFloat3(color),
            material.Metallic,
            material.Roughness);

    private static bool IsOccluded(IRayScene rays, Vector3 position, Vector3 direction, float distance)
    {
        if (!(distance > 2f * SurfaceBias))
        {
            return true;
        }

        // Trim both ends along the sampled segment. A normal offset can move the emitter inside it.
        var shadowRay = new RaySegment(position, direction, SurfaceBias, distance - SurfaceBias);
        return rays.Occluded(in shadowRay);
    }

    private int SelectEntry(float value)
    {
        double scaled = value * _entries.Length;
        int column = Math.Min((int)scaled, _entries.Length - 1);
        double fraction = scaled - column;
        return fraction < _aliasThresholds[column] ? column : _aliases[column];
    }

    private void BuildAliasTable(double totalPower)
    {
        int count = _entries.Length;
        if (count == 0)
        {
            return;
        }

        if (!(totalPower > 0d) || !double.IsFinite(totalPower))
        {
            Array.Fill(_aliases, 0);
            Array.Fill(_aliasThresholds, 1d);
            return;
        }

        int[] small = new int[count];
        int[] large = new int[count];
        int smallCount = 0;
        int largeCount = 0;
        for (int i = 0; i < count; i++)
        {
            double probability = _entries[i].Power / totalPower;
            _selectionProbabilities[i] = probability;
            double scaled = probability * count;
            _aliasThresholds[i] = scaled;
            if (scaled < 1d)
            {
                small[smallCount++] = i;
            }
            else
            {
                large[largeCount++] = i;
            }
        }

        while (smallCount > 0 && largeCount > 0)
        {
            int low = small[--smallCount];
            int high = large[--largeCount];
            _aliases[low] = high;
            // A large entry can donate to multiple columns. Keep its residual separate from the original PDF.
            double remaining = _aliasThresholds[high] + _aliasThresholds[low] - 1d;
            _aliasThresholds[high] = remaining;
            if (remaining < 1d)
            {
                small[smallCount++] = high;
            }
            else
            {
                large[largeCount++] = high;
            }
        }

        while (largeCount > 0)
        {
            int index = large[--largeCount];
            _aliasThresholds[index] = 1d;
            _aliases[index] = index;
        }

        while (smallCount > 0)
        {
            int index = small[--smallCount];
            _aliasThresholds[index] = 1d;
            _aliases[index] = index;
        }
    }

    private static float EvaluateAttenuation(
        LightPhotometryMode mode,
        float distance,
        float range,
        float sourceRadius,
        bool useRangeAttenuation)
    {
        if (mode == LightPhotometryMode.Physical)
        {
            float effectiveDistance = MathF.Max(distance, sourceRadius);
            float attenuation = 1f / (effectiveDistance * effectiveDistance);
            if (useRangeAttenuation)
            {
                float ratio = distance / range;
                float fade = Math.Clamp(1f - ratio * ratio, 0f, 1f);
                attenuation *= fade * fade;
            }

            return attenuation;
        }

        float legacyRatio = distance / range;
        float legacyFade = Math.Clamp(1f - legacyRatio * legacyRatio, 0f, 1f);
        return (legacyFade * legacyFade) / MathF.Max(distance * distance + 1f, 1f);
    }

    internal static void ValidateLights(ReadOnlySpan<PointLight> points, ReadOnlySpan<SpotLight> spots)
    {
        foreach (ref readonly PointLight light in points)
        {
            ValidateCommonLight(
                light.Position,
                light.Range,
                light.Color,
                light.Intensity,
                light.PhotometryMode,
                light.ColorTemperatureKelvin,
                light.LightLinkMask,
                light.IesProfile,
                light.SourceRadiusMeters);
            if (light.UseRangeAttenuation && light.PhotometryMode != LightPhotometryMode.Physical)
            {
                throw new NotSupportedException("Range attenuation is supported only for physical point lights.");
            }
        }

        foreach (ref readonly SpotLight light in spots)
        {
            ValidateCommonLight(
                light.Position,
                light.Range,
                light.Color,
                light.Intensity,
                light.PhotometryMode,
                light.ColorTemperatureKelvin,
                light.LightLinkMask,
                light.IesProfile,
                light.SourceRadiusMeters);
            if (light.Cookie is not null)
            {
                throw new NotSupportedException("Spot-light cookies are not supported by the dynamic path sampler.");
            }

            if (light.UseRangeAttenuation && light.PhotometryMode != LightPhotometryMode.Physical)
            {
                throw new NotSupportedException("Range attenuation is supported only for physical spot lights.");
            }

            if (!IsFinite(light.Direction) ||
                light.Direction.LengthSquared() <= 1e-20f ||
                !(light.InnerCosAngle is >= -1f and <= 1f) ||
                !(light.OuterCosAngle is >= -1f and <= 1f) ||
                light.InnerCosAngle <= light.OuterCosAngle)
            {
                throw new ArgumentException("Spot lights require a finite direction and ordered cosine cone angles.", nameof(spots));
            }
        }
    }

    private static void ValidateCommonLight(
        Vector3 position,
        float range,
        Vector3 color,
        float intensity,
        LightPhotometryMode photometryMode,
        float colorTemperatureKelvin,
        ushort lightLinkMask,
        LightProfile? profile,
        float sourceRadius)
    {
        if (!IsFinite(position) || !IsFinite(color) ||
            color.X < 0f || color.Y < 0f || color.Z < 0f ||
            !(range > 0f) || !float.IsFinite(range) ||
            !(intensity >= 0f) || !float.IsFinite(intensity))
        {
            throw new ArgumentException("Local lights require finite position, color, positive range, and nonnegative intensity.");
        }

        if (photometryMode is not LightPhotometryMode.Legacy and not LightPhotometryMode.Physical)
        {
            throw new NotSupportedException($"Photometry mode {photometryMode} is not supported by the dynamic path sampler.");
        }

        if (colorTemperatureKelvin != 0f || profile is not null || lightLinkMask != 0)
        {
            throw new NotSupportedException("Color temperature, light profiles, and light linking are not supported by the dynamic path sampler.");
        }

        if (photometryMode == LightPhotometryMode.Physical &&
            (!(sourceRadius >= 1e-18f) || !float.IsFinite(sourceRadius)))
        {
            throw new ArgumentException("Physical local lights require a finite positive source radius.");
        }

        if (photometryMode == LightPhotometryMode.Physical &&
            intensity > 0f &&
            !(Luminance(color) > 0d))
        {
            throw new ArgumentException("Physical local lights with positive intensity require positive-luminance color.");
        }
    }

    private static double TriangleArea(in RayTriangle triangle)
    {
        Vector3 cross = Vector3.Cross(triangle.B.Position - triangle.A.Position, triangle.C.Position - triangle.A.Position);
        float twiceArea = cross.Length();
        if (!(twiceArea > 0f) || !float.IsFinite(twiceArea))
        {
            return 0d;
        }

        return twiceArea * 0.5d;
    }

    private static double Luminance(Vector3 color) =>
        Math.Max(0d, 0.2126d * color.X + 0.7152d * color.Y + 0.0722d * color.Z);

    private static Vector3 EvaluateLightColor(Vector3 color, LightPhotometryMode mode, float intensity)
    {
        if (mode != LightPhotometryMode.Physical)
        {
            return color;
        }

        if (intensity == 0f && color == Vector3.Zero)
        {
            return Vector3.Zero;
        }

        return Photometry.NormalizeChromaticityToUnitLuminance(color);
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static Float3 ToFloat3(Vector3 value) => new(value.X, value.Y, value.Z);

    private static Vector3 NormalizeOrZero(Vector3 value)
    {
        float lengthSquared = value.LengthSquared();
        return float.IsFinite(lengthSquared) && lengthSquared > 1e-20f
            ? value / MathF.Sqrt(lengthSquared)
            : Vector3.Zero;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private enum LightKind : byte
    {
        Triangle,
        Point,
        Spot
    }

    private readonly record struct LightEntry(LightKind Kind, int Index, double Power);
}
