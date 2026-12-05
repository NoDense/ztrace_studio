using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Blocking Time Graph: per-instance blocked time (Response - Execution)
/// plotted with the Actor Instance Graph engine. The official view shows
/// blocking intervals against the scheduling trace; this internal view uses
/// the existing Interference metric and supports Sync/zoom/instance
/// selection (recorded approximation).
/// </summary>
public sealed class BlockingTimeGraphDocument : DockContent
{
    public ActorInstanceGraphPanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();

    public BlockingTimeGraphDocument()
    {
        Text = "Blocking Time Graph";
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
            Padding = new Padding(2),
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

        Panel = new ActorInstanceGraphPanel
        {
            Dock = DockStyle.Fill,
            Metric = ActorGraphMetric.Interference,
        };
        Panel.RangeChanged += (_, _) => UpdateRange();
        Panel.PrimaryActorChanged += (_, _) => UpdateTitle();
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    protected override string GetPersistString() => "BlockingTimeGraph";

    public void SetTrace(DemoTrace trace) =>
        Panel.UpdateTrace(trace, preserveState: false);

    public void UpdateTrace(DemoTrace trace, bool preserveState) =>
        Panel.UpdateTrace(trace, preserveState);

    public void SetViewer(TraceViewerBox viewer) => Panel.SetViewer(viewer);

    public void SetActor(TraceActor actor) => Panel.SelectPrimaryActor(actor);

    public void RefreshTimeFormat()
    {
        UpdateRange();
        Panel.Invalidate();
    }

    private void UpdateTitle()
    {
        Text = string.IsNullOrEmpty(Panel.PrimaryActorName)
            ? "Blocking Time Graph"
            : "Blocking Time Graph - " + Panel.PrimaryActorName;
        TabText = Text;
    }

    private void UpdateRange()
    {
        if (Panel.RangeEnd > Panel.RangeStart)
        {
            _range.Text = TraceFormat.Clock(Panel.RangeStart) + " - " +
                          TraceFormat.Clock(Panel.RangeEnd);
        }
        else
        {
            _range.Text = "";
        }
    }
}
