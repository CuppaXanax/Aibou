using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Tool;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LiveSessionTests
{
    private enum Mood
    {
        Calm,
        Angry
    }

    private struct Heart
    {
        public float Love;
        public float Broken;
        public Mood Mood;
        public Vector2 Look;
        public int? Gift;
        public bool Met { get; set; }
    }

    [Fact]
    public void World_inspector_reports_names_and_parented_positions()
    {
        using IAibouHost host = new AibouHostBuilder().AddWorld().Build();
        EntityWorld world = host.Services.GetRequiredService<EntityWorld>();
        EntityId room = world.Spawn("Room", new Transform(new Vector3(10, 0, 0), Quaternion.Identity, Vector3.One)).Id;
        EntityId moira = world.Spawn("Moira", new Transform(new Vector3(-1.5f, 0, 2), Quaternion.Identity, Vector3.One)).Id;
        world.SetParent(moira, room);

        JsonElement state = Inspect(host, new SessionInspectRequest(false, "Moira"));

        Assert.Equal(1, state.GetProperty("entities").GetArrayLength());
        JsonElement entity = state.GetProperty("entities")[0];
        Assert.Equal("Moira", entity.GetProperty("name").GetString());
        Assert.Equal("[-1.5,0,2]", entity.GetProperty("position").GetRawText());
        Assert.Equal("[8.5,0,2]", entity.GetProperty("worldPosition").GetRawText());
        Assert.False(entity.TryGetProperty("components", out _));
    }

    [Fact]
    public void World_inspector_dumps_component_fields_as_readable_json()
    {
        using IAibouHost host = new AibouHostBuilder().AddWorld().Build();
        EntityWorld world = host.Services.GetRequiredService<EntityWorld>();
        EntityId moira = world.Spawn("Moira").Id;
        world.Table<Heart>().Set(moira, new Heart
        {
            Love = 0.5f,
            Broken = float.NaN,
            Mood = Mood.Angry,
            Look = new Vector2(1, 2),
            Gift = null,
            Met = true
        });
        world.Spawn("Lamp");

        JsonElement entities = Inspect(host, new SessionInspectRequest(true, null)).GetProperty("entities");

        JsonElement heart = entities[0].GetProperty("components").GetProperty(typeof(Heart).FullName!);
        Assert.Equal(
            """{"Love":0.5,"Broken":"NaN","Mood":"Angry","Look":[1,2],"Gift":null,"Met":true}""", heart.GetRawText());
        Assert.Empty(entities[1].GetProperty("components").EnumerateObject());
    }

    [Fact]
    public void Session_input_holds_only_the_named_inputs_and_produces_edges()
    {
        var state = new SimulatedInputState();
        ISessionInput input = state;

        input.NextFrame(["space", "MouseLeft"], new Vector2(4, 6));
        Assert.True(state.WasKeyPressed(KeyCode.Space));
        Assert.True(state.WasMouseButtonPressed(MouseButton.Left));
        Assert.Equal(new Vector2(4, 6), state.MouseDelta);

        input.NextFrame(["Space"], null);
        Assert.True(state.IsKeyDown(KeyCode.Space));
        Assert.False(state.WasKeyPressed(KeyCode.Space));
        Assert.True(state.WasMouseButtonReleased(MouseButton.Left));
        Assert.Equal(new Vector2(4, 6), state.MousePosition);

        input.NextFrame([], null);
        Assert.True(state.WasKeyReleased(KeyCode.Space));
        Assert.False(input.IsSupported("32"));
        Assert.False(input.IsSupported("Left,Right"));
    }

    [Fact]
    public void Simulation_random_is_a_fixed_sequence_per_seed()
    {
        var first = new SimulationRandom(42);
        var second = new SimulationRandom(42);
        var other = new SimulationRandom(43);
        float[] values = [.. Enumerable.Range(0, 1000).Select(_ => first.NextSingle())];

        Assert.Equal(values, Enumerable.Range(0, 1000).Select(_ => second.NextSingle()));
        Assert.NotEqual(values, Enumerable.Range(0, 1000).Select(_ => other.NextSingle()));
        Assert.All(values, static value => Assert.InRange(value, 0f, 0.99999997f));
    }

    [Fact]
    public void Build_errors_become_distinct_located_diagnostics()
    {
        const string Error = @"game\Story.cs(12,7): error CS0103: The name 'oops' does not exist [game\Game.csproj]";
        JsonArray errors = PlayCommand.ParseBuildErrors(
            $"  Restored\r\n{Error}\r\ngame\\Story.cs(3,1): warning CS0168: unused [game\\Game.csproj]\r\n{Error}\r\n");

        JsonNode error = Assert.Single(errors)!;
        Assert.Equal(@"game\Story.cs", (string?)error["file"]);
        Assert.Equal(12, (int?)error["line"]);
        Assert.Equal("CS0103", (string?)error["code"]);
        Assert.Equal("The name 'oops' does not exist", (string?)error["message"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../other")]
    [InlineData("a b")]
    public void Session_names_cannot_escape_the_pipe_or_log_name(string name) =>
        Assert.Equal("invalid_session_name", Assert.Throws<ToolException>(() => SessionClient.PipeName(name)).Code);

    private static JsonElement Inspect(IAibouHost host, SessionInspectRequest request)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Assert.Single(host.Services.GetServices<ISessionInspector>()).Write(writer, request);
        }
        return JsonDocument.Parse(stream.ToArray()).RootElement;
    }
}
