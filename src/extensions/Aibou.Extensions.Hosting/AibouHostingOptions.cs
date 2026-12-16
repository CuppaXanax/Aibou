using Aibou.GameApplication;
using System.Diagnostics.CodeAnalysis;

namespace Aibou.Extensions.Hosting;

[SuppressMessage("Performance", "CA1812", Justification = "Created by Microsoft.Extensions.Options when resolving the host configuration snapshot.")]
internal sealed class AibouHostingOptions
{
    public AibouHostingOptions() { }

    public string? Name { get; set; }
    public double? FixedDeltaTimeSeconds { get; set; }
    public double? MaxDeltaTimeSeconds { get; set; }
}
