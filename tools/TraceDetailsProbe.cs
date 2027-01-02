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

internal static class TraceDetailsProbe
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

    private static string Value(DataGridView grid, string property)
    {
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Cells[0].Value == null) continue;
            if (string.Equals(row.Cells[0].Value.ToString(), property,
                    StringComparison.Ordinal))
            {
                return row.Cells[1].Value == null
                    ? "" : row.Cells[1].Value.ToString();
            }
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds,
            trace.RecordStamps);
        var bookmarks = new List<TraceBookmark>
        {
            new TraceBookmark { Time = 1.0, Name = "Alpha" },
            new TraceBookmark { Time = 2.0, Name = "Beta" },
        };

        var doc = new TraceDetailsDocument();
        doc.ClientSize = new Size(620, 520);
        doc.Show();
        Application.DoEvents();
        doc.SetTrace(trace, bookmarks);
        Application.DoEvents();
        DataGridView grid = (DataGridView)Field(doc, "_grid");
        Check("details rows", grid.Rows.Count == 21,
            "rows=" + grid.Rows.Count);
        Check("details source", Value(grid, "Source") ==
            Path.GetFullPath(trace.SourcePath),
            "source=" + Value(grid, "Source"));
        Check("details metadata",
            Value(grid, "Platform") == trace.PlatformVersion &&
            Value(grid, "PSF format version") == "0x0A" &&
            Value(grid, "Word width") == "4 bytes" &&
            Value(grid, "Records") == "196,812" &&
            Value(grid, "Actors") == "10" &&
            Value(grid, "Kernel objects") == "16" &&
            Value(grid, "Actor instances") == "464" &&
            Value(grid, "Context switches") == "1,648" &&
            Value(grid, "Bookmarks") == "2" &&
            Value(grid, "Timestamp frequency") == "32,768 Hz",
            "platform=" + Value(grid, "Platform") + " records=" +
            Value(grid, "Records") + " instances=" +
            Value(grid, "Actor instances") + " bookmarks=" +
            Value(grid, "Bookmarks"));
        Check("details times",
            Value(grid, "Trace start") == "0:00.000.000" &&
            Value(grid, "Trace end") == "0:13.958.313",
            "start=" + Value(grid, "Trace start") + " end=" +
            Value(grid, "Trace end"));

        TraceFormat.Mode = TimeFormatMode.Ticks;
        doc.RefreshTimeFormat();
        Check("details ticks",
            Value(grid, "Trace start") == "0" &&
            Value(grid, "Trace end") == "457386",
            "start=" + Value(grid, "Trace start") + " end=" +
            Value(grid, "Trace end"));
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        doc.RefreshTimeFormat();

        string output = "D:/CrawlerLab/output/trace-details.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(doc.Width, doc.Height))
        {
            doc.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, doc.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("details screenshot", File.Exists(output), output);
        doc.Close();
        doc.Dispose();

        RunMainForm(trace);
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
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
            ToolStripMenuItem detailsItem = views == null ? null :
                views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "Trace Details");
            Check("mainform menu", detailsItem != null,
                "menu=" + (detailsItem == null
                    ? "missing" : detailsItem.Text));
            if (detailsItem != null) detailsItem.PerformClick();
            Application.DoEvents();

            TraceDetailsDocument document =
                (TraceDetailsDocument)Field(form, "_traceDetailsDoc");
            DataGridView grid = (DataGridView)Field(document, "_grid");
            Check("mainform document", document.Visible &&
                document.Text == "Trace Details" &&
                grid.Rows.Count == 21 &&
                Value(grid, "Records") == "196,812",
                "visible=" + document.Visible + " rows=" +
                grid.Rows.Count);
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
