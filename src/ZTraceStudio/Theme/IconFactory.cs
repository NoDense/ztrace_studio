using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ZTraceStudio.Theme;

/// <summary>Small vector icons drawn at runtime. No Percepio assets are used.</summary>
public static class IconFactory
{
    public enum Kind
    {
        Open,
        Connect,
        Record,
        Stop,
        ZoomIn,
        ZoomOut,
        Fit,
        Save,
        Find,
        Pin,
    }

    public static Image Create(Kind kind)
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        switch (kind)
        {
            case Kind.Open:
            {
                using var body = new SolidBrush(Color.FromArgb(0xF6, 0xC1, 0x4B));
                using var pen = new Pen(Color.FromArgb(0x8A, 0x66, 0x14));
                g.FillRectangle(body, 1, 4, 14, 10);
                g.DrawRectangle(pen, 1, 4, 14, 10);
                g.FillRectangle(body, 2, 2, 6, 3);
                g.DrawRectangle(pen, 2, 2, 6, 3);
                break;
            }
            case Kind.Connect:
            {
                using var pen = new Pen(Color.FromArgb(0x2E, 0x7D, 0x32), 2.2f);
                g.DrawArc(pen, 1, 5, 8, 8, 90, 180);
                g.DrawArc(pen, 7, 3, 8, 8, 270, 180);
                using var dot = new SolidBrush(Color.FromArgb(0x2E, 0x7D, 0x32));
                g.FillEllipse(dot, 6, 7, 4, 4);
                break;
            }
            case Kind.Record:
            {
                using var brush = new SolidBrush(Color.FromArgb(0xD3, 0x2F, 0x2F));
                g.FillEllipse(brush, 3, 3, 10, 10);
                break;
            }
            case Kind.Stop:
            {
                using var brush = new SolidBrush(Color.FromArgb(0x55, 0x55, 0x55));
                g.FillRectangle(brush, 4, 4, 8, 8);
                break;
            }
            case Kind.ZoomIn:
            case Kind.ZoomOut:
            {
                using var pen = new Pen(Color.FromArgb(0x33, 0x33, 0x33), 1.6f);
                g.DrawEllipse(pen, 2, 2, 9, 9);
                g.DrawLine(pen, 10, 10, 14, 14);
                g.DrawLine(pen, 5, 6.5f, 8, 6.5f);
                if (kind == Kind.ZoomIn) g.DrawLine(pen, 6.5f, 5, 6.5f, 8);
                break;
            }
            case Kind.Fit:
            {
                using var pen = new Pen(Color.FromArgb(0x33, 0x66, 0xAA), 1.5f);
                g.DrawRectangle(pen, 2, 3, 12, 10);
                g.DrawLine(pen, 2, 8, 6, 8);
                g.DrawLine(pen, 10, 8, 14, 8);
                g.DrawLine(pen, 6, 8, 8, 6);
                g.DrawLine(pen, 10, 8, 8, 6);
                g.DrawLine(pen, 6, 8, 8, 10);
                g.DrawLine(pen, 10, 8, 8, 10);
                break;
            }
            case Kind.Save:
            {
                using var body = new SolidBrush(Color.FromArgb(0x4A, 0x7E, 0xB8));
                using var pen = new Pen(Color.FromArgb(0x24, 0x4A, 0x70));
                g.FillRectangle(body, 2, 2, 12, 12);
                g.DrawRectangle(pen, 2, 2, 12, 12);
                using var label = new SolidBrush(Color.White);
                g.FillRectangle(label, 5, 3, 6, 4);
                g.FillRectangle(label, 4, 9, 8, 4);
                break;
            }
            case Kind.Find:
            {
                using var pen = new Pen(Color.FromArgb(0x44, 0x44, 0x44), 1.5f);
                g.DrawEllipse(pen, 3, 3, 8, 8);
                g.DrawLine(pen, 10, 10, 14, 14);
                break;
            }
            case Kind.Pin:
            {
                // Official Quick Finder uses a paper push-pin image; this is
                // the same symbol drawn with the theme's vector icons.
                using var brush = new SolidBrush(
                    Color.FromArgb(0x33, 0x33, 0x33));
                using var pen = new Pen(
                    Color.FromArgb(0x33, 0x33, 0x33), 1.3f);
                g.FillEllipse(brush, 6, 1, 6, 5);
                g.FillPolygon(brush, new[]
                {
                    new Point(6, 5), new Point(12, 5),
                    new Point(10, 10), new Point(8, 10),
                });
                g.DrawLine(pen, 8.5f, 10, 6, 15);
                break;
            }
        }
        return bmp;
    }
}
