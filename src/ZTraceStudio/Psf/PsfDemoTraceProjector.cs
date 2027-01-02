using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ZTraceStudio.Model;

namespace ZTraceStudio.Psf;

public sealed class PsfDemoTraceProjector
{
    public PsfLoadResult Project(PsfDocument doc, PsfLoadOptions options,
        string name)
    {
        options ??= new PsfLoadOptions();
        var result = new PsfLoadResult();
        var objects = new PsfObjectTable(doc.Header.WordWidth);
        foreach (var entry in doc.Entries)
        {
            objects.ObserveEntry(entry);
        }
        // A TraceArchive slice starts at an index checkpoint; restore the
        // object table that was in effect before its first record.
        objects.RestoreMetadata(options.InitialState?.Objects);
        SeedActorCache(objects, options.ActorCache);
        List<PsfRecord> records = LoadRecords(doc, options.RecordCache);

        var firstConverter = new PsfTimestampConverter(doc.Header.Timestamp);
        if (options.InitialState?.TimestampState != null)
            firstConverter.RestoreState(options.InitialState.TimestampState);
        double minTime = double.PositiveInfinity;
        double maxTime = double.NegativeInfinity;
        var recordTimes = new double[records.Count];
        for (int i = 0; i < records.Count; i++)
        {
            PsfRecord record = records[i];
            double t = firstConverter.ToSeconds(record.RawTimestamp);
            recordTimes[i] = t;
            if (t < minTime) minTime = t;
            if (t > maxTime) maxTime = t;
            objects.Observe(record);
        }

        if (records.Count == 0)
            throw new InvalidOperationException("PSF contains no events");

        // Section replay (TraceArchive): keep the original timestamps but only
        // materialise the requested window. Without a window this is the old
        // whole-trace path exactly.
        bool ranged = options.RangeStartSeconds.HasValue ||
                      options.RangeEndSeconds.HasValue;
        // Keep the caller's section boundary even when it lies between the
        // last record of this slice and the first record of the next one.
        // (Clamping it to maxTime would turn a half-open end into excluding
        // this slice's own last record.)
        double startTime = ranged ? options.RangeStartSeconds ?? minTime : minTime;
        double endTime = ranged ? options.RangeEndSeconds ?? maxTime : maxTime;
        if (endTime < startTime)
            throw new ArgumentException("The selected trace section is empty.");

        var counters = new Dictionary<int, int>();
        var warningRows = new List<TraceWarning>();
        var stamps = new List<TraceRecordStamp>();
        int recordCount = 0;
        for (int i = 0; i < records.Count; i++)
        {
            PsfRecord record = records[i];
            double t = recordTimes[i];
            if (t < startTime || t > endTime ||
                (!options.RangeEndInclusive && t >= endTime)) continue;

            recordCount++;
            stamps.Add(new TraceRecordStamp
            {
                Time = t,
                // Index refers to the filtered record stream handled by this
                // projection (TimeFormat event-index mode uses this array).
                Index = recordCount - 1,
            });

            if (counters.TryGetValue(record.Core, out int last))
            {
                int expected = (last + 1) & (doc.Header.Cores > 1 ? 0x0FFF : 0xFFFF);
                if (record.Sequence != expected && warningRows.Count < 1000)
                {
                    string text =
                        $"Event counter gap on CPU {record.Core}: " +
                        $"expected {expected}, got {record.Sequence} " +
                        $"(0x{record.Offset:X})";
                    result.Warnings.Add(text);
                    warningRows.Add(new TraceWarning
                    {
                        Time = t,
                        Core = record.Core,
                        Offset = record.Offset,
                        Text = text,
                    });
                }
            }
            counters[record.Core] = record.Sequence;
        }

        if (recordCount == 0)
            throw new InvalidOperationException(
                "The selected PSF section contains no events");

        objects.FillPrioritiesFromEntryStates();

        var trace = new DemoTrace
        {
            Name = name,
            PlatformVersion = doc.Header.PlatformVersion,
            PsfVersion = doc.Header.Version,
            WordWidth = doc.Header.WordWidth,
            RecordCount = recordCount,
            SymbolCount = doc.Entries.Count,
            ObjectCount = objects.Objects.Count(),
            TimestampFrequency = firstConverter.Frequency,
            Start = startTime,
            End = endTime,
            CoreCount = Math.Max(1, doc.Header.Cores),
            TickSeconds = firstConverter.Frequency > 0
                ? 1.0 / firstConverter.Frequency
                : 1e-6,
            RecordStamps = stamps,
        };
        trace.Warnings.AddRange(warningRows);
        var actorsByHandle = CreateActors(trace, objects, options);
        foreach (var pair in actorsByHandle)
        {
            result.ActorNames[pair.Key] = pair.Value.Name;
            if (objects.TryGet(pair.Key, out PsfObject obj))
            {
                result.ActorInfo[pair.Key] = new PsfActorInfo
                {
                    Handle = pair.Key,
                    Name = pair.Value.Name,
                    Kind = obj.Kind,
                    Priority = obj.Priority,
                    StackSize = obj.StackSize,
                };
            }
        }
        var tracker = new TraceInstanceTracker(actorsByHandle);
        if (options.InitialState?.State?.Instances != null)
            tracker.RestoreState(options.InitialState.State.Instances);

        ulong current = options.InitialState?.CurrentHandle ?? 2; // TRACE_HANDLE_NO_TASK
        if (ranged)
        {
            // A section begins mid-stream: recover the running actor from
            // the last switch before the window. The lightweight warm-up
            // only reads switch records; stage 2 will persist this state in
            // index checkpoints so no prefix scan is needed at all.
            for (int i = 0; i < records.Count; i++)
            {
                if (recordTimes[i] >= startTime) break;
                PsfRecord r = records[i];
                if ((r.Code == 0x033 || r.Code == 0x034 ||
                     r.Code == 0x035 || r.Code == 0x036 ||
                     r.Code == 0x037) && r.Params.Length > 0)
                {
                    current = r.Params[0];
                }
            }
        }
        PsfProjectorCheckpointState savedState = options.InitialState?.State;
        var isrStack = savedState?.IsrStack != null
            ? new Stack<ulong>(savedState.IsrStack)
            : new Stack<ulong>();
        var fragmentStart = new Dictionary<ulong, double>();
        if (savedState?.FragmentStarts != null)
        {
            foreach (TraceFragmentStartState open in savedState.FragmentStarts)
                fragmentStart[open.Handle] = open.Start;
        }
        else if (ranged && current != 2)
        {
            // Fallback for older checkpoints without scheduler state.
            fragmentStart[current] = startTime;
        }
        var formatter = new PsfEventFormatter(objects, doc.Header.WordWidth,
            options.FunctionSymbols);
        var heaps = new TraceHeapTracker();
        foreach (PsfEntry entry in doc.Entries)
        {
            heaps.ObserveEntry(entry);
        }
        if (options.InitialState?.State?.Heaps != null)
            heaps.RestoreState(options.InitialState.State.Heaps);

        for (int recordIndex = 0; recordIndex < records.Count; recordIndex++)
        {
            PsfRecord record = records[recordIndex];
            double t = recordTimes[recordIndex];
            if (t < startTime) continue;
            if (t > endTime ||
                (!options.RangeEndInclusive && t >= endTime)) break;
            tracker.Observe(record, t, current);
            if (record.Code == 0x0EA && record.Params.Length >= 2 &&
                actorsByHandle.TryGetValue(record.Params[0], out var stackActor))
            {
                int unused = (int)(uint)record.Params[1];
                if (!stackActor.MinUnusedStack.HasValue ||
                    unused < stackActor.MinUnusedStack.Value)
                {
                    stackActor.MinUnusedStack = unused;
                }
                if (stackActor.StackSamples.Count >= 10000)
                {
                    stackActor.StackSamples.RemoveRange(0, 2500);
                }
                stackActor.StackSamples.Add(new TraceStackSample
                {
                    Time = t,
                    Unused = unused,
                });
            }
            HandleSwitch(record, t, ref current, isrStack, fragmentStart,
                actorsByHandle, trace, tracker);
            RecordHistory(record, t, objects, formatter, actorsByHandle);
            RecordCommunication(record, t, current, actorsByHandle,
                objects);
            heaps.Observe(record, t, objects, formatter);

            // Thread switches are already represented by the synthesized
            // Context switch rows; every other record goes to the Event Log.
            bool switchRecord = record.Code == 0x035 ||
                                record.Code == 0x036 ||
                                record.Code == 0x037;
            if (!switchRecord)
            {
                AddLogEntry(record, t, current, actorsByHandle, formatter,
                    objects, trace, options);
            }

            if (ShouldLabel(record, options))
            {
                AddLabel(record, t, current, actorsByHandle, formatter,
                    objects, trace, options);
            }

        }

        var lastFragment = CloseCurrent(endTime, current, fragmentStart,
            actorsByHandle, 0);
        tracker.OnFragmentClosed(current, lastFragment);
        tracker.Finish(endTime);
        heaps.Finish(trace.Start);
        trace.Heaps.AddRange(heaps.Heaps);

        trace.Events.Sort((a, b) => a.Time.CompareTo(b.Time));
        trace.Log.Sort((a, b) => a.Time.CompareTo(b.Time));
        trace.ContextSwitches.Sort((a, b) => a.Time.CompareTo(b.Time));
        foreach (PsfObject obj in objects.Objects
                     .OrderBy(o => ObjectTypeLabel(o))
                     .ThenBy(o => o.Name, StringComparer.Ordinal))
        {
            trace.Objects.Add(new TraceObject
            {
                Type = ObjectTypeLabel(obj),
                Name = obj.Name,
                Handle = obj.Handle,
                Priority = obj.Priority,
                StackSize = obj.StackSize,
                History = obj.History.OrderBy(e => e.Time).ToList(),
                States = obj.StateChanges.OrderBy(e => e.Time).ToList(),
                Communications = obj.Communications
                    .OrderBy(e => e.Time).ToList(),
            });
        }
        result.Trace = trace;
        result.RecordCount = recordCount;
        result.LabelCount = trace.Events.Count;
        return result;
    }

