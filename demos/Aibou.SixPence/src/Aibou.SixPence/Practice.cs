namespace SixPence;

public enum PracticeCommand { None, Previous, Next, Slower, Faster, Level, Pace, Listen, Again, Keyboard, Computer }
public enum Cue { Ready, Hit, Wrong, Missed, Faster, Slower, MoreNotes, Learned, Again }

/// <summary>
/// Teaches one guitar part a phrase at a time. The guitar plays whatever the learner has not taken on yet,
/// and the music can wait for each note. Runs on the audio thread; the window sends commands and reads state.
/// </summary>
public sealed class Practice
{
    public const int Width = 27, KeyboardLow = 53, ComputerLow = 48;
    public const float Slowest = .25f;
    const double Window = .25, Early = .4, Stack = .03;
    public readonly record struct Note(double Time, double Length, int Pitch)
    {
        public double End => Time + Length;
    }
    /// <summary>Number is 0 for a run through the whole part.</summary>
    public readonly record struct Phrase(int First, int Last, int Part, int Number, int Of);
    sealed record Fit(int Low, int[] Up, byte[] Tier);

    public readonly NoteQueue Commands = new();
    public Note[] Notes { get; }
    public Phrase[] Phrases { get; }
    readonly Song.Event[] events;
    readonly int[] owners, held = new int[128];
    readonly Fit keyboard, computer;
    readonly float[] speeds;
    readonly int[] levels;
    readonly bool[] learned;
    volatile Fit fit;
    int at, next, current, hits, wrong, missed;
    double stuck, idle;
    volatile int revision, wrongKey;
    volatile Cue cue;
    volatile bool listening, waits = true, waiting;
    double position;

    public int Current => Volatile.Read(ref current);
    public double Position => Volatile.Read(ref position);
    /// <summary>The next note the learner should play, or -1.</summary>
    public int NextNote => Volatile.Read(ref next);
    public float Speed => speeds[Current];
    public int Level => levels[Current];
    public bool Learned(int phrase) => learned[phrase];
    public bool Listening => listening;
    public bool Waits => waits;
    public bool Waiting => waiting;
    public Cue Cue => cue;
    public int WrongKey => wrongKey;
    /// <summary>Changes whenever there is progress worth saving.</summary>
    public int Revision => revision;
    public int Low => fit.Low;
    /// <summary>Semitones from the key under a finger to the note that sounds.</summary>
    public int Up => fit.Up[Phrases[Current].Part];
    public bool IsHeld(int key) => held[key] >= 0;
    public bool IsMine(int note) => fit.Tier[note] is > 0 and var tier && tier <= Level;

    public Practice(Song.Event[] arranged)
    {
        events = arranged;
        owners = new int[events.Length];
        List<Note> notes = [];
        var open = new int[128];
        Array.Fill(open, -1);
        for (int i = 0; i < events.Length; i++)
        {
            var (seconds, message) = events[i];
            int kind = message & 0xf0, pitch = message >> 8 & 127;
            owners[i] = -1;
            if (kind is not (0x80 or 0x90))
            {
                continue;
            }

            if (Song.IsNote(message))
            {
                open[pitch] = notes.Count;
                notes.Add(new(seconds, .3, pitch));
            }
            else if (open[pitch] >= 0)
            {
                notes[open[pitch]] = notes[open[pitch]] with { Length = Math.Max(.03, seconds - notes[open[pitch]].Time) };
            }

            owners[i] = open[pitch];
            if (!Song.IsNote(message))
            {
                open[pitch] = -1;
            }
        }
        if (notes.Count == 0)
        {
            throw new InvalidDataException("There are no notes to practise.");
        }

        Notes = [.. notes];
        Phrases = Divide(Notes);
        keyboard = Suit(KeyboardLow);
        computer = Suit(ComputerLow);
        fit = computer;
        speeds = new float[Phrases.Length];
        levels = new int[Phrases.Length];
        learned = new bool[Phrases.Length];
        Array.Fill(speeds, .5f);
        Array.Fill(held, -1);
        for (int i = 0; i < levels.Length; i++)
        {
            levels[i] = Useful(i, 1);
        }

        Rewind();
    }

