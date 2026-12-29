using System.Text;
using Aibou.Core.Hosting;
using Aibou.Drawing.Software;
using Aibou.Surfaces;
using DNMG;
using PocketDesk;
using Xunit;

namespace Aibou.PocketDesk.UnitTests;

public sealed class PocketDeskCartridgeTests
{
    [Theory]
    [InlineData(0x0f)]
    [InlineData(0x10)]
    public void Import_AcceptsMbc3RealTimeClockCartridges(byte mapper)
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var importer = new GameBoyCartridgeImporter(host.Services.GetRequiredService<IDrawingSurfaceFactory>());

        Cartridge cartridge = importer.Import(CreateRom(mapper));

        Assert.Equal("RTC TEST", cartridge.Title);
        Assert.Equal(mapper, cartridge.Type);
    }

    [Fact]
    public void Mbc3Rtc_AdvancesAndLatchesSecondsAndMinutes()
    {
        byte[] rom = CreateRom(0x10);
        byte[] program =
        [
            0x3e, 0x0a, 0xea, 0x00, 0x00,
            0x3e, 0x08, 0xea, 0x00, 0x40,
            0x3e, 0x3a, 0xea, 0x00, 0xa0,
            0x3e, 0x00, 0xea, 0x00, 0x60,
            0x3e, 0x01, 0xea, 0x00, 0x60,
            0x3e, 0x09, 0xea, 0x00, 0x40,
            0x3e, 0x00, 0xea, 0x00, 0x60,
            0x3e, 0x01, 0xea, 0x00, 0x60
        ];
        program.CopyTo(rom, 0x100);
        var cpu = new Cpu(rom);
        for (int i = 0; i < 6; i++)
        {
            cpu.ExecuteSingleStep();
        }

        cpu.TickRtc(2 * 4_194_304);
        for (int i = 0; i < 4; i++)
        {
            cpu.ExecuteSingleStep();
        }

        Assert.Equal(0, cpu.ReadMem(0xa000));

        for (int i = 0; i < 6; i++)
        {
            cpu.ExecuteSingleStep();
        }

        Assert.Equal(1, cpu.ReadMem(0xa000));
    }

    private static byte[] CreateRom(byte mapper)
    {
        var rom = new byte[32 * 1024];
        Encoding.ASCII.GetBytes("RTC TEST").CopyTo(rom, 0x134);
        rom[0x147] = mapper;
        rom[0x148] = 0;
        rom[0x149] = 0;
        byte checksum = 0;
        for (int i = 0x134; i <= 0x14c; i++)
        {
            checksum = unchecked((byte)(checksum - rom[i] - 1));
        }
        rom[0x14d] = checksum;
        return rom;
    }
}
