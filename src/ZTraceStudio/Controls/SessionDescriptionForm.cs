using System.Drawing;
using System.Windows.Forms;

namespace ZTraceStudio.Controls;

/// <summary>Editable session description attached to a trace.</summary>
public sealed class SessionDescriptionForm : Form
{
    private readonly TextBox _text = new();

    public string Description => _text.Text.Trim();

    public SessionDescriptionForm(string defaultText)
    {
        Text = "Session Description";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 330);
        Font = new Font("Segoe UI", 9f);
        MaximizeBox = false;
        MinimizeBox = false;

        var label = new Label
        {
            AutoSize = true,
            Location = new Point(12, 10),
            Text = "Description",
        };
        _text.Location = new Point(12, 30);
        _text.Size = new Size(496, 250);
        _text.Multiline = true;
        _text.ScrollBars = ScrollBars.Vertical;
        _text.AcceptsReturn = true;
        _text.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                       AnchorStyles.Left | AnchorStyles.Right;
        _text.Text = defaultText ?? "";

        var ok = new Button
        {
            Text = "OK",
            Size = new Size(75, 25),
            Location = new Point(352, 292),
            DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = "Cancel",
            Size = new Size(75, 25),
            Location = new Point(433, 292),
            DialogResult = DialogResult.Cancel,
        };

        Controls.Add(label);
        Controls.Add(_text);
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
