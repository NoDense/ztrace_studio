using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ZTraceStudio.Model;

namespace ZTraceStudio.Psf;

/// <summary>
/// Single-pass streaming index builder. Feed records in file order with
/// <see cref="Consume"/>, then call <see cref="Finish"/>. It never keeps the
/// whole trace: only the current object table, section counters, and one
/// checkpoint snapshot per section.
/// </summary>
public sealed class TraceArchiveIndexBuilder
{
    private static readonly Regex IdleRegex = new(
        @"^(.*)Idle( Task)?[ ]?[0-9]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly PsfHeader _header;
    private readonly PsfTimestampConverter _converter;
    private readonly PsfObjectTable _objects;
    private readonly List<TraceSection> _sections = new();
    private readonly List<TraceIndexCheckpoint> _checkpoints = new();
    private readonly int _eventDataOffset;
    private readonly Dictionary<int, int> _lastSequence = new();

    private bool _hasRecords;
    private int _recordCount;
    private double _startTime;
    private double _lastRecordTime;
    private ulong _current = 2;
    private readonly Stack<ulong> _isrStack = new();
    private readonly Dictionary<ulong, double> _fragmentStart = new();
    private readonly Dictionary<ulong, TraceActor> _trackerActors = new();
    private readonly TraceInstanceTracker _tracker;
    private readonly TraceHeapTracker _heapTracker;
    private readonly PsfEventFormatter _heapFormatter;
    private double? _statsBusyStart;

    private double _sectionStartTime;
    private int _sectionStartRecordIndex;
    private int _sectionRecordCount;

    public TraceArchiveIndexBuilder(PsfHeader header,
        IReadOnlyList<PsfEntry> entries, int eventDataOffset)
    {
        _header = header ?? throw new ArgumentNullException(nameof(header));
        _eventDataOffset = eventDataOffset;
        _converter = new PsfTimestampConverter(header.Timestamp);
        _objects = new PsfObjectTable(header.WordWidth);
        if (entries != null)
        {
            foreach (PsfEntry entry in entries) _objects.ObserveEntry(entry);
        }
        _tracker = new TraceInstanceTracker(_trackerActors);
        SyncTrackerActors();
        _heapTracker = new TraceHeapTracker();
        if (entries != null)
        {
            foreach (PsfEntry entry in entries) _heapTracker.ObserveEntry(entry);
        }
        _heapFormatter = new PsfEventFormatter(_objects, header.WordWidth);
    }

    public int RecordCount => _recordCount;

    /// <summary>
    /// Creates a resumable index for the bytes consumed so far. Used by the
    /// live indexer to persist periodic crash-recovery snapshots. The offset
    /// must equal the PsfRecordStream's next record boundary.
    /// </summary>
    public TraceArchiveIndex CreateSnapshot(long sourceLength,
        long sourceWriteUtcTicks)
    {
        if (!_hasRecords) return null;
        var state = new PsfProjectorCheckpointState
        {
            IsrStack = new List<ulong>(_isrStack.Reverse()),
            FragmentStarts = _fragmentStart.Select(pair =>
                new TraceFragmentStartState
                {
                    Handle = pair.Key,
                    Start = pair.Value,
                }).ToList(),
            Instances = _tracker.CaptureState(),
            Heaps = _heapTracker.CaptureState(),
        };
        var resume = new TraceArchiveResumeState
        {
            RecordCount = _recordCount,
            StartTime = _startTime,
            LastRecordTime = _lastRecordTime,
            SectionStartTime = _sectionStartTime,
            SectionStartRecordIndex = _sectionStartRecordIndex,
            SectionRecordCount = _sectionRecordCount,
            CurrentHandle = _current,
            StatsBusyStart = _statsBusyStart,
            TimestampState = _converter.CaptureState(),
            Objects = _objects.ExportMetadata().ToList(),
            State = state,
            LastSequence = _lastSequence.Select(pair =>
                new TraceSequenceState
                {
                    Core = pair.Key,
                    Sequence = pair.Value,
                }).ToList(),
        };
        return new TraceArchiveIndex
        {
            Version = TraceArchiveIndex.CurrentVersion,
            SourceLength = sourceLength,
            SourceWriteUtcTicks = sourceWriteUtcTicks,
            EventDataOffset = _eventDataOffset,
            StartSeconds = _startTime,
            EndSeconds = _lastRecordTime,
            RecordCount = _recordCount,
            Sections = new List<TraceSection>(_sections),
            Checkpoints = new List<TraceIndexCheckpoint>(_checkpoints),
            Resume = resume,
        };
    }

    /// <summary>
    /// Reconstructs a builder from a partial index's Resume state. The caller
    /// seeks its PsfRecordStream to <see cref="TraceArchiveIndex.SourceLength"/>
    /// and feeds only the remaining records.
    /// </summary>
    public static TraceArchiveIndexBuilder Resume(PsfHeader header,
        IReadOnlyList<PsfEntry> entries, int eventDataOffset,
        TraceArchiveIndex partial)
    {
        TraceArchiveResumeState r = partial?.Resume;
        if (r == null || r.TimestampState == null ||
            r.State == null || r.State.Instances == null ||
            r.State.Heaps == null || r.Objects == null ||
            r.LastSequence == null)
            throw new InvalidDataException("Archive index has no resume state.");
        var builder = new TraceArchiveIndexBuilder(header, entries,
            eventDataOffset);
        builder._converter.RestoreState(r.TimestampState);
        builder._objects.RestoreMetadata(r.Objects);
        builder.SyncTrackerActors();
        builder._tracker.RestoreState(r.State.Instances);
        foreach (ulong handle in r.State.IsrStack ?? new List<ulong>())
            builder._isrStack.Push(handle);
        foreach (TraceFragmentStartState fs in r.State.FragmentStarts ??
                 new List<TraceFragmentStartState>())
            builder._fragmentStart[fs.Handle] = fs.Start;
        builder._heapTracker.RestoreState(r.State.Heaps);
        foreach (TraceSequenceState sequence in r.LastSequence)
            if (sequence != null) builder._lastSequence[sequence.Core] =
                sequence.Sequence;
        builder._hasRecords = true;
        builder._recordCount = r.RecordCount;
        builder._startTime = r.StartTime;
        builder._lastRecordTime = r.LastRecordTime;
        builder._sectionStartTime = r.SectionStartTime;
        builder._sectionStartRecordIndex = r.SectionStartRecordIndex;
        builder._sectionRecordCount = r.SectionRecordCount;
        builder._current = r.CurrentHandle;
        builder._statsBusyStart = r.StatsBusyStart;
        builder._sections.AddRange(partial.Sections);
        builder._checkpoints.AddRange(partial.Checkpoints);
        return builder;
    }

    public void Consume(PsfRecord record)
    {
        if (record == null) return;

        // State must be captured *before* this record is applied, because a
        // section boundary belongs to this record (and is the next section's
        // inclusive start).
        PsfTimestampState stateBefore = _converter.CaptureState();
        double t = _converter.ToSeconds(record.RawTimestamp);
        bool startSection = !_hasRecords;
        if (_hasRecords)
        {
            if (_sectionRecordCount >= TraceArchive.DefaultSectionRecords ||
                t - _sectionStartTime > TraceArchive.DefaultSectionSeconds)
                startSection = true;
        }

        if (startSection)
        {
            if (_hasRecords)
            {
                TraceSection previous = _sections[_sections.Count - 1];
                if (_statsBusyStart.HasValue)
                {
                    previous.BusySeconds += Math.Max(0,
                        t - _statsBusyStart.Value);
                    _statsBusyStart = null;
                }
                previous.EndSeconds = t;
                previous.DisplayEndSeconds = t - _startTime;
                previous.RecordCount = _sectionRecordCount;
            }
            else
            {
                _hasRecords = true;
                _startTime = t;
            }
            _sectionStartTime = t;
            _sectionStartRecordIndex = _recordCount;
            _sectionRecordCount = 0;
            // Preview counters match the projector's section-local sequence
            // counter: the first record of a section never warns about a gap.
            _lastSequence.Clear();
            _sections.Add(new TraceSection
            {
                StartSeconds = t,
                EndSeconds = t, // finalised when the next section starts / Finish
                StartRecordIndex = _sectionStartRecordIndex,
                DisplayStartSeconds = t - _startTime,
            });
            _checkpoints.Add(new TraceIndexCheckpoint
            {
                Time = t,
                FileOffset = record.Offset,
                CurrentHandle = _current,
                TimestampState = stateBefore,
                Objects = _objects.ExportMetadata().ToList(),
                State = new PsfProjectorCheckpointState
                {
                    // Stack<T>.ToArray() is top-first; persist bottom-to-top
                    // so new Stack<ulong>(list) restores it directly.
                    IsrStack = new List<ulong>(_isrStack.Reverse()),
                    FragmentStarts = _fragmentStart.Select(pair =>
                        new TraceFragmentStartState
                        {
                            Handle = pair.Key,
                            Start = pair.Value,
                        }).ToList(),
                    Instances = _tracker.CaptureState(),
                    Heaps = _heapTracker.CaptureState(),
                },
            });
            // CPU busy is the fraction of the section during which the
            // current actor is neither no-task/startup nor an idle task.
            // This matches the CPU Load view's non-idle actor accounting.
            _statsBusyStart = IsBusyHandle(_current) ? t : (double?)null;
        }

        TraceSection currentSection = _sections[_sections.Count - 1];
        if (record.Code >= 0x033 && record.Code <= 0x037)
            currentSection.ContextSwitchCount++;
        if (record.Code >= 0x90 && record.Code <= 0x97)
            currentSection.UserEventCount++;
        else if (ZephyrEventTable.Events.TryGetValue(record.Code, out Ev ev) &&
                 ev.Kind == EvKind.User)
            currentSection.UserEventCount++;
        if (_lastSequence.TryGetValue(record.Core, out int previousSequence))
        {
            int expected = (previousSequence + 1) &
                           (_header.Cores > 1 ? 0x0FFF : 0xFFFF);
            if (record.Sequence != expected)
                currentSection.WarningCount++;
        }
        _lastSequence[record.Core] = record.Sequence;

        _objects.Observe(record);
        SyncTrackerActors();
        // Projector order: tracker.Observe before HandleSwitch updates the
        // current actor, so the old actor is still current here.
        _tracker.Observe(record, t, _current);
        SimulateSchedulerSwitch(record, t);
        _heapTracker.Observe(record, t, _objects, _heapFormatter);

        _recordCount++;
        _sectionRecordCount++;
        _lastRecordTime = t;
    }

    /// <summary>
    /// Mirrors the scheduler-context part of the projector's HandleSwitch:
    /// current actor, ISR stack and the start of the open fragment. No model
    /// lists are built here; only state needed by a later checkpoint load.
    /// </summary>
    private void SimulateSchedulerSwitch(PsfRecord record, double t)
    {
        if (record.Code < 0x033 || record.Code > 0x037 ||
            record.Params.Length < 1)
            return;

        TraceSection currentSection = _sections[_sections.Count - 1];
        if (_statsBusyStart.HasValue)
        {
            currentSection.BusySeconds += Math.Max(0,
                t - _statsBusyStart.Value);
            _statsBusyStart = null;
        }
        TraceFragment fragment = null;
        if (_current != 2 &&
            _fragmentStart.TryGetValue(_current, out double fragmentStart))
        {
            _fragmentStart.Remove(_current);
            if (t > fragmentStart &&
                _trackerActors.TryGetValue(_current, out TraceActor actor))
            {
                fragment = new TraceFragment
                {
                    Start = fragmentStart,
                    End = t,
                    Actor = actor,
                    Core = record.Core,
                };
            }
        }
        _tracker.OnFragmentClosed(_current, fragment);
        _tracker.OnSwitchAway(_current, t, record.Code,
            record.ParamWordCount);

        switch (record.Code)
        {
            case 0x033:
                _isrStack.Push(_current);
                _current = record.Params[0];
                _fragmentStart[_current] = t;
                break;
            case 0x034:
                if (_isrStack.Count > 0) _isrStack.Pop();
                _current = record.Params[0];
                _fragmentStart[_current] = t;
                break;
            case 0x035:
            case 0x036:
            case 0x037:
                if (record.Code == 0x037 && record.ParamWordCount == 1)
                    _isrStack.Clear();
                _current = record.Params[0];
                _fragmentStart[_current] = t;
                break;
        }
        if (IsBusyHandle(_current)) _statsBusyStart = t;
        _tracker.OnSwitchTo(_current, t, record.Code,
            record.ParamWordCount);
    }

    private bool IsBusyHandle(ulong handle)
    {
        if (handle == 2) return false;
        string name = _trackerActors.TryGetValue(handle, out TraceActor actor)
            ? actor.Name
            : _objects.Resolve(handle);
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Equals("IDLE", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("idle", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Idle Task", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NULLTASK", StringComparison.OrdinalIgnoreCase))
            return false;
        return !IdleRegex.IsMatch(name);
    }

    private void SyncTrackerActors()
    {
        foreach (PsfObject obj in _objects.Objects)
        {
            if (!obj.IsActor) continue;
            if (!_trackerActors.TryGetValue(obj.Handle, out TraceActor actor))
            {
                actor = new TraceActor
                {
                    Name = obj.Name,
                    IsIsr = obj.Kind == PsfObjectKind.Isr,
                    Priority = obj.Priority ?? 0,
                };
                _trackerActors[obj.Handle] = actor;
            }
            else
            {
                if (!string.IsNullOrEmpty(obj.Name)) actor.Name = obj.Name;
                actor.IsIsr = obj.Kind == PsfObjectKind.Isr;
                if (obj.Priority.HasValue) actor.Priority = obj.Priority.Value;
            }
        }
    }

    public TraceArchiveIndex Finish()
    {
        if (!_hasRecords)
            throw new InvalidOperationException("PSF archive contains no events.");
        TraceSection last = _sections[_sections.Count - 1];
        if (_statsBusyStart.HasValue)
        {
            last.BusySeconds += Math.Max(0,
                _lastRecordTime - _statsBusyStart.Value);
            _statsBusyStart = null;
        }
        last.EndSeconds = _lastRecordTime;
        last.DisplayEndSeconds = _lastRecordTime - _startTime;
        last.RecordCount = _sectionRecordCount;
        if (_sections.Count != _checkpoints.Count)
            throw new InvalidOperationException(
                "Checkpoint count does not match archive sections.");
        return new TraceArchiveIndex
        {
            Version = TraceArchiveIndex.CurrentVersion,
            EventDataOffset = _eventDataOffset,
            StartSeconds = _startTime,
            EndSeconds = _lastRecordTime,
            RecordCount = _recordCount,
            Sections = _sections,
            Checkpoints = _checkpoints,
        };
    }
}
