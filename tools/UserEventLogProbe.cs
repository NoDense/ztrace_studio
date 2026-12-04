using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;

internal static class UserEventLogProbe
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

    private static DemoTrace Synthetic()
    {
        var actor = new TraceActor { Name = "main" };
        var trace = new DemoTrace
        {
            Start = 0,
            End = 10,
            Name = "synthetic.psf",
            TickSeconds = 1e-6,
        };
        trace.Actors.Add(actor);
        trace.Log.Add(new TraceLogEntry
        {
            Time = 0.5, Actor = actor, ActorName = "main",
            Text = "value 42", Kind = EventKind.UserEvent,
            Category = "User events", SourceId = 101,
        });
        trace.Log.Add(new TraceLogEntry
        {
            Time = 1.5, Actor = actor, ActorName = "main",
            Text = "queue send 7", Kind = EventKind.UserEvent,
            Category = "User events", SourceId = 102,
        });
        trace.Log.Add(new TraceLogEntry
        {
            Time = 2.5, Actor = actor, ActorName = "main",
            Text = "VALUE ready", Kind = EventKind.UserEvent,
            Category = "User events", SourceId = 103,
        });
        trace.Log.Add(new TraceLogEntry
        {
            Time = 3.5, Actor = actor, ActorName = "main",
            Text = "k_sleep", Kind = EventKind.Call,
            Category = "Kernel / service", SourceId = 104,
        });
        return trace;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        string temp = Path.Combine(Path.GetTempPath(),
            "ztrace_user_event_probe");
        Directory.CreateDirectory(temp);
        string filteredPath = Path.Combine(temp, "filtered.txt");
        string allPath = Path.Combine(temp, "all.txt");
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
            DemoTrace trace = Synthetic();
            TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

            using (var doc = new UserEventLogDocument())
            {
                doc.ClientSize = new Size(700, 320);
                doc.SetTrace(trace);
                doc.Show();
                Application.DoEvents();
                Check("loads only user events",
                    doc.TotalCount == 3 && doc.VisibleCount == 3,
                    "total=" + doc.TotalCount + " visible=" +
                    doc.VisibleCount);

                doc.ExportTo(allPath, all: true);
                string[] defaultLines = File.ReadAllLines(allPath);
                Check("default format timestamp only",
                    defaultLines.Length == 3 &&
                    defaultLines[0] == "0:00.500.000  value 42",
                    "line0='" + (defaultLines.Length > 0
                        ? defaultLines[0] : "") + "'");

                doc.ShowActor = true;
                doc.UseTabs = true;
                doc.ExportTo(allPath, all: true);
                string actorLine = File.ReadAllLines(allPath)[0];
                Check("actor and tab format",
                    actorLine == "0:00.500.000\tmain\tvalue 42",
                    "line0='" + actorLine + "'");
                doc.ShowTimestamp = false;
                doc.ExportTo(allPath, all: true);
                string noTime = File.ReadAllLines(allPath)[0];
                Check("timestamp hidden",
                    noTime == "main\tvalue 42", "line0='" + noTime + "'");
                doc.ShowTimestamp = true;
                doc.ShowActor = false;
                doc.UseTabs = false;

                var filter = (TextBox)Field(doc, "_filter");
                var regex = (CheckBox)Field(doc, "_regex");
                var caseInsensitive = (CheckBox)Field(doc, "_caseInsensitive");
                filter.Text = "queue";
                Check("plain filter", doc.VisibleCount == 1,
                    "visible=" + doc.VisibleCount);
                doc.ExportTo(filteredPath, all: false);
                Check("export filtered", File.ReadAllLines(filteredPath)
                        .Length == 1,
                    "lines=" + File.ReadAllLines(filteredPath).Length);
                doc.ExportTo(allPath, all: true);
                Check("export all ignores filter",
                    File.ReadAllLines(allPath).Length == 3,
                    "lines=" + File.ReadAllLines(allPath).Length);

                filter.Text = "VALUE";
                Check("case sensitive filter", doc.VisibleCount == 1,
                    "visible=" + doc.VisibleCount);
                caseInsensitive.Checked = true;
                Check("case insensitive filter", doc.VisibleCount == 2,
                    "visible=" + doc.VisibleCount);
                caseInsensitive.Checked = false;

                regex.Checked = true;
                filter.Text = @"^value\s+\d+$";
                Check("regex filter", doc.VisibleCount == 1,
                    "visible=" + doc.VisibleCount);
                filter.Text = "[";
                Check("invalid regex shows all", doc.VisibleCount == 3,
                    "visible=" + doc.VisibleCount);
                regex.Checked = false;
                filter.Text = "";
                Check("cleared filter", doc.VisibleCount == 3,
                    "visible=" + doc.VisibleCount);

                TraceLogEntry activated = null;
                doc.EventActivated += (_, entry) => activated = entry;
                Call(doc, "SurfaceClick", new Point(20, 6));
                Check("click selects first row",
                    ReferenceEquals(doc.SelectedEntry, trace.Log[0]) &&
                    ReferenceEquals(activated, trace.Log[0]),
                    "selected=" + (doc.SelectedEntry == null
                        ? "null" : doc.SelectedEntry.Text));

                DemoTrace many = Synthetic();
                for (int i = 0; i < 20; i++)
                {
                    many.Log.Add(new TraceLogEntry
                    {
                        Time = 5 + i * 0.1, Actor = many.Actors[0],
                        ActorName = "main", Text = "extra " + i,
                        Kind = EventKind.UserEvent,
                        Category = "User events", SourceId = 200 + i,
                    });
                }
                doc.SetTrace(many);
                var scroll = (VScrollBar)Field(doc, "_scroll");
                scroll.Value = 2;
                Call(doc, "SurfaceClick", new Point(20, 6));
                Check("scroll offsets row hit",
                    ReferenceEquals(doc.SelectedEntry, many.Log[2]),
                    "selected=" + (doc.SelectedEntry == null
                        ? "null" : doc.SelectedEntry.Text));
                var surface = (Control)Field(doc, "_surface");
                surface.Focus();
                var wheel = typeof(UserEventLogDocument).GetMethod(
                    "SurfaceMouseWheel", Flags);
                wheel.Invoke(doc, new object[]
                {
                    new MouseEventArgs(MouseButtons.None, 0, 20, 6, 120),
                });
                Check("wheel scrolls lines", scroll.Value == 0,
                    "value=" + scroll.Value);
                doc.SetTrace(trace);

                var label = new TraceEventLabel
                {
                    Time = 2.5, Actor = trace.Actors[0],
                    Text = "VALUE ready", Kind = EventKind.UserEvent,
                    SourceId = 103,
                };
                doc.SyncSelection(new TraceSelectionEventArgs
                {
                    Actor = trace.Actors[0], Time = 2.5, Label = label,
                    Source = TraceSelectionSource.Event,
                });
                Check("selection sync selects row",
                    ReferenceEquals(doc.SelectedEntry, trace.Log[2]),
                    "selected=" + (doc.SelectedEntry == null
                        ? "null" : doc.SelectedEntry.Text));
                doc.SyncSelection(new TraceSelectionEventArgs
                {
                    Actor = trace.Actors[0], Time = 4.0,
                    Label = new TraceEventLabel
                    {
                        Time = 4.0, Actor = trace.Actors[0],
                        Text = "other", Kind = EventKind.Call,
                        SourceId = 999,
                    },
                    Source = TraceSelectionSource.Event,
                });
                Check("non user selection clears row",
                    doc.SelectedEntry == null,
                    "selected=" + (doc.SelectedEntry == null
                        ? "null" : doc.SelectedEntry.Text));

                doc.SetTrace(trace);
                Call(doc, "SurfaceClick", new Point(20, 6));
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/user-event-log.png";
                using (var bitmap = new Bitmap(doc.Width, doc.Height))
                {
                    doc.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, doc.Width, doc.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("standalone screenshot", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);
            }

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                var uel = (UserEventLogDocument)Field(form,
                    "_userEventLog");
                Call(form, "ShowPanel", uel);
                Application.DoEvents();
                var views = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text == "Vie&ws");
                bool menuItem = views != null &&
                    views.DropDownItems.OfType<ToolStripMenuItem>()
                        .Any(i => i.Text == "User Events (custom)");
                Check("Views menu and float view",
                    menuItem && uel.Visible && uel.DockPanel != null &&
                    uel.Text == "User Events (custom)",
                    "menu=" + menuItem + " visible=" + uel.Visible +
                    " dock='" + uel.DockState + "'");

                DemoTrace live = (DemoTrace)Field(form, "_trace");
                TraceActor actor = live.Actors[0];
                var first = new TraceLogEntry
                {
                    Time = live.Start + 1.0, Actor = actor,
                    ActorName = actor.Name, Text = "probe user 1",
                    Kind = EventKind.UserEvent, Category = "User events",
                    SourceId = 900001,
                };
                var second = new TraceLogEntry
                {
                    Time = live.Start + 2.0, Actor = actor,
                    ActorName = actor.Name, Text = "probe user 2",
                    Kind = EventKind.UserEvent, Category = "User events",
                    SourceId = 900002,
                };
                live.Log.Add(first);
                live.Log.Add(second);
                live.Events.Add(new TraceEventLabel
                {
                    Time = first.Time, Actor = actor, Text = first.Text,
                    Kind = EventKind.UserEvent, SourceId = first.SourceId,
                });
                live.Events.Add(new TraceEventLabel
                {
                    Time = second.Time, Actor = actor, Text = second.Text,
                    Kind = EventKind.UserEvent, SourceId = second.SourceId,
                });
                uel.SetTrace(live);
                Check("MainForm view shows injected events",
                    uel.TotalCount == 2 && uel.VisibleCount == 2,
                    "total=" + uel.TotalCount);

                Call(uel, "SurfaceClick", new Point(20, 6));
                var viewer = ((TraceViewDocument)Field(form,
                    "_traceDoc")).Viewer;
                Check("click navigates Trace View",
                    viewer.Selection?.Label != null &&
                    viewer.Selection.Label.SourceId == first.SourceId &&
                    viewer.Selection.Source == TraceSelectionSource.Event,
                    "source=" + viewer.Selection?.Source +
                    " id=" + viewer.Selection?.Label?.SourceId);

                viewer.SelectEvent(new TraceEventLabel
                {
                    Time = second.Time, Actor = actor,
                    Text = second.Text, Kind = EventKind.UserEvent,
                    SourceId = second.SourceId,
                });
                Application.DoEvents();
                Check("Trace View selection syncs log",
                    uel.SelectedEntry != null &&
                    uel.SelectedEntry.SourceId == second.SourceId,
                    "selected=" + (uel.SelectedEntry?.Text ?? "null"));

                uel.ShowActor = true;
                uel.ShowTimestamp = false;
                uel.UseTabs = true;
                Call(form, "SaveLayoutState");
                ZTraceLayoutSettings saved = LayoutStore.LoadSettings();
                Check("format persisted",
                    saved.UserEventLogActor &&
                    !saved.UserEventLogTimestamp &&
                    saved.UserEventLogTab,
                    "actor=" + saved.UserEventLogActor +
                    " timestamp=" + saved.UserEventLogTimestamp +
                    " tab=" + saved.UserEventLogTab);
            }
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
            try
            {
                Directory.Delete(temp, true);
            }
            catch
            {
                // Probe temp files are best-effort.
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
