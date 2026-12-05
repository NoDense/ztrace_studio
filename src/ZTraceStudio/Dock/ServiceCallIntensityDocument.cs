using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Service Call Intensity view: service-call histogram over time. Internal
/// approximation of the official density view (see ServiceCallIntensityPanel).
/// </summary>
public sealed class ServiceCallIntensityDocument : DockContent
{
    public ServiceCallIntensityPanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();
    private readonly ToolStripComboBox _slices = new();
    private readonly string _persistString;
    private bool _syncing;

    public ServiceCallIntensityDocument()
        : this("Service Call Intensity", "ServiceCallIntensity",
            ServiceCallMetric.Intensity)
    {
    }

    public ServiceCallIntensityDocument(string title, string persistString,
        ServiceCallMetric metric)
    {
        _persistString = persistString;
        Text = title;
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
            RenderMode = ToolStripRenderMode.System,
        };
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
            if (_syncing) return;
            Panel.SyncToView = _sync.Checked;
            UpdateRange();
        };
        _slices.DropDownStyle = ComboBoxStyle.DropDownList;
        _slices.Width = 70;
        _slices.ToolTipText = "Slices";
        _slices.Items.AddRange(new object[] { "20", "50", "100", "200" });
        _slices.SelectedIndex = 1;
        _slices.SelectedIndexChanged += (_, _) =>
        {
            if (int.TryParse(Convert.ToString(_slices.SelectedItem),
                    out int slices))
            {
                Panel.Slices = slices;
            }
        };
        var view = new ToolStripDropDownButton("View");
        var fit = new ToolStripMenuItem("Fit Full Trace");
        fit.Click += (_, _) => Panel.FitToFull();
        var syncItem = new ToolStripMenuItem("Sync with Trace View");
        syncItem.Click += (_, _) => _sync.Checked = true;
        view.DropDownItems.Add(fit);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(syncItem);

        tools.Items.Add(_range);
        tools.Items.Add(_sync);
        tools.Items.Add(new ToolStripLabel("Slices"));
        tools.Items.Add(_slices);
        tools.Items.Add(view);

        Panel = new ServiceCallIntensityPanel
        {
            Dock = DockStyle.Fill,
            Metric = metric,
        };
        Panel.RangeChanged += (_, _) =>
        {
            if (_sync.Checked != Panel.SyncToView)
            {
                _syncing = true;
                _sync.Checked = Panel.SyncToView;
                _syncing = false;
            }
            UpdateRange();
        };
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    protected override string GetPersistString() => _persistString;

    public void SetTrace(DemoTrace trace) =>
        Panel.UpdateTrace(trace, preserveState: false);

    public void UpdateTrace(DemoTrace trace, bool preserveState) =>
        Panel.UpdateTrace(trace, preserveState);

    public void SetViewer(TraceViewerBox viewer) => Panel.SetViewer(viewer);

    public void RefreshTimeFormat()
    {
        UpdateRange();
        Panel.Invalidate();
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
