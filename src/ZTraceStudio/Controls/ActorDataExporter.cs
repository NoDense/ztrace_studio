using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

public sealed class ActorDataExportResult
{
    public int ActorCount;
    public int InstanceCount;
}

/// <summary>
/// Official Export Actor Data text writer (cb.a in the decompiled app):
/// one block per actor with an optional statistics summary and one row per
/// instance (start / execution / response / fragments).
/// </summary>
public static class ActorDataExporter
{
    public static ActorDataExportResult Export(string path,
        IEnumerable<TraceActor> actors, bool tabSeparated,
        bool includeStatistics)
    {
        var result = new ActorDataExportResult();
        using var writer = new StreamWriter(path, false,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (TraceActor actor in actors)
        {
            List<TraceInstance> instances =
                TraceInstanceQueries.ForActor(actor);
            writer.WriteLine();
            writer.WriteLine(ActorKind(actor) + " " + actor.Name);
            if (includeStatistics)
            {
                WriteStatistics(writer, instances);
            }
            WriteInstances(writer, instances, tabSeparated);
            result.ActorCount++;
            result.InstanceCount += instances.Count;
        }
        return result;
    }

    private static void WriteStatistics(TextWriter writer,
        List<TraceInstance> instances)
    {
        Stats(instances, i => i.Execution,
            out double execMin, out double execAvg, out double execMax);
        Stats(instances, i => i.Response,
            out double respMin, out double respAvg, out double respMax);

        int fragmentCount = 0;
        int fragMin = int.MaxValue;
        int fragMax = int.MinValue;
        double fragSum = 0;
        foreach (TraceInstance instance in instances)
        {
            int fragments = instance.Fragmentation;
            fragmentCount += fragments;
            if (fragments < fragMin) fragMin = fragments;
            if (fragments > fragMax) fragMax = fragments;
            fragSum += fragments;
        }
        if (instances.Count == 0)
        {
            fragMin = 0;
            fragMax = 0;
        }

        writer.WriteLine("  Instance count: " + instances.Count);
        writer.WriteLine("  Fragment count: " + fragmentCount);
        writer.WriteLine("  Execution time");
        writer.WriteLine("     Range: " + FormatDuration(execMin) +
                         " to " + FormatDuration(execMax));
        writer.WriteLine("     Average: " + FormatDuration(execAvg));
        writer.WriteLine("  Response time");
        writer.WriteLine("     Range: " + FormatDuration(respMin) +
                         " to " + FormatDuration(respMax));
        writer.WriteLine("     Average: " + FormatDuration(respAvg));

        if (instances.Count > 1)
        {
            var periods = new List<double>(instances.Count - 1);
            var separations = new List<double>(instances.Count - 1);
            for (int i = 1; i < instances.Count; i++)
            {
                periods.Add(instances[i].Start - instances[i - 1].Start);
                separations.Add(Math.Max(0,
                    instances[i].Start - instances[i - 1].End));
            }
            Stats(periods, out double pMin, out double pAvg, out double pMax);
            Stats(separations, out double sMin, out double sAvg,
                out double sMax);
            writer.WriteLine("  Periodicity");
            writer.WriteLine("     Range: " + FormatDuration(pMin) +
                             " to " + FormatDuration(pMax));
            writer.WriteLine("     Average: " + FormatDuration(pAvg));
            writer.WriteLine("  Separation");
            writer.WriteLine("     Range: " + FormatDuration(sMin) +
                             " to " + FormatDuration(sMax));
            writer.WriteLine("     Average: " + FormatDuration(sAvg));
        }

        writer.WriteLine("  Fragmentation");
        writer.WriteLine("     Range: " + fragMin + " to " + fragMax);
        writer.WriteLine("     Average: " +
            (instances.Count == 0
                ? "0"
                : (fragSum / instances.Count).ToString("0.###",
                    CultureInfo.InvariantCulture)));
    }

    private static void WriteInstances(TextWriter writer,
        List<TraceInstance> instances, bool tabSeparated)
    {
        writer.WriteLine(tabSeparated
            ? "Start time\tExecution time\tResponse time\tFragments"
            : "Start time   Execution time   Response time   Fragments");
        foreach (TraceInstance instance in instances)
        {
            string start = TraceFormat.Clock(instance.Start);
            string execution = TraceFormat.MeasureDuration(
                instance.Execution);
            string response = TraceFormat.MeasureDuration(instance.Response);
            int fragments = instance.Fragmentation;
            if (tabSeparated)
            {
                writer.WriteLine(start + "\t" + execution + "\t" +
                                 response + "\t" + fragments);
            }
            else
            {
                writer.WriteLine(start.PadLeft(10) + "   " +
                                 execution.PadLeft(14) + "   " +
                                 response.PadLeft(13) + "   " +
                                 fragments.ToString().PadLeft(9));
            }
        }
    }

    private static string ActorKind(TraceActor actor) =>
        actor.IsIsr ? "Interrupt" : "Task";

    private static string FormatDuration(double seconds) =>
        TraceFormat.MeasureDuration(seconds);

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
        foreach (TraceInstance instance in instances)
        {
            double value = selector(instance);
            if (value < min) min = value;
            if (value > max) max = value;
            sum += value;
        }
        average = sum / instances.Count;
    }

    private static void Stats(List<double> values,
        out double min, out double average, out double max)
    {
        if (values == null || values.Count == 0)
        {
            min = 0;
            average = 0;
            max = 0;
            return;
        }
        min = double.MaxValue;
        max = double.MinValue;
        double sum = 0;
        foreach (double value in values)
        {
            if (value < min) min = value;
            if (value > max) max = value;
            sum += value;
        }
        average = sum / values.Count;
    }
}
