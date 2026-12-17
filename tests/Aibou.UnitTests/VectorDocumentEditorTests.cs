using Aibou.Animation.Vector;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorDocumentEditorTests
{
    [Fact]
    public void ShotViewSharesNestedCelsButDoesNotResolveOtherShots()
    {
        var eye = Artwork("eye", Layer("lid", Cel("open", 0)));
        var document = Document(eye, Artwork("face", Layer("eyes", Cel("left", 0, "eye"), Cel("right", 3, "eye"))),
            Artwork("set", Layer("photo", new VectorCel { Id = "unused", Image = "backdrop.png" })),
            Shot("dialogue", "face"), Shot("establishing", "set"));
        var view = document.ForShot("dialogue");
        Assert.Equal("dialogue", Assert.Single(view.Shots).Id);
        Assert.Equal(["face", "eye"], view.Symbols.Select(s => s.Id));
        Assert.Same(eye, view.Symbols[1]);
        _ = new VectorDocumentPlayer(view, _ => throw new InvalidOperationException("Unrelated image requested."));
        Assert.Throws<KeyNotFoundException>(() => document.ForShot("missing"));
    }

    [Fact]
    public void ValidationChecksNestingEvenWhenChildWasAlreadyVisited()
    {
        VectorDocument document = new() { Symbols = [Artwork("0")] };
        for (int i = 1; i <= 65; i++)
        {
            document.Symbols.Add(Artwork($"{i}", Layer("child", Cel("key", 0, symbol: $"{i - 1}"))));
        }
        Assert.Contains("nesting", Assert.Throws<ArgumentException>(() => VectorDocumentEditor.Validate(document)).Message);
    }

    [Fact]
    public void EasingHandlesMayCrossWithinTheUnitInterval()
    {
        var layer = new VectorLayer { Id = "turn", Poses = [new() { Id = "start", Ease = [.8f, 0, .2f, 1] }] };
        var document = Document(Artwork("head", layer), Shot("close", "head"));
        VectorDocumentEditor.Validate(document);
        layer.Poses[0].Ease![2] = -1;
        Assert.Throws<ArgumentException>(() => VectorDocumentEditor.Validate(document));
    }

    [Fact]
    public void EditsAndInspectsKeysByFrameAndStableId()
    {
        VectorLayer layer = new()
        {
            Id = "body",
            Cels = [Cel("first", 0), Cel("later", 8)],
            Poses = [Pose("pose", 4)]
        };

        Assert.Equal("first", VectorDocumentEditor.GetCelAtFrame(layer, 3)!.Id);
        Assert.Null(VectorDocumentEditor.GetCelAtFrame(new VectorLayer { Id = "empty" }, 0));
        Assert.Equal("later", VectorDocumentEditor.GetCelAtFrame(layer, 12)!.Id);
        Assert.Equal("pose", VectorDocumentEditor.GetPoseAtFrame(layer, 4)!.Id);
        Assert.Equal("later", VectorDocumentEditor.FindCelById(layer, "later")!.Id);

        VectorDocumentEditor.SetCel(layer, Cel("first", 10));
        Assert.Equal(["later", "first"], layer.Cels.Select(cel => cel.Id));
        Assert.True(VectorDocumentEditor.RemoveCel(layer, "later"));
        Assert.False(VectorDocumentEditor.RemoveCel(layer, "missing"));
        Assert.Null(VectorDocumentEditor.FindCelById(layer, "later"));
    }

    [Fact]
    public void ValidateRejectsCyclesInvalidTimingAndNonFiniteValues()
    {
        var ambiguous = new VectorLayer { Id = "hand", CelTrack = "same", MotionTrack = "same" };
        Assert.Contains("must differ", Assert.Throws<ArgumentException>(() =>
            VectorDocumentEditor.Validate(Document(Artwork("hero", ambiguous), Shot("take", "hero")))).Message);

        VectorDocument cycle = Document(
            Artwork("a", Layer("layer-a", Cel("to-b", 0, symbol: "b"))),
            Artwork("b", Layer("layer-b", Cel("to-a", 0, symbol: "a"))));
        Assert.Contains("cycle", Assert.Throws<ArgumentException>(() => VectorDocumentEditor.Validate(cycle)).Message);

        VectorLayer unordered = Layer("body", Cel("second", 10), Cel("first", 2));
        Assert.Contains("strictly increasing", Assert.Throws<ArgumentException>(() =>
            VectorDocumentEditor.Validate(Document(Artwork("hero", unordered), Shot("take", "hero")))).Message);

        VectorLayer invalidPose = Layer("body", Cel("base", 0));
        invalidPose.Poses.Add(new VectorPose { Id = "bad", Frame = 0, X = float.NaN });
        Assert.Contains("finite", Assert.Throws<ArgumentException>(() =>
            VectorDocumentEditor.Validate(Document(Artwork("hero", invalidPose), Shot("take", "hero")))).Message);

        VectorLayer tweenWithoutDestination = Layer("body", new VectorCel { Id = "tween", Frame = 0, Path = "M0 0 L1 0", Tween = true });
        Assert.Contains("following path cel", Assert.Throws<ArgumentException>(() =>
            VectorDocumentEditor.Validate(Document(Artwork("hero", tweenWithoutDestination), Shot("take", "hero")))).Message);

        VectorLayer invalidPaint = Layer("body", new VectorCel { Id = "paint", Frame = 0, Fill = "blue" });
        Assert.Contains("#RRGGBB", Assert.Throws<ArgumentException>(() =>
            VectorDocumentEditor.Validate(Document(Artwork("hero", invalidPaint), Shot("take", "hero")))).Message);

        VectorDocument badClock = Document(Artwork("hero"), Shot("take", "hero", frames: 0));
        Assert.Contains("positive", Assert.Throws<ArgumentException>(() => VectorDocumentEditor.Validate(badClock)).Message);
    }

    [Fact]
    public void PublishAtomicallyReplacesFileAndKeepsLiveSnapshotIsolated()
    {
        string path = Path.Combine(AppContext.BaseDirectory, $"vector-document-{Guid.NewGuid():N}.json");
        VectorDocumentStore store = new();
        try
        {
            Assert.Null(store.Current);
            VectorDocument document = Document(Artwork("hero", Layer("body", Cel("base", 0))), Shot("take", "hero"));
            VectorDocumentSnapshot first = store.Publish(path, document);
            Assert.Equal(1, first.Revision);
            Assert.Equal(first.GetSerializedDocument(), File.ReadAllBytes(path));
            Assert.Equal("hero", store.Current!.Document.Symbols[0].Id);

            VectorDocument editableCopy = first.Document;
            editableCopy.Symbols.Clear();
            Assert.Single(store.Current.Document.Symbols);

            VectorDocumentSnapshot second = store.Publish(path, Document(Artwork("new"), Shot("take", "new")));
            Assert.Equal(2, second.Revision);
            Assert.Equal("new", store.Current!.Document.Symbols[0].Id);
            Assert.Equal(second.GetSerializedDocument(), File.ReadAllBytes(path));

            byte[] publishedBytes = File.ReadAllBytes(path);
            VectorDocument invalid = Document(Artwork("invalid"), Shot("take", "missing"));
            Assert.Throws<ArgumentException>(() => store.Publish(path, invalid));
            Assert.Equal(publishedBytes, File.ReadAllBytes(path));
            Assert.Equal(2, store.Current!.Revision);
        }
        finally
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
    }

    private static VectorDocument Document(params object[] entries)
    {
        VectorArtwork[] symbols = entries.OfType<VectorArtwork>().ToArray();
        VectorShot[] shots = entries.OfType<VectorShot>().ToArray();
        return new VectorDocument { Symbols = [.. symbols], Shots = [.. shots] };
    }

    private static VectorArtwork Artwork(string id, params VectorLayer[] layers) => new() { Id = id, Layers = [.. layers] };
    private static VectorLayer Layer(string id, params VectorCel[] cels) => new() { Id = id, Cels = [.. cels] };
    private static VectorShot Shot(string id, string symbol, int frames = 24) => new() { Id = id, Symbol = symbol, Frames = frames };
    private static VectorCel Cel(string id, int frame, string? symbol = null) => new() { Id = id, Frame = frame, Symbol = symbol };
    private static VectorPose Pose(string id, int frame) => new() { Id = id, Frame = frame };
}
