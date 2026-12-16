namespace Aibou.ComponentModel;

/// <summary>Provides generated construction, inspection bindings, and optional codecs for a component type.</summary>
public sealed class ComponentMetadataDescriptor<T>
{
    /// <summary>Initializes a generated component descriptor.</summary>
    public ComponentMetadataDescriptor(
        ComponentMetadata metadata,
        Func<T> factory,
        ReadOnlyMemory<ComponentFieldBinding<T>> fields,
        IComponentCodec<T>? codec)
    {
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        Factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Fields = fields;
        Codec = codec;
    }

    /// <summary>Gets the component's generated metadata.</summary>
    public ComponentMetadata Metadata { get; }
    /// <summary>Gets the generated default-value factory.</summary>
    public Func<T> Factory { get; }
    /// <summary>Gets generated editor bindings for writable fields.</summary>
    public ReadOnlyMemory<ComponentFieldBinding<T>> Fields { get; }
    /// <summary>Gets the generated binary codec, when codec generation was opted into.</summary>
    public IComponentCodec<T>? Codec { get; }
}
