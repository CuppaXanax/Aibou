using Aibou.Core.Math;
using Aibou.GameApplication;

using var application = GameApplicationBuilder.Create(args)
    .Configure(options => options.Name = "Cornflower sample")
    .Build();

Console.WriteLine($"{application.Configuration.Name}: {Color4.CornflowerBlue}");
application.RunFrames(1);
