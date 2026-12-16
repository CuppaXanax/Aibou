namespace Aibou.ComponentModel;

/// <summary>Reads or updates one component value through generated, reflection-free accessors.</summary>
public sealed class ComponentFieldBinding<T>
{
    /// <summary>Initializes a generated field binding.</summary>
    public ComponentFieldBinding(ComponentFieldMetadata metadata, ComponentFieldGetter<T> getter, ComponentFieldSetter<T> setter)
    {
        Metadata = metadata;
        Getter = getter ?? throw new ArgumentNullException(nameof(getter));
        Setter = setter ?? throw new ArgumentNullException(nameof(setter));
    }

    /// <summary>Gets metadata for the bound field.</summary>
    public ComponentFieldMetadata Metadata { get; }
    /// <summary>Gets the generated field value.</summary>
    public ComponentFieldGetter<T> Getter { get; }
    /// <summary>Sets the generated field value.</summary>
    public ComponentFieldSetter<T> Setter { get; }
}
