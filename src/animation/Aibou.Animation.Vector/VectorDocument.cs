using System.Text.Json;

namespace Aibou.Animation.Vector;

/// <summary>Editable artwork library and ordered, independently renderable shots. All frame numbers are zero based.</summary>
public sealed class VectorDocument
{
    /// <summary>File format revision.</summary>
    public int Version { get; init; } = 1;
    /// <summary>Logical stage width.</summary>
    public int Width { get; init; } = 640;
    /// <summary>Logical stage height.</summary>
    public int Height { get; init; } = 360;
    /// <summary>Exposure sheet frames per second.</summary>
    public int Fps { get; init; } = 24;
    /// <summary>Shared library; instances reference IDs, never list positions.</summary>
    public List<VectorArtwork> Symbols { get; init; } = [];
    /// <summary>Shots in editorial order.</summary>
    public List<VectorShot> Shots { get; init; } = [];

    /// <summary>Creates a one-shot view with only its reachable artwork. The shot and artwork objects are shared with this draft.</summary>
    public VectorDocument ForShot(string shotId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shotId);
        var shot = Shots.SingleOrDefault(item => item.Id == shotId) ?? throw new KeyNotFoundException($"Unknown shot '{shotId}'.");
        var library = Symbols.ToDictionary(art => art.Id, StringComparer.Ordinal);
        var result = new VectorDocument { Version = Version, Width = Width, Height = Height, Fps = Fps, Shots = [shot] };
        HashSet<string> visited = new(StringComparer.Ordinal);
        Stack<string> pending = new();
        pending.Push(shot.Symbol);
        while (pending.TryPop(out string? id))
        {
            if (!visited.Add(id))
            {
                continue;
            }
            var art = library[id];
            result.Symbols.Add(art);
            foreach (var layer in art.Layers)
            {
                foreach (var cel in layer.Cels)
                {
                    if (cel.Symbol is { } child)
                    {
                        pending.Push(child);
                    }
                }
            }
        }
        return result;
    }

    /// <summary>Writes indented UTF-8 with generated metadata, preserving IDs and list order.</summary>
    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, VectorDocumentJson.Default.VectorDocument);

    /// <summary>Reads an editable draft. Prepare it before playback.</summary>
    public static VectorDocument Deserialize(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, VectorDocumentJson.Default.VectorDocument) ?? throw new JsonException("Missing vector document.");
}
