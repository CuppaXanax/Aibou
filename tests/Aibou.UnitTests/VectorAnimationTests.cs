using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aibou.Animation.Curves;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VectorAnimationTests
{
    [Fact]
    public void EditablePathDataRoundTripsMixedCurvesAndContoursWithoutFlattening()
    {
        var path = VectorSvgImporter.ParsePath("M-1.125 2L1e-8 4Q5 6 7 8C9 10 11 12 13 14ZM3 2L8 4Z");
        var restored = VectorSvgImporter.ParsePath(VectorSvgImporter.FormatPath(path));
        Assert.Equal(path.Verbs.ToArray(), restored.Verbs.ToArray());
        Assert.Equal(path.Points.ToArray(), restored.Points.ToArray());
        Assert.Throws<ArgumentException>(() => VectorSvgImporter.FormatPath(new DrawingPathBuilder().Build()));
        Assert.Throws<ArgumentException>(() => VectorSvgImporter.FormatPath(
            new DrawingPathBuilder().MoveTo(new(float.NaN, 0)).Build()));
    }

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

    [Theory]
    [InlineData("<g><path d=\"M0 0 L1 0 L1 1 Z\"/></g>")]
    [InlineData("<circle cx=\"5\" cy=\"5\" r=\"3\"/>")]
    [InlineData("<path transform=\"translate(2 3)\" d=\"M0 0 L1 0 L1 1 Z\"/>")]
    [InlineData("<path style=\"transform:translate(2px,3px)\" d=\"M0 0 L1 0 L1 1 Z\"/>")]
    [InlineData("<svg transform=\"scale(2)\" width=\"10\" height=\"10\"/>")]
    public void SvgImporterRejectsUnsupportedElementsAndTransforms(string content)
    {
        string svg = content.StartsWith("<svg", StringComparison.Ordinal)
            ? content
            : $"<svg width=\"10\" height=\"10\">{content}</svg>";
        Assert.Throws<FormatException>(() => VectorSvgImporter.Import(svg));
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

    [Fact]
    public void PathMorphChecksTopologyAndTrimWrapsAcrossTheSeam()
    {
        DrawingPath start = DrawingPath.CreateRect(new(0, 0, 10, 10));
        DrawingPath end = DrawingPath.CreateRect(new(10, 5, 20, 20));
        VectorPathMorph morph = new(start, end, 1, 3);

        Assert.Equal(start.Bounds, morph.Sample(1).Bounds);
        Assert.Equal(end.Bounds, morph.Sample(3).Bounds);
        Assert.Throws<ArgumentException>(() => new VectorPathMorph(
            start,
            new DrawingPathBuilder().MoveTo(Vector2.Zero).CubicTo(new(1, 1), new(2, 1), new(3, 0)).Build()));

        DrawingPath line = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(10, 0)]);
        DrawingPath wrapped = VectorPathTrim.Apply(line, .75f, .25f);
        Assert.InRange(new DrawingPathMeasurer(wrapped).TotalLength, 4.9f, 5.1f);
        DrawingPath dashed = VectorPathTrim.Apply(line, .1f, .8f, .25f);
        Assert.InRange(new DrawingPathMeasurer(dashed).TotalLength, 6.9f, 7.1f);
    }

    [Fact]
    public void MovieValidatesMorphPreparationCapacityBeforePublishingSymbols()
    {
        DrawingPath start = DrawingPath.CreateRect(new(0, 0, 5, 5));
        DrawingPath end = DrawingPath.CreateRect(new(10, 0, 5, 5));
        VectorPathElement path = new(start, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity)
        {
            Morph = new VectorPathMorph(start, end)
        };
        VectorSymbol symbol = new VectorSymbol("prepared", 16, 16, framesPerSecond: 8, frameCount: 8).Add(path);

        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(
            () => new VectorMovie([symbol], maxPreparedMorphSamples: 7));
        Assert.Contains("8 prepared path/stroke samples", error.Message);
        symbol.Add(new VectorPathElement(start, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity));

        _ = new VectorMovie([symbol], maxPreparedMorphSamples: 8);
    }

    [Fact]
    public void TrimAndDashPlaybackArePreparedAndAllocationFreeAcrossFrames()
    {
        DrawingPath path = DrawingPath.CreatePolyline([Vector2.Zero, new Vector2(10, 0)]);
        VectorPathElement element = new(path, DrawingBrush.Solid(DrawingColor.Transparent), VectorTransform2D.Identity)
        {
            Stroke = DrawingBrush.Solid(DrawingColor.White),
            StrokeStyle = new DrawingStrokeStyle(1, dashPattern: [2, 1]),
            TrimTrack = new VectorPathTrimTrack([
                new VectorPathTrimKeyframe(0, 0, .2f),
                new VectorPathTrimKeyframe(.9f, 0, 1)
            ]),
            DashOffsetTrack = new VectorDashOffsetTrack([
                new VectorDashOffsetKeyframe(0, 0),
                new VectorDashOffsetKeyframe(.9f, 9)
            ])
        };
        VectorSymbol symbol = new VectorSymbol("trim-dash", 16, 16, framesPerSecond: 10, frameCount: 10).Add(element);
        VectorMovie movie = new([symbol]);
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new();
        movie.Draw(symbol.Name, canvas, 0);
        DrawingRect previousBounds = canvas.LastStrokePathBounds;
        float previousDashOffset = canvas.LastDashOffset;
        bool changed = false;
        int frame = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            movie.Draw(symbol.Name, canvas, (frame++ % symbol.FrameCount) / (float)symbol.FramesPerSecond);
            changed |= canvas.LastStrokePathBounds != previousBounds || canvas.LastDashOffset != previousDashOffset;
            previousBounds = canvas.LastStrokePathBounds;
            previousDashOffset = canvas.LastDashOffset;
        }, warmupFrames: 5, measuredFrames: 20);
        Assert.True(changed);
    }

    [Fact]
    public void MovieValidatesTrimDashAndGlyphPreparationCapacityBeforePublishingSymbols()
    {
        DrawingPath path = DrawingPath.CreatePolyline([Vector2.Zero, new Vector2(10, 0)]);
        VectorPathElement trimmedDashed = new(path, DrawingBrush.Solid(DrawingColor.Transparent), VectorTransform2D.Identity)
        {
            Stroke = DrawingBrush.Solid(DrawingColor.White),
            StrokeStyle = new DrawingStrokeStyle(1, dashPattern: [2, 1]),
            TrimTrack = new VectorPathTrimTrack([new VectorPathTrimKeyframe(0, 0, 1)]),
            DashOffsetTrack = new VectorDashOffsetTrack([new VectorDashOffsetKeyframe(0, 0)])
        };
        VectorSymbol pathSymbol = new VectorSymbol("capacity-path", 16, 16, framesPerSecond: 2, frameCount: 3)
            .Add(trimmedDashed);

        ArgumentOutOfRangeException pathError = Assert.Throws<ArgumentOutOfRangeException>(
            () => new VectorMovie([pathSymbol], maxPreparedMorphSamples: 5));
        Assert.Contains("6 prepared path/stroke samples", pathError.Message);
        pathSymbol.Add(new VectorPathElement(path, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity));

        DrawingPositionedGlyph[] glyphs =
        [
            new(65, Vector2.Zero, new DrawingGlyphMetrics(6, Vector2.Zero, new DrawingRect(0, 0, 5, 8))),
            new(66, new Vector2(6, 0), new DrawingGlyphMetrics(6, Vector2.Zero, new DrawingRect(0, 0, 5, 8)))
        ];
        DrawingGlyphRun run = new(new VectorBuiltinFontFace(), 10, glyphs);
        VectorTextElement text = new(run, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity)
        {
            GlyphTracks = [new VectorGlyphTransformTrack(0, [new VectorTransformKeyframe(0, VectorTransform2D.Identity)])]
        };
        VectorSymbol textSymbol = new VectorSymbol("capacity-glyph", 16, 16).Add(text);

        ArgumentOutOfRangeException glyphError = Assert.Throws<ArgumentOutOfRangeException>(
            () => new VectorMovie([textSymbol], maxPreparedMorphSamples: 0, maxPreparedGlyphRuns: 1));
        Assert.Contains("2 prepared glyph runs", glyphError.Message);
        textSymbol.Add(new VectorPathElement(path, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity));
    }

    [Fact]
    public void PerGlyphTracksPlaybackWithoutAllocatingOnChangingFrames()
    {
        DrawingPositionedGlyph[] glyphs =
        [
            new(65, new Vector2(10, 5), new DrawingGlyphMetrics(6, Vector2.Zero, new DrawingRect(0, 0, 5, 8))),
            new(66, new Vector2(20, 5), new DrawingGlyphMetrics(6, Vector2.Zero, new DrawingRect(0, 0, 5, 8)))
        ];
        DrawingGlyphRun run = new(new VectorBuiltinFontFace(), 10, glyphs);
        VectorTextElement text = new(run, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity)
        {
            GlyphTracks =
            [
                new VectorGlyphTransformTrack(0,
                [
                    new VectorTransformKeyframe(0, VectorTransform2D.Identity),
                    new VectorTransformKeyframe(.9f, new(new Vector2(0, -4), .2f, Vector2.One))
                ])
            ]
        };
        VectorSymbol symbol = new VectorSymbol("glyphs", 32, 16, framesPerSecond: 10, frameCount: 10).Add(text);
        VectorMovie movie = new([symbol]);
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new();
        movie.Draw(symbol.Name, canvas, 0);
        Matrix3x2 firstTransform = canvas.FirstGlyphTransform;
        bool changed = false;
        int frame = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            movie.Draw(symbol.Name, canvas, (frame++ % symbol.FrameCount) / (float)symbol.FramesPerSecond);
            changed |= canvas.FirstGlyphTransform != firstTransform;
        }, warmupFrames: 5, measuredFrames: 20);
        Assert.True(changed);
    }

    [Fact]
    public void NestedScriptsUseChildClockSpeedOffsetAndNormalizedSynchronization()
    {
        List<int> fired = [];
        VectorSymbol child = new VectorSymbol("child", 10, 10, framesPerSecond: 4, frameCount: 8)
            .OnFrame(4, context => fired.Add(context.Frame))
            .OnFrame(5, context => fired.Add(context.Frame));
        VectorSymbol independent = new VectorSymbol("independent", 10, 10, framesPerSecond: 10, frameCount: 20)
            .Add(new VectorSymbolInstance(child, VectorTransform2D.Identity)
            {
                PlaybackSpeed = 2,
                TimeOffsetSeconds = .25f
            });
        VectorSymbol synchronized = new VectorSymbol("synchronized", 10, 10, framesPerSecond: 10, frameCount: 20)
            .Add(new VectorSymbolInstance(child, VectorTransform2D.Identity)
            {
                PlaybackMode = VectorNestedPlaybackMode.Synchronized
            });
        VectorMovie movie = new([independent, synchronized]);

        movie.DispatchScripts("independent", 0, .5f);
        Assert.Equal([4, 5], fired);
        fired.Clear();
        movie.DispatchScripts("synchronized", 0, 1);
        Assert.Equal([4], fired);
    }

    [Fact]
    [UnconditionalSuppressMessage("Aot", "IL3050", Justification = "DispatchProxy is used only by this JIT-based test to record drawing calls.")]
    public void InteractiveStateMachineTransitionsAndNestedClipsReachCanvas()
    {
        DrawingPath artwork = DrawingPath.CreateRect(new(0, 0, 10, 10));
        VectorSymbol child = new VectorSymbol("child", 10, 10)
            .Add(new VectorPathElement(artwork, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity));
        VectorSymbol idle = new VectorSymbol("idle", 10, 10)
            .Add(new VectorSymbolInstance(child, VectorTransform2D.Identity)
            {
                ClipRect = new DrawingRect(0, 0, 4, 4),
                ClipPath = artwork
            });
        VectorSymbol active = new VectorSymbol("active", 10, 10)
            .Add(new VectorPathElement(artwork, DrawingBrush.Solid(DrawingColor.Red), VectorTransform2D.Identity));
        VectorMovie movie = new([idle, active]);
        VectorInteractiveStateMachine machine = new VectorInteractiveStateMachine("idle")
            .AddState("active")
            .AddTransition("idle", "activate", "active");

        Assert.False(machine.Trigger("missing"));
        Assert.True(machine.Trigger("activate"));
        Assert.Equal("active", machine.CurrentState);

        using IDrawingCanvas canvas = DispatchProxy.Create<IDrawingCanvas, DrawingGeometryTests.CanvasProbe>();
        machine = new VectorInteractiveStateMachine("idle");
        machine.Draw(movie, canvas, 0);
        DrawingGeometryTests.CanvasProbe probe = (DrawingGeometryTests.CanvasProbe)(object)canvas;
        Assert.Equal(1, probe.ClipRectCount);
        Assert.Equal(1, probe.ClipPathCount);
        Assert.Equal(1, probe.DrawCount);
    }

    [Fact]
    public void LottieFixtureImportsSupportedShapeAndRejectsUnsupportedFeatures()
    {
        string fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "VectorLottieSubset.json"));
        VectorSymbol symbol = VectorLottieImporter.Import(fixture, "fixture");
        VectorMovie movie = new([symbol]);
        VectorTransformTrack track = Assert.Single(symbol.Tracks);
        Assert.Equal(new Vector2(10, 12), track.Sample(0).Position);
        Assert.Equal(new Vector2(15, 12), track.Sample(1).Position);
        VectorPathElement importedPath = Assert.IsType<VectorPathElement>(Assert.Single(symbol.Elements));
        Assert.Equal(Vector2.Zero, importedPath.Transform.Position);
        Assert.Equal(2, symbol.FrameCount / symbol.FramesPerSecond);

        Assert.Throws<FormatException>(() => VectorLottieImporter.Import(
            JsonWithShapeType("rc")));
        Assert.Throws<FormatException>(() => VectorLottieImporter.Import(
            fixture.Replace("\"ty\": \"sh\"", "\"ty\": \"el\"", StringComparison.Ordinal)));
        JsonObject animatedPath = JsonNode.Parse(fixture)!.AsObject();
        animatedPath["layers"]!.AsArray()[0]!["shapes"]!.AsArray()[0]!["ks"]!["a"] = 1;
        Assert.Throws<FormatException>(() => VectorLottieImporter.Import(
            animatedPath.ToJsonString()));
        JsonObject anchoredLayer = JsonNode.Parse(fixture)!.AsObject();
        anchoredLayer["layers"]!.AsArray()[0]!["ks"]!["a"] = new JsonObject
        {
            ["a"] = 0,
            ["k"] = new JsonArray(2, 0)
        };
        Assert.Throws<FormatException>(() => VectorLottieImporter.Import(
            anchoredLayer.ToJsonString()));
        Assert.Single(movie.Symbols.Keys);
    }

    [Fact]
    public void RepeatedMovieDrawHasZeroWarmedAllocations()
    {
        DrawingPath start = DrawingPath.CreateRect(new(1, 2, 8, 8));
        DrawingPath end = DrawingPath.CreateRect(new(5, 2, 8, 8));
        VectorSymbol symbol = new VectorSymbol("draw", 16, 16, framesPerSecond: 10, frameCount: 10)
            .Add(new VectorPathElement(start, DrawingBrush.Solid(DrawingColor.CornflowerBlue), VectorTransform2D.Identity)
            {
                Morph = new VectorPathMorph(start, end)
            });
        VectorMovie movie = new([symbol]);
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };
        movie.Draw("draw", canvas, 0);
        DrawingRect previousBounds = canvas.LastFillPathBounds;
        bool changingFramesChangedGeometry = false;
        int frame = 0;

        AllocationGate.AssertZeroAllocation(() =>
        {
            movie.Draw("draw", canvas, (frame++ % symbol.FrameCount) / (float)symbol.FramesPerSecond);
            changingFramesChangedGeometry |= canvas.LastFillPathBounds != previousBounds;
            previousBounds = canvas.LastFillPathBounds;
        }, warmupFrames: 5, measuredFrames: 20);
        Assert.True(changingFramesChangedGeometry);
    }

    [Fact]
    public void DocumentPlayerSnapshotsAndPreparesShapeTweenForAllocationFreePlayback()
    {
        VectorLayer layer = new()
        {
            Id = "art",
            Cels =
            [
                new VectorCel
                {
                    Id = "start",
                    Frame = 0,
                    Path = "M0 0 L10 0 L10 10 Z",
                    Tween = true,
                    Fill = "#000000"
                },
                new VectorCel
                {
                    Id = "end",
                    Frame = 2,
                    Path = "M10 0 L20 0 L20 10 Z",
                    Fill = "#FFFFFF"
                }
            ]
        };
        VectorDocument document = new()
        {
            Symbols = [new VectorArtwork { Id = "hero", Layers = [layer] }],
            Shots = [new VectorShot { Id = "intro", Symbol = "hero", Frames = 3 }]
        };
        VectorDocumentPlayer player = new(document);
        layer.Cels.Clear();
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };

        player.Draw(canvas, "intro", 1);
        Assert.Equal(5, canvas.LastFillPathBounds.X, 3);
        Assert.Equal(0.5f, canvas.LastFillBrush!.Color.R, 3);
        int frame = 0;
        AllocationGate.AssertZeroAllocation(
            () => player.Draw(canvas, "intro", frame++ % 3),
            warmupFrames: 5, measuredFrames: 20);
        Assert.Throws<KeyNotFoundException>(() => player.Draw(canvas, "missing", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Draw(canvas, "intro", 3));
    }

    [Fact]
    public void DocumentPlayerResolvesRasterOnceAndDrawsNestedArtwork()
    {
        int resolutions = 0;
        VectorDocument document = new()
        {
            Symbols =
            [
                new VectorArtwork
                {
                    Id = "face",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "mouth",
                            Cels =
                            [
                                new VectorCel
                                {
                                    Id = "mouth-open",
                                    Frame = 0,
                                    Path = "M1 1 L8 1 L8 6 Z",
                                    Fill = "#FF0000",
                                    GradientEnd = "#0000FF",
                                    Gradient = [0, 0, 8, 0],
                                    Stroke = "#FFFFFF",
                                    StrokeWidth = 2
                                }
                            ]
                        }
                    ]
                },
                new VectorArtwork
                {
                    Id = "character",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "face",
                            Cels = [new VectorCel { Id = "face", Frame = 0, Symbol = "face" }]
                        },
                        new VectorLayer
                        {
                            Id = "shirt-texture",
                            Cels = [new VectorCel { Id = "texture", Frame = 0, Image = "texture" }]
                        },
                        new VectorLayer
                        {
                            Id = "shirt-texture-copy",
                            Cels = [new VectorCel { Id = "texture-copy", Frame = 0, Image = "texture" }]
                        }
                    ]
                }
            ],
            Shots = [new VectorShot { Id = "shot", Symbol = "character", Frames = 1 }]
        };
        VectorDocumentPlayer player = new(document, _ =>
        {
            resolutions++;
            return new TestDrawingImage(8, 8);
        });
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };

        player.Draw(canvas, "shot", 0);

        Assert.Equal(1, resolutions);
        Assert.Equal(3, canvas.FillPathCount);
        Assert.Equal(1, canvas.StrokePathCount);
        Assert.Equal(DrawingBrushKind.Image, canvas.LastFillBrush?.Kind);
        Assert.Equal(0, canvas.ImageDrawCount);
    }

    [Fact]
    public void DocumentPlayerComposesNestedFlipAfterParentTranslation()
    {
        VectorDocumentPlayer player = new(new VectorDocument
        {
            Symbols =
            [
                new VectorArtwork
                {
                    Id = "child",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "eyes",
                            Cels = [new VectorCel { Id = "eyes", Frame = 0, Path = "M0 0 L10 0 L10 10 Z" }],
                            Poses = [new VectorPose { Id = "flip", Frame = 0, ScaleX = -1 }]
                        }
                    ]
                },
                new VectorArtwork
                {
                    Id = "root",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "head",
                            Cels = [new VectorCel { Id = "head", Frame = 0, Symbol = "child" }],
                            Poses = [new VectorPose { Id = "translate", Frame = 0, X = 100 }]
                        }
                    ]
                }
            ],
            Shots = [new VectorShot { Id = "shot", Symbol = "root", Frames = 1 }]
        });
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };

        player.Draw(canvas, "shot", 0);

        Assert.Equal(-1, canvas.LastAppliedTransform.M11);
        Assert.Equal(100, canvas.LastAppliedTransform.M31);
    }

    [Fact]
    public void DocumentPlayerAppliesOnesTwosAndThreesSamplingToMotionAndTween()
    {
        VectorLayer layer = new()
        {
            Id = "stepped",
            Step = 2,
            Cels =
            [
                new VectorCel { Id = "start", Frame = 0, Path = "M0 0 L10 0 L10 10 Z", Tween = true },
                new VectorCel { Id = "end", Frame = 5, Path = "M10 0 L20 0 L20 10 Z" }
            ],
            Poses =
            [
                new VectorPose { Id = "start", Frame = 0 },
                new VectorPose { Id = "end", Frame = 5, X = 10 }
            ]
        };
        VectorDocumentPlayer player = new(new VectorDocument
        {
            Symbols = [new VectorArtwork { Id = "stepped", Layers = [layer] }],
            Shots = [new VectorShot { Id = "step-shot", Symbol = "stepped", Frames = 6 }]
        });
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };

        player.Draw(canvas, "step-shot", 1);
        Assert.Equal(0, canvas.LastFillPathBounds.X);
        Assert.Equal(0, canvas.LastAppliedTransform.Translation.X);
        player.Draw(canvas, "step-shot", 2);
        Assert.Equal(4, canvas.LastFillPathBounds.X, 3);
        Assert.Equal(4, canvas.LastAppliedTransform.Translation.X, 3);
    }

    [Fact]
    public void DocumentPlayerAcceptsCorrespondenceNormalizationAndPoseControls()
    {
        VectorLayer layer = new()
        {
            Id = "shape",
            Cels =
            [
                new VectorCel
                {
                    Id = "start",
                    Frame = 0,
                    Path = "M0 0 L10 0 L10 10 Z",
                    Tween = true,
                    Correspondence = [1, 2, 0]
                },
                new VectorCel
                {
                    Id = "end",
                    Frame = 2,
                    Path = "M10 0 L20 0 L20 10 Z"
                },
                new VectorCel
                {
                    Id = "normalized-start",
                    Frame = 3,
                    Path = "M0 0 L10 0 L10 10 Z M20 20 L30 20 L30 30 Z",
                    Tween = true,
                    Normalize = 8
                },
                new VectorCel
                {
                    Id = "normalized-end",
                    Frame = 5,
                    Path = "M0 0 L20 0 L10 20 Z M20 20 L40 20 L30 40 Z"
                }
            ],
            Poses =
            [
                new VectorPose
                {
                    Id = "move",
                    Frame = 0,
                    Controls = [1, 0, 3, 0],
                    Ease = [0.25f, 0.1f, 0.75f, 1],
                    PivotX = 2,
                    PivotY = 3
                },
                new VectorPose
                {
                    Id = "turn",
                    Frame = 5,
                    X = 12,
                    Y = 4,
                    Angle = 90,
                    Rotation = "cw",
                    ScaleX = 2,
                    Opacity = 0.5f
                }
            ]
        };
        VectorDocumentPlayer player = new(new VectorDocument
        {
            Symbols = [new VectorArtwork { Id = "shape", Layers = [layer] }],
            Shots = [new VectorShot { Id = "shape-shot", Symbol = "shape", Frames = 6 }]
        });
        using DrawingGeometryTests.CanvasProbe.NoAllocationCanvas canvas = new() { Opacity = 1 };

        player.Draw(canvas, "shape-shot", 4);

        Assert.True(canvas.FillPathCount > 0);
        Assert.NotEqual(Matrix3x2.Identity, canvas.LastAppliedTransform);
    }

    private static string JsonWithShapeType(string shapeType)
    {
        const string prefix = "{\"w\":10,\"h\":10,\"fr\":10,\"ip\":0,\"op\":10,\"layers\":[{\"ty\":4,\"nm\":\"shape\",\"ks\":{\"p\":{\"a\":0,\"k\":[0,0]},\"s\":{\"a\":0,\"k\":[100,100]},\"r\":{\"a\":0,\"k\":0},\"o\":{\"a\":0,\"k\":100}},\"shapes\":[";
        const string suffix = "]}]}";
        return prefix + $"{{\"ty\":\"{shapeType}\"}}" + suffix;
    }

    private sealed class TestDrawingImage(int width, int height) : IDrawingImage
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public DrawingPixelFormat PixelFormat => DrawingPixelFormat.Rgba8Unorm;
        public DrawingAlphaMode AlphaMode => DrawingAlphaMode.Straight;
        public void Dispose() { }
    }
}
