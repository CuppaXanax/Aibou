using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PluginTests
{
    private sealed class SampleService(string tag)
    {
        public string Tag { get; } = tag;
    }

    private sealed class SamplePlugin : IAibouPlugin
    {
        public string Name => "Aibou.SamplePlugin";
        public int ConfigureCalls { get; private set; }

        public void Configure(AibouHostBuilder builder)
        {
            ConfigureCalls++;
            builder.AddSingleton(new SampleService("FromPlugin"));
        }
    }

    [Fact]
    public void HostBuilder_UsePlugin_ConfiguresOnceAndExposesPluginRegistry()
    {
        var plugin = new SamplePlugin();
        using var host = AibouHostBuilder.Create()
            .UsePlugin(plugin)
            .UsePlugin(plugin) // duplicate should be ignored idempotently
            .Build();

        host.Start();
        var svc = host.Services.GetRequiredService<SampleService>();
        var plugins = host.Services.GetRequiredService<IReadOnlyList<IAibouPlugin>>();

        Assert.Equal("FromPlugin", svc.Tag);
        Assert.Equal(1, plugin.ConfigureCalls);
        Assert.Single(plugins);
        Assert.Equal("Aibou.SamplePlugin", plugins[0].Name);
    }
}
