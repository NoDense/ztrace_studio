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

internal static class HeapUtilizationProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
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

    private static PsfRecord Record(int code, long offset,
        params ulong[] parameters)
    {
        return new PsfRecord
        {
            Code = code,
            Offset = offset,
            Params = parameters,
            ParamWordCount = parameters.Length,
        };
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;

        var objects = new PsfObjectTable(4);
        var entry = new PsfEntry
        {
            Handle = 0x20001000,
            Symbol = "Heap A",
            Options = 0x80000000,
            States = new ulong[] { 100, 150, 1000 },
        };
        objects.ObserveEntry(entry);

        var tracker = new TraceHeapTracker();
        tracker.ObserveEntry(entry);
        var formatter = new PsfEventFormatter(objects, 4);
        tracker.Observe(Record(0x084, 1, 0x20001000, 200, 0, 0x5000),
            1.0, objects, formatter);
        tracker.Observe(Record(0x088, 2, 0x20001000, 0x5000),
            2.0, objects, formatter);
        tracker.Observe(Record(0x08A, 3, 64, 0x6000),
            3.0, objects, formatter);
        tracker.Observe(Record(0x08C, 4, 10, 4, 0x7000),
            4.0, objects, formatter);
        tracker.Observe(Record(0x08A, 5, 100, 0),
            5.0, objects, formatter);
        tracker.Observe(Record(0x08B, 6, 0x6000),
            6.0, objects, formatter);
        tracker.Finish(0);

        TraceHeap heapA = tracker.Heaps.First(h => h.Name == "Heap A");
        TraceHeap system = tracker.Heaps.First(h =>
            h.Name == "System Heap");
        Check("tracker heaps", tracker.Heaps.Count == 2 &&
            heapA.MaxSize == 1000 && heapA.InitialCurrent == 100 &&
            system != null,
            "heaps=" + tracker.Heaps.Count + " max=" + heapA.MaxSize +
            " initial=" + heapA.InitialCurrent);
        Check("tracker heap A", heapA.Current == 100 &&
            heapA.HighWaterMark == 300 && heapA.Samples.Count == 3 &&
            heapA.Samples[0].SourceId == 0 &&
            heapA.Samples[1].Current == 300 &&
            heapA.Samples[2].Current == 100,
            "current=" + heapA.Current + " high=" +
            heapA.HighWaterMark + " samples=" + heapA.Samples.Count);
        Check("tracker system heap", system.Current == 40 &&
            system.Samples.Count == 4 &&
            system.Samples[1].Current == 64 &&
            system.Samples[2].Current == 104 &&
            system.Samples[3].Current == 40,
            "current=" + system.Current + " samples=" +
            system.Samples.Count);
        Check("tracker texts", heapA.Samples[1].Text.IndexOf(
                "k_heap_aligned_alloc", StringComparison.Ordinal) >= 0 &&
            system.Samples[1].Text.IndexOf("k_malloc",
                StringComparison.Ordinal) >= 0,
            "heapA=" + heapA.Samples[1].Text + " system=" +
            system.Samples[1].Text);
        Check("tracker failed alloc", system.Samples.All(s =>
            s.Current != 100), "max=" + system.HighWaterMark);

        var trace = new DemoTrace
        {
            Start = 0,
            End = 10,
            Name = "heap.psf",
            TickSeconds = 1e-6,
        };
        trace.Heaps.AddRange(tracker.Heaps);
        RunPanel(trace);
        RunMainForm(trace);

        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void RunPanel(DemoTrace trace)
    {
        var panel = new HeapUtilizationPanel();
        var host = new Form { ClientSize = new Size(940, 440) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace, false);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("panel heaps", panel.HeapCount == 2 &&
            panel.VisibleSampleCount == 7,
            "heaps=" + panel.HeapCount + " samples=" +
            panel.VisibleSampleCount);

        IList drawn = (IList)Field(panel, "_drawn");
        object item = null;
        foreach (object candidate in drawn)
        {
            object sample = Field(candidate, "Sample");
            if ((long)Field(sample, "SourceId") != 0)
            {
                item = candidate;
                break;
            }
        }
        Check("panel drawn", drawn.Count == 7 && item != null,
            "drawn=" + drawn.Count + " item=" + (item != null));
        if (item != null)
        {
            object sample = Field(item, "Sample");
            RectangleF rect = (RectangleF)Field(item, "Rect");
            var point = new Point(
                (int)Math.Round(rect.X + rect.Width / 2),
                (int)Math.Round(rect.Y + rect.Height / 2));
            TraceHeapSample hit = panel.HitTestSample(point);
            Check("panel hit", hit != null &&
                hit.SourceId == (long)Field(sample, "SourceId"),
                "hit=" + (hit == null ? "null" : hit.Time.ToString()));

            TraceHeapSample activated = null;
            EventHandler<TraceHeapSample> handler = (_, value) =>
                activated = value;
            panel.HeapSampleRequested += handler;
            panel.ActivateSampleAt(point);
            panel.HeapSampleRequested -= handler;
            Check("panel activation", activated != null &&
                activated.SourceId == hit.SourceId,
                "source=" + (activated == null
                    ? "null" : activated.SourceId.ToString()));
        }

        panel.ToggleHeap("Heap A");
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("panel legend hide",
            !panel.IsHeapVisible("Heap A") &&
            panel.VisibleSampleCount == 4,
            "visible=" + panel.VisibleSampleCount);
        panel.ToggleHeap("Heap A");

        panel.FitToFull();
        Check("panel range", panel.RangeEnd > panel.RangeStart,
            panel.RangeStart.ToString("F3") + ".." +
            panel.RangeEnd.ToString("F3"));

        string output = "D:/CrawlerLab/output/heap-utilization.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("panel screenshot", File.Exists(output), output);

        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunMainForm(DemoTrace trace)
    {
        string appData = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio");
        string settingsPath = Path.Combine(appData, "settings.json");
        string autosavePath = Path.Combine(appData, "Layouts",
            "autosave.layout.xml");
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
            var form = new MainForm();
            form.Show();
            Application.DoEvents();
            Call(form, "ApplyTrace", trace, 0, false);
            Application.DoEvents();

            MenuStrip menu = form.MainMenuStrip;
            ToolStripMenuItem views = menu.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Vie&ws");
            ToolStripMenuItem heapItem = views == null
                ? null
                : views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "Memory Heap Utilization");
            Check("mainform menu", heapItem != null,
                "menu=" + (heapItem == null ? "missing" : heapItem.Text));
            if (heapItem != null) heapItem.PerformClick();
            Application.DoEvents();

            HeapUtilizationDocument document =
                (HeapUtilizationDocument)Field(form, "_heapDoc");
            Check("mainform document", document.Visible &&
                document.Text == "Memory Heap Utilization",
                "visible=" + document.Visible +
                " title=" + document.Text);
            document.Panel.FitToFull();
            Application.DoEvents();
            Check("mainform heaps", document.Panel.HeapCount == 2 &&
                document.Panel.VisibleSampleCount == 7,
                "heaps=" + document.Panel.HeapCount +
                " samples=" + document.Panel.VisibleSampleCount);

            string output =
                "D:/CrawlerLab/output/heap-utilization-main.png";
            try
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(output));
                document.ClientSize = new Size(1000, 520);
                Application.DoEvents();
                using (var bitmap = new Bitmap(document.Width,
                    document.Height))
                {
                    document.DrawToBitmap(bitmap,
                        new Rectangle(Point.Empty, document.Size));
                    bitmap.Save(output, ImageFormat.Png);
                }
                Check("mainform screenshot", File.Exists(output),
                    output);
            }
            catch (Exception exception)
            {
                Check("mainform screenshot", false, exception.Message);
            }

            form.Close();
            form.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }
    }

    private static void Restore(string path, string backup)
    {
        try
        {
            if (backup != null)
            {
                File.Copy(backup, path, true);
                File.Delete(backup);
            }
        }
        catch (Exception)
        {
        }
    }
}
