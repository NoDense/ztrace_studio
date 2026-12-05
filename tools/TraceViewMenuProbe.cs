using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class TraceViewMenuProbe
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

    private static ToolStripMenuItem Item(ToolStripMenuItem parent,
        string text)
    {
        return parent.DropDownItems.OfType<ToolStripMenuItem>()
            .FirstOrDefault(i => i.Text == text);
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
                   ClientSize = new Size(940, 700),
                   Text = "Trace View Menu Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetView(trace.Start + 4.0, trace.Start + 5.0);
            viewer.Refresh();
            Application.DoEvents();

            int optionEvents = 0;
            viewer.ViewOptionsChanged += (_, _) => optionEvents++;
            var build = typeof(TraceViewerBox).GetMethod(
                "BuildViewContextMenu", Flags);
            var menu = (ContextMenuStrip)build.Invoke(viewer,
                new object[] { new Point(400, 300) });
            var viewMenu = menu.Items.OfType<ToolStripMenuItem>()
                .FirstOrDefault(i => i.Text == "View");
            Check("View submenu present", viewMenu != null,
                "items=" + string.Join("/",
                    menu.Items.OfType<ToolStripMenuItem>()
                        .Select(i => i.Text).ToArray()));

            var sizeMenu = Item(viewMenu, "Display Size");
            Check("Display Size items",
                sizeMenu != null && sizeMenu.DropDownItems.Count == 4 &&
                sizeMenu.DropDownItems.OfType<ToolStripMenuItem>()
                    .Count(i => i.Checked) == 1 &&
                Item(sizeMenu, "Medium").Checked,
                "items=" + (sizeMenu == null ? 0 :
                    sizeMenu.DropDownItems.Count));

            var modeMenu = Item(viewMenu, "Display Mode");
            Check("Display Mode items",
                modeMenu != null && modeMenu.DropDownItems.Count == 3 &&
                Item(modeMenu, "Gantt").Checked &&
                !Item(modeMenu, "Merged").Enabled,
                "items=" + (modeMenu == null ? 0 :
                    modeMenu.DropDownItems.Count));

            ToolStripMenuItem dynamicLegend =
                Item(viewMenu, "Show Dynamic Legend");
            Check("toggle states",
                dynamicLegend != null && dynamicLegend.Checked &&
                Item(viewMenu, "Show Actor Names").Checked &&
                Item(viewMenu, "Show Events").Checked &&
                Item(viewMenu, "Show Bookmarks").Checked &&
                Item(viewMenu, "Show Event Hotspots").Checked &&
                !Item(viewMenu, "Small Fragment Markers").Checked &&
                !Item(viewMenu, "Instance Lines").Checked,
                "dynamic=" + (dynamicLegend?.Checked) +
                " events=" + Item(viewMenu, "Show Events")?.Checked +
                " bookmarks=" + Item(viewMenu, "Show Bookmarks")?.Checked);

            var hitTestSelection = typeof(TraceViewerBox).GetMethod(
                "HitTestSelection", Flags);
            var labelHits = (System.Collections.IEnumerable)Field(viewer,
                "_labelHits");
            RectangleF labelRect = RectangleF.Empty;
            foreach (object hit in labelHits)
            {
                labelRect = (RectangleF)hit.GetType().GetField("Rect",
                    BindingFlags.Public | BindingFlags.Instance)
                    .GetValue(hit);
                break;
            }
            var labelPoint = new Point(
                (int)(labelRect.Left + labelRect.Width / 2),
                (int)(labelRect.Top + labelRect.Height / 2));
            var beforeHide = (TraceSelectionEventArgs)hitTestSelection
                .Invoke(viewer, new object[] { labelPoint });
            ToolStripMenuItem showEvents = Item(viewMenu, "Show Events");
            showEvents.PerformClick();
            viewer.Refresh();
            Application.DoEvents();
            var afterHide = (TraceSelectionEventArgs)hitTestSelection
                .Invoke(viewer, new object[] { labelPoint });
            Check("label hit before hiding",
                beforeHide != null &&
                beforeHide.Source == TraceSelectionSource.Event,
                "point=" + labelPoint + " text=" +
                (beforeHide?.Label?.Text ?? "null"));
            Check("Show Events hides labels",
                !viewer.ShowEvents && !showEvents.Checked &&
                afterHide == null,
                "value=" + viewer.ShowEvents + " hit=" +
                (afterHide == null ? "null" : afterHide.Source.ToString()));
            showEvents.PerformClick();
            viewer.Refresh();
            Application.DoEvents();

            ToolStripMenuItem showNames = Item(viewMenu,
                "Show Actor Names");
            showNames.PerformClick();
            Check("Show Actor Names toggles",
                !viewer.ShowActorNames && !showNames.Checked,
                "value=" + viewer.ShowActorNames);
            showNames.PerformClick();
            Check("Show Actor Names restored",
                viewer.ShowActorNames && showNames.Checked,
                "value=" + viewer.ShowActorNames);

            var hide = Item(viewMenu, "Hide Empty Actor Columns");
            Check("hide inactive submenu",
                hide != null && hide.Enabled &&
                hide.DropDownItems.Count == 3 &&
                Item(hide, "Never").Checked,
                "items=" + (hide == null ? 0 :
                    hide.DropDownItems.Count));

            ToolStripMenuItem looping =
                Item(viewMenu, "Vertical Looping View");
            ToolStripMenuItem addField = Item(viewMenu, "Add Field...");
            Check("field setup enabled, looping/write disabled",
                looping != null && !looping.Enabled &&
                addField != null && addField.Enabled &&
                Item(viewMenu, "Setup Fields...").Enabled &&
                !Item(viewMenu, "Write Fields to Log...").Enabled,
                "looping=" + (looping == null ? "missing" :
                    looping.Enabled.ToString()) + " add=" +
                (addField == null ? "missing" :
                    addField.Enabled.ToString()));

            // Toggle Show Bookmarks off and confirm it is not drawn or hit.
            var bookmark = new TraceBookmark
            {
                Time = trace.Start + 4.5,
                Name = "Menu mark",
                Comment = "",
            };
            viewer.Bookmarks = new System.Collections.Generic.List<
                TraceBookmark> { bookmark };
            viewer.Refresh();
            Application.DoEvents();
            var mapY = typeof(TraceViewerBox).GetMethod("MapY", Flags);
            double y = (double)mapY.Invoke(viewer, new object[]
            {
                bookmark.Time, viewer.ViewRange.Start, viewer.ViewRange.End,
            });
            int py = (int)Math.Round(y);
            Color shown = Pixel(viewer, 3, py);

            ToolStripMenuItem showBookmarks =
                Item(viewMenu, "Show Bookmarks");
            showBookmarks.PerformClick();
            viewer.Refresh();
            Application.DoEvents();
            Color hidden = Pixel(viewer, 3, py);
            Check("Show Bookmarks toggles property",
                !viewer.ShowBookmarks && !showBookmarks.Checked &&
                optionEvents >= 1,
                "value=" + viewer.ShowBookmarks +
                " events=" + optionEvents);
            Check("hidden bookmark not drawn",
                shown != hidden && shown.G > shown.R && shown.G > shown.B,
                "shown=" + shown + " hidden=" + hidden);
            showBookmarks.PerformClick();

            Item(sizeMenu, "Large").PerformClick();
            Check("Display Size click",
                viewer.DisplaySize == TraceDisplaySize.Large,
                "size=" + viewer.DisplaySize);

            Item(modeMenu, "Compact").PerformClick();
            Check("Display Mode click",
                viewer.FieldDisplayMode == TraceFieldDisplayMode.Compact,
                "mode=" + viewer.FieldDisplayMode);

            ToolStripMenuItem hotspots =
                Item(viewMenu, "Show Event Hotspots");
            hotspots.PerformClick();
            Check("hotspot toggle", !viewer.ShowEventHotspots,
                "value=" + viewer.ShowEventHotspots);
            Item(viewMenu, "Instance Lines").PerformClick();
            Check("instance lines toggle", viewer.ShowInstanceLines,
                "value=" + viewer.ShowInstanceLines);
            Item(hide, "Always").PerformClick();
            Check("hide inactive click",
                viewer.HideInactiveActors == HideInactiveMode.Always,
                "mode=" + viewer.HideInactiveActors);
            Check("options events counted", optionEvents >= 5,
                "events=" + optionEvents);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/trace-view-menu.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);
            menu.Dispose();
            viewer.Bookmarks = null;
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static Color Pixel(Control control, int x, int y)
    {
        using var bitmap = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(bitmap,
            new Rectangle(0, 0, control.Width, control.Height));
        return bitmap.GetPixel(x, y);
    }
}
