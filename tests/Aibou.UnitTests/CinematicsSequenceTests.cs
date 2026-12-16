using Aibou.Animation.Curves;
using Aibou.Cinematics;
using Aibou.Cinematics.Animation;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class CinematicsSequenceTests
{
    [Fact]
    public void TimecodeRoundTripsDropFrameMinuteBoundaries()
    {
        var rate = new FrameRate(30000, 1001);
        Assert.Equal("00:01:00;02", new Timecode(1800, rate, dropFrame: true).ToString());
        Assert.Equal(1800, Timecode.Parse("00:01:00;02", rate).FrameNumber);
        Assert.Throws<FormatException>(() => Timecode.Parse("00:01:00;00", rate));
        Assert.Equal(-1, Timecode.FromTicks(-1, new FrameRate(30), new FrameRate(30)).FrameNumber);
        Assert.Equal(-1800, Timecode.Parse("-00:01:00;02", rate).FrameNumber);
        var highRate = new FrameRate(60000, 1001);
        Assert.Equal("00:01:00;04", new Timecode(3600, highRate, dropFrame: true).ToString());
        Assert.Equal(3600, Timecode.Parse("00:01:00;04", highRate).FrameNumber);
    }

    [Fact]
    public void NestedSequenceEvaluatesHalfOpenClipsAndForwardEventsInStableOrder()
    {
        var rate = new FrameRate(30);
        var child = new SequenceDefinition(rate, 60)
            .AddFloatClip("actor.x", 0, 60, Linear(0f, 2f, 2f), priority: 1)
            .AddEvent(30, "child-event");
        var sequence = new SequenceDefinition(rate, 120)
            .AddFloatClip("actor.x", 0, 120, Linear(0f, -2f, 4f), priority: 0)
            .AddNested(30, child)
            .AddEvent(0, "start")
            .AddEvent(60, "root-event");

        float value = 5f;
        SequencePlayer player = sequence.Prepare().CreatePlayer(new SequenceFloatBinding("actor.x", () => value, x => value = x));
        List<string> fired = [];
        player.AdvanceTo(30, (name, _, _) => fired.Add(name));
        Assert.Equal(["start"], fired);
        Assert.Equal(2f, value, 4);
        player.AdvanceTo(60, (name, _, _) => fired.Add(name));
        Assert.Equal(2f, value, 4);
        Assert.Equal(["start", "child-event", "root-event"], fired);

        player.Seek(90);
        Assert.Equal(1f, value, 4);
        Assert.Equal(90, player.CurrentTick);
        Assert.Throws<ArgumentException>(() => sequence.Prepare().CreatePlayer());
    }

    [Fact]
    public void PreparationRejectsNestedCyclesAndOutOfRangeBindingsAreAtomic()
    {
        var rate = new FrameRate(24);
        var parent = new SequenceDefinition(rate, 48);
        var child = new SequenceDefinition(rate, 24);
        parent.AddNested(0, child);
        child.AddNested(0, parent);
        Assert.Throws<InvalidOperationException>(() => parent.Prepare());

        var invalidCurve = new FloatCurve();
        invalidCurve.AddKey(0f, float.NaN);
        var invalid = new SequenceDefinition(rate, 24).AddFloatClip("x", 0, 24, invalidCurve);
        Assert.Throws<InvalidOperationException>(() => invalid.Prepare());
    }

    [Fact]
    public void WarmedSequenceSamplingAllocatesNothing()
    {
        float value = 0f;
        SequencePlayer player = new SequenceDefinition(new FrameRate(60), 600)
            .AddFloatClip("x", 0, 600, Linear(0f, 1f, 10f))
            .Prepare()
            .CreatePlayer(new SequenceFloatBinding("x", () => value, x => value = x));

        AllocationGate.AssertZeroAllocation(() =>
        {
            player.Seek((player.CurrentTick + 1) % 600);
            _ = player.SampleCamera(player.CurrentTick, new(System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, 50f));
        }, warmupFrames: 10, measuredFrames: 100);
    }

    [Fact]
    public void CameraRigsValidateAndEvaluateDeterministically()
    {
        CameraRig lookAt = CameraRig.LookAt(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitY);
        CameraPose vertical = lookAt.Evaluate(0f).Normalize();
        CameraRig orbit = CameraRig.Orbit(System.Numerics.Vector3.Zero, 3f, 0f, MathF.PI / 2f);

        Assert.True(float.IsFinite(vertical.Rotation.W));
        Assert.True(float.IsFinite(orbit.Evaluate(0.5f).Position.Y));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SequenceDefinition(new FrameRate(30), 30)
            .AddCameraShot(0, 30, default));
    }

    [Fact]
    public void WarmedFixedStepReplayAllocatesNothing()
    {
        var plan = new SequenceDefinition(new FrameRate(60), 600).Prepare();
        var simulation = new CounterReplaySimulation();
        var replay = new SequenceReplay<int>(plan, simulation, new FrameRate(60), checkpointCapacity: 8, checkpointInterval: 30);
        long tick = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            tick = (tick + 1) % plan.DurationTicks;
            replay.ReplayTo(tick);
        }, warmupFrames: 10, measuredFrames: 100);
    }

    private sealed class CounterReplaySimulation : ISequenceReplaySimulation<int>
    {
        private int _value;

        public int Capture() => _value;
        public void Restore(int state) => _value = state;
        public void Step(long stepIndex) => _value++;
    }

    private static FloatCurve Linear(float startTime, float startValue, float endTime)
    {
        var curve = new FloatCurve();
        curve.AddKey(startTime, startValue);
        curve.AddKey(endTime, 2f);
        return curve;
    }
}
