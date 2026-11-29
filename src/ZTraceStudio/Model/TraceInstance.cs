using System;
using System.Collections.Generic;

namespace ZTraceStudio.Model;

/// <summary>
/// Official actor instance (ac0): one activation of a task/ISR, from the
/// ready/activation timestamp to the finish timestamp, containing one or
/// more execution fragments (each context switch or interrupt splits it).
/// </summary>
public sealed class TraceInstance
{
    public TraceActor Actor;
    /// <summary>0-based position in <see cref="TraceActor.Instances"/>.</summary>
    public int Index;
    /// <summary>Activation/ready time when known, else first fragment start.</summary>
    public double Start;
    public double End;
    /// <summary>Still running when the trace ends without an explicit finish.</summary>
    public bool Incomplete;
    public List<TraceFragment> Fragments = new();

    public double Execution
    {
        get
        {
            double sum = 0;
            foreach (var fragment in Fragments) sum += fragment.End - fragment.Start;
            return sum;
        }
    }

    public double Response => Math.Max(0, End - Start);
    public int Fragmentation => Fragments.Count;
}

/// <summary>
/// Helpers over the instance model. Traces built without the projector's
/// instance tracker (DemoTraceFactory, older paths) fall back to one
/// synthetic instance per fragment so the Selection Details panel still
/// has something meaningful to show.
/// </summary>
public static class TraceInstanceQueries
{
    public static List<TraceInstance> ForActor(TraceActor actor)
    {
        if (actor.Instances.Count > 0) return actor.Instances;
        var list = new List<TraceInstance>(actor.Fragments.Count);
        foreach (var fragment in actor.Fragments)
        {
            var instance = new TraceInstance
            {
                Actor = actor,
                Index = list.Count,
                Start = fragment.Start,
                End = fragment.End,
            };
            instance.Fragments.Add(fragment);
            list.Add(instance);
        }
        return list;
    }

    public static TraceInstance FindByFragment(List<TraceInstance> instances,
        TraceFragment fragment)
    {
        if (fragment == null) return null;
        foreach (var instance in instances)
        {
            if (instance.Fragments.Contains(fragment)) return instance;
        }
        foreach (var instance in instances)
        {
            if (fragment.Start >= instance.Start &&
                fragment.Start <= instance.End)
            {
                return instance;
            }
        }
        return null;
    }

    public static TraceInstance FindByTime(List<TraceInstance> instances,
        double time)
    {
        TraceInstance best = null;
        foreach (var instance in instances)
        {
            if (instance.Start <= time && time <= instance.End) return instance;
            if (instance.Start <= time) best = instance;
        }
        return best;
    }

    public static TraceInstance Previous(List<TraceInstance> instances,
        TraceInstance current)
    {
        int index = instances.IndexOf(current);
        return index > 0 ? instances[index - 1] : null;
    }

    public static TraceInstance Next(List<TraceInstance> instances,
        TraceInstance current)
    {
        int index = instances.IndexOf(current);
        return index >= 0 && index + 1 < instances.Count
            ? instances[index + 1]
            : null;
    }

    public static void ExecutionStats(List<TraceInstance> instances,
        out double min, out double average, out double max) =>
        Stats(instances, i => i.Execution, out min, out average, out max);

    public static void ResponseStats(List<TraceInstance> instances,
        out double min, out double average, out double max) =>
        Stats(instances, i => i.Response, out min, out average, out max);

    public static void FragmentationStats(List<TraceInstance> instances,
        out int min, out double average, out int max)
    {
        if (instances == null || instances.Count == 0)
        {
            min = 0;
            average = 0;
            max = 0;
            return;
        }
        min = int.MaxValue;
        max = int.MinValue;
        double sum = 0;
        foreach (var instance in instances)
        {
            int value = instance.Fragmentation;
            if (value < min) min = value;
            if (value > max) max = value;
            sum += value;
        }
        average = sum / instances.Count;
    }

    private static void Stats(List<TraceInstance> instances,
        Func<TraceInstance, double> selector,
        out double min, out double average, out double max)
    {
        if (instances == null || instances.Count == 0)
        {
            min = 0;
            average = 0;
            max = 0;
            return;
        }
        min = double.MaxValue;
        max = double.MinValue;
        double sum = 0;
        foreach (var instance in instances)
        {
            double value = selector(instance);
            if (value < min) min = value;
            if (value > max) max = value;
            sum += value;
        }
        average = sum / instances.Count;
    }
}
