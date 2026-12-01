using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ActorGraphProbe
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

    private static void CallMouse(Control panel, string name,
        MouseButtons button, int x, int y)
    {
        MethodInfo info = panel.GetType().GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingMethodException(name);
        info.Invoke(panel, new object[]
        {
            new MouseEventArgs(button, 1, x, y, 0),
        });
    }

    private static void Capture(ActorInstanceGraphPanel panel, string name)
    {
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            string path = Path.Combine(Path.GetTempPath(), name);
            bitmap.Save(path,
                System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine(name + "=" + path);
        }
    }

    private static void ShowMetric(ActorInstanceGraphPanel panel,
        ActorGraphMetric metric, string name)
    {
        panel.Metric = metric;
        Capture(panel, name);
        Console.WriteLine(metric + " points=" + panel.VisiblePointCount +
                          " range=" + panel.RangeStart.ToString("0.000") +
                          ".." + panel.RangeEnd.ToString("0.000"));
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var result = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        TraceFormat.Configure(result.Trace.Start, result.Trace.End,
            result.Trace.TickSeconds);
        foreach (TraceActor actor in result.Trace.Actors)
        {
            var instances = TraceInstanceQueries.ForActor(actor);
            double maxExec = 0;
            double maxResponse = 0;
            foreach (var instance in instances)
            {
                if (instance.Execution > maxExec) maxExec = instance.Execution;
                if (instance.Response > maxResponse) maxResponse = instance.Response;
            }
            Console.WriteLine("actor " + actor.Name + " n=" +
                              instances.Count + " execMax=" +
                              maxExec.ToString("0.000000") + " respMax=" +
                              maxResponse.ToString("0.000000"));
        }

        using (var panel = new ActorInstanceGraphPanel
        {
            Width = 900,
            Height = 460,
        })
        {
            panel.CreateControl();
            panel.UpdateTrace(result.Trace, preserveState: false);
            Application.DoEvents();

            ShowMetric(panel, ActorGraphMetric.ExecutionTime,
                "ztrace_actor_execution.png");
            ShowMetric(panel, ActorGraphMetric.ResponseTime,
                "ztrace_actor_response.png");
            ShowMetric(panel, ActorGraphMetric.Fragmentation,
                "ztrace_actor_fragmentation.png");
            ShowMetric(panel, ActorGraphMetric.Separation,
                "ztrace_actor_separation.png");
            ShowMetric(panel, ActorGraphMetric.Period,
                "ztrace_actor_period.png");

            panel.Metric = ActorGraphMetric.ExecutionTime;
            Capture(panel, "ztrace_actor_execution.png");
            IList points = (IList)Field(panel, "_points");
            if (points.Count > 0)
            {
                object point = points[0];
                RectangleF rect = (RectangleF)Field(point, "Rect");
                TraceInstance selected = null;
                panel.InstanceRequested += (_, instance) =>
                    selected = instance;
                CallMouse(panel, "OnMouseDown", MouseButtons.Left,
                    (int)(rect.X + rect.Width / 2),
                    (int)(rect.Y + rect.Height / 2));
                Console.WriteLine("click selected=" +
                                  (selected != null) +
                                  " text=" + (selected == null
                                      ? "-"
                                      : selected.Start.ToString("0.000")));
                Capture(panel, "ztrace_actor_selected.png");
            }

            IList legends = (IList)Field(panel, "_legendHits");
            int before = panel.VisiblePointCount;
            if (legends.Count > 0)
            {
                Rectangle row = (Rectangle)Field(legends[0], "Rect");
                CallMouse(panel, "OnMouseDown", MouseButtons.Left,
                    row.X + 4, row.Y + 7);
                Capture(panel, "ztrace_actor_legend_off.png");
                Console.WriteLine("legend off points=" +
                                  panel.VisiblePointCount + " was=" +
                                  before);
                CallMouse(panel, "OnMouseDown", MouseButtons.Left,
                    row.X + 4, row.Y + 7);
                Capture(panel, "ztrace_actor_legend_on.png");
                Console.WriteLine("legend on points=" +
                                  panel.VisiblePointCount);
            }

            panel.SyncToView = false;
            double span = panel.RangeSeconds;
            panel.ZoomIn();
            Console.WriteLine("zoom span=" + span.ToString("0.000") +
                              " -> " + panel.RangeSeconds.ToString("0.000"));
            panel.FitToFull();
            Console.WriteLine("fit span=" +
                              panel.RangeSeconds.ToString("0.000"));
        }

        var form = new MainForm();
        form.Show();
        Application.DoEvents();
        var doc = (ActorInstanceGraphDocument)Field(form, "_graphsDoc");
        Console.WriteLine("form doc title='" + doc.Text +
                          "' points=" + doc.Panel.VisiblePointCount);
        Call(form, "ShowPanel", doc);
        Application.DoEvents();
        Console.WriteLine("doc visible=" + doc.Visible +
                          " docked=" + (doc.DockPanel != null));
        var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
        traceDoc.Viewer.SetView(traceDoc.Viewer.ViewStart,
            traceDoc.Viewer.ViewStart + 2.0);
        Application.DoEvents();
        Console.WriteLine("sync range=" +
                          doc.Panel.RangeStart.ToString("0.000") + ".." +
                          doc.Panel.RangeEnd.ToString("0.000") +
                          " viewerStart=" +
                          traceDoc.Viewer.ViewStart.ToString("0.000"));
        form.Close();
        Application.DoEvents();
        return 0;
    }
}
