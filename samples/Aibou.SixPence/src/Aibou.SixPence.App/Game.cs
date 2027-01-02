using System.Numerics;
using Aibou.Core.Math;
using Aibou.Platform;
using Aibou.Rendering.Passes;

namespace SixPence;

public sealed partial class Game(Performance live, Practice? lesson = null)
{
    public Performance Live { get; } = live;
    readonly Rig rig = live.Rig;
    public int Drawn, Dropped;
    const string Layout = "Z S X D C V G B H N J M Q 2 W 3 E R 5 T 6 Y 7 U I 9 O";
    static ReadOnlySpan<KeyCode> Keys => [KeyCode.Z,KeyCode.S,KeyCode.X,KeyCode.D,KeyCode.C,
        KeyCode.V,KeyCode.G,KeyCode.B,KeyCode.H,KeyCode.N,KeyCode.J,KeyCode.M,KeyCode.Q,
        KeyCode.D2,KeyCode.W,KeyCode.D3,KeyCode.E,KeyCode.R,KeyCode.D5,KeyCode.T,
        KeyCode.D6,KeyCode.Y,KeyCode.D7,KeyCode.U,KeyCode.I,KeyCode.D9,KeyCode.O];
    readonly int[] pressed = new int[27];
    int root = 48, slider = -1;
    bool clicking;
    float scale;
    Vector2 origin;
    UiOverlayPass ui = null!;
    public static readonly Color4 Canvas = new(.046f, .052f, .064f);
    static readonly Color4 Text = new(.99f, .90f, .73f), Muted = new(.59f, .63f, .66f),
        Gold = new(1, .68f, .24f), Mint = new(.41f, .90f, .74f), Panel = new(.096f, .11f, .13f),
        Edge = new(.19f, .20f, .22f), Black = new(.028f, .027f, .035f);

    public void Update(IInputState input, bool focus, float width, float height)
    {
        ReadOnlySpan<KeyCode> toggles = [KeyCode.F1, KeyCode.F2, KeyCode.F3, KeyCode.F4, KeyCode.F5, KeyCode.F6, KeyCode.F7, KeyCode.F8, KeyCode.F9, KeyCode.F10];
        scale = Math.Max(.01f, Math.Min(width / 1280, height / 800));
        origin = new((width - 1280 * scale) / 2, (height - 800 * scale) / 2);
        bool Down(KeyCode k) => focus && input.IsKeyDown(k);
        bool Tap(KeyCode k) => focus && input.WasKeyPressed(k);
        if (Tap(KeyCode.Home))
        {
            root = Math.Max(40, root - 12);
        }

        if (Tap(KeyCode.End))
        {
            root = Math.Min(62, root + 12);
        }

        if (Tap(KeyCode.Backspace))
        {
            Live.Keys.Send(0);
        }

        Live.KeyboardBend = Down(KeyCode.Right) ? 2 : Down(KeyCode.Left) ? -2 : 0;
        Live.KeyboardMod = Down(KeyCode.Space) ? .86f : 0;
        rig.Arm = Down(KeyCode.Up) ? 1.4f : Down(KeyCode.Down) ? -3 : 0;
        var p = (input.MousePosition - origin) / scale;
        bool click = focus && input.IsMouseButtonDown(MouseButton.Left);
        bool tap = click && !clicking;
        clicking = click;
        if ((Tap(KeyCode.Tab) && Down(KeyCode.Control)) || (tap && p.X is >= 738 and < 854 && p.Y is >= 28 and < 72))
        {
            TogglePractice();
        }

        var practice = Live.Practice;
        if (practice != null)
        {
            UpdatePractice(practice, input, focus, p, tap);
        }

        bool keyClick = practice == null && tap && p.Y is >= 135 and < 176;
        if ((practice == null && Tap(KeyCode.Tab) && !Down(KeyCode.Control)) || (keyClick && p.X is >= 218 and < 379))
        {
            bool previous = Tap(KeyCode.Tab) ? Down(KeyCode.Shift) : p.X < 264;
            rig.Tonic = (rig.Tonic + (previous ? 11 : 1)) % 12;
        }
        if ((practice == null && Tap(KeyCode.Enter)) || (keyClick && p.X is >= 389 and < 540))
        {
            rig.Minor = !rig.Minor;
        }

        if (!click)
        {
            slider = -1;
        }

        for (int i = 0; i < 10; i++)
        {
            int col = i < 6 ? i % 3 : i - 6, row = Math.Min(2, i / 3);
            bool box = row < 2 ? (p.X >= 42 + col * 108 && p.X < 144 + col * 108 && p.Y >= 530 + row * 44 && p.Y < 568 + row * 44)
                : (p.X >= 397 + col * 213 && p.X < 602 + col * 213 && p.Y is >= 596 and < 632);
            if (!Tap(toggles[i]) && !(tap && box))
            {
                continue;
            }

            if (i < 6)
            {
                rig.Switches ^= 1 << i;
            }

            if (i == 6)
            {
                rig.Harmony = !rig.Harmony;
            }

            if (i == 7)
            {
                Live.Fixed = !Live.Fixed;
            }

            if (i == 8)
            {
                rig.Chord = !rig.Chord;
            }

            if (i == 9)
            {
                rig.Repeats = !rig.Repeats;
            }
        }
        for (int i = 0; i < 8; i++)
        {
            if (tap && p.X >= 397 + 107 * i && p.X < 496 + 107 * i && p.Y is >= 504 and <= 581)
            {
                slider = i;
            }
        }

        if (slider >= 0)
        {
            Set(slider, Math.Clamp((p.X - 397 - slider * 107) / 94, 0, 1));
        }

        if (Tap(KeyCode.A))
        {
            Set(0, Live.Pick - .1f);
        }

        if (Tap(KeyCode.F))
        {
            Set(0, Live.Pick + .1f);
        }

        if (Tap(KeyCode.P))
        {
            Set(1, Next(Get(1)));
        }

        if (Tap(KeyCode.F11))
        {
            Set(2, rig.GuitarVolume - .05f);
        }

        if (Tap(KeyCode.F12))
        {
            Set(2, rig.GuitarVolume + .05f);
        }

        if (Tap(KeyCode.K))
        {
            Set(3, rig.Drive - .1f);
        }

        if (Tap(KeyCode.L))
        {
            Set(3, rig.Drive + .1f);
        }

        if (Tap(KeyCode.D0))
        {
            Set(4, Next(rig.Feedback));
        }

        if (Tap(KeyCode.D1))
        {
            Set(5, Next(rig.Echo));
        }

        if (Tap(KeyCode.Delete))
        {
            Set(6, Next(Get(6)));
        }

        if (Tap(KeyCode.D4))
        {
            Set(7, rig.Volume - .05f);
        }

        if (Tap(KeyCode.D8))
        {
            Set(7, rig.Volume + .05f);
        }

        for (int i = 0; i < Keys.Length; i++)
        {
            if ((Down(Keys[i]) || Tap(Keys[i])) && pressed[i] == 0)
            {
                pressed[i] = root + i;
                Live.Keys.Send(0x7f0090 | (pressed[i] << 8));
            }
            if (!Down(Keys[i]) && pressed[i] != 0)
            {
                Live.Keys.Send(0x80 | (pressed[i] << 8));
                pressed[i] = 0;
            }
        }
    }

