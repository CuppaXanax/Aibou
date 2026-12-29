using Aibou.GameApplication;
using Aibou.Samples.GameApplication;

var builder = GameApplicationBuilder.Create(args)
    .AddConfigurationLayer(GameApplicationConfigLayer.Engine, options => options.Name = "Engine default")
    .Configure(options =>
    {
        options.Name = "Cornflower Hop";
        options.FixedDeltaTimeSeconds = 1.0 / 60;
    });

WindowsGame.Run(builder, new Game());
