using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ZTraceStudio.Model;

namespace ZTraceStudio.Demo;

/// <summary>
/// Deterministic demo trace used by the first UI build. It has the same shape
/// as a real Percepio trace: actor priorities, fragments, kernel service calls,
/// an ISR, a state-machine field and context switches. The PSF reader will
/// later replace this factory without changing the view layer.
/// </summary>
public static class DemoTraceFactory
{
    public static DemoTrace Create()
    {
        var trace = new DemoTrace
        {
            Name = "demo_zephyr.psf",
            Start = 9.550000,
            End = 9.650000,
        };

        var idle = AddActor(trace, "IDLE", Color.FromArgb(0xA9, 0xB2, 0xBA), 15);
        var tzctrl = AddActor(trace, "TzCtrl", Color.FromArgb(0x1E, 0x88, 0xE5), 10);
        var hmi = AddActor(trace, "HMI", Color.FromArgb(0x43, 0xA0, 0x47), 8);
        var control = AddActor(trace, "Control", Color.FromArgb(0xFD, 0xD8, 0x35), 6);
        var motor = AddActor(trace, "Motor", Color.FromArgb(0xF4, 0x51, 0x1E), 4);
        var isr = AddActor(trace, "Pos_ADC_ISR", Color.FromArgb(0xC6, 0x28, 0x28), 1);
        isr.IsIsr = true;

        // Execution fragments. The ISR has the highest priority, then Motor,
        // Control, HMI and the low-priority TzCtrl helper.
        AddPeriodic(trace, isr, 0.0040, 0.00012, 0.00020);
        AddPeriodic(trace, motor, 0.0050, 0.00060, 0.00090);
        AddPeriodic(trace, control, 0.0070, 0.00100, 0.00180);
        AddPeriodic(trace, hmi, 0.0120, 0.00120, 0.00220);
        AddPeriodic(trace, tzctrl, 0.0200, 0.00030, 0.00060);

        AddIdleFragments(trace, idle);

        BuildEvents(trace, tzctrl, hmi, control, motor, isr);
        BuildStates(trace);
        BuildContextSwitches(trace);

        // Tracealyzer draws lowest-priority actors to the left and highest
        // priority to the right in the vertical view. Smaller Zephyr numeric
        // priorities mean "higher priority", so sort descending.
        trace.Actors.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        trace.Events.Sort((a, b) => a.Time.CompareTo(b.Time));
        return trace;
    }

    private static TraceActor AddActor(DemoTrace trace, string name, Color color, int priority)
    {
        var actor = new TraceActor { Name = name, Color = color, Priority = priority };
        trace.Actors.Add(actor);
        return actor;
    }

    private static void AddPeriodic(DemoTrace trace, TraceActor actor,
        double period, double minDuration, double maxDuration)
    {
        int i = 0;
        for (double t = trace.Start + period * 0.4; t < trace.End; t += period, i++)
        {
            double jitter = ((i * 37) % 11) / 11.0 * 0.25;
            double duration = minDuration + (maxDuration - minDuration) *
                (((i * 53) % 13) / 13.0);
            double start = t + jitter * period;
            double end = start + duration;
            if (end > trace.End) end = trace.End;
            if (end <= start) continue;
            actor.Fragments.Add(new TraceFragment { Start = start, End = end, Actor = actor });
        }
    }

    private static void AddIdleFragments(DemoTrace trace, TraceActor idle)
    {
        var busy = trace.Actors
            .Where(a => a != idle)
            .SelectMany(a => a.Fragments)
            .OrderBy(f => f.Start)
            .ToList();

        var merged = new List<(double Start, double End)>();
        foreach (var fragment in busy)
        {
            int last = merged.Count - 1;
            if (merged.Count == 0 || fragment.Start > merged[last].End)
            {
                merged.Add((fragment.Start, fragment.End));
            }
            else if (fragment.End > merged[last].End)
            {
                merged[last] = (merged[last].Start, fragment.End);
            }
        }

        double cursor = trace.Start;
        foreach (var (start, end) in merged)
        {
            if (start > cursor)
            {
                idle.Fragments.Add(new TraceFragment
                {
                    Start = cursor,
                    End = Math.Min(start, trace.End),
                    Actor = idle,
                });
            }
            cursor = Math.Max(cursor, end);
            if (cursor >= trace.End) break;
        }
        if (cursor < trace.End)
        {
            idle.Fragments.Add(new TraceFragment
            {
                Start = cursor,
                End = trace.End,
                Actor = idle,
            });
        }
    }

