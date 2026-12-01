using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class WarningsProbe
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

    private static void WriteU16(byte[] data, long offset, int value,
        bool swap)
    {
        if (!swap)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
        }
        else
        {
            data[offset] = (byte)(value >> 8);
            data[offset + 1] = (byte)value;
        }
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string path =
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf";
        byte[] data = File.ReadAllBytes(path);
        PsfDocument document = PsfReader.Parse(data);
        var records = document.ReadRecords().ToList();
        PsfRecord target = records[records.Count / 2];
        byte[] patched = (byte[])data.Clone();
        foreach (PsfRecord record in records)
        {
            if (record.Offset < target.Offset) continue;
            int count = (record.EventCount + 2) & 0xFFFF;
            WriteU16(patched, record.Offset + 2, count,
                document.Header.Swap);
        }
        PsfLoadResult loaded = PsfTraceLoader.Load(patched, "gap.psf");
        Console.WriteLine("warnings=" + loaded.Trace.Warnings.Count +
                          " resultWarnings=" + loaded.Warnings.Count +
                          " records=" + loaded.RecordCount);
        if (loaded.Trace.Warnings.Count > 0)
        {
            TraceWarning warning = loaded.Trace.Warnings[0];
            Console.WriteLine("warning time=" +
                              warning.Time.ToString("0.000000") +
                              " core=" + warning.Core +
                              " offset=0x" + warning.Offset.ToString("X") +
                              " text=" + warning.Text);
        }
        Console.WriteLine("baseline demo warnings=" +
                          PsfTraceLoader.Load(path).Trace.Warnings.Count);

        TraceFormat.Configure(loaded.Trace.Start, loaded.Trace.End,
            loaded.Trace.TickSeconds);
        using (var doc = new TraceWarningsDocument())
        {
            doc.SetTrace(loaded.Trace);
            Console.WriteLine("view warnings=" + doc.WarningCount);
            var grid = (DataGridView)Field(doc, "_grid");
            Console.WriteLine("grid rows=" + grid.Rows.Count);
            if (grid.Rows.Count > 0)
            {
                Console.WriteLine("row0=" +
                    grid.Rows[0].Cells[0].Value + " | " +
                    grid.Rows[0].Cells[1].Value + " | " +
                    grid.Rows[0].Cells[2].Value + " | " +
                    grid.Rows[0].Cells[3].Value);
            }
            TraceWarning activated = null;
            doc.WarningActivated += (_, warning) => activated = warning;
            Call(doc, "ActivateRow", 0);
            Console.WriteLine("activated=" + (activated != null) +
                              " time=" + (activated == null
                                  ? "-"
                                  : activated.Time.ToString("0.000000")));
            doc.Show();
            Application.DoEvents();
            using (var bitmap = new Bitmap(doc.Width, doc.Height))
            {
                doc.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, doc.Size));
                string shot = Path.Combine(Path.GetTempPath(),
                    "ztrace_trace_warnings.png");
                bitmap.Save(shot,
                    System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine("screenshot=" + shot);
            }
            doc.Close();
        }
        return 0;
    }
}
