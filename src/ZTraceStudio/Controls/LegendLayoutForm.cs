using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Select Legend Layout dialog (Application.decompiled.cs jy).
/// Two preview buttons choose the Dynamic or Background legend; previews
/// are drawn locally because the official resource images are not bundled.
/// </summary>
public sealed class LegendLayoutForm : Form
{
    private readonly RadioButton _dynamic;
    private readonly RadioButton _background;
    private readonly Image _dynamicPreview;
    private readonly Image _backgroundPreview;
    private bool _updatingBorder;

    public bool DynamicLegend { get; private set; }

    public LegendLayoutForm(bool dynamicLegend)
    {
        Text = "Select Legend Layout";
        ClientSize = new Size(562, 441);
        MinimumSize = new Size(460, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 10f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

        _dynamicPreview = CreatePreview(dynamicLegend: true);
        _backgroundPreview = CreatePreview(dynamicLegend: false);
        _dynamic = CreateChoice("Dynamic Legend", _dynamicPreview,
            dynamicLegend);
        _background = CreateChoice("Background Legend",
            _backgroundPreview, !dynamicLegend);
        _dynamic.CheckedChanged += (_, _) =>
        {
            if (_dynamic.Checked) DynamicLegend = true;
        };
        _background.CheckedChanged += (_, _) =>
        {
            if (_background.Checked) DynamicLegend = false;
        };
        layout.Controls.Add(_dynamic, 0, 0);
        layout.Controls.Add(_background, 1, 0);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(8, 6, 8, 6),
        };
        var cancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Size = new Size(78, 26),
            Margin = new Padding(6, 0, 0, 0),
        };
        var ok = new Button
        {
            Text = "OK",
            Size = new Size(78, 26),
            Margin = new Padding(6, 0, 0, 0),
        };
        ok.Click += (_, _) =>
        {
            DynamicLegend = _dynamic.Checked;
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons, 0, 2);
        layout.SetColumnSpan(buttons, 2);

        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        DynamicLegend = dynamicLegend;
        UpdateCheckedStyle();
    }

    private RadioButton CreateChoice(string text, Image preview,
        bool selected)
    {
        var button = new RadioButton
        {
            Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat,
            FlatAppearance = { BorderSize = 3 },
            Text = text,
            TextAlign = ContentAlignment.TopCenter,
            Image = preview,
            ImageAlign = ContentAlignment.MiddleCenter,
            TextImageRelation = TextImageRelation.TextAboveImage,
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 6, 6, 2),
            UseVisualStyleBackColor = true,
            Checked = selected,
            TabStop = true,
        };
        button.CheckedChanged += (_, _) => UpdateCheckedStyle();
        return button;
    }

    private void UpdateCheckedStyle()
    {
        if (_updatingBorder) return;
        _updatingBorder = true;
        try
        {
            _dynamic.FlatAppearance.BorderColor = _dynamic.Checked
                ? SystemColors.Highlight
                : SystemColors.Control;
            _background.FlatAppearance.BorderColor =
                _background.Checked
                    ? SystemColors.Highlight
                    : SystemColors.Control;
            Text = "Select Legend Layout - " +
                (_dynamic.Checked ? _dynamic.Text : _background.Text);
        }
        finally
        {
            _updatingBorder = false;
        }
    }

    private static Bitmap CreatePreview(bool dynamicLegend)
    {
        var bitmap = new Bitmap(250, 310);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.White);
        using var font = new Font("Segoe UI", 7f);
        using var small = new Font("Segoe UI", 6f);
        using var gray = new SolidBrush(Color.FromArgb(0xEE, 0xF2, 0xF6));
        using var white = new SolidBrush(Color.White);
        using var text = new SolidBrush(Color.FromArgb(0x44, 0x44, 0x44));
        using var muted = new SolidBrush(Color.FromArgb(0xA0, 0x44, 0x44, 0x44));
        using var axis = new Pen(Color.FromArgb(0xB8, 0xC0, 0xC8));
        Color[] colors =
        {
            Color.Red, Color.Orange, Color.Goldenrod, Color.Green,
            Color.Teal, Color.Blue,
        };
        string[] names = { "TzCtrl", "HMI", "Motor", "Control", "Sensor", "ISR" };
        int left = 18;
        int right = 238;
        int top = dynamicLegend ? 58 : 12;
        int laneHeight = 42;
        if (dynamicLegend)
        {
            graphics.FillRectangle(gray, left, 8, right - left, 46);
            for (int i = 0; i < names.Length; i++)
            {
                int x = left + 8 + i * 35;
                using (var chip = new SolidBrush(colors[i]))
                {
                    graphics.FillRectangle(chip, x, 38, 9, 9);
                }
                DrawRotated(graphics, names[i], font, text, x + 6, 36);
            }
            graphics.DrawLine(axis, left, 54, right, 54);
        }
        for (int i = 0; i < 6; i++)
        {
            int y = top + i * laneHeight;
            using (var band = new SolidBrush(i % 2 == 0
                       ? Color.FromArgb(0xF6, 0xF6, 0xF6)
                       : Color.White))
            {
                graphics.FillRectangle(band, left, y, right - left,
                    laneHeight);
            }
            if (!dynamicLegend)
            {
                using (var strip = new SolidBrush(colors[i]))
                {
                    graphics.FillRectangle(strip, left + 1, y + 2, 3,
                        laneHeight - 4);
                }
                DrawRotated(graphics, names[i], small, muted,
                    left + 14, y + laneHeight - 3);
            }
            int x1 = left + 18 + (i * 17) % 42;
            int width = 34 + (i * 13) % 60;
            using var fill = new SolidBrush(Color.FromArgb(210, colors[i]));
            graphics.FillRectangle(fill, x1, y + 12, width, 18);
            using var border = new Pen(colors[i]);
            graphics.DrawRectangle(border, x1, y + 12, width, 18);
            int labelX = x1 + width + 6;
            if (labelX < right - 42)
            {
                using var label = new SolidBrush(
                    Color.FromArgb(30, colors[i]));
                graphics.FillRectangle(label, labelX, y + 12,
                    Math.Min(42, right - labelX), 16);
                using var labelBorder = new Pen(
                    Color.FromArgb(150, colors[i]));
                graphics.DrawRectangle(labelBorder, labelX, y + 12,
                    Math.Min(42, right - labelX), 16);
            }
        }
        graphics.DrawLine(axis, left, top + 6 * laneHeight, right,
            top + 6 * laneHeight);
        graphics.FillRectangle(white, 0, 0, 250, 8);
        return bitmap;
    }

    private static void DrawRotated(Graphics graphics, string value,
        Font font, Brush brush, float x, float bottom)
    {
        GraphicsState state = graphics.Save();
        graphics.TranslateTransform(x, bottom);
        graphics.RotateTransform(-90f);
        graphics.DrawString(value, font, brush, 0, 0);
        graphics.Restore(state);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dynamicPreview.Dispose();
            _backgroundPreview.Dispose();
            Font.Dispose();
        }
        base.Dispose(disposing);
    }
}
