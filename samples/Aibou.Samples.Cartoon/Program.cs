using System.Globalization;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    if (args.Length < 2)
    {
        throw new ArgumentException("Expected a command and document path.");
    }

    string file = Path.GetFullPath(args[1]);
    if (args is ["eye-study", _])
    {
        EyeStudy.Write(file);
        return 0;
    }
    string assets = Path.GetDirectoryName(file)!;
    VectorDocument document = args[0] switch
    {
        "create" => LastCall.Create(assets),
        "trace" => InkDrawings.Trace(args[2..]),
        _ => VectorDocument.Deserialize(File.ReadAllBytes(file))
    };
    using var images = new RasterLibrary(assets);
    VectorDocumentEditor.Validate(document);
    switch (args[0])
    {
        case "layers" when args.Length == 3:
            var scene = new VectorDocumentPlayer(document.ForShot(args[2]), images.Resolve);
            foreach (var address in scene.GetLayerAddresses(args[2]))
            {
                Console.WriteLine(address);
            }
            break;
        case "compare-ink" when args.Length == 7:
            InkComparison.Write(new VectorDocumentPlayer(document.ForShot(args[2]), images.Resolve),
                args[2], int.Parse(args[3]), args[4], args[5], args[6], document.Width, document.Height);
            break;
        case "retime" when args.Length == 7:
            var target = document.Symbols.Single(s => s.Id == args[2]).Layers.Single(l => l.Id == args[3]);
            int time = int.Parse(args[6]);
            if (args[4] == target.CelTrack)
            {
                var key = VectorDocumentEditor.FindCelById(target, args[5]) ?? throw new ArgumentException("Unknown cel.");
                key.Frame = time;
                VectorDocumentEditor.SetCel(target, key);
            }
            else if (args[4] == target.MotionTrack)
            {
                var key = VectorDocumentEditor.FindPoseById(target, args[5]) ?? throw new ArgumentException("Unknown pose.");
                key.Frame = time;
                VectorDocumentEditor.SetPose(target, key);
            }
            else
            {
                throw new ArgumentException("Unknown track.");
            }
            VectorDocumentEditor.Validate(document);
            foreach (var shot in document.Shots)
            {
                var view = document.ForShot(shot.Id);
                if (view.Symbols.Any(s => s.Id == args[2]))
                {
                    _ = new VectorDocumentPlayer(view, images.Resolve);
                }
            }
            new VectorDocumentStore().Publish(file, document);
            break;
        case "create":
        case "trace":
            _ = new VectorDocumentPlayer(document, images.Resolve);
            new VectorDocumentStore().Publish(file, document);
            break;
        case "inspect" when args.Length == 2:
            Console.WriteLine($"{document.Width}x{document.Height} {document.Fps} fps, {document.Shots.Sum(s => s.Frames)} frames");
            foreach (var shot in document.Shots)
            {
                Console.WriteLine($"{shot.Id}\t{shot.Symbol}\t{shot.Frames}\t{shot.Audio}\t{shot.Dialogue}");
            }

            break;
        case "inspect" when args.Length == 3:
            var symbol = document.Symbols.Single(s => s.Id == args[2]);
            foreach (var layer in symbol.Layers)
            {
                foreach (var cel in layer.Cels)
                {
                    string source = cel.Symbol ?? cel.Image ?? (cel.Path is null ? "blank" : "drawing");
                    Console.WriteLine($"{layer.Id}\t{layer.CelTrack}\t{cel.Id}\t{cel.Frame}\t{source}\t{cel.Viseme}");
                }
                foreach (var pose in layer.Poses)
                {
                    Console.WriteLine($"{layer.Id}\t{layer.MotionTrack}\t{pose.Id}\t{pose.Frame}\t{pose.X},{pose.Y}\t{pose.Angle}");
                }
            }
            break;
        case "validate":
            _ = new VectorDocumentPlayer(document, images.Resolve);
            Console.WriteLine("OK");
            break;
        case "waveform" when args.Length == 4:
            var audio = document.Shots.Single(s => s.Id == args[2]).Audio ?? throw new InvalidDataException("No dialogue stem.");
            var waveform = VectorDialogueWaveform.Inspect(File.ReadAllBytes(Path.Combine(assets, audio)), int.Parse(args[3]));
            Console.WriteLine("seconds\tlow\thigh\trms");
            for (int i = 0; i < waveform.Buckets.Count; i++)
            {
                var bucket = waveform.Buckets[i];
                Console.WriteLine($"{i * waveform.DurationSeconds / waveform.Buckets.Count:F5}\t{bucket.Minimum:F5}\t{bucket.Maximum:F5}\t{bucket.RootMeanSquare:F5}");
            }
            break;
        case "onion" when args.Length is 6 or 9:
        case "still" when args.Length == 5:
        case "sheet" when args.Length >= 5:
        case "thumbnail" when args.Length == 5:
            var cut = document.Shots.Single(s => s.Id == args[2]);
            if (args[0] == "onion")
            {
                var layers = document.Symbols.Single(s => s.Id == cut.Symbol).Layers;
                var layer = layers.Single(l => l.Id == args[5]);
                layers.Clear();
                layers.Add(layer);
            }
            var review = new VectorDocumentPlayer(document.ForShot(cut.Id), images.Resolve);
            using (var png = new MemoryStream())
            {
                if (args[0] == "onion")
                {
                    int frame = int.Parse(args[4]);
                    var options = new VectorOnionSkinOptions
                    {
                        PreviousFrames = args.Length == 9 ? int.Parse(args[6]) : 2,
                        NextFrames = Math.Min(cut.Frames - frame - 1, args.Length == 9 ? int.Parse(args[7]) : 2),
                        Opacity = args.Length == 9 ? float.Parse(args[8]) : .25f
                    };
                    VectorPreviewRenderer.WriteOnionSkinPng(png, frame, document.Width, document.Height,
                        (canvas, index) => review.Draw(canvas, cut.Id, index), options);
                }
                else
                {
                    float scale = args[0] == "still" ? 1 : Math.Min(1, 320f / document.Width);
                    var options = new VectorContactSheetOptions
                    {
                        CellWidth = (int)MathF.Ceiling(document.Width * scale),
                        CellHeight = (int)MathF.Ceiling(document.Height * scale),
                        Spacing = args[0] == "sheet" ? 4 : 0
                    };
                    using var device = new SoftwareDrawingDevice();
                    using var stage = (SoftwareDrawingTarget)device.CreateTarget(document.Width, document.Height);
                    var source = new DrawingRect(0, 0, document.Width, document.Height);
                    var destination = new DrawingRect(0, 0, options.CellWidth, options.CellHeight);
                    VectorPreviewRenderer.WriteContactSheetPng(png, args.Skip(4).Select(int.Parse).ToArray(), (canvas, index) =>
                    {
                        using (var fullSize = device.BeginDraw(stage))
                        {
                            fullSize.Clear(DrawingColor.Transparent);
                            review.Draw(fullSize, cut.Id, index);
                        }
                        canvas.DrawImage(stage.Image, source, destination);
                    }, options);
                }
                File.WriteAllBytes(args[3], png.ToArray());
            }
            break;
        case "preview" when args.Length == 4:
        case "render" when args.Length == 3:
            if (args[0] == "preview")
            {
                document = document.ForShot(args[3]);
            }
            VectorDocumentPlayer? player = null;
            string? prepared = null;
            void Draw(IDrawingCanvas canvas, string shotId, int frame)
            {
                if (player is null || prepared != shotId)
                {
                    player = new VectorDocumentPlayer(document.ForShot(shotId), images.Resolve);
                    prepared = shotId;
                    Console.WriteLine($"Prepared {shotId}");
                }
                player.Draw(canvas, shotId, frame);
            }
            var movie = Aibou.Cinematics.Vector.Movie.VectorMovieExport.Render(document, assets, Path.GetFullPath(args[2]), Draw);
            Console.WriteLine($"{movie.MoviePath}: rendered {movie.RenderedShots} shots ({movie.RenderedFrames} frames), reused {movie.ReusedShots} shots ({movie.ReusedFrames} frames)");
            break;
        default:
            throw new ArgumentException("Unknown command or missing arguments.");
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
