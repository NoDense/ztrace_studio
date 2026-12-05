using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;

internal static class QuickFinderProbe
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

    private static T FindControl<T>(Control root) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            var match = child as T;
            if (match != null) return match;
            T nested = FindControl<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private static ToolStripMenuItem FindMenuItem(
        ToolStripItemCollection items, string text)
    {
        foreach (ToolStripItem item in items)
        {
            var menu = item as ToolStripMenuItem;
            if (menu == null) continue;
            if (menu.Text == text) return menu;
            ToolStripMenuItem nested = FindMenuItem(menu.DropDownItems, text);
            if (nested != null) return nested;
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string appData = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData);
        string settingsPath = Path.Combine(appData, "ZTraceStudio",
            "settings.json");
        string autosavePath = Path.Combine(appData, "ZTraceStudio",
            "Layouts", "autosave.layout.xml");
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
            // A remembered layout could leave the trace view hidden; the
            // probe needs the default arrangement for its anchor checks.
            if (File.Exists(autosavePath)) File.Delete(autosavePath);

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();

                ToolStripMenuItem findItem = FindMenuItem(
                    form.MainMenuStrip.Items, "Find...");
                Check("Find... menu shortcut",
                    findItem != null &&
                    findItem.ShortcutKeys ==
                        (Keys.Control | Keys.F),
                    findItem == null ? "missing" :
                        findItem.ShortcutKeys.ToString());

                form.Activate();
                Application.DoEvents();
                var shortcutMessage = new Message();
                object[] shortcutArgs = new object[]
                {
                    shortcutMessage, Keys.Control | Keys.F,
                };
                bool shortcutHandled = (bool)typeof(MenuStrip)
                    .GetMethod("ProcessCmdKey", Flags)
                    .Invoke(form.MainMenuStrip, shortcutArgs);
                Application.DoEvents();
                var quick = (QuickFinderForm)Field(form, "_quickFinder");
                Check("Ctrl+F opens Quick Finder",
                    shortcutHandled && quick != null && quick.Visible,
                    "handled=" + shortcutHandled + " quick=" +
                    (quick != null && quick.Visible));
                if (quick == null || !quick.Visible)
                {
                    Call(form, "ShowQuickFinder");
                    Application.DoEvents();
                    quick = (QuickFinderForm)Field(form, "_quickFinder");
                }
                var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
                TraceViewerBox viewer = traceDoc.Viewer;
                Rectangle anchor = viewer.RectangleToScreen(
                    viewer.ClientRectangle);
                int expectedWidth = Math.Max(300, Math.Min(1000,
                    (int)(anchor.Width * 0.8)));
                int expectedLeft = anchor.Left + anchor.Width / 2 -
                                   expectedWidth / 2;
                Check("quick bar shown over trace view",
                    quick.Visible && quick.TopMost &&
                    quick.FormBorderStyle == FormBorderStyle.None &&
                    quick.Height == 56 &&
                    Math.Abs(quick.Width - expectedWidth) <= 1 &&
                    Math.Abs(quick.Left - expectedLeft) <= 1 &&
                    quick.Top == anchor.Top + 20,
                    "bounds=" + quick.Bounds + " anchor=" + anchor +
                    " expected=" + expectedWidth + "x56@" +
                    expectedLeft + "," + (anchor.Top + 20));

                var countLabel = (Label)Field(quick, "_count");
                var popup = (Form)Field(quick, "_popup");
                var list = (ListView)Field(popup, "_list");
                var query = (TextBox)Field(quick, "_query");
                var pin = (CheckBox)Field(quick, "_pin");
                var popOut = (Button)Field(quick, "_popOutButton");
                var help = (Button)Field(quick, "_helpButton");
                var close = (Button)Field(quick, "_closeButton");
                Check("bar controls",
                    query != null && query.Text.Length == 0 &&
                    countLabel != null && popup != null && pin != null &&
                    pin.Image != null && help.Text == "?" &&
                    popOut.Text == "D" && close.Text == "X",
                    "query='" + query.Text + "' count='" +
                    countLabel.Text + "' help=" + help.Text +
                    " popout=" + popOut.Text + " close=" + close.Text +
                    " pinImage=" + (pin.Image != null));

                Directory.CreateDirectory("D:/CrawlerLab/output");
                using (var barBitmap = new Bitmap(quick.Width,
                           quick.Height))
                {
                    quick.DrawToBitmap(barBitmap,
                        new Rectangle(0, 0, quick.Width,
                            quick.Height));
                    barBitmap.Save(
                        "D:/CrawlerLab/output/quick-finder-empty.png",
                        ImageFormat.Png);
                }

                quick.SetQuery("event thread");
                Application.DoEvents();
                var response = (TraceSearchResponse)Field(quick,
                    "_response");
                Check("event thread counts",
                    response.Total == 853 && quick.ResultCount == 853 &&
                    countLabel.Text == "Found 853 matches",
                    "total=" + response.Total + " rows=" +
                    quick.ResultCount + " label='" +
                    countLabel.Text + "'");
                Check("drop-down columns and rows",
                    popup.Visible && list.Items.Count == 853 &&
                    list.Columns.Count == 4 &&
                    list.Columns[1].Text == "Time" &&
                    list.Columns[2].Text == "Text" &&
                    list.Columns[3].Text == "Description" &&
                    list.Items[0].SubItems[1].Text.Length > 0 &&
                    list.Items[0].SubItems[2].Text.Length > 0 &&
                    list.Items[0].SubItems[3].Text.Length > 0,
                    "visible=" + popup.Visible + " rows=" +
                    list.Items.Count + " cols=" + list.Columns.Count +
                    " first='" +
                    (list.Items.Count > 0
                        ? list.Items[0].SubItems[1].Text + " / " +
                          list.Items[0].SubItems[2].Text
                        : "") + "'");
                Check("drop-down result icons",
                    list.SmallImageList != null &&
                    list.SmallImageList.Images.Count == 12 &&
                    list.Items.Count > 0 &&
                    list.Items[0].ImageIndex == 5,
                    "images=" + (list.SmallImageList != null
                        ? list.SmallImageList.Images.Count : -1) +
                    " first=" + (list.Items.Count > 0
                        ? list.Items[0].ImageIndex : -1));

                TraceSearchResult first =
                    response.Results.Count > 0 ? response.Results[0] : null;
                TraceSearchResult second =
                    response.Results.Count > 1 ? response.Results[1] : null;
                bool moved = quick.FindNext();
                Application.DoEvents();
                long selectedId = viewer.Selection != null &&
                                  viewer.Selection.Label != null
                    ? viewer.Selection.Label.SourceId : 0;
                Check("Find Next selects first match",
                    moved && first != null && selectedId == first.SourceId,
                    "moved=" + moved + " selected=" + selectedId +
                    " expected=" + (first != null
                        ? first.SourceId : 0));
                var resultTip = (ToolTip)Field(quick, "_resultTip");
                Check("Find Next shows result tooltip",
                    resultTip != null &&
                    resultTip.ToolTipTitle == "Event",
                    "title='" + (resultTip != null
                        ? resultTip.ToolTipTitle : "") + "'");
                quick.FindNext();
                Application.DoEvents();
                selectedId = viewer.Selection != null &&
                             viewer.Selection.Label != null
                    ? viewer.Selection.Label.SourceId : 0;
                Check("Find Next advances",
                    second != null && selectedId == second.SourceId,
                    "selected=" + selectedId + " expected=" +
                    (second != null ? second.SourceId : 0));
                quick.FindPrevious();
                Application.DoEvents();
                selectedId = viewer.Selection != null &&
                             viewer.Selection.Label != null
                    ? viewer.Selection.Label.SourceId : 0;
                Check("Find Previous goes back",
                    first != null && selectedId == first.SourceId,
                    "selected=" + selectedId + " expected=" +
                    (first != null ? first.SourceId : 0));

                quick.SetQuery("event context switch");
                Application.DoEvents();
                Check("context switch icon",
                    quick.TotalMatches == 1648 &&
                    list.Items.Count > 0 &&
                    list.Items[0].ImageIndex == 11,
                    "total=" + quick.TotalMatches + " icon=" +
                    (list.Items.Count > 0
                        ? list.Items[0].ImageIndex : -1));

                quick.SetQuery("event zzzzz");
                Application.DoEvents();
                response = (TraceSearchResponse)Field(quick, "_response");
                Check("no match label and hidden drop-down",
                    response.Total == 0 &&
                    countLabel.Text == "Found no matches" &&
                    !popup.Visible,
                    "total=" + response.Total + " label='" +
                    countLabel.Text + "' popup=" + popup.Visible);

                quick.SetQuery("time 1 ms");
                Application.DoEvents();
                response = (TraceSearchResponse)Field(quick, "_response");
                Check("time query single match",
                    response.Total == 1 && quick.ResultCount == 1 &&
                    response.Results.Count == 1 &&
                    response.Results[0].Kind == TraceSearchKind.Timestamp &&
                    countLabel.Text == "Found 1 match",
                    "total=" + response.Total + " kind=" +
                    (response.Results.Count > 0
                        ? response.Results[0].Kind.ToString() : "-") +
                    " label='" + countLabel.Text + "'");

                quick.SetQuery("");
                Application.DoEvents();
                Check("empty query clears counter",
                    countLabel.Text.Length == 0 && !popup.Visible,
                    "label='" + countLabel.Text + "' popup=" +
                    popup.Visible);

                quick.SetQuery("event thread");
                Application.DoEvents();
                quick.Pinned = true;
                Application.DoEvents();
                bool pinnedSaved = LayoutStore.LoadSettings()
                    .FinderPinnedByDefault;
                Check("pin persists",
                    quick.Pinned && pin.Checked && pinnedSaved,
                    "pinned=" + quick.Pinned + " checked=" +
                    pin.Checked + " saved=" + pinnedSaved);

                string png = "D:/CrawlerLab/output/quick-finder.png";
                Directory.CreateDirectory("D:/CrawlerLab/output");
                int width = Math.Max(quick.Width, popup.Width);
                int height = quick.Height + popup.Height;
                using (var bitmap = new Bitmap(width, height))
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        g.Clear(Color.White);
                    }
                    quick.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, quick.Width, quick.Height));
                    popup.DrawToBitmap(bitmap,
                        new Rectangle(0, quick.Height, popup.Width,
                            popup.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("screenshot written", File.Exists(png) &&
                    new FileInfo(png).Length > 0,
                    png + " bytes=" +
                    (File.Exists(png)
                        ? new FileInfo(png).Length.ToString() : "0"));

                Type helpType = typeof(QuickFinderForm).Assembly.GetType(
                    "ZTraceStudio.Dock.HelpViewerForm");
                string syntax = (string)typeof(FinderForm).GetField(
                    "HelpText", BindingFlags.NonPublic |
                                BindingFlags.Static |
                                BindingFlags.Public).GetValue(null);
                using (var sheet = (Form)Activator.CreateInstance(
                    helpType,
                    BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic,
                    null,
                    new object[] { "Quick Finder Cheat Sheet", syntax },
                    null))
                {
                    sheet.Show();
                    Application.DoEvents();
                    TextBox helpText = FindControl<TextBox>(sheet);
                    Check("cheat sheet",
                        sheet.Text == "Quick Finder Cheat Sheet" &&
                        helpText != null &&
                        helpText.Text.Contains("Where clauses") &&
                        helpText.ReadOnly,
                        "title=" + sheet.Text + " readonly=" +
                        (helpText != null && helpText.ReadOnly));
                    string helpPng =
                        "D:/CrawlerLab/output/quick-finder-help.png";
                    using (var bitmap = new Bitmap(sheet.Width,
                               sheet.Height))
                    {
                        sheet.DrawToBitmap(bitmap,
                            new Rectangle(0, 0, sheet.Width,
                                sheet.Height));
                        bitmap.Save(helpPng, ImageFormat.Png);
                    }
                    sheet.Close();
                }

                popOut.PerformClick();
                Application.DoEvents();
                var finder = (FinderForm)Field(form, "_finder");
                Check("D detaches to full Finder",
                    finder != null && finder.Visible && !quick.Visible &&
                    finder.TotalMatches == 853,
                    "finderVisible=" +
                    (finder != null && finder.Visible) +
                    " total=" + (finder != null
                        ? finder.TotalMatches : -1) +
                    " quickVisible=" + quick.Visible);

                // Pin semantics: the bar survives focus loss while the
                // transient result drop-down closes; an unpinned bar
                // closes on focus loss.
                Call(form, "ShowQuickFinder");
                Application.DoEvents();
                quick = (QuickFinderForm)Field(form, "_quickFinder");
                quick.SetQuery("event thread");
                Application.DoEvents();
                popup = (Form)Field(quick, "_popup");
                quick.Pinned = true;
                Application.DoEvents();
                using (var dummy = new Form())
                {
                    dummy.Show();
                    dummy.Activate();
                    Application.DoEvents();
                    Call(quick, "CheckFocusLoss");
                    Application.DoEvents();
                    Check("pinned bar hides drop-down on focus loss",
                        quick.Visible && !popup.Visible,
                        "quick=" + quick.Visible + " popup=" +
                        popup.Visible);
                    quick.SetTrace((DemoTrace)Field(quick, "_trace"));
                    Application.DoEvents();
                    Check("refresh keeps dismissed drop-down",
                        quick.Visible && !popup.Visible &&
                        quick.ResultCount == 853 &&
                        countLabel.Text == "Found 853 matches",
                        "quick=" + quick.Visible + " popup=" +
                        popup.Visible + " rows=" + quick.ResultCount +
                        " label='" + countLabel.Text + "'");
                    dummy.Close();
                }

                quick.Pinned = false;
                Application.DoEvents();
                using (var dummy = new Form())
                {
                    dummy.Show();
                    dummy.Activate();
                    Application.DoEvents();
                    Call(quick, "CheckFocusLoss");
                    Application.DoEvents();
                    Check("unpinned bar closes on focus loss",
                        !quick.Visible,
                        "quick=" + quick.Visible + " query='" +
                        quick.Query + "'");
                    dummy.Close();
                }
                quick.Pinned = false;
                Application.DoEvents();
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
                if (settingsBackup != null)
                {
                    File.Copy(settingsBackup, settingsPath, true);
                    File.Delete(settingsBackup);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
                }
                else if (File.Exists(autosavePath))
                {
                    File.Delete(autosavePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("settings restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
