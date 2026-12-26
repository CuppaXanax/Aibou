using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Text;
using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>A detached snapshot of a completed render-graph frame and its inspection data.</summary>
public sealed class RenderGraphCapture
{
    internal RenderGraphCapture(
        string backendName,
        ulong frameIndex,
        DateTimeOffset capturedAtUtc,
        double frameCpuMilliseconds,
        double frameGpuMilliseconds,
        double cpuWarningThresholdMs,
        double gpuWarningThresholdMs,
        RenderGraphCost cost,
        RenderGraphTransientMemory transientMemory,
        RenderGraphPassCapture[] passes,
        RenderGraphResourceCapture[] resources,
        RenderGraphUsageCapture[] usages,
        RenderGraphCopyCapture[] copies)
    {
        BackendName = backendName;
        FrameIndex = frameIndex;
        CapturedAtUtc = capturedAtUtc;
        FrameCpuMilliseconds = frameCpuMilliseconds;
        FrameGpuMilliseconds = frameGpuMilliseconds;
        CpuWarningThresholdMs = cpuWarningThresholdMs;
        GpuWarningThresholdMs = gpuWarningThresholdMs;
        Cost = cost;
        TransientMemory = transientMemory;
        Passes = Array.AsReadOnly(passes);
        Resources = Array.AsReadOnly(resources);
        Usages = Array.AsReadOnly(usages);
        Copies = Array.AsReadOnly(copies);
        Diagnostics = Array.AsReadOnly(Analyze());
    }
    /// <summary>Gets the backend that produced the capture.</summary>
    public string BackendName { get; }
    /// <summary>Gets the captured device frame index.</summary>
    public ulong FrameIndex { get; }
    /// <summary>Gets when the detached snapshot was created.</summary>
    public DateTimeOffset CapturedAtUtc { get; }
    /// <summary>Gets CPU frame duration for this capture.</summary>
    public double FrameCpuMilliseconds { get; }
    /// <summary>Gets the most recently completed GPU frame duration, which can lag the captured CPU frame.</summary>
    public double FrameGpuMilliseconds { get; }
    /// <summary>Gets the configured per-pass CPU warning threshold.</summary>
    public double CpuWarningThresholdMs { get; }
    /// <summary>Gets the configured per-pass GPU warning threshold.</summary>
    public double GpuWarningThresholdMs { get; }
    /// <summary>Gets pass/resource/copy/barrier counts from the captured frame.</summary>
    public RenderGraphCost Cost { get; }
    /// <summary>Gets transient-memory estimates from the captured frame.</summary>
    public RenderGraphTransientMemory TransientMemory { get; }
    /// <summary>Gets pass executions, including repeated executions for individual screen views.</summary>
    public ReadOnlyCollection<RenderGraphPassCapture> Passes { get; }
    /// <summary>Gets graph textures declared or imported during the captured frame.</summary>
    public ReadOnlyCollection<RenderGraphResourceCapture> Resources { get; }
    /// <summary>Gets pass-to-resource state usages recorded during the captured frame.</summary>
    public ReadOnlyCollection<RenderGraphUsageCapture> Usages { get; }
    /// <summary>Gets texture copies recorded during the captured frame.</summary>
    public ReadOnlyCollection<RenderGraphCopyCapture> Copies { get; }
    /// <summary>Gets actionable timing and resource diagnostics for the capture.</summary>
    public ReadOnlyCollection<RenderGraphDiagnostic> Diagnostics { get; }