    static Phrase[] Divide(Note[] notes)
    {
        List<Phrase> result = [];
        int first = 0, part = 0;
        double end = 0;
        for (int i = 0; i <= notes.Length; i++)
        {
            if (i == notes.Length || (i > first && notes[i].Time - end > 4))
            {
                List<(int First, int Last)> pieces = [];
                Split(first, i - 1, pieces);
                for (int k = 0; k < pieces.Count; k++)
                {
                    result.Add(new(pieces[k].First, pieces[k].Last, part, k + 1, pieces.Count));
                }

                if (pieces.Count > 1)
                {
                    result.Add(new(first, i - 1, part, 0, pieces.Count));
                }

                first = i;
                part++;
            }
            if (i < notes.Length)
            {
                end = Math.Max(end, notes[i].End);
            }
        }
        return [.. result];

        // Break at the longest breath, leaning towards the middle when every gap is alike.
        void Split(int a, int b, List<(int, int)> pieces)
        {
            int at = -1;
            double best = 0;
            for (int i = a + 3; b - a >= 10 && i <= b - 2; i++)
            {
                double gap = notes[i].Time - notes[i - 1].Time;
                double score = gap <= Stack ? 0 : (gap + Math.Max(0, notes[i].Time - notes[i - 1].End)) *
                    (1 - .3 * Math.Abs(2.0 * (i - a) / (b - a) - 1));
                if (score > best)
                { best = score; at = i; }
            }
            if (at < 0)
            {
                pieces.Add((a, b));
                return;
            }
            Split(a, at - 1, pieces);
            Split(at, b, pieces);
        }
    }

    static bool Black(int key) => (key % 12) is 1 or 3 or 6 or 8 or 10;

    // Move each part to where the most notes fit under the hands, then to the fewest black keys.
    Fit Suit(int low)
    {
        var up = new int[Phrases[^1].Part + 1];
        var tier = new byte[Notes.Length];
        for (int part = 0; part < up.Length; part++)
        {
            int a = Phrases.First(p => p.Part == part).First, b = Phrases.Last(p => p.Part == part).Last;
            var line = Enumerable.Range(a, b - a + 1).Where(i => !Beneath(i)).ToArray();
            int shift = Enumerable.Range(-36, 73)
                .OrderByDescending(s => line.Count(i => Inside(Notes[i].Pitch - s)))
                .ThenBy(s => line.Count(i => Black(Notes[i].Pitch - s + 120)))
                .ThenBy(Math.Abs).First();
            up[part] = shift;
            var playable = line.Where(i => Inside(Notes[i].Pitch - shift)).ToArray();
            // Long notes carry the tune, so they are learned first.
            byte level = 1;
            foreach (double room in (double[])[.45, .22, 0])
            {
                foreach (int i in playable.OrderByDescending(i => Notes[i].Length))
                {
                    if (tier[i] == 0 && !playable.Any(k => tier[k] != 0 && Math.Abs(Notes[k].Time - Notes[i].Time) < room))
                    {
                        tier[i] = level;
                    }
                }

                level++;
            }
        }
        return new(low, up, tier);

        bool Inside(int key) => key >= low && key < low + Width;
        // In a chord the learner takes the top note and the guitar plays the rest.
        bool Beneath(int i)
        {
            for (int k = Math.Max(0, i - 5); k < Math.Min(Notes.Length, i + 6); k++)
            {
                if (k != i && Math.Abs(Notes[k].Time - Notes[i].Time) <= Stack && (Notes[k].Pitch, k).CompareTo((Notes[i].Pitch, i)) > 0)
                {
                    return true;
                }
            }

            return false;
        }
    }

    int Count(int phrase, int level)
    {
        int n = 0;
        for (int i = Phrases[phrase].First; i <= Phrases[phrase].Last; i++)
        {
            n += fit.Tier[i] > 0 && fit.Tier[i] <= level ? 1 : 0;
        }

        return n;
    }

    // Skips levels that would add no notes to this phrase.
    int Useful(int phrase, int level)
    {
        while (level < 3 && Count(phrase, level) == (level == 1 ? 0 : Count(phrase, level - 1)))
        {
            level++;
        }

        return level > 1 && Count(phrase, level) == Count(phrase, level - 1) ? level - 1 : level;
    }

