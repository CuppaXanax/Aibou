using System.Numerics;
using System.Text;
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
    public void TypedTimelineUsesRemappingEasingAndRestoresCapturedValues()
    {
        var timeline = new AnimationTimeline();
        var positionCurve = new Vector3Curve();
        positionCurve.AddKey(0f, Vector3.Zero);
        positionCurve.AddKey(4f, new Vector3(4f, 0f, 0f));
        timeline.AddVector3Track("root-position", positionCurve);
        var rotationCurve = new QuaternionCurve();
        rotationCurve.AddKey(0f, Quaternion.Identity);
        rotationCurve.AddKey(4f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f));
        timeline.AddQuaternionTrack("root-rotation", rotationCurve);
        timeline.Duration = 4f;

        var sequence = new SequenceDefinition(new FrameRate(30), 120)
            .AddTimelineClip(0, 120, timeline,
            [
                new SequenceTrackBinding("position", "root-position", SequenceTrackValueType.Vector3),
                new SequenceTrackBinding("rotation", "root-rotation", SequenceTrackValueType.Quaternion)
            ],
            timing: new SequenceClipTiming(0.5f, 1f, SequenceEasing.EaseInQuad));

        Vector3 position = new(10f, 0f, 0f);
        Quaternion rotation = Quaternion.Identity;
        SequencePlayer player = sequence.Prepare().CreateTypedPlayer(
            new SequenceValueBinding("position", () => position, value => position = value),
            new SequenceValueBinding("rotation", () => rotation, value => rotation = value));
        player.Seek(60);

        Assert.Equal(2.5f, position.X, 4);
        Assert.Equal(0f, position.Y, 4);
        float angle = 2f * MathF.Acos(Math.Clamp(Quaternion.Dot(Quaternion.Identity, rotation), -1f, 1f));
        Assert.Equal(MathF.PI * 0.3125f, angle, 3);

        player.Reset();
        Assert.Equal(new Vector3(10f, 0f, 0f), position);
        Assert.Equal(Quaternion.Identity, rotation);
    }

    [Fact]
    public void ScalarAndTimelineClipsShareOnePriorityOrder()
    {
        var timeline = new AnimationTimeline();
        var timelineCurve = new FloatCurve();
        timelineCurve.AddKey(0f, 20f);
        timelineCurve.AddKey(2f, 20f);
        timeline.AddFloatTrack("value", timelineCurve);
        timeline.Duration = 2f;
        var scalarCurve = new FloatCurve();
        scalarCurve.AddKey(0f, 10f);
        scalarCurve.AddKey(2f, 10f);

        var sequence = new SequenceDefinition(new FrameRate(30), 60)
            .AddTimelineClip(0, 60, timeline,
                [new SequenceTrackBinding("value", "value", SequenceTrackValueType.Float)], priority: 0)
            .AddFloatClip("value", 0, 60, scalarCurve, priority: 1);
        float value = 0f;
        SequencePlayer player = sequence.Prepare().CreateTypedPlayer(
            new SequenceValueBinding("value", () => value, result => value = result));

        player.Seek(30);

        Assert.Equal(10f, value);
    }

    [Fact]
    public void SequenceJsonRoundTripsDeterministicallyAndReloadIsTransactional()
    {
        var rate = new FrameRate(30);
        var originalCurve = Linear(0f, 0f, 4f);
        var original = new SequenceDefinition(rate, 120)
            .AddFloatClip("value", 0, 120, originalCurve, timing: new SequenceClipTiming(0.25f, 1f, SequenceEasing.EaseInOutQuad))
            .AddEvent(30, "beat", tag: 4, payload: 0.5f)
            .AddCameraShot(0, 120, CameraRig.Dolly(Vector3.Zero, Vector3.UnitX, Quaternion.Identity,
                new CameraLens(36f, 20f, 50f, 1.8f, 3f, new Vector2(0.1f, -0.2f))),
                timing: new SequenceClipTiming(0.1f, 0.9f, SequenceEasing.EaseOutQuad));

        var timeline = new AnimationTimeline();
        var curve = new Vector3Curve();
        curve.AddKey(0f, Vector3.Zero);
        curve.AddKey(2f, Vector3.One);
        timeline.AddVector3Track("translation", curve);
        var color = new Vector4Curve();
        color.AddKey(0f, Vector4.Zero);
        color.AddKey(2f, Vector4.One);
        timeline.AddVector4Track("color", color);
        var child = new SequenceDefinition(rate, 60)
            .AddTimelineClip(0, 60, timeline,
            [
                new SequenceTrackBinding("actor.position", "translation", SequenceTrackValueType.Vector3),
                new SequenceTrackBinding("actor.color", "color", SequenceTrackValueType.Vector4)
            ]);
        original.AddNested(30, child);

        byte[] serialized = SequenceJsonSerializer.Serialize(original);
        SequenceDefinition reloaded = SequenceJsonSerializer.Deserialize(serialized);
        byte[] serializedAgain = SequenceJsonSerializer.Serialize(reloaded);
        Assert.Equal(Encoding.UTF8.GetString(serialized), Encoding.UTF8.GetString(serializedAgain));
        Assert.Equal(1, reloaded.Prepare().TimelineClipCount);

        float value = 10f;
        Vector3 actorPosition = Vector3.Zero;
        Vector4 actorColor = Vector4.Zero;
        SequencePlan initialPlan = original.Prepare();
        SequencePlayer oldPlayer = initialPlan.CreateTypedPlayer(
            new SequenceValueBinding("value", () => value, result => value = result),
            new SequenceValueBinding("actor.position", () => actorPosition, result => actorPosition = result),
            new SequenceValueBinding("actor.color", () => actorColor, result => actorColor = result));
        var store = new SequencePlanStore(initialPlan);
        byte[] replacement = SequenceJsonSerializer.Serialize(new SequenceDefinition(rate, 120)
            .AddFloatClip("value", 0, 120, Linear(0f, 10f, 4f)));

        Assert.True(store.TryReload(replacement, out string? reloadError), reloadError);
        Assert.Equal(2, store.Version);
        SequencePlan publishedPlan = store.Current;
        Assert.False(store.TryReload(Encoding.UTF8.GetBytes("{"), out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Same(publishedPlan, store.Current);
        Assert.Equal(2, store.Version);

        oldPlayer.Seek(30);
        Assert.Equal(0.6875f, value, 4);
        oldPlayer.Reset();
        Assert.Equal(10f, value);
    }

    [Fact]
    public void CameraLensPreservesFilmbackAndFocusControls()
    {
        var lens = new CameraLens(36f, 18f, 50f, 1.4f, 2.5f, new Vector2(0.1f, -0.15f));
        CameraPose pose = CameraRig.Dolly(Vector3.Zero, Vector3.UnitX, Quaternion.Identity, lens).Evaluate(0.5f).Normalize();

        Assert.Equal(lens, pose.Lens);
        Assert.Equal(2f * MathF.Atan(18f / 100f) * 180f / MathF.PI, pose.VerticalFieldOfView, 4);

        SequencePlayer player = new SequenceDefinition(new FrameRate(30), 30)
            .AddCameraShot(0, 30, CameraRig.Dolly(Vector3.Zero, new Vector3(10f, 0f, 0f), Quaternion.Identity, lens),
                timing: new SequenceClipTiming(0f, 1f, SequenceEasing.EaseInQuad))
            .Prepare()
            .CreatePlayer();
        Assert.Equal(2.5f, player.SampleCamera(15, new(Vector3.Zero, Quaternion.Identity, lens)).Position.X, 4);
    }

    [Fact]
    public void WarmedTypedTimelineSamplingAllocatesNothing()
    {
        var timeline = new AnimationTimeline();
        var curve = new Vector3Curve();
        curve.AddKey(0f, Vector3.Zero);
        curve.AddKey(10f, new Vector3(10f, 0f, 0f));
        timeline.AddVector3Track("position", curve);
        timeline.Duration = 10f;
        var sequence = new SequenceDefinition(new FrameRate(60), 600)
            .AddTimelineClip(0, 600, timeline,
                [new SequenceTrackBinding("position", "position", SequenceTrackValueType.Vector3)]);
        Vector3 position = Vector3.Zero;
        SequencePlayer player = sequence.Prepare().CreateTypedPlayer(
            new SequenceValueBinding("position", () => position, value => position = value));
        long tick = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            tick = (tick + 1) % 600;
            player.Seek(tick);
        }, warmupFrames: 10, measuredFrames: 100);
    }

    [Fact]
    public void WarmedFixedStepReplayAllocatesNothing()
    {
        var plan = new SequenceDefinition(new FrameRate(60), 600).Prepare();
        var simulation = new CounterReplaySimulation();
        using var replay = new SequenceReplay<int>(plan, simulation, new FrameRate(60), checkpointCapacity: 8, checkpointInterval: 30);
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
