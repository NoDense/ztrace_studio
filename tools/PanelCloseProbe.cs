using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio;
using ZTraceStudio.Dock;

/// <summary>
/// Regression probe for the docked sub-pane headers: the DockPanel must be
/// laid out in the free area between the main toolbar and the status bar so
/// pane captions / document tab strips (and their close buttons) stay visible
/// and each panel can be closed on its own.
/// </summary>
internal static class PanelCloseProbe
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

    private static Rectangle ScreenRect(Control control)
    {
        return control.RectangleToScreen(control.ClientRectangle);
    }

    private static string R(Rectangle r)
    {
        return r.X + "," + r.Y + " " + r.Width + "x" + r.Height;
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
            Run();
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
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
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

    private static void Run()
    {
        using var form = new MainForm();
        form.Show();
        Application.DoEvents();
        // The Shown handler restores the window bounds and the autosave
        // layout asynchronously through BeginInvoke; pump a few frames.
        for (int i = 0; i < 15; i++)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(30);
        }

        var dock = (DockPanel)Field(form, "_dock");
        var menu = form.MainMenuStrip;
        ToolStrip toolbar = form.Controls.OfType<ToolStrip>()
            .FirstOrDefault(t => !(t is MenuStrip) && !(t is StatusStrip));
        StatusStrip status = form.Controls.OfType<StatusStrip>()
            .FirstOrDefault();
        foreach (Control child in form.Controls)
        {
            Console.WriteLine("child " + child.GetType().Name + " " +
                              R(child.Bounds) + " dock=" + child.Dock);
        }
        Console.WriteLine("dock screen=" + R(ScreenRect(dock)) +
                          " toolbar=" + R(ScreenRect(toolbar)) +
                          " status=" + R(ScreenRect(status)));

        Rectangle toolbarScreen = ScreenRect(toolbar);
        Rectangle statusScreen = ScreenRect(status);
        Rectangle dockScreen = ScreenRect(dock);
        Check("dock starts below the main toolbar",
            dockScreen.Top >= toolbarScreen.Bottom,
            "dock.Top=" + dockScreen.Top + " toolbar.Bottom=" +
            toolbarScreen.Bottom);
        Check("dock ends above the status bar",
            dockScreen.Bottom <= statusScreen.Top,
            "dock.Bottom=" + dockScreen.Bottom + " status.Top=" +
            statusScreen.Top);
        Check("menu strip is above the dock",
            dockScreen.Top >= menu.Bottom,
            "dock.Top=" + dockScreen.Top + " menu.Bottom=" +
            menu.Bottom);

        var panes = new List<DockPane>();
        foreach (DockPane pane in dock.Panes)
        {
            if (!pane.IsHidden) panes.Add(pane);
        }
        Console.WriteLine("visible panes=" + panes.Count);

        DockPane captionedPane = null;
        DockPane documentPane = null;
        foreach (DockPane pane in panes)
        {
            if (pane.DockState == DockState.Float) continue;
            string active = (pane.ActiveContent as DockContent)?.Text ??
                            pane.ActiveContent?.DockHandler.TabText ?? "";
            Console.WriteLine("pane state=" + pane.DockState +
                              " active='" + active + "' contents=" +
                              pane.DisplayingContents.Count +
                              " bounds=" + R(ScreenRect(pane)));
            if (pane.DockState == DockState.Document)
            {
                Control strip = pane.TabStripControl;
                Rectangle stripRect = ScreenRect(strip);
                Console.WriteLine("  strip " + R(stripRect) +
                                  " visible=" + strip.Visible);
                Check("document tab strip '" + active +
                      "' is visible and clear of the toolbar",
                    strip.Visible && stripRect.Width > 0 &&
                    stripRect.Height > 0 &&
                    !stripRect.IntersectsWith(toolbarScreen),
                    "strip=" + R(stripRect) + " visible=" + strip.Visible);
                if (pane.DisplayingContents.Count > 1 && documentPane == null)
                    documentPane = pane;
            }
            else if (pane.DockState == DockState.DockLeft ||
                     pane.DockState == DockState.DockRight ||
                     pane.DockState == DockState.DockTop ||
                     pane.DockState == DockState.DockBottom)
            {
                Control caption = (Control)typeof(DockPane)
                    .GetProperty("CaptionControl", Flags).GetValue(pane);
                Rectangle captionRect = ScreenRect(caption);
                Console.WriteLine("  caption " + R(captionRect) +
                                  " visible=" + caption.Visible);
                Check("pane caption '" + active +
                      "' is visible and clear of the toolbar",
                    caption.Visible && captionRect.Width > 0 &&
                    captionRect.Height > 0 &&
                    !captionRect.IntersectsWith(toolbarScreen),
                    "caption=" + R(captionRect) + " visible=" +
                    caption.Visible);
                var buttons = caption.Controls.OfType<InertButtonBase>()
                    .Where(b => b.Visible).ToList();
                Console.WriteLine("  caption buttons=" + buttons.Count);
                Check("pane caption '" + active +
                      "' exposes a visible close button",
                    buttons.Count >= 1,
                    "buttons=" + buttons.Count);
                if (captionedPane == null &&
                    pane.DockState == DockState.DockBottom)
                    captionedPane = pane;
            }
        }

        // 1. Close a captioned tool-window pane through its real caption
        // close button; the other panes must stay visible.
        if (captionedPane != null)
        {
            var content = (DockContent)captionedPane.ActiveContent;
            string name = content.Text;
            int visibleBefore = CountVisiblePanels(form);
            Control caption = (Control)typeof(DockPane)
                .GetProperty("CaptionControl", Flags)
                .GetValue(captionedPane);
            var buttons = caption.Controls.OfType<InertButtonBase>()
                .Where(b => b.Visible).ToList();
            InertButtonBase close = null;
            // The VS2013 caption keeps its close button in m_buttonClose.
            FieldInfo closeField = caption.GetType().GetField(
                "m_buttonClose", Flags);
            if (closeField != null)
                close = closeField.GetValue(caption) as InertButtonBase;
            if (close == null)
            {
                close = buttons.LastOrDefault();
            }
            Check("caption close button resolved for '" + name + "'",
                close != null && close.Visible && close.Width > 0, "btn");
            if (close != null)
            {
                // InertButtonBase is a Control (not a Button); raise the
                // same Click event the mouse would raise.
                typeof(Control).GetMethod("OnClick", Flags)
                    .Invoke(close, new object[] { EventArgs.Empty });
                Application.DoEvents();
                for (int i = 0; i < 4; i++)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
                Check("caption close hides only '" + name + "'",
                    !content.Visible && CountVisiblePanels(form) ==
                    visibleBefore - 1,
                    "visible=" + content.Visible + " before=" +
                    visibleBefore + " after=" + CountVisiblePanels(form));
                typeof(MainForm).GetMethod("ShowPanel", Flags)
                    .Invoke(form, new object[] { content });
                Application.DoEvents();
                Check("closed caption pane can be reopened", content.Visible,
                    "visible=" + content.Visible);
                Application.DoEvents();
            }
        }

        // 2. Close one tab of a multi-tab document pane through the tab
        // strip's own TryCloseTab path; the other tabs must survive.
        if (documentPane != null)
        {
            DockContent target = null;
            for (int i = 0; i < documentPane.DisplayingContents.Count; i++)
            {
                var candidate = documentPane.DisplayingContents[i]
                    as DockContent;
                if (candidate != null && candidate.CloseButton)
                {
                    target = candidate;
                    break;
                }
            }
            if (target != null)
            {
                DockPaneDocumentTabClose(documentPane, target);
                Application.DoEvents();
                for (int i = 0; i < 4; i++)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
                Check("tab close hides only '" + target.Text + "'",
                    !target.Visible &&
                    documentPane.DisplayingContents.Count > 0,
                    "visible=" + target.Visible + " remaining=" +
                    documentPane.DisplayingContents.Count);
                typeof(MainForm).GetMethod("ShowPanel", Flags)
                    .Invoke(form, new object[] { target });
                Application.DoEvents();
                Check("closed document tab can be reopened",
                    target.Visible, "visible=" + target.Visible);
            }
        }

        // 3. Every closeable visible DockContent (other than the pinned
        // main Trace View) must hide when closed on its own and leave the
        // others untouched. Try the active content pieces one at a time.
        int guard = 0;
        while (guard++ < 40)
        {
            var candidate = FindActiveCloseable(form);
            if (candidate == null) break;
            DockPane pane = candidate.DockHandler.Pane;
            string name = candidate.Text;
            int visibleBefore = CountVisiblePanels(form);
            int siblings = pane.DisplayingContents.Count;
            var others = VisibleContents(form)
                .Where(c => !ReferenceEquals(c, candidate)).ToList();
            typeof(DockPane).GetMethod("CloseContent", Flags)
                .Invoke(pane, new object[] { candidate });
            Application.DoEvents();
            int visibleAfter = CountVisiblePanels(form);
            bool othersKept = others.All(c => c.Visible);
            int expected = siblings > 1 ? visibleBefore : visibleBefore - 1;
            Check("individual close '" + name + "'",
                !candidate.Visible && othersKept &&
                visibleAfter == expected,
                "before=" + visibleBefore + " after=" + visibleAfter +
                " siblings=" + siblings + " othersKept=" + othersKept);
        }
        var traceDoc = (DockContent)Field(form, "_traceDoc");
        Check("every visible panel was closed individually",
            CountVisiblePanels(form) == 0 && !traceDoc.Visible,
            "visible=" + CountVisiblePanels(form) + " traceView=" +
            traceDoc.Visible);
        typeof(MainForm).GetMethod("ShowPanel", Flags)
            .Invoke(form, new object[] { traceDoc });
        Application.DoEvents();
        Check("main Trace View reopens from Views after closing",
            traceDoc.Visible && CountVisiblePanels(form) == 1,
            "visible=" + traceDoc.Visible);

        form.Close();
    }

    private static void DockPaneDocumentTabClose(DockPane pane,
        DockContent target)
    {
        // Index in the pane's tab list (Tabs is protected but the pane's
        // DisplayingContents order is the tab order).
        int index = -1;
        for (int i = 0; i < pane.DisplayingContents.Count; i++)
        {
            if (ReferenceEquals(pane.DisplayingContents[i], target))
            {
                index = i;
                break;
            }
        }
        MethodInfo tryClose = pane.TabStripControl.GetType()
            .GetMethod("TryCloseTab", Flags);
        if (tryClose == null)
            throw new MissingMethodException("TryCloseTab");
        tryClose.Invoke(pane.TabStripControl, new object[] { index });
    }

    private static DockContent FindActiveCloseable(MainForm form)
    {
        var dock = (DockPanel)Field(form, "_dock");
        foreach (DockPane pane in dock.Panes)
        {
            if (pane.IsHidden) continue;
            for (int i = 0; i < pane.DisplayingContents.Count; i++)
            {
                var content = pane.DisplayingContents[i] as DockContent;
                if (content == null || !content.Visible) continue;
                if (!content.CloseButton) continue;
                return content;
            }
        }
        return null;
    }

    private static int CountVisiblePanels(MainForm form)
    {
        var dock = (DockPanel)Field(form, "_dock");
        int count = 0;
        foreach (IDockContent item in dock.Contents)
        {
            var content = item as DockContent;
            if (content != null && content.Visible) count++;
        }
        return count;
    }

    private static List<DockContent> VisibleContents(MainForm form)
    {
        var dock = (DockPanel)Field(form, "_dock");
        var result = new List<DockContent>();
        foreach (IDockContent item in dock.Contents)
        {
            var content = item as DockContent;
            if (content != null && content.Visible) result.Add(content);
        }
        return result;
    }
}
