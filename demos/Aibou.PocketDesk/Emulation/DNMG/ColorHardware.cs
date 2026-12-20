namespace DNMG;

internal sealed class ColorHardware
{
    private readonly Cpu _cpu;
    private readonly byte[] _workRam = new byte[7 * 0x1000];
    private int _source;
    private int _destination;
    private int _blocks;
    private bool _hblankDma;
    private bool _blockReady;

    public byte[] VideoBank1 { get; } = new byte[0x2000];
    public byte[] Palettes { get; } = new byte[128];
    public bool VideoLocked => (_cpu.Memory[0xff41] & 3) == 3;

    public ColorHardware(Cpu cpu)
    {
        _cpu = cpu;
        byte[] io = cpu.Memory;
        var write = cpu.OnMemoryWrite;
        io[0xff4d] = 0x7e;
        io[0xff4f] = 0xfe;
        io[0xff50] = 0xff;
        io.AsSpan(0xff51, 5).Fill(0xff);
        io[0xff56] = 0x3e;
        io[0xff68] = 0xc0;
        io[0xff6a] = 0xc1;
        io[0xff6c] = 0xfe;
        io[0xff70] = 0xf8;
        Palettes.AsSpan(0, 64).Fill(0xff);

        write[0x4d] = value => io[0xff4d] = (byte)((io[0xff4d] & 0xfe) | (value & 1));
        write[0x4f] = value => io[0xff4f] = (byte)(value | 0xfe);
        write[0x51] = value => _source = (value << 8) | (_source & 0xf0);
        write[0x52] = value => _source = (_source & 0xff00) | (value & 0xf0);
        write[0x53] = value => _destination = ((value & 0x1f) << 8) | (_destination & 0xf0);
        write[0x54] = value => _destination = (_destination & 0x1f00) | (value & 0xf0);
        write[0x55] = StartTransfer;
        write[0x68] = value => io[0xff68] = (byte)(value | 0x40);
        write[0x69] = value => WritePalette(0xff69, value);
        write[0x6a] = value => io[0xff6a] = (byte)(value | 0x40);
        write[0x6b] = value => WritePalette(0xff6b, value);
        write[0x6c] = value => io[0xff6c] = (byte)(value | 0xfe);
        write[0x70] = value => io[0xff70] = (byte)(value | 0xf8);
    }

    public ref byte BankAddress(int address)
    {
        if (address >= 0xd000)
        {
            int bank = Math.Max(1, _cpu.Memory[0xff70] & 7);
            return ref _workRam[(bank - 1) * 0x1000 + address - 0xd000];
        }

        if ((_cpu.Memory[0xff4f] & 1) != 0)
        {
            return ref VideoBank1[address - 0x8000];
        }

        return ref _cpu.Memory[address];
    }

    public ref byte PaletteAddress(int address)
    {
        int offset = address == 0xff69 ? 0 : 64;
        return ref Palettes[offset + (_cpu.Memory[address - 1] & 63)];
    }

    private void WritePalette(int address, byte value)
    {
        if (!VideoLocked)
        {
            PaletteAddress(address) = value;
        }

        // The index advances even when the pixel transfer blocks a palette write.
        ref byte index = ref _cpu.Memory[address - 1];
        if ((index & 0x80) != 0)
        {
            index = (byte)(0xc0 | ((index + 1) & 63));
        }
    }

    private void StartTransfer(byte value)
    {
        if (_blocks > 0 && (value & 0x80) == 0)
        {
            _cpu.Memory[0xff55] |= 0x80;
            _blocks = 0;
            return;
        }

        _blocks = (value & 0x7f) + 1;
        _cpu.Memory[0xff55] = (byte)(_blocks - 1);
        _hblankDma = (value & 0x80) != 0;
        _blockReady = (_cpu.Memory[0xff41] & 3) == 0;
    }

    public void OnHBlank()
    {
        _blockReady = true;
    }

    public bool TransferBlock()
    {
        if (_blocks == 0 || (_hblankDma && !_blockReady && (_cpu.Memory[0xff40] & 0x80) != 0))
        {
            return false;
        }

        _blockReady = false;
        for (int i = 0; i < 16; i++)
        {
            BankAddress(0x8000 + _destination + i) = _cpu.ReadMem((ushort)(_source + i));
        }

        _source = (_source + 16) & 0xffff;
        _destination = (_destination + 16) & 0x1fff;
        _blocks--;
        _cpu.Memory[0xff55] = _blocks == 0 ? (byte)0xff : (byte)(_blocks - 1);
        return true;
    }
}
