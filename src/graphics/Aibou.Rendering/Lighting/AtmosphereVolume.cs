using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>A world-space fog box. Extinction is per metre, edge is a fraction of the half extent,
/// and noise scale is the frequency in box-local coordinates.</summary>
public readonly record struct AtmosphereVolume(
    Vector3 Center, Vector3 HalfExtent, float Extinction, Vector3 Albedo,
    float Edge = 0.1f, float NoiseScale = 0f, float NoiseAmount = 0f);
