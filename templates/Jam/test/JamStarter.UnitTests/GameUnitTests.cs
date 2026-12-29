using Xunit;

namespace JamStarter.UnitTests;

public sealed class GameUnitTests
{
    [Fact]
    public void Update_MovesPlayerAndClampsToStageEdges()
    {
        var game = new Game();

        game.Update(1f, 1f, jump: false);
        Assert.Equal(112f, game.Position.X);

        game.Update(1f, 1f, jump: false);
        Assert.Equal(124f, game.Position.X);
    }

    [Fact]
    public void Update_JumpRaisesPlayerAboveFloor()
    {
        var game = new Game();

        game.Update(1f / 60f, move: 0f, jump: true);

        Assert.True(game.Position.Y > 0f);
    }
}
