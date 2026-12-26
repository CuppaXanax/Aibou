using System.Text.Json.Serialization;

namespace Aibou.Rendering.PostProcess;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PostProcessProfile))]
internal partial class PostProcessProfileJsonContext : JsonSerializerContext;
