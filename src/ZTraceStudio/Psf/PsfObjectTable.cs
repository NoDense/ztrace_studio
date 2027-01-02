using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ZTraceStudio.Psf;

public sealed class PsfObject
{
    public ulong Handle;
    public string Name = "";
    public int? Priority;
    public int? StackSize;
    public PsfObjectKind Kind;
    /// <summary>Zephyr event-table object class (Mutex, Queue, ...).</summary>
    public string Group = "";
    public ulong[] EntryStates = Array.Empty<ulong>();
    public uint EntryOptions;
    /// <summary>Object/priority events for Object History.</summary>
    public List<ZTraceStudio.Model.TraceObjectEvent> History = new();
    /// <summary>StateAfter samples for Object Utilization.</summary>
    public List<ZTraceStudio.Model.TraceObjectStateChange> StateChanges =
        new();
    /// <summary>Actor operations for Communication Flow.</summary>
    public List<ZTraceStudio.Model.TraceCommunicationEvent>
        Communications = new();

    public bool IsActor =>
        Kind == PsfObjectKind.Thread || Kind == PsfObjectKind.Isr;
}

/// <summary>
/// Serialisable metadata snapshot of a kernel object at an archive
/// checkpoint. Histories and states are intentionally excluded: a loaded
/// section rebuilds those from the records it contains.
/// </summary>
public sealed class PsfObjectState
{
    public ulong Handle { get; set; }
    public string Name { get; set; } = "";
    public int? Priority { get; set; }
    public int? StackSize { get; set; }
    public PsfObjectKind Kind { get; set; }
    public string Group { get; set; } = "";
    public ulong[] EntryStates { get; set; } = Array.Empty<ulong>();
    public uint EntryOptions { get; set; }
}

public sealed class PsfObjectTable
{
    private readonly Dictionary<ulong, PsfObject> _byHandle = new();
    private readonly int _wordWidth;

    public PsfObjectTable(int wordWidth)
    {
        _wordWidth = wordWidth;
    }

    public IEnumerable<PsfObject> Objects => _byHandle.Values;

    public PsfObject GetOrAdd(ulong handle)
    {
        if (_byHandle.TryGetValue(handle, out var obj)) return obj;
        obj = new PsfObject { Handle = handle };
        _byHandle[handle] = obj;
        return obj;
    }

    public bool TryGet(ulong handle, out PsfObject obj) =>
        _byHandle.TryGetValue(handle, out obj);

    public PsfObjectState[] ExportMetadata()
    {
        return _byHandle.Values.Select(obj => new PsfObjectState
        {
            Handle = obj.Handle,
            Name = obj.Name,
            Priority = obj.Priority,
            StackSize = obj.StackSize,
            Kind = obj.Kind,
            Group = obj.Group,
            EntryStates = (ulong[])obj.EntryStates.Clone(),
            EntryOptions = obj.EntryOptions,
        }).ToArray();
    }

    /// <summary>
    /// Restores metadata captured by <see cref="ExportMetadata"/> before a
    /// section projector starts. Runtime histories stay empty so every view
    /// still reflects only the loaded section.
    /// </summary>
    public void RestoreMetadata(IEnumerable<PsfObjectState> states)
    {
        if (states == null) return;
        foreach (PsfObjectState state in states)
        {
            if (state == null) continue;
            PsfObject obj = GetOrAdd(state.Handle);
            obj.Name = state.Name ?? "";
            obj.Priority = state.Priority;
            obj.StackSize = state.StackSize;
            obj.Kind = state.Kind;
            obj.Group = state.Group ?? "";
            obj.EntryStates = state.EntryStates == null
                ? Array.Empty<ulong>()
                : (ulong[])state.EntryStates.Clone();
            obj.EntryOptions = state.EntryOptions;
        }
    }

    public string Resolve(ulong handle)
    {
        if (_byHandle.TryGetValue(handle, out var obj) &&
            !string.IsNullOrEmpty(obj.Name))
        {
            return obj.Name;
        }
        return $"0x{handle:X8}";
    }

    public void ObserveEntry(PsfEntry entry)
    {
        var obj = GetOrAdd(entry.Handle);
        if (!string.IsNullOrEmpty(entry.Symbol)) obj.Name = entry.Symbol;
        obj.EntryStates = entry.States;
        obj.EntryOptions = entry.Options;
    }

