using Aibou.GameApplication;
using JamStarter;

var builder = GameApplicationBuilder.Create(args)
    .Configure(options => options.Name = Game.Title);

using var application = LinuxGame.Create(builder, new Game());
return application.RunMain();