    int After(int note)
    {
        int last = Phrases[current].Last;
        for (int i = note + 1; i <= last; i++)
        {
            if (IsMine(i))
            {
                return i;
            }
        }

        return -1;
    }

    void Rewind()
    {
        var phrase = Phrases[current];
        double start = Notes[phrase.First].Time;
        at = 0;
        while (at < events.Length && events[at].Seconds < start - 1e-9)
        {
            at++;
        }

        hits = wrong = missed = 0;
        stuck = idle = 0;
        waiting = false;
        Volatile.Write(ref position, start - speeds[current]);
        Volatile.Write(ref next, After(phrase.First - 1));
    }

    static void Hush(Performance live)
    {
        for (int pitch = 0; pitch < 128; pitch++)
        {
            live.Dispatch(0x80 | pitch << 8, 4);
        }
    }

    internal void Release() => Array.Fill(held, -1);

    void Restart(Performance live)
    {
        Hush(live);
        Rewind();

        int bend = 0x4000e0, mod = 0x0001b0;
        for (int i = 0; i < at; i++)
        {
            int message = events[i].Message;
            if ((message & 0xf0) == 0xe0)
            {
                bend = message;
            }
            else if ((message & 0xfff0) == 0x01b0)
            {
                mod = message;
            }
        }
        live.Dispatch(bend, 4);
        live.Dispatch(mod, 4);
    }

    void Run(PracticeCommand command, Performance live)
    {
        bool listen = false;
        switch (command)
        {
            case PracticeCommand.Previous:
                Volatile.Write(ref current, Math.Max(0, current - 1));
                break;
            case PracticeCommand.Next:
                Volatile.Write(ref current, Math.Min(Phrases.Length - 1, current + 1));
                break;
            case PracticeCommand.Slower or PracticeCommand.Faster:
                speeds[current] = Pace(speeds[current] + (command == PracticeCommand.Faster ? .05f : -.05f));
                revision++;
                return;
            case PracticeCommand.Level:
                int up = Useful(current, Math.Min(3, levels[current] + 1));
                levels[current] = up > levels[current] ? up : Useful(current, 1);
                revision++;
                break;
            case PracticeCommand.Pace:
                waits = !waits;
                break;
            case PracticeCommand.Listen:
                listen = !listening;
                break;
            case PracticeCommand.Again:
                break;
            case PracticeCommand.Keyboard or PracticeCommand.Computer:
                fit = command == PracticeCommand.Keyboard ? keyboard : computer;
                break;
            default:
                return;
        }
        listening = listen;
        cue = Cue.Ready;
        Restart(live);
    }

    static float Pace(float speed) => Math.Clamp(MathF.Round(speed * 20) / 20, Slowest, 1);

    internal void Advance(Performance live, double seconds)
    {
        while (Commands.TryRead(out int command))
        {
            Run((PracticeCommand)command, live);
        }

        float speed = speeds[current];
        double target = position + seconds * speed;
        bool stopped = false;
        if (!listening && next >= 0)
        {
            if (waits)
            {
                double due = Notes[next].Time;
                stopped = target > due;
                if (stopped)
                {
                    // Nobody is being timed until they play their first note.
                    stuck += hits == 0 ? 0 : (target - Math.Max(due, position)) / speed;
                    target = Math.Max(due, position);
                }
            }
            else
            {
                while (next >= 0 && target > Notes[next].Time + Window * speed)
                {
                    missed++;
                    cue = Cue.Missed;
                    Volatile.Write(ref next, After(next));
                }
            }
        }
        waiting = stopped;
        PlayUntil(live, target);
        // Let the guitar's own last note ring for a moment, then leave quiet to think in.
        double before = idle;
        idle = stopped ? idle + seconds : 0;
        if (before < 1.5 && idle >= 1.5)
        {
            Hush(live);
        }

        if ((listening || next < 0) && position > End(current) + .6 * speed)
        {
            Finish(live);
        }
    }

    double End(int phrase)
    {
        double end = 0;
        for (int i = Phrases[phrase].First; i <= Phrases[phrase].Last; i++)
        {
            end = Math.Max(end, Notes[i].End);
        }

        return end;
    }

