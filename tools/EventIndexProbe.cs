using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class EventIndexProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
    private static int _failures;

    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name, Flags);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(name, Flags);
        if (method == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return method.Invoke(target, args);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string autosavePath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Layouts", "autosave.layout.xml");
        string settingsBackup = File.Exists(settingsPath)
            ? Path.GetTempFileName() : null;
        string autosaveBackup = File.Exists(autosavePath)
            ? Path.GetTempFileName() : null;
        if (settingsBackup != null)
            File.Copy(settingsPath, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosavePath, autosaveBackup, true);

        try
        {
            PsfLoadResult loaded = PsfTraceLoader.Load(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            DemoTrace trace = loaded.Trace;
            Check("record stamps",
                trace.RecordStamps.Count == trace.RecordCount &&
                trace.RecordStamps.Count == 196812,
                "stamps=" + trace.RecordStamps.Count + " records=" +
                trace.RecordCount);

            var sorted = trace.RecordStamps
                .OrderBy(s => s.Time).ThenBy(s => s.Index).ToList();
            var byIndex = trace.RecordStamps.ToDictionary(s => s.Index);
            TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds,
                trace.RecordStamps);
            TraceFormat.Mode = TimeFormatMode.Order;

            string first = TraceFormat.Clock(trace.Start);
            string last = TraceFormat.Clock(trace.End);
            Check("event index start/end",
                first == sorted[0].Index.ToString() &&
                last == sorted[sorted.Count - 1].Index.ToString(),
                "first=" + first + " expected=" + sorted[0].Index +
                " last=" + last + " expected=" +
                sorted[sorted.Count - 1].Index);

            int middleIndex = sorted[sorted.Count / 2].Index;
            double middleTime = byIndex[middleIndex].Time;
            Check("parse event index",
                TraceFormat.TryParseClock(middleIndex.ToString(),
                    out double parsedTime) &&
                Math.Abs(parsedTime - middleTime) < 1e-12,
                "index=" + middleIndex + " time=" +
                parsedTime.ToString("0.000000"));
            string roundtrip = TraceFormat.Clock(parsedTime);
            Check("index roundtrip stable",
                roundtrip == TraceFormat.Clock(middleTime),
                "formatted=" + roundtrip);
            Check("out of range rejected",
                !TraceFormat.TryParseClock("999999", out _) &&
                !TraceFormat.TryParseClock("-1", out _) &&
                !TraceFormat.TryParseClock("abc", out _),
                "999999/-1/abc");

            TraceFormat.OffsetMode = TimestampOffsetMode.Absolute;
            string absoluteFirst = TraceFormat.Clock(trace.Start);
            Check("event index ignores offset",
                absoluteFirst == first,
                "before=" + first + " after=" + absoluteFirst);
            TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;

            TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);
            Check("no stamps falls back",
                !TraceFormat.HasEventIndex &&
                !TraceFormat.TryParseClock("5", out _) &&
                TraceFormat.Clock(trace.Start).Contains(":"),
                "clock=" + TraceFormat.Clock(trace.Start));

            TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds,
                trace.RecordStamps);
            TraceFormat.Mode = TimeFormatMode.Order;
            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                var eventIndexItem = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .SelectMany(i => i.DropDownItems
                        .OfType<ToolStripMenuItem>())
                    .Where(i => i.Text == "Time Format")
                    .SelectMany(i => i.DropDownItems
                        .OfType<ToolStripMenuItem>())
                    .FirstOrDefault(i => i.Text == "Event Index");
                Check("Event Index menu enabled",
                    eventIndexItem != null && eventIndexItem.Enabled,
                    "item=" + (eventIndexItem != null) + " enabled=" +
                    (eventIndexItem?.Enabled.ToString() ?? "-"));

                Call(form, "SetTimeFormat", TimeFormatMode.Order);
                Application.DoEvents();
                var eventLog = (EventLogPanel)Field(form, "_eventLog");
                var grid = (DataGridView)Field(eventLog, "_grid");
                string firstCell = grid.Rows.Count > 0
                    ? Convert.ToString(grid.Rows[0].Cells[0].Value)
                    : "";
                Check("Event Log shows event index",
                    firstCell == first,
                    "cell='" + firstCell + "' expected='" + first + "'");
                var offsetMenu = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .SelectMany(i => i.DropDownItems
                        .OfType<ToolStripMenuItem>())
                    .FirstOrDefault(i => i.Text == "Time Offset");
                var offsetItems = offsetMenu?.DropDownItems
                    .OfType<ToolStripMenuItem>().ToList();
                Check("Time Offset disabled in Event Index",
                    offsetItems != null && offsetItems.Count == 3 &&
                    offsetItems.All(i => !i.Enabled),
                    "items=" + (offsetItems == null ? 0 :
                        offsetItems.Count) + " enabled=" +
                    (offsetItems == null ? 0 :
                        offsetItems.Count(i => i.Enabled)));

                var viewer = ((TraceViewDocument)Field(form,
                    "_traceDoc")).Viewer;
                viewer.SetView(trace.Start + 4.0, trace.Start + 5.0);
                viewer.Refresh();
                Application.DoEvents();
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/event-index.png";
                using (var bitmap = new Bitmap(viewer.Width,
                           viewer.Height))
                {
                    viewer.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, viewer.Width,
                            viewer.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("screenshot written", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);

                Call(form, "SetTimeFormat",
                    TimeFormatMode.HumanReadable);
                Application.DoEvents();
                Check("Time Offset re-enabled after Event Index",
                    offsetItems != null &&
                    offsetItems.All(i => i.Enabled),
                    "enabled=" + (offsetItems == null ? 0 :
                        offsetItems.Count(i => i.Enabled)));
            }
            TraceFormat.Mode = TimeFormatMode.HumanReadable;
        }
        catch (Exception ex)
        {
            Check("probe exception", false, ex.ToString());
        }
        finally
        {
            try
            {
                if (settingsBackup != null)
                {
                    File.Copy(settingsBackup, settingsPath, true);
                    File.Delete(settingsBackup);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
                }
                else if (File.Exists(autosavePath))
                {
                    File.Delete(autosavePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("settings restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
