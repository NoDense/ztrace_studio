using System;
using System.Collections.Generic;
using System.Drawing;
using ZTraceStudio.Model;

namespace ZTraceStudio.Psf;

/// <summary>
/// Builds Memory Heap Utilization series from heap entry states and the
/// Zephyr heap service events. EntryOptions bit 0x80000000 marks a heap
/// (states: current, high-water mark, max). malloc/calloc/free syscalls
/// carry the SystemHeap special handle; k_heap_* calls name their heap
/// handle explicitly. Free sizes are recovered from the allocation map
/// because the Zephyr events do not include the freed block size.
/// </summary>
public sealed class TraceHeapTracker
{
    private const uint EntryOptionHeap = 0x80000000;

    private static readonly Color[] Palette =
    {
        Color.FromArgb(0x2E, 0x7D, 0x32),
        Color.FromArgb(0x15, 0x65, 0xC0),
        Color.FromArgb(0xC6, 0x28, 0x28),
        Color.FromArgb(0x6A, 0x1B, 0x9A),
        Color.FromArgb(0xEF, 0x6C, 0x00),
        Color.FromArgb(0x00, 0x83, 0x8F),
    };

    private readonly Dictionary<ulong, TraceHeap> _byHandle = new();
    private readonly Dictionary<TraceHeap, Dictionary<ulong, long>>
        _allocations = new();
    private readonly List<TraceHeap> _heaps = new();
    private TraceHeap _systemHeap;
    private int _colorIndex;

    public IReadOnlyList<TraceHeap> Heaps => _heaps;

    public void Observe(PsfRecord record, double time,
        PsfObjectTable objects, PsfEventFormatter formatter)
    {
        if (record == null) return;
        switch (record.Code)
        {
            case 0x01D: // k_heap_init(handle, mem, bytes)
                if (record.Params.Length >= 3 &&
                    objects.TryGet(record.Params[0], out PsfObject heapObj))
                {
                    TraceHeap heap = GetOrCreate(record.Params[0],
                        heapObj.Name);
                    if (record.Params[2] > 0)
                        heap.MaxSize = (long)record.Params[2];
                }
                break;
            case 0x050: // k_aligned_alloc(handle, align, size) -> ret
                if (record.Params.Length >= 4)
                {
                    Allocate(HeapFor(record.Params[0]),
                        record.Params[3], record.Params[2], time, record,
                        formatter);
                }
                break;
            case 0x084: // k_heap_aligned_alloc(handle, bytes, timeout) -> ret
            case 0x0FB:
                if (record.Params.Length >= 4)
                {
                    Allocate(HeapFor(record.Params[0]),
                        record.Params[3], record.Params[1], time, record,
                        formatter);
                }
                break;
            case 0x087: // k_heap_alloc(handle, bytes, timeout) -> ret
                if (record.Params.Length >= 4)
                {
                    Allocate(HeapFor(record.Params[0]),
                        record.Params[3], record.Params[1], time, record,
                        formatter);
                }
                break;
            case 0x088: // k_heap_free(handle, mem)
                if (record.Params.Length >= 2)
                {
                    Free(HeapFor(record.Params[0]), record.Params[1],
                        time, record, formatter);
                }
                break;
            case 0x08A: // k_malloc(size) -> ret (SystemHeap)
                if (record.Params.Length >= 2)
                {
                    Allocate(SystemHeap(), record.Params[1],
                        record.Params[0], time, record, formatter);
                }
                break;
            case 0x08C: // k_calloc(nmemb, size) -> ret (SystemHeap)
                if (record.Params.Length >= 3)
                {
                    Allocate(SystemHeap(), record.Params[2],
                        Multiply(record.Params[0], record.Params[1]), time,
                        record, formatter);
                }
                break;
            case 0x08B: // k_free(ptr) (SystemHeap)
                if (record.Params.Length >= 1)
                {
                    Free(SystemHeap(), record.Params[0], time, record,
                        formatter);
                }
                break;
            case 0x059: // legacy k_malloc(size) -> ret
                if (record.Params.Length >= 3)
                {
                    Allocate(SystemHeap(), record.Params[2],
                        record.Params[0], time, record, formatter);
                }
                break;
            case 0x069: // legacy k_calloc(nmemb, size) -> ret
                if (record.Params.Length >= 4)
                {
                    Allocate(SystemHeap(), record.Params[3],
                        Multiply(record.Params[0], record.Params[1]), time,
                        record, formatter);
                }
                break;
            case 0x063: // legacy k_free(ptr)
            case 0x066:
                if (record.Params.Length >= 1)
                {
                    Free(SystemHeap(), record.Params[0], time, record,
                        formatter);
                }
                break;
        }
    }