    private static void BuildEvents(DemoTrace trace, TraceActor tzctrl,
        TraceActor hmi, TraceActor control, TraceActor motor, TraceActor isr)
    {
        AddEvent(trace, tzctrl, 9.550900, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, hmi, 9.552100, "[SystemState] Starting", EventKind.UserEvent);
        AddEvent(trace, control, 9.553500, "xQueueSend(HMIQueue)", EventKind.Call);
        AddEvent(trace, motor, 9.554800, "xQueueReceive(CtrlDataQueue, 100)", EventKind.Call);
        AddEvent(trace, isr, 9.555200, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, motor, 9.555600, "xQueueReceive(CtrlDataQueue, 100) blocks", EventKind.Block);
        AddEvent(trace, hmi, 9.557100, "xQueueReceive(HMIQueue, 0)", EventKind.Call);
        AddEvent(trace, control, 9.558600, "xSemaphoreTake(CtrlSem, 0)", EventKind.Call);
        AddEvent(trace, motor, 9.560000, "xQueueReceive(CtrlDataQueue, 100) returns 971 us", EventKind.Return);
        AddEvent(trace, hmi, 9.561700, "Actor Ready: Control", EventKind.Notice);
        AddEvent(trace, tzctrl, 9.563200, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, control, 9.564900, "xSemaphoreGive(CtrlSem)", EventKind.Return);
        AddEvent(trace, isr, 9.566300, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, motor, 9.568000, "vTaskDelay(10)", EventKind.Delay);
        AddEvent(trace, hmi, 9.569600, "[SystemState] Moving", EventKind.UserEvent);
        AddEvent(trace, control, 9.571200, "xQueueReceive(HMIQueue, 0) timeout after 100000 us", EventKind.Timeout);
        AddEvent(trace, motor, 9.573000, "xQueueReceive(CtrlDataQueue, 100)", EventKind.Call);
        AddEvent(trace, tzctrl, 9.574500, "xQueueSend(CtrlDataQueue)", EventKind.Call);
        AddEvent(trace, hmi, 9.576200, "xQueueReceive(HMIQueue, 0)", EventKind.Call);
        AddEvent(trace, isr, 9.577900, "Actor Ready: Motor", EventKind.Notice);
        AddEvent(trace, motor, 9.579500, "xQueueReceive(CtrlDataQueue, 100) blocks", EventKind.Block);
        AddEvent(trace, control, 9.581200, "xSemaphoreTake(CtrlSem, 100)", EventKind.Call);
        AddEvent(trace, hmi, 9.583000, "[SystemState] Starting", EventKind.UserEvent);
        AddEvent(trace, motor, 9.584700, "xQueueReceive(CtrlDataQueue, 100) returns 1976 us", EventKind.Return);
        AddEvent(trace, tzctrl, 9.586300, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, control, 9.588000, "xQueueSend(HMIQueue)", EventKind.Call);
        AddEvent(trace, isr, 9.589600, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, hmi, 9.591300, "[SystemState] Moving", EventKind.UserEvent);
        AddEvent(trace, motor, 9.593000, "vTaskDelay(10)", EventKind.Delay);
        AddEvent(trace, control, 9.594700, "xSemaphoreGive(CtrlSem)", EventKind.Return);
        AddEvent(trace, tzctrl, 9.596400, "xQueueSend(CtrlDataQueue)", EventKind.Call);
        AddEvent(trace, hmi, 9.598000, "xQueueReceive(HMIQueue, 0)", EventKind.Call);
        AddEvent(trace, motor, 9.599700, "xQueueReceive(CtrlDataQueue, 0) timeout after 100000 us", EventKind.Timeout);
        AddEvent(trace, isr, 9.601400, "Actor Ready: HMI", EventKind.Notice);
        AddEvent(trace, control, 9.603100, "xQueueSend(HMIQueue)", EventKind.Call);
        AddEvent(trace, hmi, 9.604800, "[SystemState] Stopped", EventKind.UserEvent);
        AddEvent(trace, motor, 9.606500, "xQueueReceive(CtrlDataQueue, 100) blocks", EventKind.Block);
        AddEvent(trace, tzctrl, 9.608200, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, control, 9.609900, "xSemaphoreTake(CtrlSem, 0)", EventKind.Call);
        AddEvent(trace, motor, 9.611600, "xQueueReceive(CtrlDataQueue, 100) returns 28533 us", EventKind.Return);
        AddEvent(trace, hmi, 9.613300, "Actor Ready: Motor", EventKind.Notice);
        AddEvent(trace, isr, 9.615000, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, control, 9.616700, "xQueueSend(HMIQueue)", EventKind.Call);
        AddEvent(trace, tzctrl, 9.618400, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, motor, 9.620100, "vTaskDelay(10)", EventKind.Delay);
        AddEvent(trace, hmi, 9.621800, "[SystemState] Stopping", EventKind.UserEvent);
        AddEvent(trace, control, 9.623500, "xSemaphoreGive(CtrlSem)", EventKind.Return);
        AddEvent(trace, motor, 9.625200, "xQueueReceive(CtrlDataQueue, 100)", EventKind.Call);
        AddEvent(trace, hmi, 9.626900, "xQueueReceive(HMIQueue, 0)", EventKind.Call);
        AddEvent(trace, tzctrl, 9.628600, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, isr, 9.630300, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, motor, 9.632000, "xQueueReceive(CtrlDataQueue, 100) returns 1000 us", EventKind.Return);
        AddEvent(trace, control, 9.633700, "xQueueSend(HMIQueue)", EventKind.Call);
        AddEvent(trace, hmi, 9.635400, "[SystemState] Stopped", EventKind.UserEvent);
        AddEvent(trace, motor, 9.637100, "vTaskDelay(10)", EventKind.Delay);
        AddEvent(trace, control, 9.638800, "xSemaphoreTake(CtrlSem, 100)", EventKind.Call);
        AddEvent(trace, tzctrl, 9.640500, "vTaskDelay(1)", EventKind.Delay);
        AddEvent(trace, isr, 9.642200, "xQueueSendFromISR(AdcQueue)", EventKind.Notice);
        AddEvent(trace, hmi, 9.643900, "xQueueReceive(HMIQueue, 0)", EventKind.Call);
        AddEvent(trace, motor, 9.645600, "xQueueReceive(CtrlDataQueue, 100) blocks", EventKind.Block);
        AddEvent(trace, control, 9.647300, "xSemaphoreGive(CtrlSem)", EventKind.Return);
        AddEvent(trace, hmi, 9.649000, "Actor Ready: Control", EventKind.Notice);
    }

