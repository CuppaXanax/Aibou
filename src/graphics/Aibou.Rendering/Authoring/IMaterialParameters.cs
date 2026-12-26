namespace Aibou.Rendering.Authoring;

/// <summary>A generated or hand-written material block.</summary>
public interface IMaterialParameters
{
    /// <summary>Writes the fields at their declared byte offsets.</summary>
    void WriteParameters(MaterialWriter writer);
}
