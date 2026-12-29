using Aibou.GameTest;
using PocketDesk;
using Xunit;

namespace Aibou.PocketDesk.GameTests;

public sealed class PocketDeskSimulationTests
{
    [Fact]
    public void HeadlessGameTestTicksAdvanceTheCartridgeSimulation()
    {
        byte[] rom = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Content", "Cartridges", "MoonHaul.gb"));
        using var emulator = new Dmg(rom);
        var context = new GameTestContext("PocketDesk headless simulation");
        int frames = 0;
        context.OnTick += _ =>
        {
            emulator.Frame(0);
            frames++;
        };

        context.AdvanceTicks(8);

        Assert.Equal(8, frames);
        Assert.Contains(emulator.Pixels, pixel => pixel != 0);
        Assert.NotEmpty(emulator.Audio);
    }
}