    void PlayUntil(Performance live, double target)
    {
        var phrase = Phrases[current];
        double end = End(current);
        for (; at < events.Length && events[at].Seconds <= target; at++)
        {
            int owner = owners[at], message = events[at].Message;
            bool note = (message & 0xf0) is 0x80 or 0x90;
            if (note ? owner < phrase.First || owner > phrase.Last || (!listening && IsMine(owner))
                : events[at].Seconds > end || (message & 0xf0) == 0xb0 && (message >> 8 & 127) != 1)
            {
                continue;
            }

            live.Dispatch(message, 4);
        }
        Volatile.Write(ref position, target);
    }

    void Finish(Performance live)
    {
        bool played = !listening && hits > 0;
        int total = hits + missed;
        cue = Cue.Again;
        if (played)
        {
            bool clean = wrong <= total / 10 && missed <= total / 10 && stuck <= .3 + .12 * total;
            if (clean && speeds[current] < 1)
            {
                speeds[current] = Pace(speeds[current] + .1f);
                cue = Cue.Faster;
            }
            else if (clean)
            {
                int more = Useful(current, Math.Min(3, levels[current] + 1));
                if (more > levels[current])
                {
                    levels[current] = more;
                    speeds[current] = .5f;
                    cue = Cue.MoreNotes;
                }
                else
                {
                    learned[current] = true;
                    cue = Cue.Learned;
                }
            }
            else if ((wrong > total / 2 || missed > total / 2 || stuck > 1.5 * total) && speeds[current] > Slowest)
            {
                speeds[current] = Pace(speeds[current] - .1f);
                cue = Cue.Slower;
            }

            revision++;
        }
        listening = false;
        Restart(live);
    }

    /// <summary>Turns a key into the note it sounds, judging it on the way.</summary>
    internal int Map(Performance live, int key, bool down)
    {
        int pitch = Math.Clamp(key + Up, 0, 127);
        if (!down)
        {
            pitch = held[key] >= 0 ? held[key] : pitch;
            held[key] = -1;
            return pitch;
        }
        held[key] = pitch;
        if (listening || next < 0)
        {
            return pitch;
        }

        float speed = speeds[current];
        if (waits)
        {
            double due = Notes[next].Time;
            bool follows = pitch == Notes[next].Pitch && !GuitarBefore(next);
            if (follows || (pitch == Notes[next].Pitch && due - position <= Early * speed))
            {
                // The learner sets the pace unless the guitar still has notes to play first.
                if (follows && due > position)
                {
                    PlayUntil(live, due);
                }

                Hit(next);
                return pitch;
            }
        }
        else
        {
            for (int i = next; i >= 0 && Notes[i].Time <= position + Window * speed; i = After(i))
            {
                if (pitch != Notes[i].Pitch)
                {
                    continue;
                }

                for (int k = next; k != i; k = After(k))
                {
                    missed++;
                }

                Hit(i);
                return pitch;
            }
        }
        wrong++;
        wrongKey = key;
        cue = Cue.Wrong;
        return pitch;
    }

    void Hit(int note)
    {
        hits++;
        cue = Cue.Hit;
        Volatile.Write(ref next, After(note));
    }

    bool GuitarBefore(int note)
    {
        for (int i = at; i < events.Length && events[i].Seconds < Notes[note].Time; i++)
        {
            if (Song.IsNote(events[i].Message) && owners[i] >= Phrases[current].First && !IsMine(owners[i]))
            {
                return true;
            }
        }

        return false;
    }

    public string Save() => string.Join('\n', Enumerable.Range(0, Phrases.Length)
        .Select(i => FormattableString.Invariant($"{speeds[i]} {levels[i]} {(learned[i] ? 1 : 0)}")));

    /// <summary>Restores saved progress. Call before the audio thread starts using this. Ignores anything that doesn't fit.</summary>
    public void Load(string text)
    {
        string[] lines = text.Split('\n');
        if (lines.Length != Phrases.Length)
        {
            return;
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string[] f = lines[i].Trim().Split(' ');
            if (f.Length == 3 && float.TryParse(f[0], System.Globalization.CultureInfo.InvariantCulture, out float speed) && float.IsFinite(speed) &&
                int.TryParse(f[1], out int level) && level is >= 1 and <= 3)
            {
                speeds[i] = Pace(speed);
                levels[i] = level;
                learned[i] = f[2] == "1";
            }
        }
        Rewind();
    }
}
