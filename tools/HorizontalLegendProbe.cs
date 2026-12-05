using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class HorizontalLegendProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;
    private static int _visibilityChanges;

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

    private static object HitFor(IEnumerable hits, string actorName,
        bool check)
    {
        foreach (object hit in hits)
        {
            var actor = (TraceActor)hit.GetType()
                .GetField("Actor", BindingFlags.Public |
                                    BindingFlags.Instance)
                .GetValue(hit);
            if (actor.Name != actorName) continue;
            if (check && hit.GetType().Name != "CheckHit") continue;
            if (!check && hit.GetType().Name != "ActorHit") continue;
            return hit;
        }
        return null;
    }

    private static Rectangle HitRect(object hit)
    {
        return (Rectangle)hit.GetType()
            .GetField("Rect", BindingFlags.Public | BindingFlags.Instance)
            .GetValue(hit);
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var form = new Form
               {
                   ClientSize = new Size(1000, 620),
                   Text = "Horizontal Legend Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            viewer.VisibilityChanged += (s, e) => _visibilityChanges++;
            form.Show();
            Application.DoEvents();
            viewer.Vertical = false;
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.Fit();
            Application.DoEvents();

            double scheduleLeft =
                (double)Field(viewer, "_scheduleLeft");
            double scheduleRight =
                (double)Field(viewer, "_scheduleRight");
            double eventLeft = (double)Field(viewer, "_eventLeft");
            double eventRight = (double)Field(viewer, "_eventRight");
            int surfaceWidth = (int)typeof(TraceViewerBox)
                .GetProperty("SurfaceWidth", Flags)
                .GetValue(viewer);
            double expectedRight = surfaceWidth - 12 - 168 - 40;
            Check("right legend reserves plot space",
                scheduleLeft == 0 &&
                Math.Abs(scheduleRight - expectedRight) < 0.5 &&
                eventLeft == 0 &&
                Math.Abs(eventRight - expectedRight) < 0.5,
                "left=" + scheduleLeft + " right=" + scheduleRight +
                " expected=" + expectedRight + " event=" +
                eventLeft + ".." + eventRight);

            double bandHeight = (double)Field(viewer,
                "_horizontalBandHeight");
            double bandTop = (double)Field(viewer, "_horizontalBandTop");
            double dataTop = (double)Field(viewer, "_dataTop");
            Check("top actor names band",
                bandHeight >= 60 && bandHeight <= 200 &&
                Math.Abs(dataTop - (bandTop + bandHeight + 4)) < 0.5,
                "band=" + bandHeight + " top=" + bandTop +
                " dataTop=" + dataTop);

            var checkHits = (IList)Field(viewer, "_checkHits");
            var actorHits = (IList)Field(viewer, "_actorHits");
            Check("legend lists every actor",
                checkHits.Count == trace.Actors.Count &&
                actorHits.Count == trace.Actors.Count,
                "checks=" + checkHits.Count + " actorHits=" +
                actorHits.Count + " actors=" + trace.Actors.Count);

            object check = HitFor(checkHits, "idle 00", true);
            TraceActor idle = trace.Actors.First(a => a.Name == "idle 00");
            bool initiallyVisible = idle.Visible;
            if (check != null)
            {
                Rectangle rect = HitRect(check);
                Call(viewer, "HandleClick",
                    new Point(rect.Left + rect.Width / 2,
                        rect.Top + rect.Height / 2));
                Application.DoEvents();
            }
            Check("legend check box hides actor",
                check != null && !idle.Visible &&
                _visibilityChanges == 1,
                "visible=" + idle.Visible + " changes=" +
                _visibilityChanges);

            checkHits = (IList)Field(viewer, "_checkHits");
            check = HitFor(checkHits, "idle 00", true);
            if (check != null)
            {
                Rectangle rect = HitRect(check);
                Call(viewer, "HandleClick",
                    new Point(rect.Left + rect.Width / 2,
                        rect.Top + rect.Height / 2));
                Application.DoEvents();
            }
            Check("legend check box restores actor",
                idle.Visible == initiallyVisible &&
                _visibilityChanges == 2,
                "visible=" + idle.Visible + " changes=" +
                _visibilityChanges);

            actorHits = (IList)Field(viewer, "_actorHits");
            object nameHit = HitFor(actorHits, "Philosopher 0", false);
            viewer.ClearSelection();
            if (nameHit != null)
            {
                Rectangle rect = HitRect(nameHit);
                Call(viewer, "HandleClick",
                    new Point(rect.Left + 30, rect.Top + 10));
                Application.DoEvents();
            }
            string selectedName = viewer.Selection != null &&
                                  viewer.Selection.Actor != null
                ? viewer.Selection.Actor.Name : "-";
            string selectedTime = viewer.Selection != null
                ? viewer.Selection.Time.ToString("0.000") : "-";
            Check("legend name selects an instance",
                nameHit != null && selectedName == "Philosopher 0",
                "selected=" + selectedName + " time=" + selectedTime);

            var legendBounds =
                (Rectangle)Field(viewer, "_horizontalLegendBounds");
            var legendRows = (IList)Field(viewer, "_legendRows");
            Rectangle idleCheck = HitRect(HitFor(
                (IList)Field(viewer, "_checkHits"), "idle 00", true));
            Check("legend field bounds cover rows",
                !legendBounds.IsEmpty &&
                legendBounds.Contains(idleCheck) &&
                legendRows.Count == trace.Actors.Count,
                "bounds=" + legendBounds + " rows=" +
                legendRows.Count);

            int before = _visibilityChanges;
            viewer.ShowNoneActors();
            Application.DoEvents();
            Check("legend Show None hides all",
                trace.Actors.All(a => !a.Visible) &&
                _visibilityChanges == before + 1,
                "visible=" + trace.Actors.Count(a => a.Visible) +
                " changes=" + (_visibilityChanges - before));

            TraceActor philosopher = trace.Actors.First(a =>
                a.Name == "Philosopher 0");
            viewer.ShowOnlyActor(philosopher);
            Application.DoEvents();
            Check("legend Show Only keeps one actor",
                philosopher.Visible &&
                trace.Actors.Count(a => a.Visible) == 1 &&
                _visibilityChanges == before + 2,
                "visible=" + trace.Actors.Count(a => a.Visible) +
                " target=" + philosopher.Visible + " changes=" +
                (_visibilityChanges - before));

            viewer.ShowAllActors();
            Application.DoEvents();
            Check("legend Show All restores every actor",
                trace.Actors.All(a => a.Visible) &&
                _visibilityChanges == before + 3,
                "visible=" + trace.Actors.Count(a => a.Visible) +
                " changes=" + (_visibilityChanges - before));

            var menu = (ContextMenuStrip)Call(viewer, "BuildLegendMenu",
                philosopher);
            string menuText = string.Join("|", menu.Items
                .Cast<ToolStripItem>()
                .Where(i => !(i is ToolStripSeparator))
                .Select(i => i.Text).ToArray());
            var plainMenu = (ContextMenuStrip)Call(viewer,
                "BuildLegendMenu", new object[] { null });
            Check("legend context menu items",
                menuText == "Show All|Show None|Show Only Philosopher 0" &&
                plainMenu.Items.Count == 2,
                "items=" + menuText + " plain=" +
                plainMenu.Items.Count);
            menu.Dispose();
            plainMenu.Dispose();

            MethodInfo down = typeof(TraceViewerBox).GetMethod(
                "OnMouseDown", Flags);
            MethodInfo up = typeof(TraceViewerBox).GetMethod(
                "OnMouseUp", Flags);
            Point legendPoint = new Point(legendBounds.Left + 30,
                idleCheck.Top + 4);
            down.Invoke(viewer, new object[]
            {
                new MouseEventArgs(MouseButtons.Right, 1,
                    legendPoint.X, legendPoint.Y, 0),
            });
            bool pending = (bool)Field(viewer, "_legendMenuPending");
            up.Invoke(viewer, new object[]
            {
                new MouseEventArgs(MouseButtons.Right, 1,
                    legendPoint.X, legendPoint.Y, 0),
            });
            bool released = (bool)Field(viewer, "_legendMenuPending");
            SendKeys.SendWait("{ESC}");
            Application.DoEvents();
            Check("right-click legend opens context menu",
                pending && !released,
                "pending=" + pending + " released=" + released);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string dynamicPng =
                "D:/CrawlerLab/output/horizontal-legend-dynamic.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(dynamicPng, ImageFormat.Png);
            }
            Check("dynamic legend screenshot", File.Exists(dynamicPng) &&
                new FileInfo(dynamicPng).Length > 0,
                dynamicPng + " bytes=" + new FileInfo(dynamicPng).Length);

            viewer.ShowDynamicLegend = false;
            Application.DoEvents();
            scheduleRight = (double)Field(viewer, "_scheduleRight");
            checkHits = (IList)Field(viewer, "_checkHits");
            actorHits = (IList)Field(viewer, "_actorHits");
            Check("background mode removes legend field",
                Math.Abs(scheduleRight - (surfaceWidth - 12)) < 0.5 &&
                checkHits.Count == 0 &&
                actorHits.Count == trace.Actors.Count(a => a.Visible),
                "right=" + scheduleRight + " checks=" +
                checkHits.Count + " rowHits=" + actorHits.Count);

            string backgroundPng =
                "D:/CrawlerLab/output/horizontal-legend-background.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(backgroundPng, ImageFormat.Png);
            }
            Check("background legend screenshot",
                File.Exists(backgroundPng) &&
                new FileInfo(backgroundPng).Length > 0,
                backgroundPng + " bytes=" +
                new FileInfo(backgroundPng).Length);

            viewer.ShowDynamicLegend = true;
            viewer.ShowActorNames = false;
            Application.DoEvents();
            bandHeight = (double)Field(viewer,
                "_horizontalBandHeight");
            dataTop = (double)Field(viewer, "_dataTop");
            Check("Show Actor Names hides top band",
                bandHeight == 0 && Math.Abs(dataTop - bandTop) < 0.5,
                "band=" + bandHeight + " dataTop=" + dataTop +
                " bandTop=" + bandTop);
            viewer.ShowActorNames = true;
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