    public void Observe(PsfRecord record)
    {
        ObserveEventClass(record);
        switch (record.Code)
        {
            case 0x003:
            {
                if (record.Params.Length < 2) return;
                var obj = GetOrAdd(record.Params[0]);
                string name = ReadString(record, 1);
                if (name.Length > 0) obj.Name = name;
                break;
            }
            case 0x007:
            {
                if (record.Params.Length < 3) return;
                var obj = GetOrAdd(record.Params[0]);
                obj.Kind = PsfObjectKind.Isr;
                obj.Priority = (int)(uint)record.Params[1];
                obj.Name = ReadString(record, 2);
                break;
            }
            case 0x010:
            {
                if (record.Params.Length < 3) return;
                var obj = GetOrAdd(record.Params[0]);
                obj.Kind = PsfObjectKind.Thread;
                obj.StackSize = (int)(uint)record.Params[1];
                obj.Priority = (int)(uint)record.Params[2];
                break;
            }
            case 0x030:
            {
                if (record.Params.Length < 1) return;
                var obj = GetOrAdd(record.Params[0]);
                if (obj.Kind == PsfObjectKind.Unknown)
                    obj.Kind = PsfObjectKind.Thread;
                break;
            }
            case 0x033:
            case 0x034:
            {
                if (record.Params.Length < 1) return;
                GetOrAdd(record.Params[0]).Kind = PsfObjectKind.Isr;
                break;
            }
            case 0x035:
            case 0x036:
            case 0x037:
            {
                if (record.Params.Length < 1) return;
                var obj = GetOrAdd(record.Params[0]);
                if (obj.Kind == PsfObjectKind.Unknown)
                    obj.Kind = PsfObjectKind.Thread;
                if (record.Params.Length >= 2 && obj.Priority == null)
                    obj.Priority = (int)(uint)record.Params[1];
                break;
            }
            case 0x004:
            {
                if (record.Params.Length < 2) return;
                var obj = GetOrAdd(record.Params[0]);
                if (obj.Priority == null)
                    obj.Priority = (int)(uint)record.Params[1];
                break;
            }
            case 0x013:
            {
                if (record.Params.Length < 1) return;
                var obj = GetOrAdd(record.Params[0]);
                if (obj.Kind == PsfObjectKind.Unknown)
                    obj.Kind = PsfObjectKind.Mutex;
                break;
            }
        }
    }

    /// <summary>
    /// Infers kernel object types from the Zephyr event-table class of the
    /// first wire parameter (Mutex, Semaphore, MessageQueue, ...). Object
    /// List uses this because PSF entries themselves carry no type tag.
    /// </summary>
    private void ObserveEventClass(PsfRecord record)
    {
        if (record.Params.Length == 0 ||
            !ZephyrEventTable.Events.TryGetValue(record.Code, out Ev ev))
        {
            return;
        }
        ParamSpec spec = ev.Params.FirstOrDefault(p => !p.Virtual);
        string group = spec?.Class ?? "";
        if (string.IsNullOrEmpty(group) || group == "Core") return;

        PsfObjectKind kind = group switch
        {
            "Thread" => PsfObjectKind.Thread,
            "ISR" or "Interrupt" => PsfObjectKind.Isr,
            "Mutex" => PsfObjectKind.Mutex,
            "Semaphore" => PsfObjectKind.Semaphore,
            "MessageQueue" or "Queue" => PsfObjectKind.MessageQueue,
            "Mailbox" or "Condvar" or "Event" or "Timer" or "Heap" or
                "MemorySlab" or "Pipe" or "Stream" or "StreamBuffer" or
                "Work" or "Futex" or "Spinlock" or "Object" =>
                PsfObjectKind.Other,
            _ => PsfObjectKind.Unknown,
        };
        if (kind == PsfObjectKind.Unknown) return;

        PsfObject obj = GetOrAdd(record.Params[0]);
        if (string.IsNullOrEmpty(obj.Group)) obj.Group = group;
        if (obj.Kind == PsfObjectKind.Unknown ||
            (obj.Kind == PsfObjectKind.Other &&
             kind != PsfObjectKind.Other))
        {
            obj.Kind = kind;
        }
    }

    public void FillPrioritiesFromEntryStates()
    {
        foreach (var obj in _byHandle.Values)
        {
            if (obj.Priority != null) continue;
            if (obj.EntryStates.Length > 0)
            {
                obj.Priority = unchecked((int)(uint)obj.EntryStates[0]);
            }
        }
    }

    private string ReadString(PsfRecord record, int startWord)
    {
        if (startWord < 0 || startWord >= record.Params.Length) return "";
        var bytes = new List<byte>(record.ParamWordCount * _wordWidth);
        for (int i = startWord; i < record.Params.Length; i++)
        {
            ulong word = record.Params[i];
            for (int b = 0; b < _wordWidth; b++)
            {
                byte value = (byte)(word >> (8 * b));
                if (value == 0) return Encoding.UTF8.GetString(bytes.ToArray());
                bytes.Add(value);
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
