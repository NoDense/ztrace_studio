using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Actor Instance Graphs view with its toolbar: zoom, visible
/// time range, Sync, View menu and the timing-property selector.
/// </summary>
public sealed class ActorInstanceGraphDocument : DockContent
{
    public ActorInstanceGraphPanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();
    private readonly ToolStripComboBox _metric = new();

    public ActorInstanceGraphDocument()
    {
        Text = "Actor Instance Graphs";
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
        _sync.Checked = false;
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
            Checked = false,
        };
        syncItem.Click += (_, _) => _sync.Checked = syncItem.Checked;
        view.DropDownItems.Add(fit);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(syncItem);
        view.DropDownOpening += (_, _) =>
            syncItem.Checked = _sync.Checked;

        _metric.DropDownStyle = ComboBoxStyle.DropDownList;
        _metric.Width = 132;
        _metric.ToolTipText = "Timing property";
        for (int i = 0; i < Enum.GetValues(
            typeof(ActorGraphMetric)).Length; i++)
        {
            _metric.Items.Add(ActorInstanceGraphPanel.MetricLabel(
                (ActorGraphMetric)i));
        }
        _metric.SelectedIndex = 0;
        _metric.SelectedIndexChanged += (_, _) =>
        {
            if (_metric.SelectedIndex >= 0)
            {
                Panel.Metric =
                    (ActorGraphMetric)_metric.SelectedIndex;
            }
        };

        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(_range);
        tools.Items.Add(_sync);
        tools.Items.Add(view);
        tools.Items.Add(_metric);

        Panel = new ActorInstanceGraphPanel { Dock = DockStyle.Fill };
        Panel.RangeChanged += (_, _) => UpdateRange();
        Panel.PrimaryActorChanged += (_, _) => UpdateTitle();
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    private void UpdateTitle()
    {
        Text = string.IsNullOrEmpty(Panel.PrimaryActorName)
            ? "Actor Instance Graphs"
            : "Actor Instance Graphs - " + Panel.PrimaryActorName;
        TabText = Text;
    }

    protected override string GetPersistString() => "ActorGraphs";

    /// <summary>Refreshes the range/clock text after a Time Format change.</summary>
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