    /// <summary>
    /// Lightweight object history for Object History / Priority Changes:
    /// priority_set/PriorityChange updates the actor history, while service
    /// events whose first handle parameter resolves to a kernel object are
    /// recorded on that object with their formatted text.
    /// </summary>
    private static void RecordHistory(PsfRecord record, double t,
        PsfObjectTable objects, PsfEventFormatter formatter,
        Dictionary<ulong, TraceActor> actors)
    {
        if (!ZephyrEventTable.Events.TryGetValue(record.Code, out Ev ev))
            return;
        int words = Math.Min(record.ParamWordCount, ev.Params.Length);
        bool priorityEvent = ev.Kind == EvKind.PriorityChange ||
            (ev.Service != null &&
             ev.Service.IndexOf("priority_set",
                 StringComparison.Ordinal) >= 0);
        if (priorityEvent && words >= 2)
        {
            ulong handle = record.Params[0];
            int priority = (int)(uint)record.Params[1];
            if (actors.TryGetValue(handle, out TraceActor actor))
            {
                if (actor.PriorityHistory.Count < 5000)
                {
                    actor.PriorityHistory.Add(new TraceActorPriorityChange
                    {
                        Time = t,
                        Priority = priority,
                        SourceId = record.Offset,
                    });
                }
                actor.Priority = priority;
            }
            if (objects.TryGet(handle, out PsfObject actorObject))
            {
                if (actorObject.History.Count < 5000)
                {
                    actorObject.History.Add(new TraceObjectEvent
                    {
                        Time = t,
                        Text = "priority -> " + priority,
                    });
                }
            }
        }

        for (int i = 0; i < words; i++)
        {
            ParamSpec spec = ev.Params[i];
            if (spec.Virtual) continue;
            if (spec.Type != PsfParamDataType.Handle &&
                spec.Type != PsfParamDataType.SpecialHandle &&
                spec.Type != PsfParamDataType.KnownObjectId)
            {
                continue;
            }
            ulong handle = record.Params[i];
            if (!objects.TryGet(handle, out PsfObject obj) || obj.IsActor)
                continue;
            string text;
            try
            {
                text = formatter.Format(record);
            }
            catch
            {
                text = ev.Text;
            }
            if (obj.History.Count < 5000)
            {
                obj.History.Add(new TraceObjectEvent
                {
                    Time = t,
                    Text = text,
                });
            }
            if (TryReadStateAfter(record, ev, words, out int state) &&
                obj.StateChanges.Count < 5000)
            {
                obj.StateChanges.Add(new TraceObjectStateChange
                {
                    Time = t,
                    Value = state,
                    Text = text,
                    SourceId = record.Offset,
                });
            }
            break;
        }
    }

