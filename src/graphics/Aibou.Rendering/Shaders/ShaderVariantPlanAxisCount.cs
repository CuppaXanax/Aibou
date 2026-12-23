namespace Aibou.Rendering.Shaders;

/// <summary>Counts and rationale for one finite axis in a shader variant plan.</summary>
public sealed record ShaderVariantPlanAxisCount(
    string Axis,
    int ChoiceCount,
    long CandidateCount,
    long RejectedCandidateCount,
    string Reason)
{
    /// <summary>Gets the candidates not rejected by this axis.</summary>
    public long IncludedCandidateCount => CandidateCount - RejectedCandidateCount;
}
