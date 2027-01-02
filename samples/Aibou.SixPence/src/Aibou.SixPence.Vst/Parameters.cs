using System.Globalization;

namespace SixPence;

enum Param
{
    Neck, Middle, Bridge, NeckFlip, MiddleFlip, BridgeFlip, Guitar, Pick, Drive, Return, Tape,
    LongEcho, RepeatTime, Harmony, Key, Scale, Chords, Level, Arm, Bend, Vibrato, Panic
}

// Steps: 0 = continuous, 1 = switch, more = list. Values cross the plugin boundary normalized to 0..1.
sealed record Knob(string Name, double Default, int Steps = 0, string Unit = "", double Low = 0, double High = 1, string[]? Names = null, bool Hidden = false)
{
    static readonly string[] OffOn = ["Off", "On"], Phase = ["Normal", "Reversed"];

    public static readonly Knob[] All =
    [
        new("Neck pickup", 0, 1, Names: OffOn),
        new("Middle pickup", 1, 1, Names: OffOn),
        new("Bridge pickup", 1, 1, Names: OffOn),
        new("Neck phase", 0, 1, Names: Phase),
        new("Middle phase", 0, 1, Names: Phase),
        new("Bridge phase", 0, 1, Names: Phase),
        new("Guitar volume", 1, Unit: "%", High: 100),
        new("Pick position", (.23 - .055) / .22, Unit: "mm", Low: .055 * 609.6, High: .275 * 609.6),
        new("Drive", .58, Unit: "%", High: 100),
        new("Speaker feedback", .12, Unit: "%", High: 100),
        new("Tape echo", .23, Unit: "%", High: 100),
        new("Long echo", 0, 1, Names: OffOn),
        new("Long echo time", (.8 - Rig.ShortestEcho) / (Rig.LongestEcho - Rig.ShortestEcho), Unit: "s", Low: Rig.ShortestEcho, High: Rig.LongestEcho),
        new("Harmony", 0, 1, Names: OffOn),
        new("Harmony key", 9 / 11.0, 11, Names: ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]),
        new("Harmony scale", 1, 1, Names: ["Major", "Minor"]),
        new("Chord mode", 0, 1, Names: OffOn),
        new("Level", .65, Unit: "%", High: 100),
        new("Tremolo arm", .5, Unit: "st", Low: -3, High: 3),
        new("Pitch bend", .5, Unit: "st", Low: -2, High: 2, Hidden: true),
        new("Vibrato", 0, Unit: "%", High: 100, Hidden: true),
        new("All notes off", 0, 1, Names: OffOn, Hidden: true)
    ];

    public int Index(double value) => (int)Math.Min(Steps, value * (Steps + 1));
    public double Plain(double value) => Steps > 0 ? Index(value) : Low + (High - Low) * value;
    public double Normal(double plain) => Math.Clamp(Steps > 0 ? plain / Steps : (plain - Low) / (High - Low), 0, 1);
    public string Text(double value) => Names != null ? Names[Index(value)]
        : Plain(value).ToString(High - Low < 10 ? "0.00" : "0.0", CultureInfo.InvariantCulture);

    public bool TryParse(string text, out double value)
    {
        value = 0;
        text = text.Trim();
        if (Names != null)
        {
            int at = Array.FindIndex(Names, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
            {
                value = at / (double)Steps;
            }

            return at >= 0;
        }
        if (Unit != "" && text.EndsWith(Unit, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^Unit.Length];
        }

        if (!double.TryParse(text, CultureInfo.InvariantCulture, out double plain) || !double.IsFinite(plain))
        {
            return false;
        }

        value = Normal(plain);
        return true;
    }

    public static void Apply(Rig rig, Param id, double value)
    {
        float v = (float)value;
        bool on = value >= .5;
        switch (id)
        {
            case <= Param.BridgeFlip:
                rig.Switches = on ? rig.Switches | 1 << (int)id : rig.Switches & ~(1 << (int)id);
                break;
            case Param.Guitar:
                rig.GuitarVolume = v;
                break;
            case Param.Pick:
                rig.Position = .055f + .22f * v;
                break;
            case Param.Drive:
                rig.Drive = v;
                break;
            case Param.Return:
                rig.Feedback = v;
                break;
            case Param.Tape:
                rig.Echo = v;
                break;
            case Param.LongEcho:
                rig.Repeats = on;
                break;
            case Param.RepeatTime:
                rig.RepeatTime = (float)All[(int)id].Plain(value);
                break;
            case Param.Harmony:
                rig.Harmony = on;
                break;
            case Param.Key:
                rig.Tonic = All[(int)id].Index(value);
                break;
            case Param.Scale:
                rig.Minor = on;
                break;
            case Param.Chords:
                rig.Chord = on;
                break;
            case Param.Level:
                rig.Volume = v;
                break;
            case Param.Arm:
                rig.Arm = 6 * v - 3;
                break;
            case Param.Bend:
                rig.Bend = 4 * v - 2;
                break;
            case Param.Vibrato:
                rig.Mod = v;
                break;
            case Param.Panic:
                if (on)
                {
                    rig.Silence();
                }

                break;
        }
    }
}