    /// <summary>
    /// Adds a trace-start sample so series begin at their entry-state
    /// current value. Unused heaps still get a flat zero line.
    /// </summary>
    public void Finish(double traceStart)
    {
        foreach (TraceHeap heap in _heaps)
        {
            if (heap.Samples.Count > 0 &&
                heap.Samples[0].Time <= traceStart)
            {
                continue;
            }
            heap.Samples.Insert(0, new TraceHeapSample
            {
                Time = traceStart,
                Current = heap.InitialCurrent,
                HighWaterMark = heap.HighWaterMark,
                Text = "Initial heap state",
            });
        }
    }

    private TraceHeap SystemHeap()
    {
        if (_systemHeap != null) return _systemHeap;
        _systemHeap = new TraceHeap
        {
            Name = "System Heap",
            Handle = 0,
            Color = Palette[_colorIndex++ % Palette.Length],
        };
        _heaps.Add(_systemHeap);
        _allocations[_systemHeap] = new Dictionary<ulong, long>();
        return _systemHeap;
    }

    private TraceHeap HeapFor(ulong handle)
    {
        if (_byHandle.TryGetValue(handle, out TraceHeap heap))
            return heap;
        return GetOrCreate(handle, null);
    }

    private TraceHeap GetOrCreate(ulong handle, string name)
    {
        if (_byHandle.TryGetValue(handle, out TraceHeap existing))
        {
            if (string.IsNullOrEmpty(existing.Name) &&
                !string.IsNullOrEmpty(name))
            {
                existing.Name = name;
            }
            return existing;
        }
        var heap = new TraceHeap
        {
            Name = string.IsNullOrEmpty(name)
                ? "Heap 0x" + handle.ToString("X8")
                : name,
            Handle = handle,
            Color = Palette[_colorIndex++ % Palette.Length],
        };
        _byHandle[handle] = heap;
        _heaps.Add(heap);
        _allocations[heap] = new Dictionary<ulong, long>();
        return heap;
    }

    /// <summary>Seeds the entry-state values of a heap entry.</summary>
    public void ObserveEntry(PsfEntry entry)
    {
        if (entry == null || (entry.Options & EntryOptionHeap) == 0)
            return;
        TraceHeap heap = GetOrCreate(entry.Handle, entry.Symbol);
        if (entry.States.Length > 0)
        {
            heap.InitialCurrent = (long)entry.States[0];
            heap.Current = heap.InitialCurrent;
        }
        if (entry.States.Length > 1)
        {
            heap.HighWaterMark = (long)entry.States[1];
        }
        if (entry.States.Length > 2)
        {
            heap.MaxSize = (long)entry.States[2];
        }
    }

    private static ulong Multiply(ulong left, ulong right)
    {
        if (left == 0 || right == 0) return 0;
        if (left > (ulong)long.MaxValue / right)
            return (ulong)long.MaxValue;
        return left * right;
    }

    private void Allocate(TraceHeap heap, ulong pointer, ulong size,
        double time, PsfRecord record, PsfEventFormatter formatter)
    {
        if (heap == null || pointer == 0) return;
        long bytes = size > long.MaxValue ? long.MaxValue : (long)size;
        Dictionary<ulong, long> allocations = _allocations[heap];
        if (allocations.TryGetValue(pointer, out long previous))
        {
            heap.Current = Math.Max(0, heap.Current - previous);
        }
        allocations[pointer] = bytes;
        heap.Current += bytes;
        if (heap.Current > heap.HighWaterMark)
            heap.HighWaterMark = heap.Current;
        AddSample(heap, time, record, formatter);
    }

    private void Free(TraceHeap heap, ulong pointer, double time,
        PsfRecord record, PsfEventFormatter formatter)
    {
        if (heap == null || pointer == 0) return;
        Dictionary<ulong, long> allocations = _allocations[heap];
        if (!allocations.TryGetValue(pointer, out long bytes)) return;
        allocations.Remove(pointer);
        heap.Current = Math.Max(0, heap.Current - bytes);
        AddSample(heap, time, record, formatter);
    }

    private static void AddSample(TraceHeap heap, double time,
        PsfRecord record, PsfEventFormatter formatter)
    {
        if (heap.Samples.Count >= 5000)
            heap.Samples.RemoveRange(0, 1250);
        string text;
        try
        {
            text = formatter.Format(record);
        }
        catch
        {
            text = "heap event 0x" + record.Code.ToString("X3");
        }
        heap.Samples.Add(new TraceHeapSample
        {
            Time = time,
            Current = heap.Current,
            HighWaterMark = heap.HighWaterMark,
            Text = text,
            SourceId = record.Offset,
        });
    }
}
