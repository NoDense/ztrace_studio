using System.Drawing;
using System.Windows.Forms;

namespace ZTraceStudio.Controls;

/// <summary>Small name prompt for View > View Presets > Save Current View.</summary>
public sealed class ViewPresetNameForm : Form
{
    private readonly TextBox _name = new();

    public string PresetName => _name.Text.Trim();

    public ViewPresetNameForm(string defaultName, string rangeText)
    {
        Text = "Save View Preset";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(360, 132);
        Font = new Font("Segoe UI", 9f);
        MaximizeBox = false;
        MinimizeBox = false;

        var nameLabel = new Label
        {
            AutoSize = true,
            Location = new Point(12, 10),
            Text = "Preset name",
        };
        _name.Location = new Point(15, 29);
        _name.Size = new Size(330, 20);
        _name.Text = defaultName ?? "";

        var rangeLabel = new Label
        {
            AutoSize = true,
            Location = new Point(12, 56),
            ForeColor = Color.DimGray,
            Text = rangeText ?? "",
        };

        var ok = new Button
        {
            Text = "OK",
            Size = new Size(75, 25),
            Location = new Point(190, 96),
            DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = "Cancel",
            Size = new Size(75, 25),
            Location = new Point(271, 96),
            DialogResult = DialogResult.Cancel,
        };

        Controls.Add(nameLabel);
        Controls.Add(_name);
        Controls.Add(rangeLabel);
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