    /// <summary>
    /// Records actor operations on communication objects for Communication
    /// Flow: successful send/receive on queues/semaphores and mutex
    /// lock/unlock. Blocked/timeout attempts are not communication edges.
    /// </summary>
    private static void RecordCommunication(PsfRecord record, double t,
        ulong current, Dictionary<ulong, TraceActor> actors,
        PsfObjectTable objects)
    {
        TraceCommunicationKind kind;
        switch (record.Code)
        {
            case 0x051: // k_sem_give
            case 0x0DE: // k_msgq_put
            case 0x0C2: // k_queue_append
            case 0x0C3: // k_queue_alloc_append
            case 0x0C5: // k_queue_prepend
            case 0x0C6: // k_queue_alloc_prepend
            case 0x0BC: // queue_insert
            case 0x105: // k_fifo_put
            case 0x117: // k_lifo_put
                kind = TraceCommunicationKind.Send;
                break;
            case 0x061: // k_sem_take
            case 0x0E1: // k_msgq_get
            case 0x0CD: // k_queue_get
            case 0x0D0: // k_queue_remove
            case 0x10D: // k_fifo_get
            case 0x11B: // k_lifo_get
                kind = TraceCommunicationKind.Receive;
                break;
            case 0x062: // k_mutex_lock
                kind = TraceCommunicationKind.Lock;
                break;
            case 0x052: // k_mutex_unlock
                kind = TraceCommunicationKind.Unlock;
                break;
            default:
                return;
        }
        if (record.Params.Length < 1) return;
        if (!objects.TryGet(record.Params[0], out PsfObject obj) ||
            obj.IsActor)
        {
            return;
        }
        if (!actors.TryGetValue(current, out TraceActor actor) ||
            actor == null)
        {
            return;
        }
        if (obj.Communications.Count >= 5000) return;
        obj.Communications.Add(new TraceCommunicationEvent
        {
            Time = t,
            ActorName = actor.Name,
            ActorColor = actor.Color,
            Kind = kind,
            SourceId = record.Offset,
        });
    }

