namespace SixPence;

// One object serves as both audio processor and controller. The host calls Process from its audio thread and
// everything else from its main thread.
sealed unsafe class Plugin
{
    struct Change { public int Offset, Order, Kind; public double Value; }
    const int NoteOn = 1 << 16, NoteOff = 2 << 16, StateVersion = 1;
    readonly double[] values = Array.ConvertAll(Knob.All, k => k.Default);
    readonly Change[] changes = new Change[2048];
    int count;
    public Rig Rig { get; private set; } = new(48000);

    public double this[int id]
    {
        get => Volatile.Read(ref values[id]);
        set => Volatile.Write(ref values[id], Math.Clamp(value, 0, 1));
    }

    public void Reset(int rate)
    {
        var rig = new Rig(rate);
        this[(int)Param.Bend] = .5;
        this[(int)Param.Vibrato] = this[(int)Param.Panic] = 0;
        for (int i = 0; i < values.Length; i++)
        {
            Knob.Apply(rig, (Param)i, this[i]);
        }

        Rig = rig;
    }

    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(StateVersion);
        w.Write((int)Param.Bend);
        for (int i = 0; i < (int)Param.Bend; i++)
        {
            w.Write(this[i]);
        }

        return stream.ToArray();
    }

    public bool Load(ReadOnlySpan<byte> state)
    {
        if (state.Length < 8 || BitConverter.ToInt32(state) != StateVersion)
        {
            return false;
        }

        int stored = BitConverter.ToInt32(state[4..]);
        if (stored < 0 || stored > (state.Length - 8) / 8)
        {
            return false;
        }

        stored = Math.Min(stored, (int)Param.Bend);
        for (int i = 0; i < stored; i++)
        {
            if (!double.IsFinite(BitConverter.ToDouble(state[(8 + 8 * i)..])))
            {
                return false;
            }
        }

        for (int i = 0; i < stored; i++)
        {
            this[i] = BitConverter.ToDouble(state[(8 + 8 * i)..]);
            Knob.Apply(Rig, (Param)i, this[i]);
        }
        return true;
    }

    public void Process(ProcessData* data)
    {
        count = 0;
        if (data->InParameters != 0)
        {
            ReadParameters(data->InParameters);
        }

        if (data->InEvents != 0)
        {
            ReadNotes(data->InEvents);
        }

        changes.AsSpan(0, count).Sort(static (a, b) => a.Offset != b.Offset ? a.Offset.CompareTo(b.Offset) : a.Order.CompareTo(b.Order));

        bool audible = data->Outputs > 0 && data->Out != null && data->Out->Buffers != null && data->Out->Channels > 0;
        float* left = audible ? data->Out->Buffers[0] : null, right = audible && data->Out->Channels > 1 ? data->Out->Buffers[1] : null;
        int next = 0;
        for (int i = 0; i < data->Samples; i++)
        {
            while (next < count && changes[next].Offset <= i)
            {
                Apply(changes[next++]);
            }

            float l = Rig.Sample(out float r);
            if (left != null)
            {
                left[i] = right == null ? .5f * (l + r) : l;
            }

            if (right != null)
            {
                right[i] = r;
            }
        }
        while (next < count)
        {
            Apply(changes[next++]);
        }

        if (audible)
        {
            data->Out->Silent = 0;
        }
    }

    void Apply(in Change c)
    {
        int id = c.Kind & 0xffff;
        if ((c.Kind & NoteOn) != 0)
        {
            Rig.On(id, (float)c.Value);
        }
        else if ((c.Kind & NoteOff) != 0)
        {
            Rig.Off(id);
        }
        else
        {
            this[id] = c.Value;
            Knob.Apply(Rig, (Param)id, this[id]);
        }
    }

    void Add(int offset, int kind, double value)
    {
        // Past the limit, apply at once rather than drop, so a flood cannot leave a note hanging.
        if (count == changes.Length)
        { Apply(new() { Kind = kind, Value = value }); return; }
        changes[count] = new() { Offset = offset, Order = count, Kind = kind, Value = value };
        count++;
    }

    static nint Method(nint obj, int slot) => (*(nint**)obj)[slot];

    void ReadParameters(nint list)
    {
        int queues = ((delegate* unmanaged[Stdcall]<nint, int>)Method(list, 3))(list);
        for (int i = 0; i < queues; i++)
        {
            nint queue = ((delegate* unmanaged[Stdcall]<nint, int, nint>)Method(list, 4))(list, i);
            if (queue == 0)
            {
                continue;
            }

            uint id = ((delegate* unmanaged[Stdcall]<nint, uint>)Method(queue, 3))(queue);
            if (id >= values.Length)
            {
                continue;
            }

            int points = ((delegate* unmanaged[Stdcall]<nint, int>)Method(queue, 4))(queue);
            for (int p = 0; p < points; p++)
            {
                int offset;
                double value;
                if (((delegate* unmanaged[Stdcall]<nint, int, int*, double*, int>)Method(queue, 5))(queue, p, &offset, &value) == Vst.Ok
                    && double.IsFinite(value))
                {
                    Add(offset, (int)id, value);
                }
            }
        }
    }

    void ReadNotes(nint list)
    {
        int events = ((delegate* unmanaged[Stdcall]<nint, int>)Method(list, 3))(list);
        for (int i = 0; i < events; i++)
        {
            NoteEvent e = default;
            if (((delegate* unmanaged[Stdcall]<nint, int, NoteEvent*, int>)Method(list, 4))(list, i, &e) != Vst.Ok)
            {
                continue;
            }

            if (e.Pitch is < 0 or > 127)
            {
                continue;
            }

            if (e.Type == 0 && e.OnVelocity > 0)
            {
                Add(e.Offset, NoteOn | (int)e.Pitch, Math.Min(1, e.OnVelocity));
            }
            else if (e.Type <= 1)
            {
                Add(e.Offset, NoteOff | (int)e.Pitch, 0);
            }
        }
    }
}
