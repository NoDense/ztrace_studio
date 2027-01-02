using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Object Utilization view: activity of a kernel object over the whole trace,
/// sliced by time. Internal approximation of the official object state /
/// utilization chart, built from the projector's object event history.
/// </summary>
public sealed class ObjectUtilizationDocument : DockContent
{
    public ObjectUtilizationPanel Panel { get; }

    private readonly ToolStripComboBox _object = new();
    private readonly ToolStripComboBox _slices = new();
    private readonly ToolStripMenuItem _allStateObjectsItem;
    private DemoTrace _trace;
    private bool _updatingObjects;

    /// <summary>Shared Filter view state (object groups).</summary>
    public TraceFilter Filter { get; set; }

    public event EventHandler<double> TimeActivated;

    public ObjectUtilizationDocument()
    {
        Text = "Object Utilization";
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
        _object.DropDownStyle = ComboBoxStyle.DropDownList;
        _object.AutoSize = false;
        _object.Width = 260;
        _object.ToolTipText = "Kernel object";
        _object.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingObjects) return;
            Panel.SetObject(SelectedObject);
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

        tools.Items.Add(new ToolStripLabel("Object"));
        tools.Items.Add(_object);
        tools.Items.Add(new ToolStripLabel("Slices"));
        tools.Items.Add(_slices);

        _allStateObjectsItem = new ToolStripMenuItem("All State Objects")
        {
            CheckOnClick = true,
            ToolTipText = "Draw every object with state samples",
        };
        _allStateObjectsItem.Click += (_, _) =>
            Panel.AllStateObjects = _allStateObjectsItem.Checked;
        var view = new ToolStripDropDownButton("View");
        view.DropDownItems.Add(_allStateObjectsItem);
        tools.Items.Add(view);

        Panel = new ObjectUtilizationPanel { Dock = DockStyle.Fill };
        Panel.TimeRequested += (_, time) =>
            TimeActivated?.Invoke(this, time);
        Controls.Add(Panel);
        Controls.Add(tools);
    }

    protected override string GetPersistString() => "ObjectUtilization";

    public TraceObject SelectedObject =>
        (_object.SelectedItem as ObjectItem)?.Object;

    public bool AllStateObjects
    {
        get => Panel.AllStateObjects;
        set
        {
            Panel.AllStateObjects = value;
            _allStateObjectsItem.Checked = value;
        }
    }

    public void SetTrace(DemoTrace trace) => UpdateTrace(trace, false);

    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        string previous = preserveState ? DescribeObject(SelectedObject)
            : null;
        _trace = trace;
        _updatingObjects = true;
        try
        {
            _object.Items.Clear();
            if (trace != null)
            {
                foreach (TraceObject obj in trace.Objects)
                {
                    if (Filter != null &&
                        !Filter.IsObjectVisible(obj.Key))
                    {
                        continue;
                    }
                    _object.Items.Add(new ObjectItem(obj));
                }
            }
            int index = previous == null ? -1 : FindObject(previous);
            if (index < 0) index = FirstObjectWithHistory();
            if (index < 0 && _object.Items.Count > 0) index = 0;
            _object.SelectedIndex = index;
            Panel.SetTrace(trace);
            Panel.SetObject(SelectedObject);
        }
        finally
        {
            _updatingObjects = false;
        }
    }

    public void RefreshTimeFormat() => Panel.RefreshTimeFormat();

    /// <summary>Re-applies the Filter object groups to the dropdown.</summary>
    public void RefreshFilter() => UpdateTrace(_trace, preserveState: true);

    private int FirstObjectWithHistory()
    {
        for (int i = 0; i < _object.Items.Count; i++)
        {
            if ((_object.Items[i] as ObjectItem)?.Object.History.Count >
                0)
            {
                return i;
            }
        }
        return -1;
    }

    private int FindObject(string description)
    {
        for (int i = 0; i < _object.Items.Count; i++)
        {
            if (DescribeObject((_object.Items[i] as ObjectItem)?.Object) ==
                description)
                return i;
        }
        return -1;
    }

    private static string DescribeObject(TraceObject obj) =>
        obj == null ? null : obj.Type + ": " + obj.Name;

    private sealed class ObjectItem
    {
        public readonly TraceObject Object;

        public ObjectItem(TraceObject obj) => Object = obj;

        public override string ToString() =>
            Object.Type + ": " + Object.Name + " (" +
            Object.History.Count + ")";
    }
}
