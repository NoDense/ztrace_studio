using System;
using System.Collections;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

internal static class ErrorEventProbe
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
        var actor = new TraceActor { Name = "worker", Priority = 3 };
        var trace = new DemoTrace
        {
            Name = "error-probe.psf",
            Start = 0,
            End = 10,
            TickSeconds = 1e-6,
        };
        trace.Actors.Add(actor);
        var fragment = new TraceFragment
        {
            Actor = actor,
            Start = 0,
            End = 10,
            Core = 0,
        };
        actor.Fragments.Add(fragment);
        actor.Instances.Add(new TraceInstance
        {
            Actor = actor,
            Index = 0,
            Start = 0,
            End = 10,
            Fragments = { fragment },
        });
        trace.Events.Add(new TraceEventLabel
        {
            Time = 5,
            Actor = actor,
            Text = "error event",
            Kind = EventKind.Error,
            SourceId = 1,
        });
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        Check("error category",
            TraceFilter.CategoryOf(EventKind.Error) ==
                TraceEventCategory.Service,
            TraceFilter.CategoryOf(EventKind.Error).ToString());

        using (var form = new Form
               {
                   ClientSize = new Size(700, 500),
                   Text = "Error Event Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetView(0, 10);
            viewer.Refresh();
            Application.DoEvents();

            IEnumerable hits = (IEnumerable)Field(viewer, "_labelHits");
            RectangleF rect = RectangleF.Empty;
            foreach (object hit in hits)
            {
                rect = (RectangleF)hit.GetType().GetField("Rect",
                    BindingFlags.Public | BindingFlags.Instance)
                    .GetValue(hit);
                break;
            }
            Check("error label hit", !rect.IsEmpty,
                "rect=" + rect);

            int fillPixels = 0;
            int palePixels = 0;
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                if (!rect.IsEmpty)
                {
                    Color errorFill = Color.FromArgb(0xCD, 0x5C, 0x5C);
                    Color paleGreen = Color.FromArgb(0x98, 0xFB, 0x98);
                    for (int y = (int)rect.Top + 2;
                         y < (int)rect.Bottom - 1; y++)
                    {
                        for (int x = (int)rect.Left + 2;
                             x < (int)rect.Right - 1; x++)
                        {
                            Color pixel = bitmap.GetPixel(x, y);
                            if (pixel.ToArgb() == errorFill.ToArgb())
                                fillPixels++;
                            if (pixel.ToArgb() == paleGreen.ToArgb())
                                palePixels++;
                        }
                    }
                }

                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/error-event.png";
                bitmap.Save(png, ImageFormat.Png);
                Check("error fill color",
                    fillPixels > 0 && palePixels == 0,
                    "errorPixels=" + fillPixels + " paleGreen=" +
                    palePixels);
                Check("screenshot written", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
