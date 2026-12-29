using DNMG;

namespace PocketDesk;

internal sealed class Dmg : IDisposable
{
    private const int DotsPerFrame = 456 * 154;
    private readonly Cpu cpu;
    private readonly Ppu ppu;
    private readonly Apu apu;
    private readonly DNMG.Timer timer;
    private readonly Input input;
    private int pendingDots;
    private int dotsPerCycle;

    public byte[] Pixels { get; } = new byte[Ppu.ScreenWidth * Ppu.ScreenHeight];

    /// <summary>Native BGR555 pixels (red in bits 0–4), or null for DMG cartridges.</summary>
    public ushort[]? ColorPixels => ppu.ColorFrameBuffer;

    public float[] Audio { get; private set; } = [];

    public Dmg(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length < 0x8000 || rom.Length % 0x4000 != 0)
        {
            throw new ArgumentException("Expected complete 16 KiB Game Boy ROM banks.", nameof(rom));
        }

        cpu = new Cpu(rom);
        timer = new DNMG.Timer(cpu);
        input = new Input(cpu);
        ppu = new Ppu(cpu);
        apu = new Apu(cpu);
        cpu.Memory[0xff47] = 0xfc;
    }

    public void Frame(byte buttons)
    {
        input.PressedButtons = (Input.JoypadButtons)buttons;
        // Split peripheral time at frame boundaries even when an instruction straddles one.
        for (int remaining = DotsPerFrame; remaining > 0;)
        {
            if (pendingDots == 0)
            {
                dotsPerCycle = cpu.DoubleSpeed ? 2 : 4;
                pendingDots = cpu.ExecuteSingleStep() * dotsPerCycle;
            }

            int dots = Math.Min(remaining, pendingDots);
            // A frame can end halfway through a normal-speed cycle after switching back.
            int cycles = dots == pendingDots ? (dots + dotsPerCycle - 1) / dotsPerCycle : dots / dotsPerCycle;
            pendingDots -= dots;
            cpu.TickRtc(dots);
            timer.ExecuteSingleStep(cycles);
            ppu.ExecuteSingleStep(dots);
            apu.ExecuteSingleStep(dots);
            remaining -= dots;
        }

        if ((cpu.Memory[0xff40] & 0x80) == 0)
        {
            Array.Clear(Pixels);
            if (ColorPixels is not null)
            {
                Array.Fill(ColorPixels, (ushort)0x7fff);
            }
        }
        else
        {
            Buffer.BlockCopy(ppu.FrameBuffer, 0, Pixels, 0, Pixels.Length);
        }

        Audio = apu.TakeSamples();
    }

    public void Dispose() { }
}
