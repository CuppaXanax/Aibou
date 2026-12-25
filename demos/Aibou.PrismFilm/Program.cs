using System.Diagnostics;
using System.Runtime.InteropServices;
using Aibou.Cinematics.Movie;
using Aibou.Rendering.Reference;
using PrismFilm;

const int fps = LanternShot.FramesPerSecond;
const int length = (int)LanternShot.DurationSeconds * fps;
if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("PrismFilm OUTPUT [--final] [--width 180] [--spp 4] [--start 0] [--frames 720] [--tile 64] [--worker I/N | --assemble] [--aovs] [--encode]");
    return;
}

var options = new Dictionary<string, string>();
for (int i = 1; i < args.Length; i++)
{
    string key = args[i];
    options.Add(key, key switch
    {
        "--final" or "--aovs" or "--encode" or "--assemble" => "true",
        "--width" or "--spp" or "--start" or "--frames" or "--tile" or "--worker" when i + 1 < args.Length => args[++i],
        _ => throw new ArgumentException($"Unknown or incomplete option: {key}")
    });
}

int Number(string key, int fallback, int min, int max)
{
    int value = options.TryGetValue(key, out string? text) ? int.Parse(text) : fallback;
    if (value < min || value > max)
    {
        throw new ArgumentOutOfRangeException(key);
    }
    return value;
}

bool final = options.ContainsKey("--final");
bool worker = options.ContainsKey("--worker");
bool assemble = options.ContainsKey("--assemble");
bool encode = options.ContainsKey("--encode");
int width = Number("--width", final ? 1080 : 180, 18, 4320);
int height = width * 16 / 9;
int samples = Number("--spp", final ? 32 : 4, 1, 65536);
int tileSize = Number("--tile", 64, 16, 1024);
int start = Number("--start", 0, 0, length - 1);
int frames = Number("--frames", length - start, 1, length - start);
string[] split = options.GetValueOrDefault("--worker", "0/1").Split('/');
if (split.Length != 2 || !int.TryParse(split[0], out int shard) || !int.TryParse(split[1], out int shards)
    || shard < 0 || shard >= shards || (worker && (assemble || encode)) || width % 9 != 0 || (encode && width % 2 != 0))
{
    throw new ArgumentException("Use width divisible by 9 (18 for H.264) and zero-based --worker I/N without --assemble or --encode.");
}

string output = Path.GetFullPath(args[0]);
int bounces = final ? 4 : 2;
string identity = $"pip-v1:{typeof(LanternShot).Module.ModuleVersionId}:{typeof(PathTracer).Module.ModuleVersionId}:{fps}:{samples}:{bounces}";
var queue = new MovieWorkQueue(Path.Combine(output, "tiles"), identity, width, height, length, tileSize);
var timer = Stopwatch.StartNew();
int rendered = 0;
int perFrame = queue.Items.Count / length;
for (int frame = start; frame < start + frames; frame++)
{
    var tiles = Enumerable.Range(frame * perFrame, perFrame).Select(i => queue.Items[i]).ToArray();
    if (!assemble)
    {
        var pending = tiles.Where(t => t.Index % shards == shard && !queue.IsComplete(t)).ToArray();
        if (pending.Length > 0)
        {
            var (scene, camera) = LanternShot.Evaluate(frame / (double)fps);
            using var tracer = new PathTracer(scene, camera, width, height, bounces, (uint)frame + 1);
            Parallel.ForEach(pending, tile =>
            {
                var pixels = new PathLayers[tile.Width * tile.Height];
                tracer.RenderTile(tile.X, tile.Y, tile.Width, tile.Height, samples, LanternShot.KeyLightMaterialId,
                    LanternShot.MaterialClay, LanternShot.MaterialLanternEmitter, pixels);
                queue.Publish(tile, MemoryMarshal.AsBytes(pixels.AsSpan()));
            });
            rendered += pending.Length;
        }
    }

    if (!worker)
    {
        var pixels = new PathLayers[width * height];
        foreach (var tile in tiles)
        {
            var data = MemoryMarshal.Cast<byte, PathLayers>(queue.Read(tile));
            for (int y = 0; y < tile.Height; y++)
            {
                data.Slice(y * tile.Width, tile.Width).CopyTo(pixels.AsSpan((tile.Y + y) * width + tile.X));
            }
        }
        Delivery.Write(Path.Combine(output, $"pip-{frame:D4}"), pixels, width, height, final, options.ContainsKey("--aovs"));
    }
    if (frame == start || frame % fps == fps - 1 || frame == start + frames - 1)
    {
        Console.WriteLine($"Frame {frame}, {rendered} new tiles, {timer.Elapsed.TotalSeconds:F2}s");
    }
}

if (encode)
{
    Delivery.Encode(output, start, frames);
}
