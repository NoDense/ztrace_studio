using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// HTML statistics report built from the current trace model. The report is
/// an internal approximation of Tracealyzer's statistics report: trace
/// summary, per-actor execution/response/fragmentation/period statistics,
/// stack high-water values, recorder warnings and bookmarks.
/// </summary>
public static class StatisticsReport
{
    public static string BuildHtml(DemoTrace trace,
        IEnumerable<TraceBookmark> bookmarks)
    {
        if (trace == null)
        {
            return "<!doctype html><html><body>No trace loaded.</body></html>";
        }

        var sb = new StringBuilder(16 * 1024);
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\">");
        sb.Append("<title>").Append(E(trace.Name))
          .Append(" - Statistics Report</title>");
        sb.Append("<style>");
        sb.Append(Css);
        sb.Append("</style></head><body>");
        sb.Append("<h1>Statistics Report</h1>");
        sb.Append("<div class=\"muted\">").Append(E(trace.Name))
          .Append(" &middot; generated ")
          .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",
              CultureInfo.InvariantCulture))
          .Append("</div>");

        double span = Math.Max(0, trace.End - trace.Start);
        List<TraceBookmark> bookmarkList = bookmarks == null
            ? new List<TraceBookmark>()
            : bookmarks.Where(b => b != null).OrderBy(b => b.Time).ToList();
        int instanceCount = trace.Actors.Sum(a =>
            TraceInstanceQueries.ForActor(a).Count);

        sb.Append("<h2>Trace Summary</h2><table class=\"summary\">");
        SummaryRow(sb, "Source", string.IsNullOrEmpty(trace.SourcePath)
            ? trace.Name : trace.SourcePath);
        string sessionDescription = SessionDescriptionStore.Load(
            SessionDescriptionStore.KeyFor(trace));
        if (!string.IsNullOrWhiteSpace(sessionDescription))
        {
            SummaryRow(sb, "Session description", sessionDescription);
        }
        SummaryRow(sb, "Platform", trace.PlatformVersion);
        SummaryRow(sb, "PSF version",
            "0x" + trace.PsfVersion.ToString("X2",
                CultureInfo.InvariantCulture));
        SummaryRow(sb, "Word width", trace.WordWidth.ToString(
            CultureInfo.InvariantCulture) + " bytes");
        SummaryRow(sb, "Trace start", TraceFormat.Clock(trace.Start));
        SummaryRow(sb, "Trace end", TraceFormat.Clock(trace.End));
        SummaryRow(sb, "Duration", TraceFormat.MeasureDuration(span));
        SummaryRow(sb, "Records", trace.RecordCount.ToString("N0",
            CultureInfo.InvariantCulture));
        SummaryRow(sb, "Events", (trace.Log.Count > 0
                ? trace.Log.Count
                : trace.Events.Count).ToString("N0",
                CultureInfo.InvariantCulture));
        SummaryRow(sb, "Canvas labels", trace.Events.Count.ToString("N0",
            CultureInfo.InvariantCulture));
        SummaryRow(sb, "Actors", trace.Actors.Count.ToString(
            CultureInfo.InvariantCulture));
        SummaryRow(sb, "Instances", instanceCount.ToString("N0",
            CultureInfo.InvariantCulture));
        SummaryRow(sb, "Context switches",
            trace.ContextSwitches.Count.ToString("N0",
                CultureInfo.InvariantCulture));
        SummaryRow(sb, "Warnings",
            trace.Warnings.Count.ToString("N0",
                CultureInfo.InvariantCulture));
        SummaryRow(sb, "Bookmarks",
            bookmarkList.Count.ToString("N0",
                CultureInfo.InvariantCulture));
        SummaryRow(sb, "Timestamp frequency",
            trace.TimestampFrequency > 0
                ? trace.TimestampFrequency.ToString("N0",
                      CultureInfo.InvariantCulture) + " Hz"
                : "-");
        SummaryRow(sb, "Tick", TraceFormat.Span(trace.TickSeconds));
        sb.Append("</table>");

        sb.Append("<h2>Actor Statistics</h2>");
        sb.Append("<table><thead><tr>");
        foreach (string header in new[]
                 {
                     "Actor", "Type", "Prio", "Instances", "Fragments",
                     "Execution total", "Execution avg", "Execution max",
                     "Response avg", "Response max", "Fragmentation avg",
                     "Period avg", "Separation avg", "CPU usage",
                     "Stack", "Min free",
                 })
        {
            sb.Append("<th>").Append(header).Append("</th>");
        }
        sb.Append("</tr></thead><tbody>");

        foreach (TraceActor actor in trace.Actors)
        {
            List<TraceInstance> instances =
                TraceInstanceQueries.ForActor(actor);
            TraceInstanceQueries.ExecutionStats(instances,
                out double execMin, out double execAvg,
                out double execMax);
            TraceInstanceQueries.ResponseStats(instances,
                out double respMin, out double respAvg,
                out double respMax);
            TraceInstanceQueries.FragmentationStats(instances,
                out int fragMin, out double fragAvg, out int fragMax);
            double executionTotal = instances.Sum(i => i.Execution);
            double cpu = span > 0 ? 100.0 * executionTotal / span : 0;
            double periodSum = 0;
            double separationSum = 0;
            int periodCount = 0;
            for (int i = 1; i < instances.Count; i++)
            {
                periodSum += instances[i].Start - instances[i - 1].Start;
                separationSum += instances[i].Start -
                                 instances[i - 1].End;
                periodCount++;
            }

            sb.Append("<tr>");
            Cell(sb, actor.Name);
            Cell(sb, actor.IsIsr ? "Interrupt" : "Task");
            NumCell(sb, actor.Priority.ToString(
                CultureInfo.InvariantCulture));
            NumCell(sb, instances.Count.ToString(
                CultureInfo.InvariantCulture));
            NumCell(sb, actor.Fragments.Count.ToString(
                CultureInfo.InvariantCulture));
            NumCell(sb, TraceFormat.MeasureDuration(executionTotal));
            NumCell(sb, TraceFormat.MeasureDuration(execAvg));
            NumCell(sb, TraceFormat.MeasureDuration(execMax));
            NumCell(sb, TraceFormat.MeasureDuration(respAvg));
            NumCell(sb, TraceFormat.MeasureDuration(respMax));
            NumCell(sb, fragAvg.ToString("0.##",
                CultureInfo.InvariantCulture));
            NumCell(sb, periodCount > 0
                ? TraceFormat.MeasureDuration(periodSum / periodCount)
                : "-");
            NumCell(sb, periodCount > 0
                ? TraceFormat.MeasureDuration(separationSum / periodCount)
                : "-");
            NumCell(sb, cpu.ToString("0.00",
                CultureInfo.InvariantCulture) + " %");
            NumCell(sb, actor.StackSize.HasValue
                ? actor.StackSize.Value.ToString(
                    CultureInfo.InvariantCulture)
                : "-");
            NumCell(sb, actor.MinUnusedStack.HasValue
                ? actor.MinUnusedStack.Value.ToString(
                    CultureInfo.InvariantCulture)
                : "-");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");

        sb.Append("<h2>Recorder Warnings</h2>");
        if (trace.Warnings.Count == 0)
        {
            sb.Append("<p class=\"muted\">None.</p>");
        }
        else
        {
            sb.Append("<table><thead><tr><th>Timestamp</th>" +
                      "<th>CPU</th><th>Offset</th><th>Message</th>" +
                      "</tr></thead><tbody>");
            foreach (TraceWarning warning in trace.Warnings)
            {
                sb.Append("<tr>");
                Cell(sb, TraceFormat.Clock(warning.Time));
                NumCell(sb, warning.Core.ToString(
                    CultureInfo.InvariantCulture));
                NumCell(sb, "0x" + warning.Offset.ToString("X",
                    CultureInfo.InvariantCulture));
                Cell(sb, warning.Text);
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        sb.Append("<h2>Bookmarks</h2>");
        if (bookmarkList.Count == 0)
        {
            sb.Append("<p class=\"muted\">None.</p>");
        }
        else
        {
            sb.Append("<table><thead><tr><th>Name</th>" +
                      "<th>Timestamp</th><th>Comment</th>" +
                      "</tr></thead><tbody>");
            foreach (TraceBookmark bookmark in bookmarkList)
            {
                sb.Append("<tr>");
                Cell(sb, bookmark.Name);
                Cell(sb, TraceFormat.Clock(bookmark.Time));
                Cell(sb, bookmark.Comment);
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        sb.Append("<p class=\"muted footer\">ZTrace Studio statistics " +
                  "report (internal approximation).</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static void SummaryRow(StringBuilder sb, string label,
        string value)
    {
        sb.Append("<tr><th>").Append(E(label)).Append("</th><td>")
          .Append(E(value)).Append("</td></tr>");
    }

    private static void Cell(StringBuilder sb, string value)
    {
        sb.Append("<td>").Append(E(value)).Append("</td>");
    }

    private static void NumCell(StringBuilder sb, string value)
    {
        sb.Append("<td class=\"num\">").Append(E(value)).Append("</td>");
    }

    private static string E(string value) =>
        WebUtility.HtmlEncode(value ?? "");

    private const string Css = @"
body { font-family: 'Segoe UI', Arial, sans-serif; margin: 22px 26px 40px;
       color: #1d232b; background: #fff; }
h1 { font-size: 20px; margin: 0 0 4px; font-weight: 650; }
h2 { font-size: 15px; margin: 24px 0 8px; padding-bottom: 4px;
     border-bottom: 1px solid #d9dee5; font-weight: 650; }
table { border-collapse: collapse; width: 100%; font-size: 12px; }
th, td { border: 1px solid #dde2e8; padding: 3px 6px; text-align: left;
         vertical-align: top; }
th { background: #f2f5f8; font-weight: 600; }
tbody tr:nth-child(even) td { background: #fafbfc; }
.summary { width: 720px; }
.summary th { width: 170px; }
.num { text-align: right; font-variant-numeric: tabular-nums;
       white-space: nowrap; }
.muted { color: #6b7280; font-size: 12px; }
.footer { margin-top: 28px; }
";
}
