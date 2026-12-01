using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class TraceOverviewProbe
{
    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name,
            BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo info = target.GetType().GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return info.Invoke(target, args);
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string path =
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf";
        PsfLoadResult loaded = PsfTraceLoader.Load(path);
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);
        Console.WriteLine("source=" + trace.SourcePath);
        Console.WriteLine("platform=" + trace.PlatformVersion +
                          " psf=0x" + trace.PsfVersion.ToString("X2") +
                          " word=" + trace.WordWidth +
                          " records=" + trace.RecordCount +
                          " symbols=" + trace.SymbolCount +
                          " objects=" + trace.ObjectCount +
                          " freq=" +
                          trace.TimestampFrequency.ToString("0.##"));
        trace.Warnings.Add(new TraceWarning
        {
            Time = trace.Start + 1.0,
            Core = 0,
            Offset = 0x1234,
            Text = "Test warning A",
        });
        trace.Warnings.Add(new TraceWarning
        {
            Time = trace.Start + 2.0,
            Core = 1,
            Offset = 0x5678,
            Text = "Test warning B",
        });
        var bookmarks = new List<TraceBookmark>
        {
            new TraceBookmark
            {
                Time = trace.Start + 0.5,
                Name = "Startup",
                Comment = "first",
            },
            new TraceBookmark
            {
                Time = trace.Start + 1.5,
                Name = "Steady state",
                Comment = "later",
            },
        };

        using (var form = new TraceOverviewForm())
        {
            form.SetTrace(trace, bookmarks);
            form.Show();
            Application.DoEvents();
            var tree = (TreeView)Field(form, "_tree");
            var list = (ListView)Field(form, "_list");
            var title = (Label)Field(form, "_listTitle");
            foreach (TreeNode node in tree.Nodes)
            {
                Console.WriteLine("node=" + node.Text);
            }
            Console.WriteLine("timeline title='" + title.Text +
                              "' rows=" + list.Items.Count);
            foreach (ListViewItem item in list.Items)
            {
                Console.WriteLine("timeline|" + item.Text + " | " +
                                  item.SubItems[1].Text);
            }

            TreeNode warnings = null;
            TreeNode bookmarkNode = null;
            foreach (TreeNode node in tree.Nodes)
            {
                if (node.Text.StartsWith("Warnings from Recorder"))
                    warnings = node;
                if (node.Text.StartsWith("Bookmarks"))
                    bookmarkNode = node;
            }
            tree.SelectedNode = warnings;
            Application.DoEvents();
            Console.WriteLine("warnings title='" + title.Text +
                              "' rows=" + list.Items.Count);
            foreach (ListViewItem item in list.Items)
            {
                Console.WriteLine("warning|" + item.Text + " | " +
                                  item.SubItems[1].Text);
            }
            tree.SelectedNode = bookmarkNode;
            Application.DoEvents();
            Console.WriteLine("bookmarks title='" + title.Text +
                              "' rows=" + list.Items.Count);
            foreach (ListViewItem item in list.Items)
            {
                Console.WriteLine("bookmark|" + item.Text + " | " +
                                  item.SubItems[1].Text);
            }

            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, form.Size));
                string shot = Path.Combine(Path.GetTempPath(),
                    "ztrace_trace_overview.png");
                bitmap.Save(shot,
                    System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine("screenshot=" + shot);
            }
            form.Close();
        }

        var main = new MainForm();
        main.Show();
        Application.DoEvents();
        Call(main, "ShowTraceOverview");
        Application.DoEvents();
        var overview = (TraceOverviewForm)Field(main, "_overviewForm");
        Console.WriteLine("main overview open=" +
                          (overview != null && overview.Visible) +
                          " title='" + (overview == null
                              ? "-"
                              : overview.Text) + "'");
        if (overview != null) overview.Close();
        main.Close();
        Application.DoEvents();
        return 0;
    }
}