    /// <summary>
    /// Reads the StateAfter PSF parameter (semaphore count, slab free
    /// blocks, ...) when the event table declares one.
    /// </summary>
    private static bool TryReadStateAfter(PsfRecord record, Ev ev,
        int words, out int value)
    {
        value = 0;
        // The Zephyr port emits k_sem_take success/failure as
        // (semaphore, count, ret); the generated table still lists the
        // timeout parameter, so the generic StateAfter index would read
        // the return code instead of the count.
        if ((record.Code == 0x061 || record.Code == 0x064) &&
            record.ParamWordCount >= 2)
        {
            value = unchecked((int)(uint)record.Params[1]);
            return true;
        }
        for (int i = 0; i < words; i++)
        {
            ParamSpec spec = ev.Params[i];
            if (spec.Virtual || spec.Use != PsfParamUsage.StateAfter)
                continue;
            value = unchecked((int)(uint)record.Params[i]);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Returns the complete record list, reusing the live cache when the
    /// retained byte prefix is unchanged. Parsing new bytes is the only
    /// incremental part; projection still rebuilds the trace (documented).
    /// </summary>
    private static List<PsfRecord> LoadRecords(PsfDocument doc,
        PsfRecordCache cache)
    {
        if (cache == null)
        {
            return doc.ReadRecordsFrom(doc.EventDataOffset, out _);
        }
        byte[] data = doc.Data;
        if (cache.Records.Count > 0 &&
            cache.EventDataOffset == doc.EventDataOffset &&
            cache.ParsedLength > 0 &&
            cache.ParsedLength <= data.Length &&
            HashPrefix(data, cache.ParsedLength) == cache.PrefixHash)
        {
            if (data.Length > cache.ParsedLength)
            {
                int start = cache.ParsedLength;
                List<PsfRecord> appended = doc.ReadRecordsFrom(start,
                    out int end);
                if (end > start)
                {
                    cache.Records.AddRange(appended);
                    cache.ParsedLength = end;
                    cache.PrefixHash = HashPrefix(data, end);
                }
            }
            return cache.Records;
        }

        List<PsfRecord> full = doc.ReadRecordsFrom(doc.EventDataOffset,
            out int fullEnd);
        cache.Records = full;
        cache.ParsedLength = Math.Max(fullEnd, doc.EventDataOffset);
        cache.EventDataOffset = doc.EventDataOffset;
        cache.PrefixHash = HashPrefix(data, cache.ParsedLength);
        return full;
    }

    private static ulong HashPrefix(byte[] data, int length)
    {
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < length; i++)
            {
                hash ^= data[i];
                hash *= 1099511628211UL;
            }
            return hash;
        }
    }

