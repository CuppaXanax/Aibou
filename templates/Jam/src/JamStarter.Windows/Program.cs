using Aibou.GameApplication;
using JamStarter;

var builder = GameApplicationBuilder.Create(args)
    .Configure(options => options.Name = Game.Title);

using var application = WindowsGame.Create(builder, new Game());
return application.RunMain();
