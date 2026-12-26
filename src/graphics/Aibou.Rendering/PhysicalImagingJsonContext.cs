using System.Text.Json.Serialization;

namespace Aibou.Rendering;

[JsonSourceGenerationOptions(
    IncludeFields = true,
    WriteIndented = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PhysicalImagingProfile))]
[JsonSerializable(typeof(PhysicalImagingSettings))]
internal sealed partial class PhysicalImagingJsonContext : JsonSerializerContext
{
}
