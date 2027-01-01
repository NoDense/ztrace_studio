using System;
using System.Collections.Generic;
using System.Linq;

namespace ZTraceStudio.Psf;

/// <summary>
/// Single-pass streaming index builder. Feed records in file order with
/// <see cref="Consume"/>, then call <see cref="Finish"/>. It never keeps the
/// whole trace: only the current object table, section counters, and one
/// checkpoint snapshot per section.
/// </summary>
public sealed class TraceArchiveIndexBuilder
{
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
    }

    public int RecordCount => _recordCount;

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
            });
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
        if ((record.Code == 0x033 || record.Code == 0x034 ||
             record.Code == 0x035 || record.Code == 0x036 ||
             record.Code == 0x037) && record.Params.Length > 0)
            _current = record.Params[0];

        _recordCount++;
        _sectionRecordCount++;
        _lastRecordTime = t;
    }

    public TraceArchiveIndex Finish()
    {
        if (!_hasRecords)
            throw new InvalidOperationException("PSF archive contains no events.");
        TraceSection last = _sections[_sections.Count - 1];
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
