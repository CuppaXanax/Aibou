namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Describes a generated WGSL bind-group resource entry.
    /// </summary>
    internal sealed record BindingInfo(
        int Group,
        int Binding,
        int Kind,
        int SampleType,
        int SamplerType,
        int Visibility,
        bool HasDynamicOffset);
}
