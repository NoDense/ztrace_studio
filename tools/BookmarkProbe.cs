using System;
using System.Collections.Generic;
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

internal static class BookmarkProbe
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

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string probeDir = Path.Combine(Path.GetTempPath(),
            "ztrace_bookmark_probe");
        Directory.CreateDirectory(probeDir);
        string exportPath = Path.Combine(probeDir, "export.bookmarks.json");
        string xmlPath = Path.Combine(probeDir, "export.bmkxml");
        string clampPath = Path.Combine(probeDir, "clamp.bookmarks.json");
        string badPath = Path.Combine(probeDir, "bad.json");
        string badXmlPath = Path.Combine(probeDir, "bad.bmkxml");
        string bookmarksStore = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "bookmarks.json");
        string backup = File.Exists(bookmarksStore)
            ? Path.GetTempFileName()
            : null;
        if (backup != null) File.Copy(bookmarksStore, backup, true);

        try
        {
            var source = new List<TraceBookmark>
            {
                new TraceBookmark
                {
                    Time = 5.25, Name = "Alpha", Comment = "first note",
                },
                new TraceBookmark
                {
                    Time = 7.5, Name = "Beta", Comment = "second note",
                },
            };
            BookmarkFile.Save(exportPath, source);
            List<TraceBookmark> loaded = BookmarkFile.Load(exportPath);
            Check("file roundtrip count", loaded.Count == 2,
                "count=" + loaded.Count);
            Check("file roundtrip values",
                loaded[0].Name == "Alpha" &&
                Math.Abs(loaded[0].Time - 5.25) < 1e-12 &&
                loaded[0].Comment == "first note" &&
                loaded[1].Name == "Beta",
                string.Join("; ", loaded.Select(b => b.Name + "@" +
                    b.Time.ToString("0.###") + "(" + b.Comment + ")")));

            BookmarkFile.Save(xmlPath, source);
            string xml = File.ReadAllText(xmlPath);
            Check("official xml format",
                xml.Contains("<Bookmarks mode=\"fmt-abs\">") &&
                xml.Contains("<Timestamp>0:05.250.000</Timestamp>") &&
                xml.Contains("<Name>Alpha</Name>") &&
                xml.Contains("<Comment>first note</Comment>"),
                xml.Replace("\r", "").Replace("\n", ""));
            List<TraceBookmark> xmlLoaded = BookmarkFile.Load(xmlPath);
            Check("official xml roundtrip",
                xmlLoaded.Count == 2 &&
                Math.Abs(xmlLoaded[0].Time - 5.25) < 1e-9 &&
                xmlLoaded[0].Name == "Alpha" &&
                xmlLoaded[1].Comment == "second note",
                string.Join("; ", xmlLoaded.Select(b => b.Name + "@" +
                    b.Time.ToString("0.######"))));

            File.WriteAllText(badXmlPath,
                "<Bookmarks mode=\"nt-abs\"><Bookmark>" +
                "<Timestamp>1</Timestamp><Name>x</Name>" +
                "<Comment/></Bookmark></Bookmarks>");
            bool badXml = false;
            try
            {
                BookmarkFile.Load(badXmlPath);
            }
            catch (InvalidDataException ex)
            {
                badXml = ex.Message.Contains("fmt-abs");
            }
            Check("unsupported xml mode rejected", badXml, badXmlPath);

            File.WriteAllText(badPath, "{ not json");
            bool rejected = false;
            try
            {
                BookmarkFile.Load(badPath);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Check("invalid json rejected", rejected, badPath);

            File.WriteAllText(badPath, "[]");
            rejected = false;
            try
            {
                BookmarkFile.Load(badPath);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Check("non bookmark file rejected", rejected, "bare array");

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();

                var traceDoc = (TraceViewDocument)Field(form,
                    "_traceDoc");
                var viewer = traceDoc.Viewer;
                var bookmarks = (List<TraceBookmark>)Field(form,
                    "_bookmarks");
                var selection = (SelectionDetailsPanel)Field(form,
                    "_selection");
                var status = (ToolStripStatusLabel)Field(form, "_status");

                bookmarks.Clear();
                var mark = new TraceBookmark
                {
                    Time = viewer.ViewRange.Start + 0.5,
                    Name = "Probe mark",
                    Comment = "canvas note",
                };
                var second = new TraceBookmark
                {
                    Time = mark.Time + 0.3,
                    Name = "Second mark",
                    Comment = "",
                };
                bookmarks.Add(mark);
                bookmarks.Add(second);
                viewer.Bookmarks = bookmarks;
                viewer.SetView(mark.Time - 0.5, mark.Time + 0.5);
                viewer.Refresh();
                Application.DoEvents();

                var mapY = typeof(TraceViewerBox).GetMethod("MapY", Flags);
                double y = (double)mapY.Invoke(viewer, new object[]
                {
                    mark.Time, viewer.ViewRange.Start, viewer.ViewRange.End,
                });
                var flagPoint = new Point(3, (int)Math.Round(y));
                var hitTest = typeof(TraceViewerBox).GetMethod(
                    "HitTestBookmark", Flags);
                TraceBookmark hit = (TraceBookmark)hitTest.Invoke(viewer,
                    new object[] { flagPoint });
                Check("bookmark hit test", ReferenceEquals(hit, mark),
                    "hit=" + (hit?.Name ?? "null") +
                    " point=" + flagPoint);

                var down = typeof(TraceViewerBox).GetMethod("OnMouseDown",
                    Flags);
                down.Invoke(viewer, new object[]
                {
                    new MouseEventArgs(MouseButtons.Left, 1, flagPoint.X,
                        flagPoint.Y, 0),
                });
                Application.DoEvents();
                Check("click selects bookmark",
                    viewer.Selection != null &&
                    viewer.Selection.Source == TraceSelectionSource.Bookmark &&
                    ReferenceEquals(viewer.SelectedBookmark, mark),
                    "source=" + viewer.Selection?.Source +
                    " bookmark=" + viewer.SelectedBookmark?.Name);
                Check("status shows bookmark",
                    status.Text.Contains("Bookmark: Probe mark"),
                    "status=" + status.Text);

                var tree = (TreeView)Field(selection, "_tree");
                TreeNode root = tree.Nodes.Cast<TreeNode>().FirstOrDefault(
                    n => n.Text.StartsWith("Bookmark:"));
                Check("selection details bookmark root",
                    root != null && root.Text == "Bookmark: Probe mark" &&
                    ReferenceEquals(root.Tag, mark) &&
                    selection.Text == "Selection Details - Bookmark",
                    "root=" + (root?.Text ?? "missing") +
                    " title=" + selection.Text);
                Check("selection details bookmark rows",
                    root != null && root.Nodes.Count == 2 &&
                    root.Nodes[0].Text.StartsWith("Time: ") &&
                    root.Nodes[0].Tag is double &&
                    root.Nodes[1].Text == "Comment: canvas note",
                    "children=" + (root == null ? 0 : root.Nodes.Count));

                var buildMenu = typeof(TraceViewerBox).GetMethod(
                    "BuildViewContextMenu", Flags);
                var menu = (ContextMenuStrip)buildMenu.Invoke(viewer,
                    new object[] { flagPoint });
                var timeMenu = menu.Items.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text == "Time");
                var remove = timeMenu?.DropDownItems
                    .OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text ==
                        "Remove Bookmark Probe mark");
                Check("context menu remove item", remove != null,
                    "items=" + string.Join("/", timeMenu == null
                        ? new string[0]
                        : timeMenu.DropDownItems.OfType<ToolStripMenuItem>()
                            .Select(i => i.Text).ToArray()));
                if (remove != null)
                {
                    remove.PerformClick();
                    Application.DoEvents();
                }
                Check("remove bookmark clears it",
                    !bookmarks.Contains(mark) &&
                    viewer.SelectedBookmark == null &&
                    bookmarks.Count == 1,
                    "count=" + bookmarks.Count + " selected=" +
                    (viewer.SelectedBookmark == null
                        ? "none" : viewer.SelectedBookmark.Name));
                menu.Dispose();

                int exported = form.ExportBookmarksTo(exportPath);
                Check("export current bookmarks", exported == 1,
                    "exported=" + exported);
                List<TraceBookmark> exportedList =
                    BookmarkFile.Load(exportPath);
                Check("export file contents",
                    exportedList.Count == 1 &&
                    exportedList[0].Name == "Second mark",
                    "count=" + exportedList.Count + " name=" +
                    (exportedList.Count > 0
                        ? exportedList[0].Name : "none"));

                bookmarks.Clear();
                int imported = form.ImportBookmarksFrom(exportPath);
                Check("import adds bookmarks",
                    imported == 1 && bookmarks.Count == 1 &&
                    bookmarks[0].Name == "Second mark",
                    "imported=" + imported + " count=" + bookmarks.Count);
                int again = form.ImportBookmarksFrom(exportPath);
                Check("duplicate import skipped", again == 0 &&
                    bookmarks.Count == 1, "added=" + again +
                    " count=" + bookmarks.Count);

                bookmarks.Clear();
                int xmlImported = form.ImportBookmarksFrom(xmlPath);
                Check("import official xml",
                    xmlImported == 2 && bookmarks.Count == 2 &&
                    bookmarks[0].Name == "Alpha" &&
                    Math.Abs(bookmarks[0].Time - 5.25) < 1e-9,
                    "imported=" + xmlImported + " count=" +
                    bookmarks.Count);

                BookmarkFile.Save(clampPath, new[]
                {
                    new TraceBookmark { Time = -5, Name = "Low" },
                    new TraceBookmark { Time = 9999, Name = "High" },
                });
                bookmarks.Clear();
                int clamped = form.ImportBookmarksFrom(clampPath);
                DemoTrace trace = (DemoTrace)Field(form, "_trace");
                Check("import clamps to trace",
                    clamped == 2 &&
                    Math.Abs(bookmarks[0].Time - trace.Start) < 1e-12 &&
                    Math.Abs(bookmarks[1].Time - trace.End) < 1e-12,
                    string.Join("; ", bookmarks.Select(b => b.Name + "@" +
                        b.Time.ToString("0.000000"))));

                int before = bookmarks.Count;
                bool badRejected = false;
                try
                {
                    form.ImportBookmarksFrom(badPath);
                }
                catch (InvalidDataException)
                {
                    badRejected = true;
                }
                Check("bad import leaves bookmarks",
                    badRejected && bookmarks.Count == before,
                    "rejected=" + badRejected + " count=" +
                    bookmarks.Count);

                bookmarks.Clear();
                bookmarks.Add(mark);
                viewer.Invalidate();
                Application.DoEvents();

                var organizer = new BookmarkOrganizerForm(
                    new List<TraceBookmark>
                    {
                        new TraceBookmark
                        {
                            Time = 1.0, Name = "First", Comment = "",
                        },
                        new TraceBookmark
                        {
                            Time = 2.0, Name = "Later", Comment = "",
                        },
                    }, () => { }, bookmark =>
                    {
                        navigated = bookmark.Name;
                    });
                organizer.Show();
                Application.DoEvents();
                var list = (ListBox)Field(organizer, "_list");
                list.SelectedIndex = 1;
                Application.DoEvents();
                Check("organizer navigation", navigated == "Later",
                    "navigated=" + (navigated ?? "null"));
                organizer.Close();

                // Horizontal flag: 6 px around the top-edge marker.
                viewer.Vertical = false;
                viewer.SetView(mark.Time - 0.5, mark.Time + 0.5);
                viewer.Refresh();
                Application.DoEvents();
                var mapX = typeof(TraceViewerBox).GetMethod("MapX", Flags);
                double scheduleLeft = (double)Field(viewer,
                    "_scheduleLeft");
                // The horizontal dynamic legend reserves the right-side
                // actor field; hit testing uses _scheduleRight, not the
                // raw surface edge.
                double scheduleRight = (double)Field(viewer,
                    "_scheduleRight");
                double dataTop = (double)Field(viewer, "_dataTop");
                double x = (double)mapX.Invoke(viewer, new object[]
                {
                    mark.Time, viewer.ViewRange.Start,
                    viewer.ViewRange.End, scheduleLeft, scheduleRight,
                });
                var horizontalPoint = new Point((int)Math.Round(x),
                    (int)Math.Round(dataTop + 3));
                TraceBookmark horizontalHit =
                    (TraceBookmark)hitTest.Invoke(viewer,
                        new object[] { horizontalPoint });
                Check("horizontal bookmark hit test",
                    ReferenceEquals(horizontalHit, mark),
                    "hit=" + (horizontalHit?.Name ?? "null") +
                    " point=" + horizontalPoint);

                viewer.Vertical = true;
                viewer.SetView(mark.Time - 0.5, mark.Time + 0.5);
                viewer.SelectBookmark(mark);
                // Hide the playhead band so the screenshot shows both the
                // selection glow and the dashed bookmark line.
                viewer.ClearTimeSelection();
                viewer.SetView(mark.Time - 0.1, mark.Time + 0.9);
                viewer.Refresh();
                Application.DoEvents();
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png =
                    "D:/CrawlerLab/output/bookmarks-probe.png";
                using (var bitmap = new Bitmap(viewer.Width,
                           viewer.Height))
                {
                    viewer.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, viewer.Width,
                            viewer.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("screenshot written", File.Exists(png) &&
                    new FileInfo(png).Length > 0,
                    png + " bytes=" + new FileInfo(png).Length);
            }
        }
        catch (Exception ex)
        {
            Check("probe exception", false, ex.ToString());
        }
        finally
        {
            try
            {
                if (backup != null)
                {
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(bookmarksStore));
                    File.Copy(backup, bookmarksStore, true);
                    File.Delete(backup);
                }
                else if (File.Exists(bookmarksStore))
                {
                    File.Delete(bookmarksStore);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("bookmark store restore failed: " +
                                  ex.Message);
            }
            try
            {
                Directory.Delete(probeDir, true);
            }
            catch
            {
                // Probe temp files are best-effort.
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static string navigated;
}
