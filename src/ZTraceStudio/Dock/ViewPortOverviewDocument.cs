using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official View Port Overview (floating tool window): polls the current
/// view ranges and shows one rectangle per distinct range. The View menu
/// refreshes immediately; a 750 ms timer keeps shared/synchronized ports
/// up to date while the window is visible.
/// </summary>
public sealed class ViewPortOverviewDocument : DockContent
{
    public ViewPortOverviewPanel Panel { get; }

    private readonly Timer _timer = new() { Interval = 750 };
    private DemoTrace _trace;
    private bool _disposed;

    public Func<IReadOnlyList<ViewPortInfo>> Provider { get; set; }

    public ViewPortOverviewDocument()
    {
        Text = "View Port Overview";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        MinimumSize = new Size(300, 200);
        ClientSize = new Size(600, 250);
        Padding = new Padding(2);

        var menu = new MenuStrip
        {
            Dock = DockStyle.Top,
            BackColor = Color.White,
            Padding = new Padding(2, 0, 0, 0),
        };
        var view = new ToolStripMenuItem("View");
        var refresh = new ToolStripMenuItem("Refresh", null,
            (_, _) => RefreshPorts());
        view.DropDownItems.Add(refresh);
        menu.Items.Add(view);

        Panel = new ViewPortOverviewPanel { Dock = DockStyle.Fill };
        Controls.Add(Panel);
        Controls.Add(menu);
        _timer.Tick += (_, _) =>
        {
            if (Visible) RefreshPorts();
        };
        // A never-shown document must not keep a native timer (and through
        // Provider the owning MainForm/trace) alive after the window closes.
        VisibleChanged += (_, _) =>
        {
            if (_disposed) return;
            if (Visible)
            {
                RefreshPorts();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    protected override string GetPersistString() => "ViewPortOverview";

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        RefreshPorts();
    }

    public void RefreshPorts()
    {
        IReadOnlyList<ViewPortInfo> ports = Provider?.Invoke();
        Panel.SetContent(_trace, ports);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
