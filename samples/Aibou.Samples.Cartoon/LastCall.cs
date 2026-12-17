using Aibou.Animation.Vector;

// "Last Call" - a diner, an empty plate, and an exceptionally literal robot.
internal static class LastCall
{
    private const string Ink = "#241B39", Cream = "#FFF1CC", Coral = "#FF7066", Mint = "#53E2CD";

    private static VectorLayer Art(string id, string path, string fill, float width = 0) => new()
    {
        Id = id,
        Cels = [new() { Id = "ink", Path = path, Fill = fill, Stroke = width > 0 ? Ink : "none", StrokeWidth = width > 0 ? width : 1 }]
    };

    private static VectorPose At(string id, int frame, float x, float y, float scale = 1, float angle = 0) =>
        new() { Id = id, Frame = frame, X = x, Y = y, ScaleX = scale, ScaleY = scale, Angle = angle, Ease = [.25f, 0, .15f, 1] };

    private static VectorLayer Instance(string id, string symbol, params VectorPose[] poses) => new()
    {
        Id = id,
        Step = 2,
        Cels = [new() { Id = "start", Symbol = symbol }],
        Poses = [.. poses]
    };

    public static VectorDocument Create(string directory)
    {
        VectorDocument doc = new();
        void Symbol(string id, params VectorLayer[] layers) => doc.Symbols.Add(new() { Id = id, Layers = [.. layers] });
        Symbol("diner",
            new VectorLayer
            {
                Id = "wall",
                Cels = [new() { Id = "dusk", Path = "M0 0H640V360H0Z",
                Fill = "#32224C", GradientEnd = "#B35367", Gradient = [0, 0, 0, 360] }]
            },
            Art("window", "M32 0H608V214H32Z", Ink),
            Art("sky", "M42 0H598V204H42Z", "#445385"),
            Art("city", "M42 204V130H90V75H142V155H197V95H283V134H340V64H418V148H480V110H526V40H598V204Z", "#313458"),
            Art("lights", "M103 88H122V98H103Z M212 112H226V122H212Z M356 83H376V94H356Z M548 63H568V74H548Z", "#FFC567"),
            Art("reflection", "M44 148L162 0H184L44 176Z M402 204L561 0H596L437 204Z", "#6777A2"),
            Art("rail", "M0 210H640V220H0Z", Coral),
            Art("cord", "M316 0H324V37H316Z", Ink),
            Art("lamp", "M265 61Q320 -19 375 61Z", Coral, 5),
            Art("bulb", "M294 65Q320 100 346 65Z", "#FFDF76"));
        Symbol("counter",
            Art("table", "M0 286H640V360H0Z", "#FFAD77", 6),
            Art("edge", "M0 337H640V360H0Z", "#9B475A"),
            Art("rim", "M0 340H640V346H0Z", Cream));
        Symbol("plate",
            Art("shadow", "M-82 7Q0 -19 82 7Q0 41 -82 7Z", "#B25858"),
            Art("dish", "M-80 -4Q0 -28 80 -4Q65 16 0 16Q-65 16 -80 -4Z", Cream, 4),
            Art("lip", "M-58 -3Q0 9 58 -3Q0 17 -58 -3Z", "#AD99B1"),
            Art("crumbs", "M-24 -7L-17 -11L-13 -4Z M8 -4L14 -10L18 -4Z M28 0L34 -5L39 0Z", "#994443"));
        Symbol("cat",
            Art("apron", "M-75 150Q-74 60 0 55Q74 60 75 150Z", Mint, 6),
            Art("bib", "M-35 85H35L45 150H-45Z", Cream, 4),
            Art("head", "M-94 -95L-34 -59Q0 -68 34 -59L94 -95L87 -18Q117 78 0 83Q-117 78 -87 -18Z", "#FF994B", 6),
            Art("ears", "M-81 -73L-51 -51L-77 -37Z M81 -73L51 -51L77 -37Z", Coral),
            Art("muzzle", "M-61 46C-61 -6 61 -6 61 46Q0 106 -61 46Z", Cream),
            Art("nose", "M-12 17Q0 11 12 17L0 28Z", Ink),
            Art("whiskers", "M-53 26L-109 12L-109 18Z M-53 33L-107 42L-107 48Z M53 26L109 12L109 18Z M53 33L107 42L107 48Z", Ink));
        Symbol("pip",
            Art("torso", "M-64 150V93Q0 68 64 93V150Z", "#776BC4", 6),
            Art("panel", "M-33 103H33V128H-33Z", Ink),
            Art("led", "M-25 110H12V120H-25Z", Mint),
            Art("aerial", "M-4 -72L14 -109L20 -105L4 -72Z", Ink),
            Art("tip", "M4 -107Q16 -133 30 -107Q17 -83 4 -107Z", Coral, 4),
            Art("case", "M-98 -46Q-98 -76 -65 -76H65Q98 -76 98 -46V48Q98 78 65 78H-65Q-98 78 -98 48Z", Mint, 6),
            Art("visor", "M-83 -48H83V22H-83Z", Ink, 3),
            Art("sprinkles", "M47 41L56 36L59 42L50 47Z M57 55L65 59L62 64L54 60Z", Coral));
        Symbol("eyes",
            Art("whites", "M-63 -13C-63 -57 -11 -57 -11 -13C-11 25 -63 25 -63 -13Z M11 -13C11 -57 63 -57 63 -13C63 25 11 25 11 -13Z", Cream, 3),
            Art("pupils", "M-39 -15C-39 -36 -23 -36 -23 -15C-23 6 -39 6 -39 -15Z M35 -15C35 -36 51 -36 51 -15C51 6 35 6 35 -15Z", Ink));
        Symbol("blink", Art("lids", "M-62 -13H-12V-7H-62Z M12 -13H62V-7H12Z", Cream, 2));
        Symbol("rest", Art("line", "M-19 39H19V44H-19Z", Ink));
        Symbol("round", Art("o", "M-12 46C-12 20 12 20 12 46C12 70 -12 70 -12 46Z", Ink));
        Symbol("wide", Art("jaw", "M-29 33H29Q0 91 -29 33Z", Ink), Art("tongue", "M-12 53Q0 44 12 53Q0 65 -12 53Z", Coral));
        Symbol("teeth", Art("grit", "M-26 34H26V48H-26Z", Cream, 4));
        Symbol("smile", Art("smirk", "M-24 39Q0 49 28 32Q0 60 -24 39Z", Ink));
        Symbol("paw",
            Art("arm", "M-108 -10Q-54 54 -13 -7L12 9Q-52 105 -124 19Z", "#FF994B", 5),
            Art("fingers", "M-20 5Q-29 -16 -12 -17Q-6 -32 8 -20Q26 -22 24 -5Q34 18 4 23Q-16 23 -20 5Z", Cream, 4),
            Art("claws", "M-11 -16L-6 -6L-6 -18Z M7 -19L9 -6L12 -19Z", Ink));
        Symbol("salute",
            Art("wrist", "M-14 -2H14V102Q14 152 -126 124L-118 96Q-14 118 -14 90Z", "#776BC4", 5),
            Art("glove", "M-18 14L-26 -19L-75 -25Q-89 -35 -74 -43H1Q19 -43 19 -21V14Z", Mint, 5),
            Art("cuff", "M-21 10H22V26H-21Z", Cream, 4));
        foreach (string id in new[] { "alarm", "report", "question", "answer", "tag" })
        {
            AddShot(doc, directory, id);
        }
        return doc;
    }

