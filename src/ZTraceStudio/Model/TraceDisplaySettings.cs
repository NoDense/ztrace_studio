namespace ZTraceStudio.Model;

/// <summary>Official field DisplaySize enum (Minimum/Small/Medium/Large).</summary>
public enum TraceDisplaySize
{
    Minimum,
    Small,
    Medium,
    Large,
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
