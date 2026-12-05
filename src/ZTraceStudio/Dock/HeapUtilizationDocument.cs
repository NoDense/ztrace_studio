using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Memory Heap Utilization document with the point-graph toolbar.
/// </summary>
public sealed class HeapUtilizationDocument : DockContent
{
    public HeapUtilizationPanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();

    public event EventHandler<TraceHeapSample> HeapSampleActivated;

    public HeapUtilizationDocument()
    {
        Text = "Memory Heap Utilization";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        var tools = new ToolStrip
        {
            Dock = DockStyle.Top,
            GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Color.White,
            Padding = new Padding(2, 2, 2, 2),
            ImageScalingSize = new Size(16, 16),
            RenderMode = ToolStripRenderMode.System,
        };

        var zoomOut = new ToolStripButton(null,
            IconFactory.Create(IconFactory.Kind.ZoomOut))
        {
            ToolTipText = "Zoom Out",
        };
        zoomOut.Click += (_, _) => Panel.ZoomOut();
        var zoomIn = new ToolStripButton(null,
            IconFactory.Create(IconFactory.Kind.ZoomIn))
        {
            ToolTipText = "Zoom In",
        };
        zoomIn.Click += (_, _) => Panel.ZoomIn();

        _range.ReadOnly = true;
        _range.AutoSize = false;
        _range.Width = 230;
        _range.ToolTipText = "Visible time range";

        _sync.Text = "Sync";
        _sync.CheckOnClick = true;
        _sync.Checked = true;
        _sync.ToolTipText = "Sync the time range with the Trace View";
        _sync.CheckedChanged += (_, _) =>
        {
            Panel.SyncToView = _sync.Checked;
            UpdateRange();
        };

        var view = new ToolStripDropDownButton("View");
        var fit = new ToolStripMenuItem("Fit Full Trace");
        fit.Click += (_, _) => Panel.FitToFull();
        var syncItem = new ToolStripMenuItem("Sync with Trace View")
        {
            CheckOnClick = true,
            Checked = true,
        };
        syncItem.Click += (_, _) => _sync.Checked = syncItem.Checked;
        view.DropDownItems.Add(fit);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(syncItem);
        view.DropDownOpening += (_, _) =>
            syncItem.Checked = _sync.Checked;

        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(_range);
        tools.Items.Add(_sync);
        tools.Items.Add(view);

        Panel = new HeapUtilizationPanel { Dock = DockStyle.Fill };
        Panel.SyncToView = true;
        Panel.RangeChanged += (_, _) => UpdateRange();
        Panel.HeapSampleRequested += (_, sample) =>
            HeapSampleActivated?.Invoke(this, sample);
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    protected override string GetPersistString() => "MemoryHeapUtilization";

    public void UpdateTrace(DemoTrace trace, bool preserveState) =>
        Panel.UpdateTrace(trace, preserveState);

    public void RefreshTimeFormat()
    {
        UpdateRange();
        Panel.Invalidate();
    }

    private void UpdateRange()
    {
        if (Panel.RangeEnd > Panel.RangeStart)
        {
            _range.Text = TraceFormat.Clock(Panel.RangeStart) +
                          " - " + TraceFormat.Clock(Panel.RangeEnd);
        }
        else
        {
            _range.Text = "";
        }
    }
}
