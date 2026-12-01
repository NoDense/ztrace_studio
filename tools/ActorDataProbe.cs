using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ActorDataProbe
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

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        string allPath = Path.Combine(Path.GetTempPath(),
            "ztrace_actor_all.txt");
        ActorDataExportResult all = ActorDataExporter.Export(allPath,
            trace.Actors, tabSeparated: true, includeStatistics: true);
        Console.WriteLine("all actors=" + all.ActorCount +
                          " instances=" + all.InstanceCount);
        string[] lines = File.ReadAllLines(allPath);
        Console.WriteLine("all lines=" + lines.Length);
        for (int i = 0; i < Math.Min(24, lines.Length); i++)
        {
            Console.WriteLine("all|" + lines[i]);
        }
        Console.WriteLine("all tail:");
        for (int i = Math.Max(0, lines.Length - 5); i < lines.Length; i++)
        {
            Console.WriteLine("all|" + lines[i]);
        }
        File.Delete(allPath);

        var selected = trace.Actors.Where(a =>
            a.Name.IndexOf("Philosopher 1", StringComparison.Ordinal) >= 0 ||
            a.Name.IndexOf("Zephyr", StringComparison.Ordinal) >= 0)
            .ToList();
        string somePath = Path.Combine(Path.GetTempPath(),
            "ztrace_actor_some.txt");
        ActorDataExportResult some = ActorDataExporter.Export(somePath,
            selected, tabSeparated: false, includeStatistics: false);
        Console.WriteLine("some actors=" + some.ActorCount +
                          " instances=" + some.InstanceCount);
        string[] someLines = File.ReadAllLines(somePath);
        for (int i = 0; i < Math.Min(8, someLines.Length); i++)
        {
            Console.WriteLine("some|" + someLines[i]);
        }
        File.Delete(somePath);

        var form = new ExportActorDataForm(trace);
        form.Show();
        Application.DoEvents();
        Console.WriteLine("form selected=" + form.SelectedActors.Count +
                          " tab=" + form.TabSeparated +
                          " startsWith=" +
                          ((RadioButton)Field(form, "_startsWith")).Checked +
                          " contains=" +
                          ((RadioButton)Field(form, "_contains")).Checked);
        var list = (ListBox)Field(form, "_actors");
        Console.WriteLine("form list=" + list.Items.Count +
                          " selectedItems=" + list.SelectedItems.Count);
        var filter = (TextBox)Field(form, "_filter");
        filter.Text = "Phil";
        Application.DoEvents();
        Console.WriteLine("filter Phil list=" + list.Items.Count +
                          " selectedItems=" + list.SelectedItems.Count);
        var contains = (RadioButton)Field(form, "_contains");
        contains.Checked = true;
        filter.Text = "opher 2";
        Application.DoEvents();
        Console.WriteLine("contains 'opher 2' list=" + list.Items.Count);

        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, form.Size));
            string path = Path.Combine(Path.GetTempPath(),
                "ztrace_export_actor_dialog.png");
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine("dialog screenshot=" + path);
        }
        form.Close();
        return 0;
    }
}
