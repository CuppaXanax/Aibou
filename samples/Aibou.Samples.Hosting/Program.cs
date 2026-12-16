using Aibou.Extensions.Hosting;
using Aibou.GameApplication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.AddAibouGameApplication(game => game
    .AddConfigurationLayer(GameApplicationConfigurationLayer.Engine, options => options.Name = "Engine default")
    .AddConfigurationLayer(GameApplicationConfigurationLayer.Game, options => options.Name = "Hosting sample"));

using var host = builder.Build();
await host.StartAsync();
var application = host.Services.GetRequiredService<GameApplication>();
Console.WriteLine($"{application.Configuration.Name}: frame {application.Host.FrameCount}");
await host.StopAsync();
