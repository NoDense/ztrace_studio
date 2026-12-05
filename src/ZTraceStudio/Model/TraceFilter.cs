using System;
using System.Collections.Generic;

namespace ZTraceStudio.Model;

/// <summary>
/// Event categories of the Tracealyzer 4.12 Filter view. The official
/// "Event Types" group (z9.h in Tracealyzer.Application) lists User,
/// Scheduling, Notice, Service and Raw; Raw is only offered for traces that
/// contain raw events, and the current PSF model does not produce any yet.
/// </summary>
public enum TraceEventCategory
{
    User,
    Scheduling,
    Notice,
    Service,
}

/// <summary>
/// Shared filter state for the Trace View and Event Log.
/// Actor visibility itself stays on <see cref="TraceActor.Visible"/> because
/// the canvas lane header, the Actors menu and the Filter panel all toggle it
/// directly; the hidden names are mirrored here so a live refresh, which
/// rebuilds every actor, keeps the user's selection.
/// </summary>
/// <summary>Serializable Filter panel state (hidden actor/category names).</summary>
public sealed class TraceFilterState
{
    public List<string> HiddenActors { get; set; } = new();
    public List<string> HiddenCategories { get; set; } = new();
    /// <summary>
    /// Hidden kernel-object keys (see <see cref="TraceObjectKeys"/>), used by
    /// the Filter view's object groups.
    /// </summary>
    public List<string> HiddenObjects { get; set; } = new();
    /// <summary>Hidden user-event channel names.</summary>
    public List<string> HiddenChannels { get; set; } = new();
}

public sealed class TraceFilter
{
    private readonly HashSet<string> _hiddenActors =
        new(StringComparer.Ordinal);
    private readonly HashSet<TraceEventCategory> _hiddenCategories = new();
    private readonly HashSet<string> _hiddenObjects =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _hiddenChannels =
        new(StringComparer.Ordinal);

    public bool IsActorVisible(TraceActor actor) => actor == null || actor.Visible;

    public bool IsCategoryVisible(TraceEventCategory category) =>
        !_hiddenCategories.Contains(category);

    public bool IsObjectVisible(string key) =>
        string.IsNullOrEmpty(key) || !_hiddenObjects.Contains(key);

    public IReadOnlyCollection<string> HiddenObjects => _hiddenObjects;

    public void SetObjectVisible(string key, bool visible)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (visible) _hiddenObjects.Remove(key);
        else _hiddenObjects.Add(key);
    }

    /// <summary>Replaces the retained object selection from saved state.</summary>
    public void SetHiddenObjects(IEnumerable<string> keys)
    {
        _hiddenObjects.Clear();
        if (keys == null) return;
        foreach (string key in keys)
        {
            if (!string.IsNullOrEmpty(key)) _hiddenObjects.Add(key);
        }
    }

    public void ClearHiddenObjects() => _hiddenObjects.Clear();

    public bool IsChannelVisible(string channel) =>
        string.IsNullOrEmpty(channel) ||
        !_hiddenChannels.Contains(channel);

    public IReadOnlyCollection<string> HiddenChannels => _hiddenChannels;

    public void SetChannelVisible(string channel, bool visible)
    {
        if (string.IsNullOrEmpty(channel)) return;
        if (visible) _hiddenChannels.Remove(channel);
        else _hiddenChannels.Add(channel);
    }

    public void SetHiddenChannels(IEnumerable<string> channels)
    {
        _hiddenChannels.Clear();
        if (channels == null) return;
        foreach (string channel in channels)
        {
            if (!string.IsNullOrEmpty(channel)) _hiddenChannels.Add(channel);
        }
    }

    public void ClearHiddenChannels() => _hiddenChannels.Clear();

    public void SetCategoryVisible(TraceEventCategory category, bool visible)
    {
        if (visible) _hiddenCategories.Remove(category);
        else _hiddenCategories.Add(category);
    }

    public void SetActorVisible(string name, bool visible)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (visible) _hiddenActors.Remove(name);
        else _hiddenActors.Add(name);
    }

    /// <summary>Reads the current <see cref="TraceActor.Visible"/> flags.</summary>
    public void CaptureActorVisibility(DemoTrace trace)
    {
        _hiddenActors.Clear();
        if (trace == null) return;
        foreach (var actor in trace.Actors)
        {
            if (!actor.Visible) _hiddenActors.Add(actor.Name);
        }
    }

    /// <summary>Re-applies the retained selection to a freshly built trace.</summary>
    public void ApplyActorVisibility(DemoTrace trace)
    {
        if (trace == null) return;
        foreach (var actor in trace.Actors)
        {
            actor.Visible = !_hiddenActors.Contains(actor.Name);
        }
    }

    public static TraceEventCategory CategoryOf(EventKind kind)
    {
        switch (kind)
        {
            case EventKind.UserEvent:
                return TraceEventCategory.User;
            case EventKind.Notice:
                return TraceEventCategory.Notice;
            default:
                // Call / Block / Return / Timeout / Delay are all kernel
                // service-call lifecycle events in the official model.
                return TraceEventCategory.Service;
        }
    }

    public bool IsEventVisible(TraceEventLabel label) =>
        label != null &&
        IsActorVisible(label.Actor) &&
        IsCategoryVisible(CategoryOf(label.Kind)) &&
        IsObjectVisible(label.ObjectKey) &&
        IsChannelVisible(label.Channel);

    public bool IsLogEntryVisible(TraceLogEntry entry) =>
        entry != null &&
        IsActorVisible(entry.Actor) &&
        IsCategoryVisible(CategoryOf(entry.Kind)) &&
        IsObjectVisible(entry.ObjectKey) &&
        IsChannelVisible(entry.Channel);

    /// <summary>
    /// Synthesized context-switch rows belong to the Scheduling category.
    /// They have no single owning actor, so they stay visible only while the
    /// category is enabled and neither endpoint actor is hidden.
    /// </summary>
    public bool IsContextSwitchVisible(ContextSwitchRow row)
    {
        if (!IsCategoryVisible(TraceEventCategory.Scheduling)) return false;
        if (row == null) return true;
        return IsActorVisible(row.FromActor) && IsActorVisible(row.ToActor);
    }
}
