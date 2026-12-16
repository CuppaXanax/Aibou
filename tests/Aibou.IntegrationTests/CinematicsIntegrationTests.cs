using System.Numerics;
using System.Text;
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
        using var replay = new SequenceReplay<int>(plan, simulation, new FrameRate(60), checkpointInterval: 30);

        replay.ReplayTo(120);
        int atFrame120 = simulation.Value;
        replay.ReplayTo(240);
        replay.ReplayTo(120);

        Assert.Equal(240, atFrame120);
        Assert.Equal(atFrame120, simulation.Value);
        Assert.True(replay.CheckpointCount >= 3);
    }

    [Fact]
    public void StatefulReplayMatchesForwardEvaluationAfterReverseSeekAndPreroll()
    {
        var plan = new SequenceDefinition(new FrameRate(30), 300).Prepare();
        var forwardSimulation = new StatefulSimulation();
        var seekSimulation = new StatefulSimulation();
        StatefulSimulation.State initialAfterPreroll;
        StatefulSimulation.State expectedAt60;
        StatefulSimulation.State expectedAtEnd;

        using (var forward = new SequenceReplay<StatefulSimulation.State>(plan, forwardSimulation,
                   new FrameRate(60), forwardSimulation, checkpointCapacity: 4, checkpointInterval: 10, preRollSteps: 5))
        using (var seek = new SequenceReplay<StatefulSimulation.State>(plan, seekSimulation,
                   new FrameRate(60), seekSimulation, checkpointCapacity: 4, checkpointInterval: 10, preRollSteps: 5))
        {
            initialAfterPreroll = forwardSimulation.Capture();
            Assert.Equal(initialAfterPreroll, seekSimulation.Capture());

            forward.ReplayTo(2);
            StatefulSimulation.State expectedWhileChildAlive = forwardSimulation.Capture();
            Assert.True(expectedWhileChildAlive.ChildAlive);
            Assert.Equal(1, expectedWhileChildAlive.SpawnedChildren);
            forward.ReplayTo(60);
            expectedAt60 = forwardSimulation.Capture();

            seek.ReplayTo(250);
            seek.ReplayTo(2);
            Assert.Equal(expectedWhileChildAlive, seekSimulation.Capture());
            seek.ReplayTo(60);
            Assert.Equal(expectedAt60, seekSimulation.Capture());

            forward.ReplayTo(300);
            seek.ReplayTo(300);
            expectedAtEnd = forwardSimulation.Capture();

            Assert.Equal(expectedAtEnd, seekSimulation.Capture());
            Assert.Equal(600, forward.CurrentStep);
            Assert.Equal(600, seek.CurrentStep);
            Assert.InRange(forward.CheckpointCount, 1, 4);
            Assert.InRange(seek.CheckpointCount, 1, 4);

            seek.Reset();
            Assert.Equal(initialAfterPreroll, seekSimulation.Capture());
            Assert.Equal(1, seekSimulation.SpawnCount);
        }

        Assert.Equal(1, forwardSimulation.DespawnCount);
        Assert.Equal(1, seekSimulation.DespawnCount);
        Assert.False(forwardSimulation.IsSpawned);
        Assert.False(seekSimulation.IsSpawned);
    }

    [Fact]
    public void PersistedTypedAnimationReloadsWithCameraLensControls()
    {
        var timeline = new AnimationTimeline();
        var curve = new Vector2Curve();
        curve.AddKey(0f, Vector2.Zero);
        curve.AddKey(2f, new Vector2(2f, 4f));
        timeline.AddVector2Track("offset", curve);
        timeline.Duration = 2f;

        CameraLens lens = new(36f, 18f, 50f, 2f, 4f, new Vector2(0.05f, -0.1f));
        var authored = new SequenceDefinition(new FrameRate(30), 60)
            .AddTimelineClip(0, 60, timeline,
                [new SequenceTrackBinding("ui.offset", "offset", SequenceTrackValueType.Vector2)],
                timing: new SequenceClipTiming(0.25f, 1f, SequenceEasing.SmoothStep))
            .AddCameraShot(0, 60, CameraRig.Static(new CameraPose(Vector3.Zero, Quaternion.Identity, lens)));

        byte[] bytes = SequenceJsonSerializer.Serialize(authored);
        SequencePlan initial = SequenceJsonSerializer.Deserialize(bytes).Prepare();
        var store = new SequencePlanStore(initial);
        Vector2 value = new(-1f, -1f);
        SequencePlayer player = store.Current.CreateTypedPlayer(
            new SequenceValueBinding("ui.offset", () => value, result => value = result));
        player.Seek(30);
        Assert.Equal(new Vector2(1.25f, 2.5f), value);
        Assert.Equal(lens, player.SampleCamera(30, new(Vector3.Zero, Quaternion.Identity, 45f)).Lens);
        Assert.True(store.TryReload(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes)), out string? error), error);
        Assert.Equal(2, store.Version);
        player.Reset();
        Assert.Equal(new Vector2(-1f, -1f), value);
    }

    private sealed class CounterSimulation : ISequenceReplaySimulation<int>
    {
        public int Value { get; private set; }

        public int Capture() => Value;

        public void Restore(int state) => Value = state;

        public void Step(long stepIndex) => Value++;
    }

    private sealed class StatefulSimulation :
        ISequenceReplaySimulation<StatefulSimulation.State>,
        ISequenceReplayLifetime
    {
        public readonly record struct State(long LastStep, float Position, int SpawnedChildren, bool ChildAlive);

        private State _state;

        public int SpawnCount { get; private set; }
        public int DespawnCount { get; private set; }
        public bool IsSpawned { get; private set; }

        public void Spawn()
        {
            Assert.False(IsSpawned);
            IsSpawned = true;
            _state = default;
            SpawnCount++;
        }

        public State Capture()
        {
            Assert.True(IsSpawned);
            return _state;
        }

        public void Restore(State state)
        {
            Assert.True(IsSpawned);
            _state = state;
        }

        public void Step(long stepIndex)
        {
            Assert.True(IsSpawned);
            _state = new(
                stepIndex,
                _state.Position + (stepIndex > 0 ? 1f : -1f) / 60f,
                _state.SpawnedChildren + (stepIndex == 2 ? 1 : 0),
                stepIndex >= 2 && stepIndex < 6);
        }

        public void Despawn()
        {
            Assert.True(IsSpawned);
            IsSpawned = false;
            DespawnCount++;
        }
    }
}
