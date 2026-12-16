using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;

string input = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "GoldenPath.svg");
string output = args.Length > 1 ? args[1] : Path.Combine(Environment.CurrentDirectory, "golden-path.ppm");
VectorSymbol symbol = VectorSvgImporter.Import(File.ReadAllText(input), "golden-path");
BasicDrawingTextShaper shaper = new();
DrawingGlyphRun title = shaper.Shape("VECTOR".AsSpan(),
    new DrawingTextStyle(new VectorBuiltinFontFace(), 8, DrawingColor.White));
symbol.Add(new VectorTextElement(title, DrawingBrush.Solid(DrawingColor.White),
    new Aibou.Animation.Vector.VectorTransform2D(new System.Numerics.Vector2(5, 8), 0, System.Numerics.Vector2.One)));
VectorSymbol scene = new VectorSymbol("scene", symbol.Width, symbol.Height, framesPerSecond: 24, frameCount: 24)
    .Add(new VectorSymbolInstance(symbol, VectorTransform2D.Identity) { Name = "artwork" })
    .Animate(new VectorTransformTrack("artwork",
    [
        new VectorTransformKeyframe(0, VectorTransform2D.Identity),
        new VectorTransformKeyframe(1, new(new System.Numerics.Vector2(4, 0), 0, System.Numerics.Vector2.One))
    ]))
    .OnFrame(12, context => Console.WriteLine($"C# frame script crossed frame {context.Frame}"));
VectorMovie movie = new([scene]);
movie.DispatchScripts("scene", 0, .5f);
using SoftwareDrawingDevice device = new();
using IDrawingTarget target = device.CreateTarget((int)symbol.Width, (int)symbol.Height);
using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
{
    canvas.Clear(new DrawingColor(.015f, .025f, .06f));
    movie.Draw(scene.Name, canvas, .5f, new System.Numerics.Vector2(8, 0));
}

SoftwareDrawingImage image = ((SoftwareDrawingTarget)target).Image;
using FileStream stream = File.Create(output);
byte[] header = System.Text.Encoding.ASCII.GetBytes($"P6\n{image.Width} {image.Height}\n255\n");
stream.Write(header);
ReadOnlySpan<byte> pixels = image.Buffer.Span;
for (int i = 0; i < pixels.Length; i += 4)
{
    stream.WriteByte(pixels[i]);
    stream.WriteByte(pixels[i + 1]);
    stream.WriteByte(pixels[i + 2]);
}

Console.WriteLine($"Rendered {image.Width}x{image.Height} SVG vector frame to {output}");