    private static void SeedActorCache(PsfObjectTable objects,
        IDictionary<ulong, PsfActorInfo> cache)
    {
        if (cache == null) return;
        foreach (PsfActorInfo info in cache.Values)
        {
            if (info == null) continue;
            PsfObject obj = objects.GetOrAdd(info.Handle);
            if (string.IsNullOrEmpty(obj.Name) &&
                !string.IsNullOrEmpty(info.Name))
            {
                obj.Name = info.Name;
            }
            if (obj.Kind == PsfObjectKind.Unknown &&
                info.Kind != PsfObjectKind.Unknown)
            {
                obj.Kind = info.Kind;
            }
            if (!obj.Priority.HasValue) obj.Priority = info.Priority;
            if (!obj.StackSize.HasValue) obj.StackSize = info.StackSize;
        }
    }

    private static Dictionary<ulong, TraceActor> CreateActors(
        DemoTrace trace, PsfObjectTable objects, PsfLoadOptions options)
    {
        var actors = objects.Objects
            .Where(o => o.IsActor)
            .OrderByDescending(o => o.Priority ?? int.MinValue)
            .ThenBy(o => o.Handle)
            .ToList();

        var map = new Dictionary<ulong, TraceActor>();
        foreach (var obj in actors)
        {
            string actorName = obj.Name;
            if (string.IsNullOrWhiteSpace(actorName) &&
                options.ActorNameCache != null &&
                options.ActorNameCache.TryGetValue(obj.Handle,
                    out string cachedName) &&
                !string.IsNullOrWhiteSpace(cachedName))
            {
                actorName = cachedName;
            }
            if (string.IsNullOrWhiteSpace(actorName))
            {
                actorName = $"0x{obj.Handle:X8}";
            }

            var actor = new TraceActor
            {
                Name = actorName,
                Color = Color.Gray,
                Priority = obj.Priority ?? 0,
                InitialPriority = obj.Priority,
                IsIsr = obj.Kind == PsfObjectKind.Isr,
                StackSize = obj.StackSize,
            };
            trace.Actors.Add(actor);
            map[obj.Handle] = actor;
        }
        // Official default Spectrum scheme; MainForm may re-apply
        // Classic/Custom and per-actor overrides from settings.
        TraceActorColorScheme.Apply(trace, TraceColorStyle.Spectrum, null);
        return map;
    }