    static float Next(float value) => value >= .99f ? 0 : Math.Min(1, value + .2f);
    float Get(int i) => i switch
    {
        0 => Live.Pick,
        1 => (rig.Position - .055f) / .22f,
        2 => rig.GuitarVolume,
        3 => rig.Drive,
        4 => rig.Feedback,
        5 => rig.Echo,
        6 => (rig.RepeatTime - Rig.ShortestEcho) / (Rig.LongestEcho - Rig.ShortestEcho),
        _ => rig.Volume
    };
    void Set(int i, float v)
    {
        v = Math.Clamp(v, 0, 1);
        switch (i)
        {
            case 0:
                Live.Pick = Math.Max(v, .05f);
                break;
            case 1:
                rig.Position = .055f + .22f * v;
                break;
            case 2:
                rig.GuitarVolume = v;
                break;
            case 3:
                rig.Drive = v;
                break;
            case 4:
                rig.Feedback = v;
                break;
            case 5:
                rig.Echo = v;
                break;
            case 6:
                rig.RepeatTime = Rig.ShortestEcho + (Rig.LongestEcho - Rig.ShortestEcho) * v;
                break;
            case 7:
                rig.Volume = v;
                break;
        }
    }

    void Rect(float x, float y, float w, float h, Color4 c) =>
        ui.DrawRect(origin + new Vector2(x, y) * scale, new Vector2(w, h) * scale, c);
    void Label(float x, float y, string text, Color4 c, float size = 1.5f) =>
        ui.DrawText(origin + new Vector2(x, y) * scale, text, c, scale * size);

    static string Name(int n)
    {
        ReadOnlySpan<string> names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        return names[n % 12];
    }
    static string Pitch(int n) => Name(n) + (n / 12 - 1);

