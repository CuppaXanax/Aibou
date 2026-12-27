namespace Aibou.RHI;

/// <summary>Immutable, validated resource bindings for a linked pipeline.</summary>
public sealed class RHIShaderLayout
{
    private readonly RHIShaderBinding[] _bindings;

    /// <summary>Gets the resources in logical group and binding order.</summary>
    public IReadOnlyList<RHIShaderBinding> Bindings { get; }

    /// <summary>Copies and validates the complete resource set before pipeline creation.</summary>
    public RHIShaderLayout(params RHIShaderBinding[] bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        _bindings = bindings.OrderBy(static b => b.Group).ThenBy(static b => b.Binding).ToArray();
        Bindings = Array.AsReadOnly(_bindings);
        HashSet<(uint Group, uint Binding)> addresses = [];
        HashSet<(uint Space, char Class, uint Index)> registers = [];
        foreach (var item in _bindings)
        {
            if (!addresses.Add((item.Group, item.Binding)))
            {
                throw new ArgumentException($"Overlapping shader binding {item.Group}:{item.Binding}.", nameof(bindings));
            }
            char registerClass = item.Kind switch
            {
                RHIBindingKind.UniformBuffer => 'b',
                RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D => 't',
                RHIBindingKind.ReadWriteStorageBuffer or RHIBindingKind.StorageTexture2D => 'u',
                RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler => 's',
                _ => throw new ArgumentException($"Unknown shader resource kind {item.Kind}.", nameof(bindings))
            };
            if (!registers.Add((item.Space, registerClass, item.Register)))
            {
                throw new ArgumentException($"Overlapping shader register {registerClass}{item.Register} in space {item.Space}.", nameof(bindings));
            }
            const RHIBindingVisibility stages = RHIBindingVisibility.All | RHIBindingVisibility.Mesh | RHIBindingVisibility.Amplification;
            if (item.Visibility == RHIBindingVisibility.None || (item.Visibility & ~stages) != 0)
            {
                throw new ArgumentException($"Invalid stage visibility at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            if (item.ByteSize != 0 && (item.Kind != RHIBindingKind.UniformBuffer || item.ByteSize % sizeof(uint) != 0))
            {
                throw new ArgumentException($"Inline constants at {item.Group}:{item.Binding} require a whole number of 32-bit words.", nameof(bindings));
            }
            if (item.HasDynamicOffset && item.Kind is not (RHIBindingKind.UniformBuffer or
                RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.ReadWriteStorageBuffer))
            {
                throw new ArgumentException($"Only buffers support dynamic offsets at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            bool validSample = item.Kind switch
            {
                RHIBindingKind.DepthTexture2D => item.SampleType is RHIBindingSampleType.None or RHIBindingSampleType.Depth,
                RHIBindingKind.Texture2D => Enum.IsDefined(item.SampleType) && item.SampleType != RHIBindingSampleType.Depth,
                _ => item.SampleType == RHIBindingSampleType.None
            };
            bool validSampler = item.Kind switch
            {
                RHIBindingKind.ComparisonSampler => item.SamplerType is RHIBindingSamplerType.None or RHIBindingSamplerType.Comparison,
                RHIBindingKind.Sampler => item.SamplerType is RHIBindingSamplerType.None or RHIBindingSamplerType.Filtering or RHIBindingSamplerType.NonFiltering,
                _ => item.SamplerType == RHIBindingSamplerType.None
            };
            if (item.Kind != RHIBindingKind.StorageTexture2D &&
                (item.StorageFormat != RHIFormat.Unknown || item.StorageReadWrite))
            {
                throw new ArgumentException($"Only storage textures declare a storage format or access at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            if (!validSample || !validSampler)
            {
                throw new ArgumentException($"Incompatible sample or sampler type at {item.Group}:{item.Binding}.", nameof(bindings));
            }
        }
    }

    /// <summary>Looks up a resource without allocating during command recording.</summary>
    public RHIShaderBinding GetBinding(uint group, uint binding)
    {
        foreach (ref readonly var item in _bindings.AsSpan())
        {
            if (item.Group == group && item.Binding == binding)
            {
                return item;
            }
        }
        throw new InvalidOperationException($"Active shader layout does not declare binding {group}:{binding}.");
    }

    /// <summary>Projects the logical resources to explicit bind-group entries.</summary>
    public RHIBindGroupLayoutEntry[] ToBindGroupLayout() =>
        Array.ConvertAll(_bindings, static b => new RHIBindGroupLayoutEntry(
            b.Group, b.Binding, b.Kind, b.SampleType, b.Visibility, b.HasDynamicOffset, b.SamplerType));
}