    private static void AddShot(VectorDocument doc, string directory, string id)
    {
        bool robot = id is "report" or "answer";
        bool wide = id is "alarm" or "tag";
        string[] script = File.ReadAllLines(Path.Combine(directory, id + ".tsv"));
        string audio = id + ".wav";
        long samples = VectorDialogueWaveform.Inspect(File.ReadAllBytes(Path.Combine(directory, audio)), 1).SampleCount;
        int frames = checked((int)((samples * doc.Fps + 47999) / 48000)) + (id == "answer" ? 24 : 6);
        doc.Shots.Add(new() { Id = id, Symbol = id, Frames = frames, Audio = audio, Dialogue = script[0] });
        VectorLayer lips = new() { Id = "lips", CelTrack = "visemes" };
        int cue = 0;
        foreach (string line in script.Skip(1))
        {
            string[] fields = line.Split('\t');
            int frame = (int)Math.Round(long.Parse(fields[0]) * doc.Fps / (double)TimeSpan.TicksPerSecond);
            string shape = int.Parse(fields[1]) switch
            {
                0 or 21 => "rest",
                7 or 8 or 9 or 10 or 11 or 13 or 16 => "round",
                1 or 2 or 3 or 4 or 5 or 12 => "wide",
                _ => "teeth"
            };
            if (lips.Cels.Count != 0 && lips.Cels[^1].Frame == frame)
            {
                lips.Cels.RemoveAt(lips.Cels.Count - 1);
            }

            lips.Cels.Add(new() { Id = $"cue-{cue++}", Frame = frame, Symbol = shape, Viseme = fields[1] });
        }
        if (id == "answer")
        {
            lips.Cels.Add(new() { Id = "grin", Frame = frames - 28, Symbol = "smile" });
        }

        VectorLayer eyes = Instance("eyes", "eyes", new VectorPose { Id = "look", ScaleX = robot ? -1 : 1 });
        eyes.Cels.Add(new() { Id = "close", Frame = 14, Symbol = "blink" });
        eyes.Cels.Add(new() { Id = "open", Frame = 17, Symbol = "eyes" });
        VectorCel Brow(string key, int frame, string path, bool tween) => new()
        {
            Id = key,
            Frame = frame,
            Path = path,
            Tween = tween,
            Fill = robot ? Mint : Ink
        };
        const string level = "M-65 -46L-14 -46L-14 -40L-65 -40Z M14 -46L65 -46L65 -40L14 -40Z";
        const string angry = "M-65 -52L-14 -35L-14 -27L-65 -44Z M14 -35L65 -52L65 -44L14 -27Z";
        const string raised = "M-65 -44L-14 -59L-14 -52L-65 -37Z M14 -46L65 -46L65 -40L14 -40Z";
        VectorLayer brows = new()
        {
            Id = "brows",
            Step = 2,
            Cels = [Brow("flat", 0, level, true), Brow("accent", 8, robot ? raised : angry, true),
                Brow("reset", 22, level, true), Brow("take", 36, robot ? raised : angry, false)]
        };
        string actor = id + "-actor";
        doc.Symbols.Add(new() { Id = actor, Layers = [Instance("body", robot ? "pip" : "cat"), eyes, brows, lips] });
        float x = wide ? 161 : id == "report" ? 260 : 320;
        float y = wide ? 162 : 175, s = wide ? 1 : robot ? 1.18f : 1.35f;
        VectorLayer lead = new()
        {
            Id = "lead",
            Step = id == "question" ? 3 : 2,
            Cels = [new() { Id = "start", Symbol = actor }],
            Poses =
            [
                At("anticipate", 0, x, y + 12, s, -5),
                new() { Id = "pop", Frame = 4, X = x, Y = y - 13, ScaleX = s * .9f, ScaleY = s * 1.12f, Angle = 4 },
                new() { Id = "hold", Frame = 10, X = x, Y = y, ScaleX = s, ScaleY = s, Hold = true },
                new() { Id = "windup", Frame = 30, X = x, Y = y, ScaleX = s, ScaleY = s, Controls = [x - 15, y - 20, x + 12, y - 8] },
                At("reaction", 40, x + 16, y, s, robot ? 9 : -9),
                At("settle", 56, x, y, s)
            ]
        };
        if (id == "question")
        {
            lead.Poses.Add(At("lean-in", 67, x + 10, y - 15, 1.57f, 6));
        }
        if (id == "tag")
        {
            lead.Poses.Clear();
            lead.Poses.AddRange([At("deadpan", 0, x, y), At("wait", 49, x, y), At("point", 61, x + 20, y, 1, 8)]);
        }
        VectorArtwork stage = new() { Id = id, Layers = [Instance("set", "diner"), lead] };
        if (id == "report")
        {
            stage.Layers.Add(Instance("salute", "salute", At("down", 0, 428, 375), At("pause", 58, 428, 375),
                At("snap", 64, 438, 145, 1, -12), At("attention", 69, 440, 158),
                At("hold", 98, 440, 158), At("release", 108, 440, 370, 1, 22)));
        }
        if (wide)
        {
            string listener = id + "-listener";
            VectorLayer stare = Instance("listen", "eyes", new VectorPose { Id = "left", ScaleX = -1 });
            stare.Cels.Add(new() { Id = "blink", Frame = 44, Symbol = "blink" });
            stare.Cels.Add(new() { Id = "double-take", Frame = 49, Symbol = "eyes" });
            doc.Symbols.Add(new() { Id = listener, Layers = [Instance("tin", "pip"), stare, Instance("jaw", id == "tag" ? "round" : "rest")] });
            stage.Layers.Add(Instance("pip", listener, At("start", 0, 487, 163), At("wait", 48, 487, 163),
                At("flinch", 52, 500, 148, 1, 8), At("sink", 68, 487, id == "tag" ? 232 : 163)));
        }
        if (id == "alarm")
        {
            stage.Layers.Add(new()
            {
                Id = "smear",
                Cels = [new() { Id = "speed", Frame = 3, Path = "M65 176L260 140L135 179L263 170L91 211Z", Fill = "#FFE278" },
                    new() { Id = "clear", Frame = 4 }]
            });
        }
        stage.Layers.Add(Instance("bar", "counter"));
        stage.Layers.Add(Instance("evidence", "plate", At("slide", 0, id == "alarm" ? -85 : 320, 310), At("stop", 15, 320, 310)));
        if (id == "tag")
        {
            stage.Layers.Add(Instance("paw", "paw", At("off", 0, 198, 412), At("wait", 48, 198, 412),
                At("lift", 56, 258, 240, 1, -18), At("tap", 62, 269, 287), At("bounce", 66, 267, 279)));
        }
        doc.Symbols.Add(stage);
    }
}
