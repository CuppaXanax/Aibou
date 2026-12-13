using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

/// <summary>Represents GPU upload ticket.</summary>
public readonly record struct GpuUploadTicket(uint AssetId, string AssetKind);
