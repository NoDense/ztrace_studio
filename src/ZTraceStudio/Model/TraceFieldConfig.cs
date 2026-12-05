using System;
using System.Collections.Generic;

namespace ZTraceStudio.Model;

/// <summary>
/// One Trace View field group. Official Tracealyzer's field setup assigns
/// actors to named fields; this internal model keeps the same grouping and
/// ordering while the viewer still paints one scheduling strip per field.
/// Persisted in settings.json by actor name.
/// </summary>
public sealed class TraceFieldConfig
{
    public string Name { get; set; } = "Field";
    public List<string> Actors { get; set; } = new();

    public TraceFieldConfig()
    {
    }

    public TraceFieldConfig(string name, IEnumerable<string> actors)
    {
        Name = name;
        if (actors != null) Actors.AddRange(actors);
    }

    public TraceFieldConfig Clone()
    {
        return new TraceFieldConfig(Name, Actors);
    }
}
