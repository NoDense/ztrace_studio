using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Trace Overview: metadata tree on the left and a detail list on
/// the right (Timeline / Warnings from Recorder / Bookmarks). The Selection
/// menu copies tree nodes and optionally enables tree check boxes.
/// </summary>
public sealed class TraceOverviewForm : Form
{
    private readonly TreeView _tree = new();
    private readonly ListView _list = new();
    private readonly Label _listTitle = new();
    private readonly ToolStripMenuItem _selectionMode = new();
    private DemoTrace _trace;
    private IList<TraceBookmark> _bookmarks = new List<TraceBookmark>();

    public event EventHandler<double> TimeActivated;

    public TraceOverviewForm()
    {
        Text = "Trace Overview";
        ClientSize = new Size(700, 460);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 8.5f);
        BackColor = Color.White;

        var menu = new MenuStrip
        {
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
        };
        var selection = new ToolStripMenuItem("Selection");
        _selectionMode.Text = "Selection Mode";
        _selectionMode.CheckOnClick = true;
        _selectionMode.Click += (_, _) =>
            _tree.CheckBoxes = _selectionMode.Checked;
        var copySelected = new ToolStripMenuItem(
            "Copy Selected Nodes", null,
            (_, _) => CopyNodes(selectedOnly: true));
        var copyAll = new ToolStripMenuItem(
            "Copy All Nodes", null, (_, _) => CopyNodes(selectedOnly: false));
        selection.DropDownItems.Add(_selectionMode);
        selection.DropDownItems.Add(new ToolStripSeparator());
        selection.DropDownItems.Add(copySelected);
        selection.DropDownItems.Add(copyAll);
        menu.Items.Add(selection);
        MainMenuStrip = menu;
        Controls.Add(menu);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            SplitterDistance = 330,
            FixedPanel = FixedPanel.Panel1,
            BackColor = Color.FromArgb(0xDD, 0xDD, 0xDD),
        };
        split.Panel1.BackColor = Color.White;
        split.Panel2.BackColor = Color.White;

        _tree.Dock = DockStyle.Fill;
        _tree.BorderStyle = BorderStyle.None;
        _tree.HideSelection = false;
        _tree.ShowLines = true;
        _tree.ShowRootLines = true;
        _tree.ItemHeight = 20;
        _tree.ShowNodeToolTips = true;
        _tree.AfterSelect += (_, e) => ShowNode(e.Node);
        split.Panel1.Controls.Add(_tree);

        _listTitle.Dock = DockStyle.Top;
        _listTitle.Height = 24;
        _listTitle.TextAlign = ContentAlignment.MiddleLeft;
        _listTitle.Padding = new Padding(6, 0, 0, 0);
        _listTitle.ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B);

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.GridLines = false;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.BorderStyle = BorderStyle.None;
        _list.Font = new Font("Segoe UI", 8.5f);
        _list.Columns.Add("Time", 130);
        _list.Columns.Add("Details", 220);
        _list.Resize += (_, _) => ResizeDetailsColumn();
        _list.DoubleClick += (_, _) =>
        {
            if (_list.SelectedItems.Count == 0) return;
            if (_list.SelectedItems[0].Tag is double time &&
                !double.IsNaN(time))
            {
                TimeActivated?.Invoke(this, time);
            }
        };
        split.Panel2.Controls.Add(_list);
        split.Panel2.Controls.Add(_listTitle);
        Controls.Add(split);
        menu.Dock = DockStyle.Top;
    }

    public void SetTrace(DemoTrace trace,
        IList<TraceBookmark> bookmarks)
    {
        string previousText = _tree.SelectedNode?.Text;
        object previousTag = _tree.SelectedNode?.Tag;
        _trace = trace;
        _bookmarks = bookmarks ?? new List<TraceBookmark>();
        _tree.BeginUpdate();
        try
        {
            _tree.Nodes.Clear();
            if (_trace == null)
            {
                _tree.Nodes.Add("(No trace loaded)");
                return;
            }
            string file = string.IsNullOrEmpty(_trace.SourcePath)
                ? _trace.Name
                : _trace.SourcePath;
            _tree.Nodes.Add("File: " + file);
            string description = SessionDescriptionStore.Load(
                SessionDescriptionStore.KeyFor(_trace));
            string preview = string.IsNullOrWhiteSpace(description)
                ? "(none)"
                : description.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (preview.Length > 80)
                preview = preview.Substring(0, 80) + "...";
            var descriptionNode = _tree.Nodes.Add(
                "Session Description: " + preview);
            descriptionNode.Tag = DetailKind.Description;
            if (!string.IsNullOrWhiteSpace(description))
                descriptionNode.ToolTipText = description;
            _tree.Nodes.Add("Platform: " +
                (string.IsNullOrEmpty(_trace.PlatformVersion)
                    ? _trace.Name
                    : _trace.PlatformVersion));
            _tree.Nodes.Add("Trace Length: " +
                TraceFormat.MeasureDuration(_trace.End - _trace.Start));
            _tree.Nodes.Add("Timestamp Frequency: " +
                (_trace.TimestampFrequency > 0
                    ? _trace.TimestampFrequency.ToString("0.##") + " Hz"
                    : _trace.TickSeconds > 0
                        ? (1.0 / _trace.TickSeconds).ToString("0.##") + " Hz"
                        : "-"));
            _tree.Nodes.Add("Events: " + (_trace.RecordCount > 0
                ? _trace.RecordCount
                : _trace.Events.Count));

            var capabilities = _tree.Nodes.Add("Capabilities: 1");
            capabilities.Nodes.Add("Scheduling");

            var extended = _tree.Nodes.Add("Extended Details");
            var header = extended.Nodes.Add("PSF Header");
            header.Nodes.Add("Platform: " +
                (string.IsNullOrEmpty(_trace.PlatformVersion)
                    ? "-"
                    : _trace.PlatformVersion));
            header.Nodes.Add("PSF format version: 0x" +
                _trace.PsfVersion.ToString("X2"));
            header.Nodes.Add($"PSF word width: {_trace.WordWidth * 8}-bit");
            header.Nodes.Add("Object Table: " + _trace.ObjectCount);
            header.Nodes.Add("Symbol Table: " + _trace.SymbolCount);

            var warnings = _tree.Nodes.Add(
                "Warnings from Recorder: " + _trace.Warnings.Count);
            warnings.Tag = DetailKind.Warnings;
            _tree.Nodes.Add("Missing Data Sources: 0");
            var bookmarkNode = _tree.Nodes.Add(
                "Bookmarks: " + _bookmarks.Count);
            bookmarkNode.Tag = DetailKind.Bookmarks;
            _tree.Nodes.Add("Imported Logs: 0");

            var timeline = _tree.Nodes.Add("Timeline: 2");
            timeline.Tag = DetailKind.Timeline;
            timeline.Nodes.Add(
                "[" + TraceFormat.Clock(_trace.Start) + "] Trace Start")
                .Tag = DetailKind.Timeline;
            timeline.Nodes.Add(
                "[" + TraceFormat.Clock(_trace.End) + "] Trace End");
            _tree.ExpandAll();
            TreeNode restore = FindNode(previousTag, previousText) ?? timeline;
            _tree.SelectedNode = restore;
            ShowNode(restore);
        }
        finally
        {
            _tree.EndUpdate();
        }
    }

    private TreeNode FindNode(object tag, string text)
    {
        foreach (TreeNode node in _tree.Nodes)
        {
            if (tag != null && tag.Equals(node.Tag)) return node;
            if (tag == null && !string.IsNullOrEmpty(text) &&
                string.Equals(node.Text, text, StringComparison.Ordinal))
            {
                return node;
            }
        }
        return null;
    }

    public void RefreshTimeFormat()
    {
        if (_trace == null) return;
        SetTrace(_trace, _bookmarks);
    }

    private void ShowNode(TreeNode node)
    {
        string title;
        var items = new List<DetailRow>();
        if (node?.Tag is DetailKind kind)
        {
            switch (kind)
            {
                case DetailKind.Warnings:
                    title = "Warnings from Recorder: " +
                            _trace.Warnings.Count;
                    foreach (TraceWarning warning in _trace.Warnings)
                    {
                        items.Add(new DetailRow(TraceFormat.Clock(
                            warning.Time), warning.Text, warning.Time));
                    }
                    break;
                case DetailKind.Description:
                {
                    title = "Session Description";
                    string description = SessionDescriptionStore.Load(
                        SessionDescriptionStore.KeyFor(_trace));
                    if (string.IsNullOrWhiteSpace(description))
                    {
                        items.Add(new DetailRow("", "(none)",
                            double.NaN));
                    }
                    else
                    {
                        foreach (string line in description
                                     .Replace("\r\n", "\n")
                                     .Replace('\r', '\n')
                                     .Split('\n'))
                        {
                            items.Add(new DetailRow("", line,
                                double.NaN));
                        }
                    }
                    break;
                }
                case DetailKind.Bookmarks:
                    title = "Bookmarks: " + _bookmarks.Count;
                    foreach (TraceBookmark bookmark in _bookmarks)
                    {
                        string detail = bookmark.Name;
                        if (!string.IsNullOrWhiteSpace(bookmark.Comment))
                        {
                            detail += " - " + bookmark.Comment;
                        }
                        items.Add(new DetailRow(TraceFormat.Clock(
                            bookmark.Time), detail, bookmark.Time));
                    }
                    break;
                default:
                    title = "Timeline: 2";
                    items.Add(new DetailRow(TraceFormat.Clock(_trace.Start),
                        "Trace Start", _trace.Start));
                    items.Add(new DetailRow(TraceFormat.Clock(_trace.End),
                        "Trace End", _trace.End));
                    break;
            }
        }
        else
        {
            title = "Timeline: 2";
            items.Add(new DetailRow(TraceFormat.Clock(_trace.Start),
                "Trace Start", _trace.Start));
            items.Add(new DetailRow(TraceFormat.Clock(_trace.End),
                "Trace End", _trace.End));
        }

        _listTitle.Text = title;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (DetailRow row in items)
            {
                var item = new ListViewItem(row.Time);
                item.SubItems.Add(row.Details);
                item.Tag = row.TimeValue;
                _list.Items.Add(item);
            }
        }
        finally
        {
            _list.EndUpdate();
        }
        ResizeDetailsColumn();
    }

    private void ResizeDetailsColumn()
    {
        if (_list.Columns.Count < 2) return;
        int width = _list.ClientSize.Width - _list.Columns[0].Width - 4;
        _list.Columns[1].Width = Math.Max(80, width);
    }

    private void CopyNodes(bool selectedOnly)
    {
        var builder = new StringBuilder();
        if (selectedOnly && _selectionMode.Checked)
        {
            CopyChecked(_tree.Nodes, builder, 0);
        }
        else if (selectedOnly && _tree.SelectedNode != null)
        {
            AppendNode(_tree.SelectedNode, builder, 0);
        }
        else
        {
            foreach (TreeNode node in _tree.Nodes)
            {
                AppendNode(node, builder, 0);
            }
        }
        if (builder.Length > 0)
        {
            Clipboard.SetText(builder.ToString());
        }
    }

    private void CopyChecked(TreeNodeCollection nodes, StringBuilder builder,
        int depth)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Checked)
            {
                builder.Append('\t', depth).AppendLine(node.Text);
            }
            CopyChecked(node.Nodes, builder, depth + 1);
        }
    }

    private void AppendNode(TreeNode node, StringBuilder builder, int depth)
    {
        builder.Append('\t', depth).AppendLine(node.Text);
        foreach (TreeNode child in node.Nodes)
        {
            AppendNode(child, builder, depth + 1);
        }
    }

    private enum DetailKind
    {
        Timeline,
        Warnings,
        Bookmarks,
        Description,
    }

    private sealed class DetailRow
    {
        public readonly string Time;
        public readonly string Details;
        public readonly double TimeValue;

        public DetailRow(string time, string details, double value)
        {
            Time = time;
            Details = details;
            TimeValue = value;
        }
    }
}
