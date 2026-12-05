using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ZTraceStudio.Model;

/// <summary>Official field DisplaySize enum (Minimum/Small/Medium/Large).</summary>
public enum TraceDisplaySize
{
    Minimum,
    Small,
    Medium,
    Large,
}

/// <summary>
/// Official actor color styles (Application.decompiled.cs h3.ColorStyle):
/// Spectrum (default red→yellow→green→blue), Classic (red→blue→green) and
/// Custom (per-actor overrides on top of the spectrum base).
/// </summary>
public enum TraceColorStyle
{
    Spectrum,
    Classic,
    Custom,
}

/// <summary>
/// Official default actor color assignment. Actors are ordered by
/// ascending raw priority (Zephyr uses lower numbers for higher priority),
/// so the most urgent actor gets red and the lowest gets blue; idle actors
/// use the official light gray (240,240,240).
/// </summary>
public static class TraceActorColorScheme
{
    private static readonly Color[] SpectrumColors =
    {
        Color.Red, Color.Yellow, Color.Green, Color.Blue,
    };

    private static readonly Color[] ClassicColors =
    {
        Color.Red, Color.Blue, Color.Green,
    };

    public static bool IsIdleName(string name) =>
        !string.IsNullOrEmpty(name) &&
        name.IndexOf("idle", StringComparison.OrdinalIgnoreCase) >= 0;

    public static void Apply(DemoTrace trace, TraceColorStyle style,
        IDictionary<string, int> customColors)
    {
        if (trace == null) return;
        Color[] palette = style == TraceColorStyle.Classic
            ? ClassicColors : SpectrumColors;
        var ordered = trace.Actors
            .Where(actor => !IsIdleName(actor.Name))
            .OrderBy(actor => actor.Priority)
            .ThenBy(actor => actor.Name, StringComparer.Ordinal)
            .ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i].Color = Interpolate(palette, i, ordered.Count);
        }
        foreach (TraceActor actor in trace.Actors)
        {
            if (IsIdleName(actor.Name))
                actor.Color = Color.FromArgb(240, 240, 240);
        }
        if (customColors == null ||
            style != TraceColorStyle.Custom)
        {
            return;
        }
        foreach (TraceActor actor in trace.Actors)
        {
            if (customColors.TryGetValue(actor.Name, out int argb))
                actor.Color = Color.FromArgb(argb);
        }
    }

    private static Color Interpolate(Color[] palette, int index,
        int count)
    {
        if (count <= 1) return palette[0];
        if (count <= palette.Length) return palette[index];
        double position = (double)index * (palette.Length - 1) /
                          (count - 1);
        int left = (int)position;
        int right = Math.Min(palette.Length - 1, left + 1);
        double fraction = position - left;
        return Color.FromArgb(
            Blend(palette[left].R, palette[right].R, fraction),
            Blend(palette[left].G, palette[right].G, fraction),
            Blend(palette[left].B, palette[right].B, fraction));
    }

    private static int Blend(int left, int right, double fraction) =>
        (int)Math.Round(left + (right - left) * fraction);
}

/// <summary>Official field DisplayMode enum (Gantt/Compact/Merged).</summary>
public enum TraceFieldDisplayMode
{
    Gantt,
    Compact,
    Merged,
}

/// <summary>
/// Official bar/gap metrics per DisplaySize
/// (Tracealyzer.Application.decompiled.cs:514465-514627). The lane pitch
/// keeps the recorded 24 px actor column at Medium (bar + gap + separator).
/// </summary>
public readonly struct DisplayMetrics
{
    public readonly int BarThickness;
    public readonly int LaneGap;
    public readonly int SecondaryThickness;

    private DisplayMetrics(int barThickness, int laneGap,
        int secondaryThickness)
    {
        BarThickness = barThickness;
        LaneGap = laneGap;
        SecondaryThickness = secondaryThickness;
    }

    /// <summary>
    /// Lane stride used by the canvas. Official lane offset is
    /// 4 + index * (bar + gap); our recorded Medium column is 24 px, so the
    /// three trailing pixels are kept as the separator.
    /// </summary>
    public int LanePitch => BarThickness + LaneGap + 3;

    public static DisplayMetrics For(TraceDisplaySize size) =>
        size switch
        {
            TraceDisplaySize.Minimum => new DisplayMetrics(3, 2, 3),
            TraceDisplaySize.Small => new DisplayMetrics(7, 2, 5),
            TraceDisplaySize.Large => new DisplayMetrics(25, 4, 19),
            _ => new DisplayMetrics(17, 4, 13),
        };
}
