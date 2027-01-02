using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

namespace SixPence;

// Drives the plugin the way a DAW does: through raw vtables, with the host's side of each interface mocked natively.
public unsafe class PluginTests
{
    const int Rate = 48000, Block = 480;
    static readonly List<(int Offset, int Note, float Velocity)> notes = [];
    static readonly List<(int Offset, uint Id, double Value)> moves = [];
    static byte[] stream = [];
    static int streamAt;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] static int NoteCount(nint self) => notes.Count;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetNote(nint self, int i, byte* e)
    {
        *(int*)(e + 4) = notes[i].Offset;
        bool on = notes[i].Velocity > 0;
        *(ushort*)(e + 18) = (ushort)(on ? 0 : 1);
        *(short*)(e + 26) = (short)notes[i].Note;
        *(float*)(e + (on ? 32 : 28)) = on ? notes[i].Velocity : .5f;
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] static int MoveCount(nint self) => moves.Count;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] static nint GetMove(nint self, int i) => (nint)(queues + 2 * i);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] static uint MoveId(nint self) => moves[(int)((nint*)self)[1]].Id;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] static int PointCount(nint self) => 1;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int GetPoint(nint self, int i, int* offset, double* value)
    {
        (*offset, _, *value) = moves[(int)((nint*)self)[1]];
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Read(nint self, byte* to, int size, int* got)
    {
        *got = Math.Min(Math.Min(size, 7), stream.Length - streamAt);
        stream.AsSpan(streamAt, *got).CopyTo(new(to, *got));
        streamAt += *got;
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Write(nint self, byte* from, int size, int* wrote)
    {
        stream = new ReadOnlySpan<byte>(from, size).ToArray();
        return 0;
    }

    static nint* Native(params ReadOnlySpan<nint> words)
    {
        var p = (nint*)NativeMemory.Alloc((nuint)words.Length, (nuint)sizeof(nint));
        words.CopyTo(new(p, words.Length));
        return p;
    }

    static readonly nint queueTable = (nint)Native(0, 0, 0, (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&MoveId,
        (nint)(delegate* unmanaged[Stdcall]<nint, int>)&PointCount, (nint)(delegate* unmanaged[Stdcall]<nint, int, int*, double*, int>)&GetPoint);
    static readonly nint* queues = Native(queueTable, 0, queueTable, 1, queueTable, 2);
    static readonly nint moveList = (nint)Native((nint)Native(0, 0, 0, (nint)(delegate* unmanaged[Stdcall]<nint, int>)&MoveCount,
        (nint)(delegate* unmanaged[Stdcall]<nint, int, nint>)&GetMove));
    static readonly nint noteList = (nint)Native((nint)Native(0, 0, 0, (nint)(delegate* unmanaged[Stdcall]<nint, int>)&NoteCount,
        (nint)(delegate* unmanaged[Stdcall]<nint, int, byte*, int>)&GetNote));
    static readonly nint streamObject = (nint)Native((nint)Native(0, 0, 0, (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int, int*, int>)&Read,
        (nint)(delegate* unmanaged[Stdcall]<nint, byte*, int, int*, int>)&Write));

    static nint Slot(nint obj, int i) => (*(nint**)obj)[i];

    static nint Ask(nint obj, Guid iid)
    {
        nint found;
        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(obj, 0))(obj, &iid, &found));
        return found;
    }

    static uint Free(nint obj) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(obj, 2))(obj);

    static nint Make()
    {
        Guid cls = Vst.SixPence, iid = Vst.Component;
        nint made;
        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(Exports.Factory, 6))(Exports.Factory, &cls, &iid, &made));
        return made;
    }

    [Fact]
    public void PluginMatchesTheRigToTheSample()
    {
        nint component = Make(), processor = Ask(component, Vst.Processor);
        var setup = new ProcessSetup { MaxBlock = Block, Rate = Rate };
        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, ProcessSetup*, int>)Slot(processor, 7))(processor, &setup));
        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, byte, int>)Slot(component, 11))(component, 1));
        var process = (delegate* unmanaged[Stdcall]<nint, ProcessData*, int>)Slot(processor, 9);

        var rig = new Rig(Rate);

        for (int i = 0; i < Knob.All.Length; i++)

        {

            Knob.Apply(rig, (Param)i, Knob.All[i].Default);

        }
        float* left = stackalloc float[Block], right = stackalloc float[Block];
        float** sides = stackalloc float*[2] { left, right };
        var bus = new AudioBus { Channels = 2, Buffers = sides };
        var data = new ProcessData { Samples = Block, Outputs = 1, Out = &bus, InParameters = moveList, InEvents = noteList };
        float peak = 0;
        for (int b = 0; b < 200; b++)
        {
            notes.Clear();
            moves.Clear();
            // Equal offsets put controls before notes.
            if (b == 1)
            {
                moves.AddRange([(37, (uint)Param.LongEcho, 1), (37, (uint)Param.Neck, 1), (200, (uint)Param.Drive, .8)]);
                notes.AddRange([(37, 64, .8f), (301, 71, .6f)]);
            }
            if (b == 60)
            {
                notes.AddRange([(5, 71, 0), (479, 67, .9f)]);
            }

            Assert.Equal(0, process(processor, &data));
            for (int i = 0; i < Block; i++)
            {
                if (b == 1 && i == 37)
                { rig.Repeats = true; rig.Switches |= 1; rig.On(64, .8f); }
                if (b == 1 && i == 200)
                {
                    rig.Drive = .8f;
                }

                if (b == 1 && i == 301)
                {
                    rig.On(71, .6f);
                }

                if (b == 60 && i == 5)
                {
                    rig.Off(71);
                }

                if (b == 60 && i == 479)
                {
                    rig.On(67, .9f);
                }

                float l = rig.Sample(out float r);
                Assert.Equal(l, left[i], 1e-5f);
                Assert.Equal(r, right[i], 1e-5f);
                peak = Math.Max(peak, Math.Abs(l));
            }
        }
        Assert.InRange(peak, .05f, 1);

        // Hosts flush changes with no samples and no buffers.
        notes.Clear();
        moves.Clear();
        moves.Add((0, (uint)Param.Level, .25));
        var flush = new ProcessData { InParameters = moveList };
        Assert.Equal(0, process(processor, &flush));
        nint controller = Ask(component, Vst.Controller);
        Assert.Equal(.25, ((delegate* unmanaged[Stdcall]<nint, uint, double>)Slot(controller, 14))(controller, (uint)Param.Level));

        // A project reopened in a fresh instance gets the same settings, and a damaged one changes nothing.
        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(component, 13))(component, streamObject));
        nint copy = Make(), copyControls = Ask(copy, Vst.Controller);
        var load = (delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(copy, 12);
        byte[] saved = stream;
        stream = saved[..40];
        streamAt = 0;
        Assert.NotEqual(0, load(copy, streamObject));
        stream = saved;
        streamAt = 0;
        Assert.Equal(0, load(copy, streamObject));
        for (uint i = 0; i < (uint)Param.Bend; i++)
        {
            Assert.Equal(((delegate* unmanaged[Stdcall]<nint, uint, double>)Slot(controller, 14))(controller, i),
                ((delegate* unmanaged[Stdcall]<nint, uint, double>)Slot(copyControls, 14))(copyControls, i));
        }

        Free(copyControls);
        Assert.Equal(0u, Free(copy));
        Free(controller);
        Free(processor);
        Assert.Equal(0u, Free(component));
    }

    [Fact]
    public void KnobsStartWhereTheGuitarStarts()
    {
        Rig plain = new(Rate), knobs = new(Rate);
        for (int i = 0; i < Knob.All.Length; i++)
        {
            Knob.Apply(knobs, (Param)i, Knob.All[i].Default);
        }

        foreach (var field in typeof(Rig).GetFields().Where(f => !f.IsInitOnly && !f.IsLiteral))
        {
            object? a = field.GetValue(plain), b = field.GetValue(knobs);
            if (a is float x)
            {
                Assert.Equal(x, (float)b!, 1e-6f);
            }
            else
            {
                Assert.Equal(a, b);
            }
        }
        foreach (var knob in Knob.All)
        {
            for (int step = 0; step <= Math.Max(4, knob.Steps); step++)
            {
                double value = step / (double)Math.Max(4, knob.Steps);
                Assert.True(knob.TryParse(knob.Text(value), out double back));
                Assert.Equal(knob.Text(value), knob.Text(back));
            }
        }
    }
}
