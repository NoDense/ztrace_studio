using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Bookmark Organizer: list on the left, name/timestamp/comment
/// on the right, Remove and Close. Edits apply immediately to the trace.
/// </summary>
public sealed class BookmarkOrganizerForm : Form
{
    private readonly List<TraceBookmark> _bookmarks;
    private readonly Action _changed;
    private readonly Action<TraceBookmark> _navigate;
    private readonly ListBox _list = new();
    private readonly TextBox _name = new();
    private readonly TextBox _time = new();
    private readonly TextBox _comment = new();
    private readonly Button _remove = new();
    private readonly Button _close = new();
    private bool _updating;

    public BookmarkOrganizerForm(List<TraceBookmark> bookmarks,
        Action changed)
        : this(bookmarks, changed, null)
    {
    }

    public BookmarkOrganizerForm(List<TraceBookmark> bookmarks,
        Action changed, Action<TraceBookmark> navigate)
    {
        _bookmarks = bookmarks ?? new List<TraceBookmark>();
        _changed = changed;
        _navigate = navigate;

        Text = "Bookmark Organizer";
        ClientSize = new Size(520, 360);
        MinimumSize = new Size(440, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        _list.Location = new Point(8, 8);
        _list.Size = new Size(190, 310);
        _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                       AnchorStyles.Left;
        _list.IntegralHeight = false;
        _list.FormattingEnabled = true;
        _list.Format += (_, e) =>
        {
            if (e.ListItem is TraceBookmark bookmark)
            {
                e.Value = string.IsNullOrWhiteSpace(bookmark.Name)
                    ? TraceFormat.Clock(bookmark.Time)
                    : bookmark.Name;
            }
        };
        _list.SelectedIndexChanged += (_, _) =>
        {
            LoadSelected();
            // Official organizer navigates the Trace View when a bookmark
            // node is clicked (Application.decompiled.cs:191491).
            if (!_updating && _navigate != null &&
                _list.SelectedItem is TraceBookmark bookmark)
            {
                _navigate(bookmark);
            }
        };

        var nameLabel = new Label
        {
            AutoSize = true,
            Location = new Point(210, 10),
            Text = "Bookmark name",
        };
        _name.Location = new Point(210, 28);
        _name.Width = 300;
        _name.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                       AnchorStyles.Right;
        _name.TextChanged += (_, _) => SaveSelected();

        var timeLabel = new Label
        {
            AutoSize = true,
            Location = new Point(210, 58),
            Text = "Timestamp",
        };
        _time.Location = new Point(210, 76);
        _time.Width = 300;
        _time.ReadOnly = true;
        _time.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                       AnchorStyles.Right;
        _time.BackColor = SystemColors.Window;

        var commentLabel = new Label
        {
            AutoSize = true,
            Location = new Point(210, 106),
            Text = "Comment",
        };
        _comment.Location = new Point(210, 124);
        _comment.Size = new Size(300, 190);
        _comment.Multiline = true;
        _comment.ScrollBars = ScrollBars.Vertical;
        _comment.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                          AnchorStyles.Left | AnchorStyles.Right;
        _comment.TextChanged += (_, _) => SaveSelected();

        _remove.Text = "Remove";
        _remove.Size = new Size(75, 25);
        _remove.Location = new Point(210, 325);
        _remove.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _remove.Click += (_, _) => RemoveSelected();

        _close.Text = "Close";
        _close.Size = new Size(75, 25);
        _close.Location = new Point(435, 325);
        _close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _close.Click += (_, _) => Close();

        Controls.Add(_list);
        Controls.Add(nameLabel);
        Controls.Add(_name);
        Controls.Add(timeLabel);
        Controls.Add(_time);
        Controls.Add(commentLabel);
        Controls.Add(_comment);
        Controls.Add(_remove);
        Controls.Add(_close);

        RefreshList();
    }

    /// <summary>Rebuilds the list after an external Add Bookmark.</summary>
    public void RefreshList()
    {
        _bookmarks.Sort((a, b) => a.Time.CompareTo(b.Time));
        TraceBookmark selected = _list.SelectedItem as TraceBookmark;
        _updating = true;
        try
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (TraceBookmark bookmark in _bookmarks)
            {
                _list.Items.Add(bookmark);
            }
            if (selected != null)
            {
                int index = _list.Items.IndexOf(selected);
                if (index >= 0) _list.SelectedIndex = index;
            }
            if (_list.SelectedIndex < 0 && _list.Items.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
        }
        finally
        {
            _list.EndUpdate();
            _updating = false;
        }
        LoadSelected();
    }

    private void LoadSelected()
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var bookmark = _list.SelectedItem as TraceBookmark;
            bool enabled = bookmark != null;
            _name.Enabled = enabled;
            _time.Enabled = enabled;
            _comment.Enabled = enabled;
            _remove.Enabled = enabled;
            if (bookmark == null)
            {
                _name.Text = "";
                _time.Text = "";
                _comment.Text = "";
                return;
            }
            _name.Text = bookmark.Name;
            _time.Text = TraceFormat.Clock(bookmark.Time);
            _comment.Text = bookmark.Comment;
        }
        finally
        {
            _updating = false;
        }
    }

    private void SaveSelected()
    {
        if (_updating) return;
        if (_list.SelectedItem is not TraceBookmark bookmark) return;
        bookmark.Name = _name.Text.Trim();
        bookmark.Comment = _comment.Text.Trim();
        _list.Refresh();
        _changed?.Invoke();
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItem is not TraceBookmark bookmark) return;
        _bookmarks.Remove(bookmark);
        _changed?.Invoke();
        RefreshList();
    }
}
