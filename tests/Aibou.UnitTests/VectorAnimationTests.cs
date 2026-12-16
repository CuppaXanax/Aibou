using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorAnimationTests
{
    [Fact]
    public void TrackInterpolatesTransformAndWrapsRotationByShortestArc()
    {
        VectorTransformTrack track = new("hero", [
            new VectorTransformKeyframe(0, new(Vector2.Zero, MathF.PI * 1.9f, Vector2.One)),
            new VectorTransformKeyframe(2, new(new Vector2(20, 10), MathF.PI * 0.1f, new Vector2(3, 5)))
        ]);

        VectorTransform2D middle = track.Sample(1);

        Assert.Equal(new Vector2(10, 5), middle.Position);
        Assert.Equal(new Vector2(2, 3), middle.Scale);
        Assert.InRange(MathF.Abs(MathF.Abs(middle.Rotation) - MathF.Tau), 0, .001f);
    }

    [Fact]
    public void MovieValidatesCyclesAndMissingAnimationTargets()
    {
        VectorSymbol a = new("a", 10, 10);
        VectorSymbol b = new("b", 10, 10);
        a.Add(new VectorSymbolInstance(b, VectorTransform2D.Identity));
        b.Add(new VectorSymbolInstance(a, VectorTransform2D.Identity));

        Assert.Throws<ArgumentException>(() => new VectorMovie([a, b]));

        VectorSymbol missing = new VectorSymbol("missing", 10, 10)
            .Animate(new VectorTransformTrack("absent", [new VectorTransformKeyframe(0, VectorTransform2D.Identity)]));
        Assert.Throws<ArgumentException>(() => new VectorMovie([missing]));

        VectorSymbol published = new("published", 10, 10);
        _ = new VectorMovie([published]);
        Assert.Throws<InvalidOperationException>(() => published.Add(
            new VectorPathElement(VectorSvgImporter.ParsePath("M0 0 L1 0 L1 1 Z"),
                DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity)));
    }

    [Fact]
    public void SvgImporterBuildsCurvedPathsAndRejectsUnsupportedCommands()
    {
        DrawingPath path = VectorSvgImporter.ParsePath("M2 3 h8 v5 q-4 3 -8 0 z");
        Assert.True(path.Bounds.Width > 0);
        Assert.True(path.Bounds.Height > 0);
        Assert.Throws<FormatException>(() => VectorSvgImporter.ParsePath("M0 0 S1 1 2 2"));
    }

    [Fact]
    public void ScriptsDispatchCrossedFramesOnlyAndInOrder()
    {
        List<int> fired = [];
        VectorSymbol symbol = new VectorSymbol("scripted", 10, 10, framesPerSecond: 10, frameCount: 6)
            .OnFrame(2, context => fired.Add(context.Frame))
            .OnFrame(4, context => fired.Add(context.Frame));
        VectorMovie movie = new([symbol]);

        movie.DispatchScripts("scripted", 0.1f, 0.4f);
        movie.DispatchScripts("scripted", 0.4f, 0.5f);

        Assert.Equal([2, 4], fired);
    }

    [Fact]
    public void TransformSamplingHasNoWarmedAllocations()
    {
        VectorTransformTrack track = new("sprite", [
            new VectorTransformKeyframe(0, VectorTransform2D.Identity),
            new VectorTransformKeyframe(1, new(new Vector2(8, 4), .5f, new Vector2(2)))
        ]);
        VectorTransform2D result = default;
        AllocationGate.AssertZeroAllocation(() => result = track.Sample(.37f));
        Assert.True(result.Position.X > 0);
    }

    [Fact]
    public void ExistingAnimationTimelineCanDriveVectorTransform()
    {
        AnimationTimeline timeline = new();
        int positionIndex = timeline.AddVector2Track("position", new Vector2Curve([
            new Keyframe<Vector2>(0, Vector2.Zero),
            new Keyframe<Vector2>(1, new Vector2(30, 10))
        ]));
        FloatCurve rotation = new();
        rotation.AddKey(0, 0);
        rotation.AddKey(1, MathF.PI);
        int rotationIndex = timeline.AddFloatTrack("rotation", rotation);
        VectorTransformTrack track = VectorTransformTrack.FromTimeline("item", timeline, positionIndex, rotationIndex);

        VectorTransform2D transform = track.Sample(.5f);

        Assert.Equal(new Vector2(15, 5), transform.Position);
        Assert.Equal(MathF.PI / 2, transform.Rotation, 4);
        AllocationGate.AssertZeroAllocation(() => transform = track.Sample(.37f));
        Assert.True(transform.Position.X > 0);
    }

    [Fact]
    public void RigResolvesParentedBonesAndSolvesReachableTarget()
    {
        VectorRig rig = new([
            new VectorRigBone("root", null, new Vector2(2, 0), 0, 10),
            new VectorRigBone("hand", "root", new Vector2(5, 0), 0, 4)
        ]);
        VectorRigPose pose = rig.Evaluate();
        Assert.True(pose.TryGetTransform("hand", out VectorTransform2D hand));
        Assert.Equal(new Vector2(7, 0), hand.Position);
        VectorRigPose reusablePose = rig.CreatePose();
        AllocationGate.AssertZeroAllocation(() => rig.Evaluate(reusablePose));
        Assert.True(reusablePose.TryGetTransform("hand", out hand));
        Assert.Equal(new Vector2(7, 0), hand.Position);

        (float root, float joint) = VectorRig.SolveTwoBone(new Vector2(8, 0), 5, 5);
        Assert.True(float.IsFinite(root));
        Assert.True(float.IsFinite(joint));
    }
}
