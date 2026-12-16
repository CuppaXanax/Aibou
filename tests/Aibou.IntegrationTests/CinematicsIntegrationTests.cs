using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Cinematics;
using Aibou.Cinematics.Animation;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class CinematicsIntegrationTests
{
    [Fact]
    public void RationalTimecodeSequenceAndCameraRigReplayAtRandomAccessBoundaries()
    {
        var rootRate = new FrameRate(24);
        var childRate = new FrameRate(30000, 1001);
        var curve = new FloatCurve();
        curve.AddKey(0f, 0f);
        curve.AddKey(2f, 4f);
        var child = new SequenceDefinition(childRate, 74)
            .AddFloatClip("Seed-san.x", 0, 74, curve)
            .AddEvent(30, "beat");
        var sequence = new SequenceDefinition(rootRate, 72)
            .AddNested(12, child)
            .AddCameraShot(0, 48, CameraRig.Dolly(Vector3.Zero, new Vector3(8, 0, 0), Quaternion.Identity));

        float x = 0f;
        SequencePlayer player = sequence.Prepare().CreatePlayer(new SequenceFloatBinding("Seed-san.x", () => x, value => x = value));
        CameraPose fallback = new(Vector3.Zero, Quaternion.Identity, 45f);
        CameraPose middle = player.SampleCamera(24, fallback);
        player.Seek(24);
        float firstSample = x;
        player.Seek(24);

        Assert.Equal(4f, middle.Position.X, 4);
        Assert.Equal(firstSample, x);
        Assert.Equal("00:00:01:00", new Timecode(24, rootRate).ToString());

        List<string> events = [];
        player.AdvanceTo(24, (name, _, _) => events.Add(name));
        player.AdvanceTo(36, (name, _, _) => events.Add(name));
        Assert.Equal(["beat"], events);
        player.Reset();
        Assert.Equal(0f, x);
    }

    [Fact]
    public void FixedStepReplayRestoresCheckpointAndMatchesSequentialEvaluation()
    {
        var plan = new SequenceDefinition(new FrameRate(30), 300).Prepare();
        var simulation = new CounterSimulation();
        var replay = new SequenceReplay<int>(plan, simulation, new FrameRate(60), checkpointInterval: 30);

        replay.ReplayTo(120);
        int atFrame120 = simulation.Value;
        replay.ReplayTo(240);
        replay.ReplayTo(120);

        Assert.Equal(240, atFrame120);
        Assert.Equal(atFrame120, simulation.Value);
        Assert.True(replay.CheckpointCount >= 3);
    }

    private sealed class CounterSimulation : ISequenceReplaySimulation<int>
    {
        public int Value { get; private set; }

        public int Capture() => Value;

        public void Restore(int state) => Value = state;

        public void Step(long stepIndex) => Value++;
    }
}