    /// <summary>Builds a self-contained, accessible HTML report with timing charts, resource lifetimes, and diagnostics.</summary>
    public string ToHtml()
    {
        var html = new StringBuilder(16_384);
        html.Append("""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Render graph capture</title>
            <style>
            :root{color-scheme:light dark;font:16px/1.5 system-ui,sans-serif;--border:#8993a4;--panel:#f2f5fa;--ink:#172234;--muted:#43536a;--link:#075db8;--cpu:#1459a6;--gpu:#6b348f;--warn:#9a3600}
            @media(prefers-color-scheme:dark){:root{--panel:#202a39;--ink:#eef3fc;--muted:#c1cada;--link:#8bc0ff;--cpu:#78b2ff;--gpu:#d7a5ff;--warn:#ffae7d}.bar-title{fill:#111}}
            *{box-sizing:border-box}body{margin:0 auto;padding:1.25rem;max-width:1200px;color:var(--ink)}
            h1,h2{line-height:1.2}h2{margin-top:2rem}a{color:var(--link)}.summary{display:flex;flex-wrap:wrap;gap:.65rem}
            .metric{background:var(--panel);border:1px solid var(--border);border-radius:.4rem;padding:.55rem .8rem}
            .metric strong{display:block;font-size:1.1rem}.muted{color:var(--muted)}.scroll{overflow-x:auto}
            table{border-collapse:collapse;width:100%;margin:.6rem 0 1rem}caption{text-align:left;font-weight:700;padding:.4rem 0}
            th,td{border:1px solid var(--border);padding:.45rem .55rem;text-align:left;vertical-align:top}
            th{background:var(--panel)}td.num{text-align:right;font-variant-numeric:tabular-nums}
            .diagnostic{border-left:.3rem solid var(--warn);padding:.5rem .8rem;margin:.6rem 0;background:var(--panel)}
            .diagnostic h3{margin:.1rem 0}.badge{font-weight:700}.chart{width:100%;height:auto;min-width:520px}
            .cpu{fill:var(--cpu)}.gpu{fill:var(--gpu)}.axis{stroke:var(--border);stroke-width:1}
            .resource-bar{fill:var(--cpu)}.resource-bar.aliased{fill:var(--gpu)}
            .label{fill:var(--ink);font:13px system-ui,sans-serif}.bar-title{fill:#fff;font:12px system-ui,sans-serif}
            code{overflow-wrap:anywhere}svg text{user-select:text}
            </style>
            </head>
            <body>
            <main>
            <h1>Render graph capture</h1>
            """);
        html.Append("<p>Backend <strong>").Append(E(BackendName)).Append("</strong>; frame ")
            .Append(FrameIndex.ToString(CultureInfo.InvariantCulture)).Append("; captured ")
            .Append(E(CapturedAtUtc.ToString("O", CultureInfo.InvariantCulture))).Append(".</p>");

        html.Append("<section aria-labelledby=\"summary-heading\"><h2 id=\"summary-heading\">Frame summary</h2><div class=\"summary\">");
        Metric(html, "CPU frame", Ms(FrameCpuMilliseconds));
        Metric(html, "GPU frame", Ms(FrameGpuMilliseconds), "latest completed frame");
        Metric(html, "Passes / barriers", $"{Cost.Passes} / {Cost.Barriers}");
        Metric(html, "Resources / usages / copies", $"{Cost.Resources} / {Cost.Usages} / {Cost.Copies}");
        Metric(html, "Transient memory", $"{Bytes(TransientMemory.PhysicalBytes)} physical · {Bytes(TransientMemory.LogicalBytes)} logical");
        Metric(html, "Peak live / saved", $"{Bytes(TransientMemory.PeakLiveBytes)} / {Bytes(TransientMemory.SavedBytes)}");
        html.Append("</div><p class=\"muted\">GPU frame and pass timings are read from the most recently completed GPU frame and may lag the CPU capture.</p></section>");

        AppendTimeline(html, "CPU recording timeline", useGpu: false);
        AppendTimeline(html, "GPU execution timeline", useGpu: true);
        AppendResourceTimeline(html);

        html.Append("""
            <section aria-labelledby="passes-heading"><h2 id="passes-heading">Pass executions</h2><div class="scroll">
            <table><caption>CPU timings describe this frame. GPU timings describe the latest completed GPU frame.</caption>
            <thead><tr><th scope="col">Pass</th><th scope="col">View</th><th scope="col">Stage</th><th scope="col">Queue</th>
            <th scope="col">CPU start (ms)</th><th scope="col">CPU (ms)</th><th scope="col">GPU start (ms)</th><th scope="col">GPU (ms)</th>
            </tr></thead><tbody>
            """);
        foreach (RenderGraphPassCapture pass in Passes)
        {
            html.Append("<tr><th scope=\"row\">").Append(E(pass.Name)).Append("</th><td>")
                .Append(pass.ViewIndex.ToString(CultureInfo.InvariantCulture)).Append("</td><td>")
                .Append(E(pass.Stage.ToString())).Append("</td><td>").Append(E(pass.Queue.ToString()))
                .Append("</td><td class=\"num\">").Append(N(pass.CpuStartMs)).Append("</td><td class=\"num\">")
                .Append(N(pass.CpuDurationMs)).Append("</td><td class=\"num\">")
                .Append(pass.HasGpuTiming ? N(pass.GpuStartMs) : "—")
                .Append("</td><td class=\"num\">")
                .Append(pass.HasGpuTiming ? N(pass.GpuDurationMs) : "—").Append("</td></tr>");
        }
        html.Append("</tbody></table></div></section>");

        html.Append("""
            <section aria-labelledby="resources-heading"><h2 id="resources-heading">Resource lifetimes</h2><div class="scroll">
            <table><caption>Estimated texture allocations; memory sizes are estimates, not driver-reported residency.</caption>
            <thead><tr><th scope="col">Resource</th><th scope="col">View</th><th scope="col">Texture</th><th scope="col">Lifetime (pass index)</th>
            <th scope="col">Estimated bytes</th><th scope="col">Allocation</th></tr></thead><tbody>
            """);
        foreach (RenderGraphResourceCapture resource in Resources)
        {
            string lifetime = resource.FirstPass < 0
                ? "unused"
                : $"{resource.FirstPass}–{resource.LastPass}";
            string allocation = resource.IsExternal ? "external"
                : resource.IsHistory ? $"history · #{resource.PhysicalAllocationId}"
                : $"{(resource.IsAliased ? "aliased" : "transient")} · #{resource.PhysicalAllocationId}";
            RhiTextureDesc desc = resource.Description;
            html.Append("<tr><th scope=\"row\">").Append(E(resource.Name)).Append("</th><td>")
                .Append(resource.ViewIndex.ToString(CultureInfo.InvariantCulture)).Append("</td><td>")
                .Append(desc.Width.ToString(CultureInfo.InvariantCulture)).Append(" × ")
                .Append(desc.Height.ToString(CultureInfo.InvariantCulture)).Append(" · ")
                .Append(E(desc.Format.ToString())).Append(" · ").Append(E(desc.Usage.ToString()))
                .Append("</td><td>").Append(E(lifetime)).Append("</td><td class=\"num\">")
                .Append(E(Bytes(resource.EstimatedBytes))).Append("</td><td>").Append(E(allocation))
                .Append("</td></tr>");
        }
        html.Append("</tbody></table></div></section>");

        html.Append("""
            <section aria-labelledby="usages-heading"><h2 id="usages-heading">Pass/resource edges</h2><div class="scroll">
            <table><caption>Declared resource states and texture copies.</caption><thead>
            <tr><th scope="col">Operation</th><th scope="col">Pass</th><th scope="col">View</th><th scope="col">Resource / state</th></tr>
            </thead><tbody>
            """);
        foreach (RenderGraphUsageCapture usage in Usages)
        {
            html.Append("<tr><td>Use</td><th scope=\"row\">").Append(E(usage.PassName)).Append("</th><td>")
                .Append(usage.ViewIndex.ToString(CultureInfo.InvariantCulture)).Append("</td><td>")
                .Append(E(usage.ResourceName)).Append(" · ").Append(E(usage.State.ToString())).Append("</td></tr>");
        }
        foreach (RenderGraphCopyCapture copy in Copies)
        {
            html.Append("<tr><td>Copy</td><th scope=\"row\">").Append(E(copy.PassName)).Append("</th><td>")
                .Append(copy.ViewIndex.ToString(CultureInfo.InvariantCulture)).Append("</td><td>")
                .Append(E(copy.SourceName)).Append(" → ").Append(E(copy.DestinationName)).Append("</td></tr>");
        }
        html.Append("</tbody></table></div></section>");

        html.Append("<section aria-labelledby=\"diagnostics-heading\"><h2 id=\"diagnostics-heading\">Diagnostics</h2>");
        if (Diagnostics.Count == 0)
        {
            html.Append("<p>No configured warning thresholds were exceeded and no unused transient textures were found.</p>");
        }
        else
        {
            foreach (RenderGraphDiagnostic diagnostic in Diagnostics)
            {
                html.Append("<article class=\"diagnostic\"><h3><span class=\"badge\">")
                    .Append(E(diagnostic.Severity.ToString())).Append(" · ")
                    .Append(E(diagnostic.Code)).Append("</span>: ").Append(E(diagnostic.Message))
                    .Append("</h3><p><strong>Next step:</strong> ")
                    .Append(E(diagnostic.Recommendation)).Append("</p></article>");
            }
        }
        html.Append("""
            </section>
            </main>
            </body>
            </html>
            """);
        return html.ToString();
    }