    private static void AddEvent(DemoTrace trace, TraceActor actor,
        double time, string text, EventKind kind)
    {
        trace.Events.Add(new TraceEventLabel
        {
            Time = time,
            Actor = actor,
            Text = text,
            Kind = kind,
        });
    }

    private static void BuildStates(DemoTrace trace)
    {
        var init = new StateTrack { Name = "Init", Color = Color.FromArgb(0xD6, 0xEC, 0xFF) };
        var starting = new StateTrack { Name = "Starting", Color = Color.FromArgb(0x1E, 0x88, 0xE5) };
        var moving = new StateTrack { Name = "Moving", Color = Color.FromArgb(0x43, 0xA0, 0x47) };
        var stopped = new StateTrack { Name = "Stopped", Color = Color.FromArgb(0xD8, 0x1B, 0x60) };
        var stopping = new StateTrack { Name = "Stopping", Color = Color.FromArgb(0xF4, 0x51, 0x1E) };

        init.Intervals.Add(new StateInterval { Start = 9.550000, End = 9.552000 });
        starting.Intervals.Add(new StateInterval { Start = 9.552000, End = 9.558000 });
        moving.Intervals.Add(new StateInterval { Start = 9.558000, End = 9.575000 });
        starting.Intervals.Add(new StateInterval { Start = 9.575000, End = 9.582000 });
        moving.Intervals.Add(new StateInterval { Start = 9.582000, End = 9.595000 });
        stopped.Intervals.Add(new StateInterval { Start = 9.595000, End = 9.605000 });
        moving.Intervals.Add(new StateInterval { Start = 9.605000, End = 9.625000 });
        stopping.Intervals.Add(new StateInterval { Start = 9.625000, End = 9.635000 });
        stopped.Intervals.Add(new StateInterval { Start = 9.635000, End = 9.650000 });

        trace.States.Add(init);
        trace.States.Add(starting);
        trace.States.Add(moving);
        trace.States.Add(stopped);
        trace.States.Add(stopping);
    }

    private static void BuildContextSwitches(DemoTrace trace)
    {
        var boundaries = trace.Actors
            .SelectMany(a => a.Fragments)
            .Select(f => (Time: f.Start, Actor: f.Actor))
            .OrderBy(x => x.Time)
            .ToList();

        string current = "scheduler";
        foreach (var (time, actor) in boundaries)
        {
            if (!string.Equals(current, actor.Name, StringComparison.Ordinal))
            {
                trace.ContextSwitches.Add(new ContextSwitchRow
                {
                    Time = time,
                    From = current,
                    To = actor.Name,
                });
                current = actor.Name;
            }
        }
    }
}
