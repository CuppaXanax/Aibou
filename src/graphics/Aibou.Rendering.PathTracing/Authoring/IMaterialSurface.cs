namespace Aibou.Rendering.Authoring;

/// <summary>Typed UV surface entry point implemented by generated materials.</summary>
public interface IMaterialSurface : IMaterialParameters
{
    /// <summary>Evaluates the base layer.</summary>
    Surface Evaluate(SurfaceInput input);
}