    /// <summary>Writes the standalone HTML report to <paramref name="path"/>.</summary>
    public void WriteHtml(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, ToHtml(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private RenderGraphDiagnostic[] Analyze()
    {
        var diagnostics = new List<RenderGraphDiagnostic>();
        foreach (RenderGraphResourceCapture resource in Resources)
        {
            if (!resource.IsExternal && !resource.IsHistory && resource.FirstPass < 0)
            {
                diagnostics.Add(new RenderGraphDiagnostic(
                    "RG001",
                    RenderGraphDiagnosticSeverity.Warning,
                    $"Transient texture '{resource.Name}' is never used by a pass.",
                    "Remove the declaration or connect the texture to a pass; unused transients waste graph setup and memory."));
            }
        }

        foreach (RenderGraphPassCapture pass in Passes)
        {
            if (pass.CpuDurationMs > CpuWarningThresholdMs)
            {
                diagnostics.Add(new RenderGraphDiagnostic(
                    "RG002",
                    RenderGraphDiagnosticSeverity.Warning,
                    $"Pass '{pass.Name}' CPU recording took {Ms(pass.CpuDurationMs)} (budget {Ms(CpuWarningThresholdMs)}).",
                    "Inspect CPU work and allocations in this pass; move independent command recording to an opted-in parallel pass where safe.",
                    pass.Name));
            }
            if (pass.HasGpuTiming && pass.GpuDurationMs > GpuWarningThresholdMs)
            {
                diagnostics.Add(new RenderGraphDiagnostic(
                    "RG003",
                    RenderGraphDiagnosticSeverity.Warning,
                    $"Pass '{pass.Name}' GPU execution took {Ms(pass.GpuDurationMs)} (budget {Ms(GpuWarningThresholdMs)}).",
                    "Inspect the pass's resolution, shader cost, overdraw, and resource bandwidth before changing its quality settings.",
                    pass.Name));
            }
        }

        if (Passes.Count > 0 && !Passes.Any(static pass => pass.HasGpuTiming))
        {
            diagnostics.Add(new RenderGraphDiagnostic(
                "RG004",
                RenderGraphDiagnosticSeverity.Info,
                "No GPU pass timestamps are available in this capture.",
                "GPU query data can lag; capture after additional submitted frames and confirm the active backend supports pass timestamps."));
        }

        if (TransientMemory.SavedBytes > 0)
        {
            diagnostics.Add(new RenderGraphDiagnostic(
                "RG005",
                RenderGraphDiagnosticSeverity.Info,
                $"Transient texture aliasing reuses {Bytes(TransientMemory.SavedBytes)}.",
                "Review the lifetime table when changing dependencies to preserve non-overlapping transient lifetimes."));
        }
        return diagnostics.ToArray();
    }

    private void AppendTimeline(StringBuilder html, string heading, bool useGpu)
    {
        RenderGraphPassCapture[] visible = Passes
            .Where(pass => useGpu ? pass.HasGpuTiming : pass.CpuDurationMs >= 0)
            .ToArray();
        html.Append("<section aria-labelledby=\"").Append(useGpu ? "gpu-timeline" : "cpu-timeline")
            .Append("\"><h2 id=\"").Append(useGpu ? "gpu-timeline" : "cpu-timeline").Append("\">")
            .Append(E(heading)).Append("</h2>");
        if (visible.Length == 0)
        {
            html.Append("<p class=\"muted\">No GPU scope timestamps are available yet.</p></section>");
            return;
        }

        double total = 1;
        foreach (RenderGraphPassCapture pass in visible)
        {
            double end = (useGpu ? pass.GpuStartMs + pass.GpuDurationMs : pass.CpuStartMs + pass.CpuDurationMs);
            total = Math.Max(total, end);
        }
        const double labelWidth = 220;
        const double chartWidth = 880;
        const double rowHeight = 30;
        double scale = chartWidth / total;
        int width = (int)(labelWidth + chartWidth + 12);
        int height = Math.Max(54, (int)(visible.Length * rowHeight + 36));
        html.Append("<svg class=\"chart\" role=\"img\" aria-label=\"")
            .Append(E($"{heading}, with each pass shown as a time bar."))
            .Append("\" viewBox=\"0 0 ").Append(width.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(height.ToString(CultureInfo.InvariantCulture)).Append("\" xmlns=\"http://www.w3.org/2000/svg\">")
            .Append("<line class=\"axis\" x1=\"").Append(N(labelWidth)).Append("\" y1=\"22\" x2=\"")
            .Append(N(labelWidth + chartWidth)).Append("\" y2=\"22\"/><text class=\"label\" x=\"")
            .Append(N(labelWidth)).Append("\" y=\"14\">0 ms</text><text class=\"label\" x=\"")
            .Append(N(labelWidth + chartWidth - 52)).Append("\" y=\"14\">")
            .Append(E(Ms(total))).Append("</text>");
        for (int i = 0; i < visible.Length; i++)
        {
            RenderGraphPassCapture pass = visible[i];
            double start = useGpu ? pass.GpuStartMs : pass.CpuStartMs;
            double duration = useGpu ? pass.GpuDurationMs : pass.CpuDurationMs;
            double x = labelWidth + Math.Clamp(start, 0, total) * scale;
            double barWidth = Math.Max(.8, Math.Clamp(duration, 0, total) * scale);
            double y = 31 + i * rowHeight;
            string cssClass = useGpu ? "gpu" : "cpu";
            html.Append("<text class=\"label\" x=\"4\" y=\"").Append(N(y + 13)).Append("\">")
                .Append(E(pass.Name)).Append("</text><rect class=\"").Append(cssClass).Append("\" x=\"")
                .Append(N(x)).Append("\" y=\"").Append(N(y)).Append("\" width=\"").Append(N(barWidth))
                .Append("\" height=\"18\" rx=\"3\"><title>").Append(E($"{pass.Name} ({pass.Queue}): {Ms(duration)}"))
                .Append("</title></rect>");
            if (barWidth > 38)
            {
                html.Append("<text class=\"bar-title\" x=\"").Append(N(x + 4)).Append("\" y=\"")
                    .Append(N(y + 13)).Append("\">").Append(E(Ms(duration))).Append("</text>");
            }
        }
        html.Append("</svg><p class=\"muted\">Horizontal position and bar width use milliseconds relative to the ")
            .Append(useGpu ? "completed GPU frame." : "current frame start.")
            .Append("</p></section>");
    }

    private void AppendResourceTimeline(StringBuilder html)
    {
        RenderGraphResourceCapture[] visible = Resources
            .Where(static resource => resource.FirstPass >= 0 && resource.LastPass >= resource.FirstPass)
            .ToArray();
        html.Append("<section aria-labelledby=\"resource-timeline\"><h2 id=\"resource-timeline\">Resource lifetime timeline</h2>");
        if (visible.Length == 0)
        {
            html.Append("<p class=\"muted\">No resources with pass lifetimes are available.</p></section>");
            return;
        }

        int passCount = visible.Max(static resource => resource.LastPass) + 1;
        const double labelWidth = 220;
        const double chartWidth = 880;
        const double rowHeight = 30;
        double scale = chartWidth / Math.Max(passCount, 1);
        int width = (int)(labelWidth + chartWidth + 12);
        int height = Math.Max(54, (int)(visible.Length * rowHeight + 36));
        html.Append("<svg class=\"chart\" role=\"img\" aria-label=\"")
            .Append(E("Resource lifetime chart. Each bar covers its first through last using pass, inclusively."))
            .Append("\" viewBox=\"0 0 ").Append(width.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(height.ToString(CultureInfo.InvariantCulture)).Append("\" xmlns=\"http://www.w3.org/2000/svg\">")
            .Append("<line class=\"axis\" x1=\"").Append(N(labelWidth)).Append("\" y1=\"22\" x2=\"")
            .Append(N(labelWidth + chartWidth)).Append("\" y2=\"22\"/><text class=\"label\" x=\"")
            .Append(N(labelWidth)).Append("\" y=\"14\">pass 0</text><text class=\"label\" x=\"")
            .Append(N(labelWidth + chartWidth - 72)).Append("\" y=\"14\">pass ")
            .Append((passCount - 1).ToString(CultureInfo.InvariantCulture)).Append("</text>");
        for (int i = 0; i < visible.Length; i++)
        {
            RenderGraphResourceCapture resource = visible[i];
            double x = labelWidth + resource.FirstPass * scale;
            double barWidth = Math.Max(1, (resource.LastPass - resource.FirstPass + 1) * scale);
            double y = 31 + i * rowHeight;
            html.Append("<text class=\"label\" x=\"4\" y=\"").Append(N(y + 13)).Append("\">")
                .Append(E(resource.Name)).Append("</text><rect class=\"resource-bar")
                .Append(resource.IsAliased ? " aliased" : "").Append("\" x=\"").Append(N(x))
                .Append("\" y=\"").Append(N(y)).Append("\" width=\"").Append(N(barWidth))
                .Append("\" height=\"18\" rx=\"3\"><title>")
                .Append(E($"{resource.Name}: pass {resource.FirstPass}–{resource.LastPass}" +
                    (resource.IsAliased ? ", aliased allocation" : ", distinct allocation")))
                .Append("</title></rect>");
        }
        html.Append("</svg><p class=\"muted\">Bars cover inclusive pass indexes; purple bars share a transient allocation.")
            .Append("</p></section>");
    }

    private static void Metric(StringBuilder html, string label, string value, string? note = null)
    {
        html.Append("<div class=\"metric\"><span>").Append(E(label)).Append("</span><strong>")
            .Append(E(value)).Append("</strong>");
        if (note is not null)
        {
            html.Append("<span class=\"muted\">").Append(E(note)).Append("</span>");
        }
        html.Append("</div>");
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
    private static string N(double value) => value.ToString("F3", CultureInfo.InvariantCulture);
    private static string Ms(double value) => $"{N(value)} ms";
    private static string Bytes(ulong value) => value switch
    {
        >= 1_073_741_824 => $"{value / 1_073_741_824d:F2} GiB",
        >= 1_048_576 => $"{value / 1_048_576d:F2} MiB",
        >= 1_024 => $"{value / 1_024d:F2} KiB",
        _ => $"{value} B"
    };
}
