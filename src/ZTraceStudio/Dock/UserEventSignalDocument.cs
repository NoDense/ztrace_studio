using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official User Event Signal Plot document: zoom, visible range, Sync and
/// the view's View menu. Signal Setup is opened from the View menu, as in
/// the official 4.12 view.
/// </summary>
public sealed class UserEventSignalDocument : DockContent
{
    public UserEventSignalPanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();
    private readonly ToolStripMenuItem _basicModeItem;
    private readonly ToolStripMenuItem _advancedModeItem;
    private readonly ToolStripMenuItem _setupItem;
    private UserEventSignalSetupForm _setupForm;

    public event EventHandler<TraceLogEntry> EventActivated;

    public UserEventSignalDocument()
    {
        Text = "User Event Signal Plot";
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

        // The official signal plot starts with Sync enabled (the screenshot
        // shows the checked state); the Trace View range is the default.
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
        var setup = new ToolStripMenuItem("Signal Setup...");
        setup.Click += (_, _) => ShowSignalSetup();
        _basicModeItem = new ToolStripMenuItem("Basic Channels")
        {
            CheckOnClick = true,
        };
        _advancedModeItem = new ToolStripMenuItem("Advanced Signals")
        {
            CheckOnClick = true,
            Checked = true,
        };
        _basicModeItem.Click += (_, _) => SetBasicMode(true);
        _advancedModeItem.Click += (_, _) => SetBasicMode(false);
        _setupItem = setup;
        view.DropDownItems.Add(fit);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(_basicModeItem);
        view.DropDownItems.Add(_advancedModeItem);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(syncItem);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(setup);
        view.DropDownOpening += (_, _) =>
        {
            syncItem.Checked = _sync.Checked;
            _basicModeItem.Checked = Panel.BasicMode;
            _advancedModeItem.Checked = !Panel.BasicMode;
            _setupItem.Enabled = !Panel.BasicMode;
        };

        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(_range);
        tools.Items.Add(_sync);
        tools.Items.Add(view);

        Panel = new UserEventSignalPanel { Dock = DockStyle.Fill };
        Panel.SyncToView = true;
        Panel.RangeChanged += (_, _) => UpdateRange();
        Panel.EventRequested += (_, entry) =>
            EventActivated?.Invoke(this, entry);
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    protected override string GetPersistString() => "UserEventSignalPlot";

    public void SetStore(UserEventSignalStore store) =>
        Panel.SetStore(store);

    public void UpdateTrace(DemoTrace trace, bool preserveState) =>
        Panel.UpdateTrace(trace, preserveState);

    public bool BasicMode => Panel.BasicMode;

    public void SetBasicMode(bool basic)
    {
        Panel.BasicMode = basic;
        _basicModeItem.Checked = basic;
        _advancedModeItem.Checked = !basic;
        _setupItem.Enabled = !basic;
        UpdateRange();
    }

    /// <summary>Refreshes the range/clock text after a Time Format change.</summary>
    public void RefreshTimeFormat()
    {
        UpdateRange();
        Panel.Invalidate();
    }

    public void ShowSignalSetup()
    {
        if (_setupForm != null && !_setupForm.IsDisposed)
        {
            if (_setupForm.WindowState == FormWindowState.Minimized)
                _setupForm.WindowState = FormWindowState.Normal;
            _setupForm.Activate();
            return;
        }
        _setupForm = new UserEventSignalSetupForm(Panel.Store)
        {
            Owner = FindForm(),
        };
        _setupForm.FormClosed += (_, _) => _setupForm = null;
        _setupForm.Show();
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

    protected override void Dispose(bool disposing)
    {
        if (disposing && _setupForm != null && !_setupForm.IsDisposed)
        {
            _setupForm.Close();
            _setupForm = null;
        }
        base.Dispose(disposing);
    }
}
