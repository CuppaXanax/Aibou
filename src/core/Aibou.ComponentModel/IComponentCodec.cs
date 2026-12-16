namespace Aibou.ComponentModel;

/// <summary>Serializes a component with deterministic generated field order, suitable for asset data and network payloads.</summary>
public interface IComponentCodec<T>
{
    /// <summary>Gets the stable component type name.</summary>
    string TypeName { get; }
    /// <summary>Gets the schema version used by this codec.</summary>
    int Version { get; }
    /// <summary>Writes one component, including schema/version framing.</summary>
    void Write(BinaryWriter writer, in T value);
    /// <summary>Reads and validates one component, including schema/version framing.</summary>
    T Read(BinaryReader reader);
}
