using System.IO.Pipes;
using System.Numerics;
using System.Text.Json;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.GameApplication;
using Aibou.Testing;
using Xunit;

namespace Aibou.GameApplication.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("aibou-session-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Starts_paused_and_advances_exactly_the_requested_frames()
    {
        using var session = new Session();

        Assert.Equal(0, session.Send("""{"protocol":1,"command":"status"}""").GetProperty("frame").GetInt32());
        JsonElement advanced = session.Send("""{"protocol":1,"command":"advance","frames":7}""");

        Assert.Equal(7, advanced.GetProperty("frame").GetInt32());
        Assert.Equal(7, advanced.GetProperty("framesAdvanced").GetInt32());
        Assert.Equal(7, session.Game.Ticks);
    }

    [Fact]
    public void Until_choice_stops_on_the_frame_the_choice_appears_and_choosing_reaches_the_game()
    {
        using var session = new Session();

        JsonElement advanced = session.Send("""{"protocol":1,"command":"advance","frames":100,"untilChoice":true}""");
        JsonElement again = session.Send("""{"protocol":1,"command":"advance","frames":100,"untilChoice":true}""");
        JsonElement chosen = session.Send("""{"protocol":1,"command":"choose","number":2}""");

        Assert.Equal("choice", advanced.GetProperty("stoppedBy").GetString());
        Assert.Equal(StoryGame.ChoiceFrame, advanced.GetProperty("frame").GetInt32());
        Assert.Equal("ask", advanced.GetProperty("choices")[0].GetProperty("id").GetString());
        Assert.Equal(0, again.GetProperty("framesAdvanced").GetInt32());
        Assert.Equal("leave", chosen.GetProperty("chosen").GetProperty("id").GetString());
        Assert.Equal("leave", session.Game.Chosen);
    }

    [Theory]
    [InlineData("""{"protocol":1,"command":"advance","frames":0}""", "invalid_frames")]
    [InlineData("""{"protocol":1,"command":"advance","frames":2,"untilChoice":true}""", "choice_not_reached")]
    [InlineData("""{"protocol":1,"command":"advance","hold":["Bogus"]}""", "unknown_input")]
    [InlineData("""{"protocol":1,"command":"advance","pointer":[1]}""", "invalid_pointer")]
    [InlineData("""{"protocol":1,"command":"choose","number":1}""", "no_choices")]
    [InlineData("""{"protocol":1,"command":"capture","path":"x.png"}""", "capture_unsupported")]
    [InlineData("""{"protocol":1,"command":"dance"}""", "unknown_command")]
    [InlineData("""{"protocol":99,"command":"status"}""", "protocol_mismatch")]
    [InlineData("not json", "invalid_request")]
    public void Bad_requests_return_a_code_and_leave_the_session_usable(string request, string code)
    {
        using var session = new Session();

        Assert.Equal(code, session.SendExpectingError(request).GetProperty("code").GetString());
        session.Send("""{"protocol":1,"command":"advance"}""");
    }

    [Fact]
    public void Choosing_an_option_that_is_not_offered_lists_the_ones_that_are()
    {
        using var session = new Session();
        session.Send("""{"protocol":1,"command":"advance","frames":100,"untilChoice":true}""");

        JsonElement error = session.SendExpectingError("""{"protocol":1,"command":"choose","number":3}""");

        Assert.Equal("invalid_choice", error.GetProperty("code").GetString());
        Assert.Contains("'leave'", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Null(session.Game.Chosen);
    }

    [Fact]
    public void A_crash_reports_its_source_and_the_game_can_still_be_inspected()
    {
        using var session = new Session(game => game.CrashFrame = 3);

        JsonElement error = session.SendExpectingError("""{"protocol":1,"command":"advance","frames":10}""");
        JsonElement next = session.SendExpectingError("""{"protocol":1,"command":"advance"}""");
        JsonElement inspected = session.Send("""{"protocol":1,"command":"inspect"}""");

        JsonElement exception = error.GetProperty("exception");
        Assert.Equal("game_exception", error.GetProperty("code").GetString());
        Assert.Equal(typeof(FileNotFoundException).FullName, exception.GetProperty("type").GetString());
        Assert.Equal("moira.png", exception.GetProperty("asset").GetString());
        Assert.EndsWith("SessionTests.cs", exception.GetProperty("file").GetString(), StringComparison.Ordinal);
        Assert.True(exception.GetProperty("line").GetInt32() > 0);
        Assert.Equal("game_exception", next.GetProperty("code").GetString());
        Assert.Equal(3, inspected.GetProperty("state").GetProperty("story").GetProperty("ticks").GetInt32());
    }

    [Fact]
    public void A_startup_failure_is_reported_to_the_client()
    {
        using var session = new Session(game => game.FailStart = true);

        JsonElement error = session.SendExpectingError("""{"protocol":1,"command":"status"}""");

        Assert.Equal("game_start_failed", error.GetProperty("code").GetString());
        Assert.Contains("no save slot", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Replaying_a_recording_reproduces_seed_input_and_choices()
    {
        string path = Path.Combine(_directory, "run.json");
        string expected;
        using (var recorded = new Session(null, "--aibou-seed", "42", "--aibou-record", path))
        {
            recorded.Send("""{"protocol":1,"command":"advance","frames":5}""");
            recorded.Send("""{"protocol":1,"command":"advance","frames":100,"untilChoice":true,"hold":["Right"],"pointer":[3,4]}""");
            recorded.Send("""{"protocol":1,"command":"choose","id":"ask"}""");
            recorded.Send("""{"protocol":1,"command":"advance","frames":6,"hold":["Space"]}""");
            expected = string.Join('\n', recorded.Game.History);
        }

        using var replayed = new Session(null, "--aibou-replay", path);
        // Uneven steps: replay must not depend on how the frames are grouped into commands.
        replayed.Send("""{"protocol":1,"command":"advance","frames":7}""");
        Assert.Equal(
            "replay_active",
            replayed.SendExpectingError("""{"protocol":1,"command":"advance","hold":["Left"]}""").GetProperty("code").GetString());
        JsonElement end = replayed.Send("""{"protocol":1,"command":"advance","frames":9}""");

        Assert.Equal(16, end.GetProperty("frame").GetInt32());
        Assert.Equal(expected, string.Join('\n', replayed.Game.History));
        Assert.Equal("ask", replayed.Game.Chosen);
        replayed.Send("""{"protocol":1,"command":"advance","hold":["Left"]}""");
    }

    [Fact]
    public void Replay_fails_when_the_recorded_choice_is_not_offered()
    {
        string path = Path.Combine(_directory, "run.json");
        using (var recorded = new Session(null, "--aibou-record", path))
        {
            recorded.Send("""{"protocol":1,"command":"advance","frames":100,"untilChoice":true}""");
            recorded.Send("""{"protocol":1,"command":"choose","id":"ask"}""");
        }

        using var replayed = new Session(game => game.OfferChoices = false, "--aibou-replay", path);
        JsonElement error = replayed.SendExpectingError("""{"protocol":1,"command":"advance","frames":20}""");

        Assert.Equal("replay_diverged", error.GetProperty("code").GetString());
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task RunMain_serves_a_client_and_stop_interrupts_a_running_advance()
    {
        string pipe = $"aibou-test-{Guid.NewGuid():N}";
        using var game = new StoryGame { OfferChoices = false };
        using GameApplication app = Session.Build(game, "--aibou-run", "session", "--aibou-session", pipe);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task<int> running = Task.Factory.StartNew(
            () => app.RunMain(timeout.Token), timeout.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        JsonElement status = await SendAsync(pipe, """{"protocol":1,"command":"status"}""", timeout.Token);
        game.TickDelay = TimeSpan.FromMilliseconds(1);
        Task<JsonElement> advance = SendAsync(pipe, """{"protocol":1,"command":"advance","frames":1000000}""", timeout.Token);
        while (game.Ticks == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), timeout.Token);
        }
        JsonElement stopped = await SendAsync(pipe, """{"protocol":1,"command":"stop"}""", timeout.Token);

        Assert.Equal(0, status.GetProperty("frame").GetInt32());
        Assert.Equal("cancelled", (await advance).GetProperty("stoppedBy").GetString());
        Assert.True(stopped.GetProperty("ok").GetBoolean());
        Assert.Equal(0, await running);
    }

    private static async Task<JsonElement> SendAsync(string pipe, string request, CancellationToken cancellationToken)
    {
        await using var client = new NamedPipeClientStream(
            ".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(cancellationToken);
        await using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, leaveOpen: true);
        await writer.WriteLineAsync(request.AsMemory(), cancellationToken);
        return JsonDocument.Parse((await reader.ReadLineAsync(cancellationToken))!).RootElement;
    }

    private sealed class Session : IDisposable
    {
        private readonly GameApplication _application;
        private readonly SessionRunner _runner;

        public Session(Action<StoryGame>? configure = null, params string[] args)
        {
            configure?.Invoke(Game);
            _application = Build(Game, ["--aibou-run", "session", "--aibou-session", "unused", .. args]);
            string? replay = _application.Host.Services.GetRequiredService<AibouRunOptions>().ReplayPath;
            _runner = new SessionRunner(_application, replay is null ? null : SessionRecording.Load(replay));
            _runner.Start();
        }

        public StoryGame Game { get; } = new();

        public static GameApplication Build(StoryGame game, params string[] args)
        {
            GameApplicationBuilder builder = GameApplicationBuilder.Create(args);
            builder.HostBuilder
                .AddSubsystem(_ => game)
                .AddSingleton<ISessionInput>(game)
                .AddSingleton<ISessionChoices>(game)
                .AddSingleton<ISessionInspector>(game);
            return builder.Build();
        }

        public JsonElement Send(string request)
        {
            JsonElement response = JsonDocument.Parse(_runner.Execute(request)).RootElement;
            Assert.True(response.GetProperty("ok").GetBoolean(), response.GetRawText());
            return response;
        }

        public JsonElement SendExpectingError(string request)
        {
            JsonElement response = JsonDocument.Parse(_runner.Execute(request)).RootElement;
            Assert.False(response.GetProperty("ok").GetBoolean(), response.GetRawText());
            return response.GetProperty("error");
        }

        public void Dispose() => _application.Dispose();
    }

    private sealed class StoryGame : IEngineSubsystem, ISessionInput, ISessionChoices, ISessionInspector
    {
        public const int ChoiceFrame = 10;

        private readonly List<SessionChoice> _choices = [];
        private SimulationRandom? _random;
        private string _input = "";
        private volatile int _ticks;

        public int Ticks => _ticks;
        public int CrashFrame { get; set; }
        public bool FailStart { get; set; }
        public bool OfferChoices { get; set; } = true;
        public TimeSpan TickDelay { get; set; }
        public string? Chosen { get; private set; }
        public List<string> History { get; } = [];

        string IEngineSubsystem.Name => "Story";
        string ISessionInspector.Name => "story";
        public int ExecutionOrder => 0;
        public IReadOnlyList<SessionChoice> Current => _choices;

        public void Initialize(IAibouServiceProvider services)
        {
            _random = services.GetRequiredService<SimulationRandom>();
            if (FailStart)
            {
                throw new InvalidOperationException("no save slot");
            }
        }

        public void Tick(FrameContext context)
        {
            _ticks++;
            if (_ticks == CrashFrame)
            {
                throw new FileNotFoundException("Missing portrait.", "moira.png");
            }
            if (TickDelay > TimeSpan.Zero)
            {
                Thread.Sleep(TickDelay);
            }
            History.Add($"{_ticks} {_random!.NextSingle():R} {_input} {Chosen}");
            if (OfferChoices && _ticks == ChoiceFrame)
            {
                _choices.Add(new SessionChoice("ask", "Ask"));
                _choices.Add(new SessionChoice("leave", "Leave"));
            }
        }

        public void Choose(int index)
        {
            Chosen = _choices[index].Id;
            _choices.Clear();
        }

        public bool IsSupported(string name) => name is "Left" or "Right" or "Space";

        public void NextFrame(IReadOnlyList<string> held, Vector2? pointer) =>
            _input = $"{string.Join('+', held)}@{pointer}";

        public void Write(Utf8JsonWriter writer, SessionInspectRequest request)
        {
            writer.WriteStartObject();
            writer.WriteNumber("ticks", _ticks);
            writer.WriteEndObject();
        }

        public void Shutdown()
        {
        }

        public void Dispose()
        {
        }
    }
}
