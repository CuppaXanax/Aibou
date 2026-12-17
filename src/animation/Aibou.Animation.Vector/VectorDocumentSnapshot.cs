namespace Aibou.Animation.Vector;

/// <summary>Isolated serialized document state published by <see cref="VectorDocumentStore"/>.</summary>
public sealed class VectorDocumentSnapshot
{
    private readonly byte[] _json;

    internal VectorDocumentSnapshot(byte[] json, long revision)
    {
        _json = (byte[])json.Clone();
        Revision = revision;
    }

    /// <summary>Monotonically increasing publication number within the owning store.</summary>
    public long Revision { get; }

    /// <summary>Returns a fresh editable document, isolated from this published snapshot.</summary>
    public VectorDocument Document => VectorDocument.Deserialize(_json);

    /// <summary>Returns a copy of the exact JSON bytes associated with this snapshot.</summary>
    public byte[] GetSerializedDocument() => (byte[])_json.Clone();
}
