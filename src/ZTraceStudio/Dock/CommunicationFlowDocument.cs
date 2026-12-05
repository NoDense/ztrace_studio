using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Communication Flow document: actor/object graph with the zoom
/// tools and the View > Actors and Objects / Actors Only modes.
/// </summary>
public sealed class CommunicationFlowDocument : DockContent
{
    public CommunicationFlowPanel Panel { get; }

    private readonly ToolStripMenuItem _actorsAndObjects;
    private readonly ToolStripMenuItem _actorsOnly;

    public event EventHandler<TraceObject> ObjectActivated;
    public event EventHandler<TraceCommunicationEvent> ActorActivated;

    public CommunicationFlowDocument()
    {
        Text = "Communication Flow";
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

        var view = new ToolStripDropDownButton("View");
        _actorsAndObjects = new ToolStripMenuItem("Actors and Objects")
        {
            Checked = true,
        };
        _actorsOnly = new ToolStripMenuItem("Actors Only");
        _actorsAndObjects.Click += (_, _) => SetActorsOnly(false);
        _actorsOnly.Click += (_, _) => SetActorsOnly(true);
        var fit = new ToolStripMenuItem("Fit Full Trace");
        fit.Click += (_, _) => Panel.Fit();
        var selectObjects = new ToolStripMenuItem("Select Objects...");
        selectObjects.Click += (_, _) => Panel.SelectObjects();
        view.DropDownItems.Add(_actorsAndObjects);
        view.DropDownItems.Add(_actorsOnly);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(selectObjects);
        view.DropDownItems.Add(fit);
        view.DropDownOpening += (_, _) => SyncViewMenu();

        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(view);

        Panel = new CommunicationFlowPanel { Dock = DockStyle.Fill };
        Panel.ObjectActivated += (_, obj) =>
            ObjectActivated?.Invoke(this, obj);
        Panel.ActorActivated += (_, ev) =>
            ActorActivated?.Invoke(this, ev);
        Controls.Add(Panel);
        Controls.Add(tools);
    }

    protected override string GetPersistString() => "CommunicationFlow";

    public void SetActorsOnly(bool actorsOnly)
    {
        Panel.ActorsOnly = actorsOnly;
        SyncViewMenu();
    }

    private void SyncViewMenu()
    {
        _actorsAndObjects.Checked = !Panel.ActorsOnly;
        _actorsOnly.Checked = Panel.ActorsOnly;
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState = false) =>
        Panel.UpdateTrace(trace, preserveState);

    public void RefreshTimeFormat()
    {
        // Node labels contain no timestamps; layout is trace-independent.
        Panel.Invalidate();
    }
}
