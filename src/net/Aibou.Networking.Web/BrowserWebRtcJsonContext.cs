using System.Text.Json.Serialization;

namespace Aibou.Networking.Web;

[JsonSerializable(typeof(BrowserIceServerPayload[]))]
internal sealed partial class BrowserWebRtcJsonContext : JsonSerializerContext;