    private static void HandleSwitch(PsfRecord record, double t,
        ref ulong current, Stack<ulong> isrStack,
        Dictionary<ulong, double> fragmentStart,
        Dictionary<ulong, TraceActor> actors, DemoTrace trace,
        TraceInstanceTracker tracker)
    {
        switch (record.Code)
        {
            case 0x033:
            {
                if (record.Params.Length < 1) return;
                ulong isr = record.Params[0];
                var fragment = CloseCurrent(t, current, fragmentStart,
                    actors, record.Core);
                tracker.OnFragmentClosed(current, fragment);
                tracker.OnSwitchAway(current, t, record.Code,
                    record.ParamWordCount);
                AddContext(trace, actors, current, isr, t, record.Core);
                isrStack.Push(current);
                current = isr;
                fragmentStart[isr] = t;
                tracker.OnSwitchTo(isr, t, record.Code,
                    record.ParamWordCount);
                break;
            }
            case 0x034:
            {
                if (record.Params.Length < 1) return;
                ulong isr = record.Params[0];
                var fragment = CloseCurrent(t, current, fragmentStart,
                    actors, record.Core);
                tracker.OnFragmentClosed(current, fragment);
                tracker.OnSwitchAway(current, t, record.Code,
                    record.ParamWordCount);
                if (isrStack.Count > 0) isrStack.Pop();
                AddContext(trace, actors, current, isr, t, record.Core);
                current = isr;
                fragmentStart[isr] = t;
                tracker.OnSwitchTo(isr, t, record.Code,
                    record.ParamWordCount);
                break;
            }
            case 0x035:
            case 0x036:
            case 0x037:
            {
                if (record.Params.Length < 1) return;
                ulong task = record.Params[0];
                var fragment = CloseCurrent(t, current, fragmentStart,
                    actors, record.Core);
                tracker.OnFragmentClosed(current, fragment);
                tracker.OnSwitchAway(current, t, record.Code,
                    record.ParamWordCount);
                bool isrReturn = record.Code == 0x037 &&
                    record.ParamWordCount == 1;
                if (isrReturn) isrStack.Clear();
                AddContext(trace, actors, current, task, t, record.Core);
                current = task;
                fragmentStart[task] = t;
                tracker.OnSwitchTo(task, t, record.Code,
                    record.ParamWordCount);
                break;
            }
        }
    }

    private static TraceFragment CloseCurrent(double t, ulong current,
        Dictionary<ulong, double> fragmentStart,
        Dictionary<ulong, TraceActor> actors, int core)
    {
        if (current == 2 || !fragmentStart.TryGetValue(current, out double start))
            return null;
        fragmentStart.Remove(current);
        if (t <= start) return null;
        if (!actors.TryGetValue(current, out var actor)) return null;
        var fragment = new TraceFragment
        {
            Start = start,
            End = t,
            Actor = actor,
            Core = core,
        };
        actor.Fragments.Add(fragment);
        return fragment;
    }

    private static void AddContext(DemoTrace trace,
        Dictionary<ulong, TraceActor> actors, ulong from, ulong to, double t,
        int cpu)
    {
        if (from == to) return;
        bool fromKnown = actors.TryGetValue(from, out var a);
        bool toKnown = actors.TryGetValue(to, out var b);
        string fromName = from == 2
            ? "startup"
            : fromKnown ? a.Name : $"0x{from:X8}";
        string toName = to == 2
            ? "startup"
            : toKnown ? b.Name : $"0x{to:X8}";
        trace.ContextSwitches.Add(new ContextSwitchRow
        {
            Time = t,
            From = fromName,
            To = toName,
            FromActor = from != 2 && fromKnown ? a : null,
            ToActor = to != 2 && toKnown ? b : null,
            Cpu = cpu,
        });
    }

