using Aibou.GameApplication;
using Jam;

var builder = GameApplicationBuilder.Create(args)
    .Configure(options => options.Name = Game.Title);

using var application = LinuxGame.Create(builder, new Game());
return application.RunMain();
