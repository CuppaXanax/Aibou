using System.Numerics;
using Aibou.Core.Math;
using Aibou.Platform;

namespace SixPence;

public sealed partial class Game
{
    const float LaneLeft = 46, LaneWidth = 44, LaneTop = 130, HitLine = 384, Ahead = 3;
    static ReadOnlySpan<KeyCode> PracticeKeys => [KeyCode.Home, KeyCode.End, KeyCode.None, KeyCode.None, KeyCode.Tab, KeyCode.None, KeyCode.None, KeyCode.Enter, KeyCode.None];
    bool? external;
    int freeRoot = 48;

    public void TogglePractice()
    {
        if (lesson == null)
        {
            return;
        }

        if (Live.Practice == null)
        {
            freeRoot = root;
            external = null;
            Live.Practice = lesson;
        }
        else
        {
            Live.Practice = null;
            root = freeRoot;
        }
        // Sent after the switch, so notes held across it end cleanly in the new mode.
        Live.Keys.Send(0);
    }

    void UpdatePractice(Practice practice, IInputState input, bool focus, Vector2 p, bool tap)
    {
        bool midi = Live.Device is not ("NO MIDI" or "MIDI BUSY");
        if (external != midi)
        {
            external = midi;
            practice.Commands.Send((int)(midi ? PracticeCommand.Keyboard : PracticeCommand.Computer));
        }
        root = practice.Low;
        for (int i = 0; i < 9; i++)
        {
            bool click = tap && p.Y is >= 446 and < 480 && p.X >= 36 + i * 135 && p.X < 164 + i * 135;
            if (!click && !(focus && PracticeKeys[i] != KeyCode.None && input.WasKeyPressed(PracticeKeys[i]) && !input.IsKeyDown(KeyCode.Control)))
            {
                continue;
            }

            practice.Commands.Send(i < 8 ? i + 1 : (int)(practice.Low == Practice.KeyboardLow ? PracticeCommand.Computer : PracticeCommand.Keyboard));
        }
    }

    void DrawPractice(Practice practice)
    {
        int current = practice.Current, next = practice.NextNote, low = practice.Low, up = practice.Up;
        var phrase = practice.Phrases[current];
        double now = practice.Position;
        bool listening = practice.Listening;
        Label(40, 102, phrase.Number == 0 ? "THE WHOLE THING" : $"PHRASE {phrase.Number} OF {phrase.Of}", Gold, 2);
        string message = listening ? "LISTEN TO THIS ONE" : next < 0 && practice.Cue == Cue.Ready ? "THE GUITAR PLAYS THIS ONE" : practice.Cue switch
        {
            Cue.Wrong => $"THAT WAS {Name(practice.WrongKey)}" + (next >= 0 ? $", TRY {Name(practice.Notes[next].Pitch - up)}" : ""),
            Cue.Missed => "KEEP GOING",
            Cue.Faster => "NICE! A LITTLE FASTER",
            Cue.Slower => "LET'S TAKE IT SLOWER",
            Cue.MoreNotes => "NICE! HERE ARE MORE OF THE NOTES",
            Cue.Learned => "YOU'VE GOT IT! TRY THE NEXT ONE",
            Cue.Again => "ONCE MORE",
            _ => practice.Waiting ? "YOUR TURN, NO RUSH" : ""
        };
        Label(330, 102, message, practice.Cue == Cue.Wrong ? Text : Mint, 2);
        int first = current, last = current;
        while (first > 0 && practice.Phrases[first - 1].Part == phrase.Part)
        {
            first--;
        }

        while (last + 1 < practice.Phrases.Length && practice.Phrases[last + 1].Part == phrase.Part)
        {
            last++;
        }

        float step = Math.Min(22, 400f / (last - first + 1));
        for (int i = first; i <= last; i++)
        {
            Rect(1234 - (last - i + 1) * step, 104, step - 4, 14, i == current ? Gold : practice.Learned(i) ? Mint : Edge);
        }

        for (int i = 0; i < Practice.Width; i++)
        {
            Rect(LaneLeft + i * LaneWidth, LaneTop, LaneWidth - 2, HitLine - LaneTop, IsBlack(low + i) ? Black : Panel);
        }

        const float pixels = (HitLine - LaneTop) / Ahead;
        for (int i = phrase.First; i <= phrase.Last; i++)
        {
            var note = practice.Notes[i];
            int lane = note.Pitch - up - low;
            if (note.End < now || note.Time > now + Ahead || lane is < 0 or >= Practice.Width)
            {
                continue;
            }

            float bottom = Math.Min(HitLine, HitLine - (float)(note.Time - now) * pixels);
            float top = Math.Clamp(HitLine - (float)(note.End - now) * pixels + 2, LaneTop, Math.Max(LaneTop, bottom - 7));
            bool mine = !listening && practice.IsMine(i);
            float inset = mine ? 3 : 13;
            Rect(LaneLeft + lane * LaneWidth + inset, top, LaneWidth - 2 - 2 * inset, bottom - top, i == next && mine ? Mint : mine ? Gold : Muted);
        }
        Rect(LaneLeft, HitLine, Practice.Width * LaneWidth - 2, 3, Text);
        int target = listening || next < 0 ? -1 : practice.Notes[next].Pitch - up;
        for (int i = 0; i < Practice.Width; i++)
        {
            int key = low + i;
            bool dark = IsBlack(key), held = practice.IsHeld(key);
            var ink = held || key == target || !dark ? Black : Text;
            float x = LaneLeft + i * LaneWidth;
            Rect(x, HitLine + 4, LaneWidth - 2, dark ? 38 : 52, held ? Gold : key == target ? Mint : dark ? Edge : Text);
            Label(x + 8, HitLine + 10, Name(key), ink, 1.5f);
            if (low == Practice.ComputerLow)
            {
                Label(x + 8, HitLine + 26, Layout.AsSpan(i * 2, 1).ToString(), ink, 1.2f);
            }
        }
        string level = practice.Level switch { 1 => "EASY", 2 => "MORE", _ => "ALL NOTES" };
        ReadOnlySpan<string> buttons = ["HOME  BACK", "END  NEXT", "SLOWER", "FASTER", $"TAB  {level}",
            practice.Waits ? "WAITS FOR ME" : "KEEPS TIME", listening ? "STOP" : "LISTEN", "ENTER  AGAIN", low == Practice.KeyboardLow ? "MIDI KEYS" : "PC KEYS"];
        for (int i = 0; i < buttons.Length; i++)
        {
            bool on = i == 5 && practice.Waits || i == 6 && listening;
            Rect(36 + i * 135, 446, 128, 34, on ? Gold : Edge);
            Label(44 + i * 135, 457, buttons[i], on ? Black : Text, 1.15f);
        }
    }

    static bool IsBlack(int key) => (key % 12) is 1 or 3 or 6 or 8 or 10;
}
