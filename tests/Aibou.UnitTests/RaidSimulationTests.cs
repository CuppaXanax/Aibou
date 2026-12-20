using Aibou.Benchmarks.GameplayGc;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class RaidSimulationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Modes_ProduceIdenticalDigestsStateAndAdapterViews_AcrossBurstsAndRespawnWave(bool scripts)
    {
        const int seed = 1337;
        const int actors = 48;
        const int entities = 192;
        const int hz = 4;
        const int burstTick = 15 * hz;
        const int waveTick = 60 * hz;
        const int totalTicks = waveTick + 20;

        RaidSimulation linq = new(RaidMode.Linq, seed, actors, entities, hz, scripts);
        RaidSimulation zlinq = new(RaidMode.ZLinq, seed, actors, entities, hz, scripts);
        RaidSimulation loop = new(RaidMode.Loop, seed, actors, entities, hz, scripts);
        long scriptBytes = 0;

        Assert.Equal(linq.StateHash(), zlinq.StateHash());
        Assert.Equal(linq.StateHash(), loop.StateHash());

        for (int tick = 0; tick < totalTicks; tick++)
        {
            ulong dLinq = linq.Step(tick);
            ulong dZLinq = zlinq.Step(tick);
            ulong dLoop = loop.Step(tick);
            scriptBytes += loop.ScriptBytes;

            Assert.Equal(dLinq, dZLinq);
            Assert.Equal(dLinq, dLoop);

            if (tick == burstTick || tick == waveTick)
            {
                ulong hLinq = linq.StateHash();
                Assert.Equal(hLinq, zlinq.StateHash());
                Assert.Equal(hLinq, loop.StateHash());
            }
        }

        ulong finalHash = linq.StateHash();
        Assert.Equal(scripts, scriptBytes > 0);
        Assert.Equal(finalHash, zlinq.StateHash());
        Assert.Equal(finalHash, loop.StateHash());

        for (int i = 0; i < actors; i++)
        {
            int hp = linq.Health(i);
            int x = linq.PositionX(i);
            int y = linq.PositionY(i);

            Assert.Equal(hp, zlinq.Health(i));
            Assert.Equal(hp, loop.Health(i));
            Assert.Equal(x, zlinq.PositionX(i));
            Assert.Equal(x, loop.PositionX(i));
            Assert.Equal(y, zlinq.PositionY(i));
            Assert.Equal(y, loop.PositionY(i));

            Assert.True(hp >= 0);
            Assert.InRange(x, 0, 32767);
            Assert.InRange(y, 0, 32767);
        }
    }

    [Fact]
    public void Modes_MatchAt60HzThroughFirstRaidBurst()
    {
        const int seed = 42;
        const int actors = 32;
        const int entities = 128;
        const int hz = 60;
        const int totalTicks = (15 * hz) + 5;

        RaidSimulation linq = new(RaidMode.Linq, seed, actors, entities, hz);
        RaidSimulation zlinq = new(RaidMode.ZLinq, seed, actors, entities, hz);
        RaidSimulation loop = new(RaidMode.Loop, seed, actors, entities, hz);

        for (int tick = 0; tick < totalTicks; tick++)
        {
            ulong dLinq = linq.Step(tick);
            Assert.Equal(dLinq, zlinq.Step(tick));
            Assert.Equal(dLinq, loop.Step(tick));
        }

        ulong finalHash = linq.StateHash();
        Assert.Equal(finalHash, zlinq.StateHash());
        Assert.Equal(finalHash, loop.StateHash());
    }

    [Fact]
    public void SeedSensitivity_DifferentSeedsDivergeAndSameSeedReproduces()
    {
        const int actors = 40;
        const int entities = 160;
        const int hz = 4;
        const int ticks = (15 * hz) + 10;

        RaidSimulation a1 = new(RaidMode.Loop, 101, actors, entities, hz);
        RaidSimulation a2 = new(RaidMode.Loop, 101, actors, entities, hz);
        RaidSimulation b = new(RaidMode.Loop, 202, actors, entities, hz);

        Assert.Equal(a1.StateHash(), a2.StateHash());
        Assert.NotEqual(a1.StateHash(), b.StateHash());

        ulong digestA1 = 0;
        ulong digestA2 = 0;
        ulong digestB = 0;
        for (int tick = 0; tick < ticks; tick++)
        {
            digestA1 = a1.Step(tick);
            digestA2 = a2.Step(tick);
            digestB = b.Step(tick);
        }

        Assert.Equal(digestA1, digestA2);
        Assert.Equal(a1.StateHash(), a2.StateHash());
        Assert.NotEqual(digestA1, digestB);
        Assert.NotEqual(a1.StateHash(), b.StateHash());
    }

    [Fact]
    public void BoundsAndMinimalConfiguration_AreValidatedAndEquivalent()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaidSimulation((RaidMode)99, 1, 8, 16, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaidSimulation(RaidMode.Loop, 1, 0, 16, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaidSimulation(RaidMode.Loop, 1, 8, -1, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaidSimulation(RaidMode.Loop, 1, 8, 16, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => new RaidSimulation(RaidMode.Loop, 7, 1, 0, 1));
        RaidSimulation linq = new(RaidMode.Linq, 7, 1, 16, 1);
        RaidSimulation zlinq = new(RaidMode.ZLinq, 7, 1, 16, 1);
        RaidSimulation loop = new(RaidMode.Loop, 7, 1, 16, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => loop.Step(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.Health(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.Health(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.PositionX(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.PositionX(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.PositionY(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => loop.PositionY(1));

        for (int tick = 0; tick <= 65; tick++)
        {
            ulong d = linq.Step(tick);
            Assert.Equal(d, zlinq.Step(tick));
            Assert.Equal(d, loop.Step(tick));
        }

        Assert.Equal(linq.StateHash(), zlinq.StateHash());
        Assert.Equal(linq.StateHash(), loop.StateHash());
    }

    [Fact]
    public void LoopCombatLogDoesNotBoxTiedEventKinds()
    {
        var raid = new RaidSimulation(RaidMode.Loop, 42, 256, 2560, 60);
        for (int i = 0; i < 120; i++)
        {
            raid.Step(i);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 120; i < 240; i++)
        {
            raid.Step(i);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
