using Aibou.GameTest;
using Xunit;

namespace JamStarter.GameTests;

public sealed class GamePlayTests
{
    [Fact]
    [GameTest(TimeoutTicks = 120, FixedDeltaTime = 1f / 60f, Seed = 42)]
    public void Player_JumpsIntoStar_CollectsIt()
    {
        var game = new Game();
        var context = new GameTestContext(nameof(Player_JumpsIntoStar_CollectsIt), seed: 42);
        float move = 0f;
        bool jump = false;
        context.OnTick += dt => game.Update(dt, move, jump);

        GameTestResult result = GameScenario.Create("Player jumps into a star")
            .Given("the player starts on the floor", _ =>
                Assert.Equal(0f, game.Position.Y))
            .When("the player moves below the star", testContext =>
            {
                move = 1f;
                testContext.AdvanceTicks(39);
                move = 0f;
            })
            .When("the player jumps through the star", testContext =>
            {
                jump = true;
                testContext.AdvanceTicks(1);
                jump = false;
                testContext.AdvanceTicks(17);
            })
            .Then("the star is collected and the player is airborne", _ =>
            {
                Assert.Equal(1, game.Score);
                Assert.True(game.Position.Y > 0f);
                Assert.Equal(-72f, game.StarPosition);
            })
            .Run(context);

        Assert.True(result.Passed, result.FailureMessage);
        Assert.Equal(57, result.TicksExecuted);
    }
}
