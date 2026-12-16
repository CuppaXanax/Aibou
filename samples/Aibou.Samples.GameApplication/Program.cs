using Aibou.Core.Math;
using Aibou.GameApplication;

using var application = GameApplicationBuilder.Create(args)
    .AddConfigurationLayer(GameApplicationConfigurationLayer.Engine, options => options.Name = "Engine default")
    .AddConfigurationLayer(GameApplicationConfigurationLayer.Game, options => options.Name = "Cornflower sample")
    .Build();

Console.WriteLine($"{application.Configuration.Name}: {Color4.CornflowerBlue}");
application.RunFrames(1);