    public void Draw(UiOverlayPass overlay)
    {
        ui = overlay;
        ui.DpiScale = 1;
        Rect(0, 0, 1280, 800, Canvas);
        Rect(36, 29, 7, 38, Gold);
        Label(61, 30, "SIXPENCE", Text, 4.25f);
        Label(462, 31, "SIX STRINGS / 24 IN", Gold, 1.55f);
        Label(462, 54, "STIFF STRING MODEL     01", Muted, 1.25f);
        Rect(738, 28, 116, 44, lesson == null ? Panel : Edge);
        Label(746, 35, Live.Practice == null ? "PRACTICE" : "GUITAR", lesson == null ? Muted : Gold, 1.5f);
        Label(746, 55, lesson == null ? "NO SONG YET" : "CTRL TAB", lesson == null ? Muted : Text, 1.15f);
        Label(868, 32, "OUTPUT", Muted);
        for (int i = 0; i < 28; i++)
        {
            Rect(963 + i * 10, 30, 7, 16, Live.Peak * 36 > i ? i < 22 ? Mint : Gold : Edge);
        }

        Label(868, 55, $"LOAD {Live.Cpu * 100,4:0.0}%     UNDERRUNS {Live.Underruns}", Text, 1.4f);
        Rect(36, 88, 1208, 1, Edge);
        if (Live.Practice is { } practice)
        {
            DrawPractice(practice);
        }
        else
        {
            Guitar();
            Label(40, 149, "HARMONY KEY", rig.Harmony ? Gold : Muted, 1.75f);
            Rect(218, 135, 161, 41, Panel);
            Rect(389, 135, 151, 41, Panel);
            Label(232, 148, "-", Muted, 2);
            Label(284, 148, Name(rig.Tonic), Mint, 2);
            Label(348, 148, "+", Muted, 2);
            Label(425, 148, rig.Minor ? "MINOR" : "MAJOR", Mint, 2);
            Label(224, 186, "SHIFT TAB / TAB", Muted, 1.18f);
            Label(441, 186, "ENTER", Muted, 1.18f);
            Label(40, 404, $"ARM   {rig.Arm,+5:0.0}    BEND  {rig.Bend,+5:0.0}    VIB  {rig.Mod * 100:0}%", Gold);
            for (int i = 0; i < 6; i++)
            {
                var s = rig.Strings[i];
                Label(40 + i * 113, 441, s.Held ? $"{Pitch(s.Note)} /{s.Fret}" : $"{Pitch(Wire.Open[i])}  --", s.Held ? Mint : Muted);
            }
        }
        Rect(24, 486, 350, 160, Panel);
        Rect(384, 486, 872, 160, Panel);
        for (int i = 0; i < 3; i++)
        {
            int x = 42 + i * 108;
            Label(x, 503, i == 0 ? "NECK" : i == 1 ? "MIDDLE" : "BRIDGE", Text);
            bool on = (rig.Switches & (1 << i)) != 0, flip = (rig.Switches & (8 << i)) != 0;
            Rect(x, 530, 101, 38, on ? Mint : Edge);
            Label(x + 8, 543, $"F{i + 1} " + (on ? "ON" : "OFF"), on ? Black : Muted);
            Rect(x, 574, 101, 38, flip ? Gold : Edge);
            Label(x + 8, 587, $"F{i + 4} " + (flip ? "REV" : "NORM"), flip ? Black : Text, 1.35f);
        }
        Label(42, 624, "SERIES     /     PHASE INVERT", Muted, 1.25f);
        ReadOnlySpan<string> controls = ["PICK", "POINT", "GUITAR", "DRIVE", "RETURN", "TAPE", "REPEAT", "LEVEL"];
        for (int i = 0; i < controls.Length; i++)
        {
            int x = 397 + i * 107;
            Label(x, 505, controls[i], Text);
            float v = Get(i);
            Label(x, 529, i == 1 ? $"{rig.Position * 609.6f:0} MM" : i == 6 ? $"{rig.RepeatTime:0.00} S" : $"{v * 100:0}%", Gold, 1.6f);
            Rect(x, 560, 94, 6, Edge);
            Rect(x, 560, v * 94, 6, Gold);
            Rect(x + v * 94 - 2, 554, 5, 18, Text);
        }
        ReadOnlySpan<string> modes = ["F7  HARMONY", "F8  FIX PICK", "F9  CHORDS", "F10  ECHO"];
        for (int i = 0; i < modes.Length; i++)
        {
            bool on = i == 0 ? rig.Harmony : i == 1 ? Live.Fixed : i == 2 ? rig.Chord : rig.Repeats;
            int x = 397 + i * 213;
            Rect(x, 596, 205, 36, on ? Gold : Edge);
            Label(x + 12, 608, modes[i], on ? Black : Text);
        }
        Label(39, 672, Layout, Text, 1.95f);
        Label(927, 673, Live.Practice is { } p ? $"SPEED {p.Speed * 100:0}%" : $"HOME / END   {Pitch(root)} - {Pitch(root + 26)}", Gold, Live.Practice == null ? 1.5f : 2);
        Label(39, 703, "LEFT RIGHT  BEND     UP DOWN  ARM     SPACE  VIBRATO     BACKSPACE  MUTE     DRAG SLIDERS", Muted);
        Rect(36, 735, 1208, 1, Edge);
        int msg = Live.LastMessage;
        Label(39, 756, $"{Live.Device}   #{Live.Messages}   {msg & 255:X2}  {msg >> 8 & 127:000}  {msg >> 16 & 127:000}", Mint, 1.33f);
        Label(621, 756, Live.Audio, Muted, 1.31f);
    }
}
