using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.GameApplication;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.RHI.D3D12;
using SixPence;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

if (args.FirstOrDefault() == "--render")
{
    Demos.Render(args.ElementAtOrDefault(1) ?? @"artifacts\demos");
    return 0;
}
string? Option(string name)
{
    int at = Array.IndexOf(args, name);
    return at < 0 ? null : at + 1 < args.Length ? args[at + 1] : throw new ArgumentException($"Supply a value after {name}");
}
Song.Event[]? song = null;
int? pickups = null;
int guitarVolume = 100;
float? repeat = null;
bool practise = args.Contains("--practice");
try
{
    if (Option("--guitar-volume") is string level && (!int.TryParse(level, out guitarVolume) || guitarVolume is < 0 or > 100))
    {
        throw new ArgumentException("--guitar-volume needs a percentage from 0 to 100");
    }

    if (Option("--long-echo") is string gap)
    {
        repeat = float.TryParse(gap, System.Globalization.CultureInfo.InvariantCulture, out float s) && s is >= Rig.ShortestEcho and <= Rig.LongestEcho
            ? s : throw new ArgumentException($"--long-echo needs seconds from {Rig.ShortestEcho} to {Rig.LongestEcho}");
    }

    if (Option("--pickups") is string wiring)
    {
        int bits = 0;
        foreach (string part in wiring.ToLowerInvariant().Split(','))
        {
            int coil = Array.IndexOf(["neck", "middle", "bridge"], part.TrimStart('-'));
            if (coil < 0)
            {
                throw new ArgumentException("Pickups look like: neck,-middle (a minus reverses the phase)");
            }

            bits |= (part[0] == '-' ? 9 : 1) << coil;
        }
        pickups = bits;
    }
    if (practise && !args.Contains("--song"))
    {
        throw new ArgumentException("--practice needs a song: --song song.mid --practice");
    }

    if (Option("--song") is string path)
    {
        var midiFile = new Song(File.ReadAllBytes(path));
        int? number = Option("--track") is not string text ? null : int.TryParse(text, out int n) ? n : throw new ArgumentException("--track needs a number");
        foreach (var t in midiFile.Tracks.Where(t => t.Notes > 0))
        {
            Console.WriteLine($"{t.Number,3}  {t.Name,-24} {t.Notes,5} notes, {t.Playable} in guitar range");
        }

        var track = midiFile.Pick(number);
        Console.WriteLine($"{(practise ? "Ready to practise" : "Playing")} track {track.Number}: {track.Name}");
        song = Song.Arrange(track);
        if (Option("--wav") is string output)
        {
            SongPlayer.Render(song, output, pickups ?? 6, guitarVolume / 100f, repeat);
            return 0;
        }

        PracticeLog.Remember(path, track.Number);
    }
}
catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}
int index = Array.IndexOf(args, "--midi");
if (index == args.Length - 1 && index >= 0) { Console.Error.WriteLine("Supply a device name after --midi"); return 2; }
using var audio = new Wasapi();
audio.Live.Rig.GuitarVolume = guitarVolume / 100f;
using var midi = new MidiInput(audio.Live, index >= 0 ? args[index + 1] : "");
midi.Refresh();
Console.WriteLine($"Input: {audio.Live.Device}");
if (args.Contains("--audio-check"))
{
    audio.Live.Rig.Volume = .08f;
    audio.Live.Keys.Send(0x703c90);
    Thread.Sleep(1800);
    audio.Live.Keys.Send(0x3c80);
    Thread.Sleep(500);
    return audio.Failed ? 1 : 0;
}
var builder = GameApplicationBuilder.Create([]).Configure(o => o.Name = "SixPence");
bool smoke = args.Contains("--smoke");
if (repeat is float time)
{
    audio.Live.Rig.Repeats = true;
    audio.Live.Rig.RepeatTime = time;
}
if (pickups is int chosen)
{
    audio.Live.Rig.Switches = chosen;
}

var lesson = song ?? PracticeLog.Recall();
var practice = lesson == null ? null : new Practice(lesson);
var log = practice == null ? null : new PracticeLog(practice);
if (song != null && !practise)
{
    SongPlayer.Play(audio.Live, song);
}

var game = new Game(audio.Live, practice);
if (smoke && practise)
{
    game.TogglePractice();
}

builder.HostBuilder.AddContentSystem(o => o.ContentRoot = AppContext.BaseDirectory)
    .UseWindowsPlatform(o => { o.Title = "SixPence"; o.Width = 1280; o.Height = 800; })
    .UseD3D12RHI()
    .AddRenderGraph(o => o.ClearColor = Game.Canvas)
    .AddUiOverlay(12000)
    .UseFrameMiddleware(s => new GameLoop(game, s, () =>
    {
        midi.Refresh();
        log?.Save();
    }, smoke));
using var application = builder.Build();
int result = application.RunMain();
return smoke && (audio.Failed || audio.Frames == 0 || game.Drawn == 0 || game.Dropped != 0) ? 1 : result;
