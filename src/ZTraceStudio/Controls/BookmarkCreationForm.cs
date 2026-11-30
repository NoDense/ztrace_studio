using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZTraceStudio.Controls;

/// <summary>Official Add Bookmark dialog (name + comment, Create).</summary>
public sealed class BookmarkCreationForm : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _comment = new();
    private readonly Button _create = new();

    public string BookmarkName => _name.Text.Trim();

    public string Comment => _comment.Text.Trim();

    public BookmarkCreationForm(string defaultName)
    {
        Text = "Add Bookmark";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(361, 190);
        Font = new Font("Segoe UI", 9f);
        MaximizeBox = false;
        MinimizeBox = false;

        var nameLabel = new Label
        {
            AutoSize = true,
            Location = new Point(12, 8),
            Text = "Bookmark name",
        };
        _name.Location = new Point(15, 25);
        _name.Size = new Size(334, 20);
        _name.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                       AnchorStyles.Right;
        _name.Text = defaultName ?? "";

        var commentLabel = new Label
        {
            AutoSize = true,
            Location = new Point(12, 56),
            Text = "Comment",
        };
        _comment.Location = new Point(15, 73);
        _comment.Size = new Size(334, 76);
        _comment.Multiline = true;
        _comment.ScrollBars = ScrollBars.Vertical;
        _comment.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                          AnchorStyles.Left | AnchorStyles.Right;

        _create.Text = "Create";
        _create.Size = new Size(75, 23);
        _create.Location = new Point(196, 155);
        _create.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _create.DialogResult = DialogResult.OK;
        var cancel = new Button
        {
            Text = "Cancel",
            Size = new Size(75, 23),
            Location = new Point(276, 155),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.Cancel,
        };

        Controls.Add(nameLabel);
        Controls.Add(_name);
        Controls.Add(commentLabel);
        Controls.Add(_comment);
        Controls.Add(_create);
        Controls.Add(cancel);
        AcceptButton = _create;
        CancelButton = cancel;
    }
}
