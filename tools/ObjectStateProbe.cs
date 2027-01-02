using System;
using System.Collections;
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
using ZTraceStudio.Psf;

internal static class ObjectStateProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private const string Fixture =
        "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs";
    private static int _failures;

    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name, Flags);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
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
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;

        DemoTrace snapshot = Load(Fixture);
        TraceObject semaphore = snapshot.Objects.First(o =>
            o.Type == "Semaphore" && o.States.Count > 0);
        Check("snapshot states", snapshot.Objects.Count(o =>
                o.States.Count > 0) == 2 &&
            semaphore.States.Count == 30 &&
            semaphore.States.All(s => s.SourceId != 0 &&
                s.Text.Length > 0),
            "objects=" + snapshot.Objects.Count(o => o.States.Count > 0) +
            " states=" + semaphore.States.Count);

        Check("semaphore take state index",
            ReadSemaphoreTakeState(7, 0) == 7,
            "state=" + ReadSemaphoreTakeState(7, 0));
        RunStatePanel(snapshot, semaphore);
        RunSyntheticPanel();
        RunDocument(snapshot);
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static DemoTrace Load(string path)
    {
        PsfLoadResult loaded = PsfTraceLoader.Load(path);
        return loaded.Trace;
    }

    /// <summary>
    /// Zephyr k_sem_take is (semaphore, count, ret); verify the projector
    /// reads word 1 rather than the generated table's StateAfter index 2.
    /// </summary>
    private static int ReadSemaphoreTakeState(int count, int ret)
    {
        MethodInfo method = typeof(PsfDemoTraceProjector).GetMethod(
            "TryReadStateAfter",
            BindingFlags.NonPublic | BindingFlags.Static);
        if (method == null)
            throw new MissingMethodException("TryReadStateAfter");
        var record = new PsfRecord
        {
            Code = 0x061,
            ParamWordCount = 3,
            Params = new ulong[] { 0x1234, (ulong)count, (ulong)ret },
        };
        Ev ev = ZephyrEventTable.Events[0x061];
        object[] args = { record, ev, 3, 0 };
        bool ok = (bool)method.Invoke(null, args);
        return ok ? (int)args[3] : -999;
    }

    private static void RunStatePanel(DemoTrace trace, TraceObject obj)
    {
        var panel = new ObjectUtilizationPanel();
        var host = new Form { ClientSize = new Size(900, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.SetTrace(trace);
        panel.SetObject(obj);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("panel state mode", panel.IsStateMode &&
            panel.StateCount == 30 &&
            panel.VisibleStateCount == 30,
            "state=" + panel.IsStateMode + " count=" +
            panel.StateCount + " visible=" + panel.VisibleStateCount);

        IList hits = (IList)Field(panel, "_hits");
        if (hits.Count > 0)
        {
            object hit = hits[0];
            object state = Field(hit, "State");
            RectangleF rect = (RectangleF)Field(hit, "Rect");
            var point = new Point(
                (int)Math.Round(rect.X + rect.Width / 2),
                (int)Math.Round(rect.Y + rect.Height / 2));
            TraceObjectStateChange found = panel.HitTestState(point);
            Check("panel state hit", found != null,
                "found=" + (found == null
                    ? "null" : found.Time.ToString()));

            double activated = double.NaN;
            EventHandler<double> handler = (_, time) => activated = time;
            panel.TimeRequested += handler;
            panel.ActivateStateAt(point);
            panel.TimeRequested -= handler;
            Check("panel state activation", !double.IsNaN(activated) &&
                found != null &&
                Math.Abs(activated - found.Time) < 1e-9,
                "time=" + activated);
        }

        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunSyntheticPanel()
    {
        var trace = new DemoTrace
        {
            Start = 0,
            End = 4,
            Name = "state.psf",
            TickSeconds = 1e-6,
        };
        var obj = new TraceObject
        {
            Type = "Semaphore",
            Name = "counting",
            Handle = 0x1234,
        };
        double[] times = { 0.5, 1.5, 2.5, 3.5 };
        int[] values = { 0, 2, 1, 3 };
        for (int i = 0; i < times.Length; i++)
        {
            obj.States.Add(new TraceObjectStateChange
            {
                Time = times[i],
                Value = values[i],
                Text = "state " + values[i],
                SourceId = 100 + i,
            });
        }
        trace.Objects.Add(obj);

        var panel = new ObjectUtilizationPanel();
        var host = new Form { ClientSize = new Size(900, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.SetTrace(trace);
        panel.SetObject(obj);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("synthetic state panel", panel.IsStateMode &&
            panel.VisibleStateCount == 4,
            "visible=" + panel.VisibleStateCount);

        string output = "D:/CrawlerLab/output/object-state.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("state screenshot", File.Exists(output), output);

        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunDocument(DemoTrace trace)
    {
        var doc = new ObjectUtilizationDocument();
        doc.ClientSize = new Size(900, 420);
        doc.SetTrace(trace);
        doc.Show();
        Application.DoEvents();
        Check("document state mode", doc.Panel.IsStateMode &&
            doc.Panel.SelectedObject.States.Count > 0,
            "mode=" + doc.Panel.IsStateMode + " states=" +
            doc.Panel.StateCount);

        double time = double.NaN;
        doc.TimeActivated += (_, value) => time = value;
        doc.Panel.TimeRequested += (_, value) =>
        {
            // The document forwards the panel event; avoid double count.
        };
        IList hits = (IList)Field(doc.Panel, "_hits");
        if (hits.Count > 0)
        {
            object hit = hits[0];
            RectangleF rect = (RectangleF)Field(hit, "Rect");
            var point = new Point(
                (int)Math.Round(rect.X + rect.Width / 2),
                (int)Math.Round(rect.Y + rect.Height / 2));
            doc.Panel.ActivateStateAt(point);
            Application.DoEvents();
            Check("document time event", !double.IsNaN(time),
                "time=" + time);
        }
        doc.Close();
        doc.Dispose();
    }
}
