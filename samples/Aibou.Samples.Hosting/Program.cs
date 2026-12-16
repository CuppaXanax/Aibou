using Aibou.Extensions.Hosting;
#if DEBUG
using Aibou.Development;
#endif
using Aibou.GameApplication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);
string expectedName =
    builder.Configuration["Aibou:Name"] ??
    builder.Configuration["Aibou:CommandLine:Name"] ??
    builder.Configuration["Aibou:Player:Name"] ??
    builder.Configuration["Aibou:Development:Name"] ??
    builder.Configuration["Aibou:Platform:Name"] ??
    builder.Configuration["Aibou:Game:Name"] ??
    builder.Configuration["Aibou:Engine:Name"] ??
    "Hosting sample";
builder.AddAibouGameApplication(game => game
#if DEBUG
    .ConfigureHost(host => host.AddDevelopmentHotReload())
#endif
    .AddConfigurationLayer(GameApplicationConfigLayer.Engine, options => options.Name = "Engine default")
    .AddConfigurationLayer(GameApplicationConfigLayer.Game, options => options.Name = "Hosting sample"));

using var host = builder.Build();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
await host.StartAsync(timeout.Token);
var application = host.Services.GetRequiredService<GameApplication>();
GameApplicationConfiguration options =
    host.Services.GetRequiredService<IOptions<GameApplicationConfiguration>>().Value;
while (application.Host.FrameCount == 0)
{
    await Task.Delay(1, timeout.Token);
}

if (application.Configuration.Name != expectedName || options.Name != expectedName)
{
    throw new InvalidOperationException("The application and options snapshots did not preserve configuration precedence.");
}

Console.WriteLine($"{options.Name}: frame {application.Host.FrameCount}");
await host.StopAsync(timeout.Token);
