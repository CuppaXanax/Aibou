namespace Aibou.Animation.Vector;

/// <summary>Validates and atomically publishes vector documents to disk and a live snapshot.</summary>
public sealed class VectorDocumentStore
{
    private readonly object _publishLock = new();
    private VectorDocumentSnapshot? _current;

    /// <summary>The latest published snapshot, or null until the first successful publication.</summary>
    public VectorDocumentSnapshot? Current
    {
        get
        {
            lock (_publishLock)
            {
                return _current;
            }
        }
    }

    /// <summary>Validates, durably stages, and publishes a document as one replacement operation.</summary>
    /// <remarks>The staged file is created beside the destination so replacement remains on one volume.
    /// The live snapshot changes only after the disk replacement succeeds.</remarks>
    public VectorDocumentSnapshot Publish(string path, VectorDocument document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(document);
        byte[] json = document.Serialize();
        VectorDocumentEditor.Validate(VectorDocument.Deserialize(json));
        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        lock (_publishLock)
        {
            VectorDocumentSnapshot? previous = _current;
            long revision = checked((previous?.Revision ?? 0) + 1);
            VectorDocumentSnapshot next = new(json, revision);
            string stagedPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.pending");
            try
            {
                using (FileStream stream = new(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(json);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(stagedPath, fullPath, overwrite: true);
                _current = next;
                return next;
            }
            finally
            {
                if (File.Exists(stagedPath))
                {
                    File.Delete(stagedPath);
                }
            }
        }
    }
}
