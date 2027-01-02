using Xunit;

namespace SixPence;

public class PracticeTests
{
    const int Rate = 48000, Block = 480;

    sealed class Lesson
    {
        public readonly Performance Live = new(new Rig(Rate));
        public readonly Practice Practice;
        public Lesson(params (double Time, double Length, int Pitch)[] notes)
        {
            Practice = new(Arrange(notes));
            Live.Practice = Practice;
            Send(PracticeCommand.Keyboard);
        }
        public void Send(PracticeCommand command)
        {
            Practice.Commands.Send((int)command);
            Live.Drain();
        }
        public void Run(double seconds)
        {
            for (int i = 0; i < seconds * Rate / Block; i++)
            {
                Live.Drain(Block);
            }
        }
        public bool Sounds(int pitch) => Live.Rig.Strings.Any(s => s.Held && s.Note == pitch);
        public void Press(int key) => Live.Midi.Send(0x640090 | key << 8);
        public void Lift(int key) => Live.Midi.Send(0x80 | key << 8);
        public void PlayThrough(int limit = 6000)
        {
            int start = Practice.Revision, key = -1;
            for (int i = 0; i < limit && Practice.Revision == start; i++)
            {
                if (key >= 0)
                {
                    Lift(key);
                    key = -1;
                }
                else if (Practice.Waiting)
                {
                    key = Practice.Notes[Practice.NextNote].Pitch - Practice.Up;
                    Press(key);
                }
                Live.Drain(Block);
            }
            Assert.NotEqual(start, Practice.Revision);
        }
    }

    static Song.Event[] Arrange(params (double Time, double Length, int Pitch)[] notes) =>
        [.. notes.SelectMany(n => new Song.Event[] { new(n.Time, 0x640090 | n.Pitch << 8), new(n.Time + n.Length, 0x80 | n.Pitch << 8) })
            .OrderBy(e => e.Seconds).ThenBy(e => Song.IsNote(e.Message))];

    [Fact]
    public void WaitsForTheRightKeyAndForgivesWrongOnes()
    {
        var lesson = new Lesson((1, .5, 82), (2, .5, 77), (3, .5, 61));
        var p = lesson.Practice;
        lesson.Run(20);
        Assert.True(p.Waiting);
        Assert.Equal((0, 1.0), (p.NextNote, p.Position));
        Assert.InRange(82 - p.Up, p.Low, p.Low + Practice.Width - 1);

        lesson.Press(82 - p.Up - 1);
        lesson.Run(.1);
        Assert.Equal((0, Cue.Wrong), (p.NextNote, p.Cue));
        lesson.Lift(82 - p.Up - 1);
        lesson.Press(82 - p.Up);
        lesson.Run(.1);
        Assert.Equal((1, Cue.Hit), (p.NextNote, p.Cue));
        Assert.True(lesson.Sounds(82));
        lesson.Lift(82 - p.Up);
        lesson.Run(.1);
        Assert.False(lesson.Sounds(82));
    }

    [Fact]
    public void RepeatedNotesNeedRepeatedPresses()
    {
        var lesson = new Lesson((1, .5, 64), (2, .5, 64), (3, .5, 64));
        var p = lesson.Practice;
        lesson.Run(4);
        lesson.Press(64 - p.Up);
        lesson.Run(10);
        Assert.Equal(1, p.NextNote);
        lesson.Lift(64 - p.Up);
        lesson.Press(64 - p.Up);
        lesson.Run(.1);
        Assert.Equal(2, p.NextNote);
    }

    [Fact]
    public void ReleaseEndsTheSoundingNoteAfterThePhraseMovesKeys()
    {
        var lesson = new Lesson((1, .5, 82), (2, .5, 82), (3, .5, 82), (20, .5, 42), (21, .5, 42), (22, .5, 42));
        var p = lesson.Practice;
        int key = 82 - p.Up, before = p.Up;
        lesson.Press(key);
        lesson.Run(.1);
        lesson.Send(PracticeCommand.Next);
        Assert.NotEqual(before, p.Up);
        Assert.True(lesson.Sounds(82));
        lesson.Lift(key);
        lesson.Run(.1);
        Assert.False(lesson.Sounds(82));
    }

    [Fact]
    public void GuitarPlaysTheFastNotesUntilTheLearnerTakesThem()
    {
        var run = Enumerable.Range(0, 9).Select(i => (1 + i * .1, i is 0 or 8 ? .6 : .09, 60 + i)).ToArray();
        var lesson = new Lesson(run);
        var p = lesson.Practice;
        Assert.Equal([0, 8], Enumerable.Range(0, 9).Where(p.IsMine));

        lesson.Run(4);
        lesson.Press(60 - p.Up);
        HashSet<int> heard = [];
        for (int i = 0; i < 400; i++)
        {
            lesson.Live.Drain(Block);
            heard.UnionWith(Enumerable.Range(61, 8).Where(lesson.Sounds));
        }
        Assert.Equal(Enumerable.Range(61, 7), heard.Order());
        Assert.Equal(8, p.NextNote);

        lesson.Send(PracticeCommand.Level);
        lesson.Send(PracticeCommand.Level);
        Assert.All(Enumerable.Range(0, 9), i => Assert.True(p.IsMine(i)));
    }

    [Fact]
    public void GoodRunsSpeedUpThenAddNotesThenCountAsLearned()
    {
        var lesson = new Lesson((1, .6, 60), (1.6, .1, 62), (1.7, .1, 64), (1.8, .6, 65));
        var p = lesson.Practice;
        Assert.Equal((.5f, 1), (p.Speed, p.Level));
        lesson.PlayThrough();
        Assert.Equal((.6f, 1), (p.Speed, p.Level));
        for (int i = 0; i < 40 && !p.Learned(0); i++)
        {
            lesson.PlayThrough();
        }

        Assert.True(p.Learned(0));
        Assert.All(Enumerable.Range(0, 4), i => Assert.True(p.IsMine(i)));

        var again = new Practice(Arrange((1, .6, 60), (1.6, .1, 62), (1.7, .1, 64), (1.8, .6, 65)));
        again.Load(p.Save());
        Assert.Equal((p.Speed, p.Level, true), (again.Speed, again.Level, again.Learned(0)));
        again.Load("nonsense");
        Assert.True(again.Learned(0));
    }

    [Fact]
    public void KeepingTimeCarriesOnPastMissedNotesAndNeverDropsBelowAQuarter()
    {
        var lesson = new Lesson((1, .5, 60), (2, .5, 62), (3, .5, 64));
        var p = lesson.Practice;
        lesson.Send(PracticeCommand.Pace);
        for (int i = 0; i < 20; i++)
        {
            lesson.Send(PracticeCommand.Slower);
        }

        Assert.Equal(Practice.Slowest, p.Speed);
        for (int i = 0; i < 2000 && p.NextNote != 1; i++)
        {
            lesson.Live.Drain(Block);
        }

        Assert.Equal((1, Cue.Missed), (p.NextNote, p.Cue));
        Assert.False(p.Waiting);
    }
}
