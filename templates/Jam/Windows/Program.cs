using Aibou.GameApplication;
using Jam;

var builder = GameApplicationBuilder.Create(args)
    .Configure(options => options.Name = Game.Title);

WindowsGame.Run(builder, new Game());
