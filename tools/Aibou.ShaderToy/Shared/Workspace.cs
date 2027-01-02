using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.ShaderToy.Compiler;

namespace Aibou.ShaderToy;

internal sealed record GalleryItem(string Name, ShaderDocument Document, string? Thumbnail)
{
    private static readonly System.Reflection.Assembly Assets = typeof(GalleryItem).Assembly;
    public Stream? OpenThumbnail() => Thumbnail is null ? null : Assets.GetManifestResourceStream(Thumbnail);
    public static List<GalleryItem> Load(bool strict = false)
    {
        static string Read(string name)
        {
            using var stream = Assets.GetManifestResourceStream(name) ?? throw new InvalidDataException("Missing " + name);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        List<GalleryItem> items = [new("Aurora", new ShaderDocument(Read("Aurora.cs"), [])
        {
            Title = "Aurora", Description = "Layered ribbons of light. Drag the centre to steer the curtain.",
            Tags = ["waves", "colour", "light"]
        }, "Aurora.png")];
        var names = Assets.GetManifestResourceNames();
        foreach (var resource in names.Order(StringComparer.Ordinal))
        {
            string path = resource.Replace('/', '\\');
            if (!path.StartsWith("Gallery\\", StringComparison.Ordinal) || !path.EndsWith(".aiboushader", StringComparison.Ordinal))
            {
                continue;
            }
            try
            {
                string name = path[8..^12];
                int start = path.LastIndexOf('\\') + 1;
                var document = ShaderDocument.Load(Read(resource), file => Read(resource[..start] + file));
                items.Add(new(name, document with { Title = document.Title ?? name[(name.LastIndexOf('\\') + 1)..] },
                    resource[..^12] + ".png"));
            }
            catch (Exception error) when (!strict && error is InvalidDataException or JsonException)
            {
                Console.Error.WriteLine($"{resource}: {error.Message}");
            }
        }
        return items;
    }
}

internal sealed record SavedTab(string Name, string? Path, string Document, bool Dirty);
internal sealed record Workspace(SavedTab[] Tabs, int Active, string[] Recent, bool Light, double Split, double Inspector,
    string[]? Quarantined)
{
    public static readonly string SavePath = OperatingSystem.IsBrowser() ? "" :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aibou", "ShaderToy", "session.json");
    public static Workspace? Load(Func<string?>? restore)
    {
        try
        {
            string? data = restore is null ? File.Exists(SavePath) ? File.ReadAllText(SavePath) : null : restore();
            if (data is null)
            {
                return null;
            }
            var state = JsonSerializer.Deserialize(data, WorkspaceJson.Default.Workspace);
            if (state?.Tabs is not { Length: > 0 } || state.Active < 0 || state.Active >= state.Tabs.Length)
            {
                return null;
            }
            foreach (var tab in state.Tabs)
            {
                ShaderDocument.Load(tab.Document);
            }
            return state;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine("Recovery: " + error.Message);
            return null;
        }
    }
    public void Save(Action<string>? store)
    {
        var json = JsonSerializer.Serialize(this, WorkspaceJson.Default.Workspace);
        if (store is not null)
        {
            store(json);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
        File.WriteAllText(SavePath + ".new", json);
        File.Move(SavePath + ".new", SavePath, true);
    }
}

[JsonSerializable(typeof(Workspace))]
internal partial class WorkspaceJson : JsonSerializerContext;

public sealed record LaunchOptions(string? Showcase, double? Time, bool? Light, bool Gallery = false, int? Frames = null,
    bool Capture = false, bool Small = false)
{
    public static LaunchOptions Parse(string[] args)
    {
        string? Option(string prefix) => args.SingleOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        double? time = Option("--time=") is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : null;
        if (time is { } t && (!double.IsFinite(t) || t < 0))
        {
            throw new ArgumentException("Time must be a finite, nonnegative number.");
        }
        int? frames = Option("--frames=") is { } count ? int.Parse(count, CultureInfo.InvariantCulture) : null;
        if (frames < 1)
        {
            throw new ArgumentException("Frames must be at least 1.");
        }
        return new(Option("--showcase="), time, Option("--theme=") switch
        {
            "light" => true, "dark" => false, null => null, _ => throw new ArgumentException("Use --theme=dark or --theme=light.")
        }, args.Contains("--gallery"), frames, args.Contains("--capture"), args.Contains("--small"));
    }
}
