namespace Aibou.Rhi;

/// <summary>Describes a linked shader resource and its compiled register mapping.</summary>
/// <param name="Group">Logical resource group.</param>
/// <param name="Binding">Logical binding within the group.</param>
/// <param name="Kind">Required resource and access type.</param>
/// <param name="Visibility">Stages that reach this resource in the selected implementation.</param>
/// <param name="Register">Index within the corresponding register class.</param>
/// <param name="Space">Compiled register space.</param>
/// <param name="ByteSize">Size of inline constants, or zero for a resource handle.</param>
/// <param name="SampleType">Texture sample type.</param>
/// <param name="SamplerType">Sampler filtering or comparison mode.</param>
/// <param name="HasDynamicOffset">Whether the binding allows a dynamic buffer offset.</param>
/// <param name="StorageFormat">Format required by a storage texture, if declared.</param>
/// <param name="StorageReadWrite">Whether a writable texture also supports shader reads.</param>
public readonly record struct RhiShaderBinding(
    uint Group,
    uint Binding,
    RhiBindingKind Kind,
    RhiBindingVisibility Visibility,
    uint Register = 0,
    uint Space = 0,
    uint ByteSize = 0,
    RhiBindingSampleType SampleType = RhiBindingSampleType.None,
    RhiBindingSamplerType SamplerType = RhiBindingSamplerType.None,
    bool HasDynamicOffset = false,
    RhiFormat StorageFormat = RhiFormat.Unknown,
    bool StorageReadWrite = false);