    private static bool ShouldLabel(PsfRecord record, PsfLoadOptions options)
    {
        switch (record.Code)
        {
            case 0x001:
            case 0x033:
            case 0x034:
            case 0x035:
            case 0x036:
            case 0x037:
                return false;
            case 0x0B4:
            case 0x0F3:
                if (!options.IncludeBusyWaitEvents) return false;
                break;
            case 0x0FE:
            case 0x0FF:
                if (!options.IncludeGenericSyscallEvents) return false;
                break;
        }
        return true;
    }

    private static void AddLabel(PsfRecord record, double t, ulong current,
        Dictionary<ulong, TraceActor> actors, PsfEventFormatter formatter,
        PsfObjectTable objects, DemoTrace trace, PsfLoadOptions options)
    {
        long sourceId = record.Offset;
        if (trace.Events.Count >= options.MaxEventLabels)
        {
            if (!options.KeepLatestLabels) return;
            // Live mode follows the tail of the stream: retire the oldest
            // quarter in one pass so recent events keep their labels.
            trace.Events.RemoveRange(0,
                Math.Max(1, options.MaxEventLabels / 4));
        }

        var actor = ResolveEventActor(record, current, actors);
        if (actor == null) return;

        string text = formatter.Format(record);
        if (string.IsNullOrWhiteSpace(text)) return;

        EventKind kind = MapKind(record);
        string channel = "";
        if (kind == EventKind.UserEvent)
        {
            ResolveUserEventChannel(record, objects, out channel, out _);
        }
        trace.Events.Add(new TraceEventLabel
        {
            Time = t,
            Actor = actor,
            Text = text,
            Kind = kind,
            ObjectKey = ResolveObjectKey(record, objects),
            Channel = channel,
            SourceId = sourceId,
        });
    }

    private static void AddLogEntry(PsfRecord record, double t, ulong current,
        Dictionary<ulong, TraceActor> actors, PsfEventFormatter formatter,
        PsfObjectTable objects, DemoTrace trace, PsfLoadOptions options)
    {
        long sourceId = record.Offset;
        if (trace.Log.Count >= options.MaxLogEntries)
        {
            if (!options.KeepLatestLogEntries) return;
            trace.Log.RemoveRange(0,
                Math.Max(1, options.MaxLogEntries / 4));
        }

        string text = formatter.Format(record);
        if (string.IsNullOrWhiteSpace(text)) return;

        var actor = ResolveEventActor(record, current, actors);
        EventKind kind = MapKind(record);
        string channel = "";
        double? channelValue = null;
        if (kind == EventKind.UserEvent)
        {
            ResolveUserEventChannel(record, objects, out channel,
                out channelValue);
        }
        trace.Log.Add(new TraceLogEntry
        {
            Time = t,
            Actor = actor,
            ActorName = actor?.Name ?? (current == 2 ? "startup" : ""),
            Text = text,
            Kind = kind,
            Category = kind == EventKind.UserEvent
                ? "User events"
                : "Kernel / service",
            Cpu = record.Core,
            Channel = channel,
            ChannelValue = channelValue,
            ObjectKey = ResolveObjectKey(record, objects),
            SourceId = sourceId,
        });
    }

    private static TraceActor ResolveEventActor(PsfRecord record, ulong current,
        Dictionary<ulong, TraceActor> actors)
    {
        ulong target = current;
        switch (record.Code)
        {
            case 0x003:
            case 0x007:
            case 0x010:
            case 0x030:
            case 0x004:
            case 0x0EA:
            case 0x033:
            case 0x034:
                if (record.Params.Length > 0 &&
                    actors.ContainsKey(record.Params[0]))
                {
                    target = record.Params[0];
                }
                break;
        }

        if (target == 2) return null;
        return actors.TryGetValue(target, out var actor) ? actor : null;
    }

