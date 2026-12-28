namespace Aibou.Rendering.Rays;

/// <summary>Closest covered intersection queries against a fixed triangle topology.</summary>
public interface IRayScene : IDisposable
{
    /// <summary>Returns the closest covered surface or false for an unobstructed segment.</summary>
    bool Trace(in RaySegment ray, out RayHit hit);

    /// <summary>Tests whether any covered surface blocks the ray segment.</summary>
    bool Occluded(in RaySegment ray);

    /// <summary>Updates posed vertices and surfaces while retaining the original primitive ordering.</summary>
    void Refit(ReadOnlySpan<RayTriangle> triangles);
}
