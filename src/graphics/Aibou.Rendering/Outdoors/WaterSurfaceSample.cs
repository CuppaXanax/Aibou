using System.Numerics;

namespace Aibou.Rendering.Outdoors;

/// <summary>CPU water query matching the generated water shader's displacement and normal.</summary>
public readonly record struct WaterSurfaceSample(
    float Height, Vector3 Normal, Vector3 FlowVelocity, float ShorelineFoam, float UnderwaterBlend);