    /// <summary>
    /// First non-actor handle parameter that resolves to a kernel object.
    /// This is the same association used by Object History, exposed on log
    /// rows/labels so the Filter view's object groups can hide events.
    /// </summary>
    private static string ResolveObjectKey(PsfRecord record,
        PsfObjectTable objects)
    {
        if (objects == null ||
            !ZephyrEventTable.Events.TryGetValue(record.Code, out Ev ev))
        {
            return "";
        }
        int words = Math.Min(record.ParamWordCount, ev.Params.Length);
        for (int i = 0; i < words; i++)
        {
            ParamSpec spec = ev.Params[i];
            if (spec.Virtual) continue;
            if (spec.Type != PsfParamDataType.Handle &&
                spec.Type != PsfParamDataType.SpecialHandle &&
                spec.Type != PsfParamDataType.KnownObjectId)
            {
                continue;
            }
            ulong handle = record.Params[i];
            if (!objects.TryGet(handle, out PsfObject obj) || obj.IsActor)
                continue;
            return TraceObjectKeys.For(ObjectTypeLabel(obj), obj.Name,
                obj.Handle);
        }
        return "";
    }

    /// <summary>
    /// Basic User Event Signal Plot data: the Channel StringHandle and the
    /// first numeric argument after it. Events without a value (0x090/0x091
    /// or a message-only record) keep ChannelValue null.
    /// </summary>
    private static void ResolveUserEventChannel(PsfRecord record,
        PsfObjectTable objects, out string channel, out double? value)
    {
        channel = "";
        value = null;
        if (objects == null ||
            !ZephyrEventTable.Events.TryGetValue(record.Code, out Ev ev))
        {
            return;
        }
        int words = Math.Min(record.ParamWordCount, ev.Params.Length);
        bool valueSeen = false;
        for (int i = 0; i < words; i++)
        {
            ParamSpec spec = ev.Params[i];
            if (spec.Virtual) continue;
            if (!valueSeen && spec.Use == PsfParamUsage.Channel &&
                spec.Type == PsfParamDataType.StringHandle)
            {
                channel = objects.Resolve(record.Params[i]);
                continue;
            }
            if (!valueSeen &&
                (spec.Use == PsfParamUsage.PrintfArgStart ||
                 spec.Use == PsfParamUsage.Arg))
            {
                switch (spec.Type)
                {
                    case PsfParamDataType.UInt32:
                        value = (uint)record.Params[i];
                        valueSeen = true;
                        break;
                    case PsfParamDataType.Int32:
                    case PsfParamDataType.NegInt32:
                        value = unchecked((int)(uint)record.Params[i]);
                        valueSeen = true;
                        break;
                }
            }
        }
    }

    private static string ObjectTypeLabel(PsfObject obj)
    {
        if (!string.IsNullOrEmpty(obj.Group)) return obj.Group;
        return obj.Kind switch
        {
            PsfObjectKind.Thread => "Thread",
            PsfObjectKind.Isr => "ISR",
            PsfObjectKind.Mutex => "Mutex",
            PsfObjectKind.Semaphore => "Semaphore",
            PsfObjectKind.MessageQueue => "MessageQueue",
            PsfObjectKind.Other => "Other",
            _ => "Unknown",
        };
    }

    private static EventKind MapKind(PsfRecord record)
    {
        if (record.Code >= 0x90 && record.Code <= 0x97)
            return EventKind.UserEvent;

        if (!ZephyrEventTable.Events.TryGetValue(record.Code, out var ev))
            return EventKind.Notice;

        return ev.Kind switch
        {
            EvKind.User => EventKind.UserEvent,
            EvKind.Call => EventKind.Call,
            EvKind.CallIsr => EventKind.Call,
            EvKind.Block => record.Code == 0x02A || record.Code == 0x02C ||
                            record.Code == 0x02E
                ? EventKind.Delay
                : EventKind.Block,
            EvKind.Return => EventKind.Return,
            EvKind.Timeout => EventKind.Timeout,
            EvKind.Error => EventKind.Error,
            _ => EventKind.Notice,
        };
    }
}
