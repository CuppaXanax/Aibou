using Aibou.GameApplication;
using Aibou.Samples.GameApplication;

var builder = GameApplicationBuilder.Create(args)
    .Configure(options =>
    {
        options.Name = "Cornflower Hop";
        options.FixedDeltaTimeSeconds = 1.0 / 60;
    });

WindowsGame.Run(builder, new Game());
