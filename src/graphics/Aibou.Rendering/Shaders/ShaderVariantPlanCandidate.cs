namespace Aibou.Rendering.Shaders;

internal readonly struct ShaderVariantPlanCandidate
{
    public PipelineVariantKey? Key { get; }
    public string? RejectedAxis { get; }
    public string? RejectionReason { get; }
    public IReadOnlyList<ShaderStageRequest> Stages { get; }

    private ShaderVariantPlanCandidate(
        PipelineVariantKey? key,
        string? rejectedAxis,
        string? rejectionReason,
        IReadOnlyList<ShaderStageRequest>? stages)
    {
        Key = key;
        RejectedAxis = rejectedAxis;
        RejectionReason = rejectionReason;
        Stages = stages ?? Array.Empty<ShaderStageRequest>();
    }

    public static ShaderVariantPlanCandidate Include(PipelineVariantKey normalizedKey) =>
        Include(normalizedKey, Array.Empty<ShaderStageRequest>());

    public static ShaderVariantPlanCandidate Include(
        PipelineVariantKey normalizedKey,
        IReadOnlyList<ShaderStageRequest> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return new ShaderVariantPlanCandidate(normalizedKey, null, null, Array.AsReadOnly(stages.ToArray()));
    }

    public static ShaderVariantPlanCandidate Exclude(string axis, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axis);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new ShaderVariantPlanCandidate(null, axis, reason, null);
    }
}
