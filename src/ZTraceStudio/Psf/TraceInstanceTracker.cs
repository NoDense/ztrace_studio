using System;
using System.Collections.Generic;
using ZTraceStudio.Model;

namespace ZTraceStudio.Psf;

public sealed class TraceInstanceTrackerState
{
    public List<TraceInstanceActorState> Actors { get; set; } = new();
}

public sealed class TraceInstanceActorState
{
    public ulong Handle { get; set; }
    public bool Blocked { get; set; }
    public bool EndNow { get; set; }
    public bool EndNext { get; set; }
    public double? PendingReady { get; set; }
    public bool HasOpen { get; set; }
    public double OpenStart { get; set; }
    public double OpenEnd { get; set; }
    public bool OpenIncomplete { get; set; }
    public List<TraceFragmentSpanState> OpenFragments { get; set; } = new();
}

public sealed class TraceFragmentSpanState
{
    public double Start { get; set; }
    public double End { get; set; }
    public int Core { get; set; }
}

/// <summary>
/// Groups execution fragments into official actor instances (ac0).
///
/// A task instance starts at its ready/activation time when the trace
/// contains one, otherwise at the switch-in time; it ends when the actor
/// blocks (<see cref="EvStatus.StatusBlocks"/>) or an InstanceEnd record
/// (0x03C / 0x03D) closes it. ISR instances are one entry per ISR begin
/// (0x033) and close on ISR exit (0x037 with one word) or resume (0x034).
///
/// The tracker only sees the single global "current" actor of the existing
/// projector; multi-core traces are not accurate (known P2 gap).
/// </summary>
internal sealed class TraceInstanceTracker
{
    private sealed class State
    {
        public TraceInstance Open;
        public bool Blocked;
        public bool EndNow;
        public bool EndNext;
        public double? PendingReady;
    }

    private readonly Dictionary<ulong, TraceActor> _actors;
    private readonly Dictionary<ulong, State> _states = new();

    public TraceInstanceTracker(Dictionary<ulong, TraceActor> actors)
    {
        _actors = actors;
    }

    private State StateOf(ulong handle)
    {
        if (!_states.TryGetValue(handle, out var state))
        {
            state = new State();
            _states[handle] = state;
        }
        return state;
    }

    /// <summary>Copies the per-actor runtime flags/open instance for a checkpoint.</summary>
    public TraceInstanceTrackerState CaptureState()
    {
        var snapshot = new TraceInstanceTrackerState();
        foreach (KeyValuePair<ulong, State> pair in _states)
        {
            State state = pair.Value;
            var item = new TraceInstanceActorState
            {
                Handle = pair.Key,
                Blocked = state.Blocked,
                EndNow = state.EndNow,
                EndNext = state.EndNext,
                PendingReady = state.PendingReady,
            };
            if (state.Open != null)
            {
                item.HasOpen = true;
                item.OpenStart = state.Open.Start;
                item.OpenEnd = state.Open.End;
                item.OpenIncomplete = state.Open.Incomplete;
                foreach (TraceFragment fragment in state.Open.Fragments)
                {
                    item.OpenFragments.Add(new TraceFragmentSpanState
                    {
                        Start = fragment.Start,
                        End = fragment.End,
                        Core = fragment.Core,
                    });
                }
            }
            snapshot.Actors.Add(item);
        }
        return snapshot;
    }

    /// <summary>
    /// Rebuilds tracker state after a section start. The restored open
    /// instance keeps its fragments (so Execution remains correct); closed
    /// instances from before the section are intentionally not carried over.
    /// </summary>
    public void RestoreState(TraceInstanceTrackerState snapshot)
    {
        if (snapshot?.Actors == null) return;
        foreach (TraceInstanceActorState item in snapshot.Actors)
        {
            if (item == null || !_actors.TryGetValue(item.Handle, out TraceActor actor))
                continue;
            State state = StateOf(item.Handle);
            state.Blocked = item.Blocked;
            state.EndNow = item.EndNow;
            state.EndNext = item.EndNext;
            state.PendingReady = item.PendingReady;
            if (!item.HasOpen) continue;
            var instance = new TraceInstance
            {
                Actor = actor,
                Index = actor.Instances.Count,
                Start = item.OpenStart,
                End = item.OpenEnd,
                Incomplete = item.OpenIncomplete,
            };
            if (item.OpenFragments != null)
            {
                foreach (TraceFragmentSpanState span in item.OpenFragments)
                {
                    if (span == null) continue;
                    instance.Fragments.Add(new TraceFragment
                    {
                        Start = span.Start,
                        End = span.End,
                        Core = span.Core,
                        Actor = actor,
                    });
                }
            }
            actor.Instances.Add(instance);
            state.Open = instance;
        }
    }

    /// <summary>
    /// Called for every record before the switch handling: tracks ready,
    /// instance-end and blocking status of the currently running actor.
    /// </summary>
    public void Observe(PsfRecord record, double time, ulong current)
    {
        if (record.Code == 0x030 && record.Params.Length > 0)
        {
            ulong handle = record.Params[0];
            if (handle == 2 || !_actors.ContainsKey(handle)) return;
            var state = StateOf(handle);
            if (state.Open == null || state.Blocked || state.EndNext)
            {
                state.PendingReady = time;
            }
            return;
        }

        if (record.Code == 0x03C || record.Code == 0x03D)
        {
            if (current == 2) return;
            var state = StateOf(current);
            if (record.Code == 0x03C) state.EndNow = true;
            else state.EndNext = true;
            return;
        }

        if (current == 2) return;
        if (!ZephyrEventTable.Events.TryGetValue(record.Code, out var ev))
            return;
        if (ev.Status == EvStatus.StatusBlocks)
        {
            StateOf(current).Blocked = true;
        }
        else if (ev.Kind == EvKind.Return ||
                 ev.Kind == EvKind.Timeout ||
                 ev.Kind == EvKind.Error)
        {
            // Any service-call completion unblocks the actor.
            StateOf(current).Blocked = false;
        }
    }

    /// <summary>Adds a closed execution fragment to the actor's open instance.</summary>
    public void OnFragmentClosed(ulong handle, TraceFragment fragment)
    {
        if (fragment == null || handle == 2 ||
            !_actors.TryGetValue(handle, out var actor))
        {
            return;
        }
        var state = StateOf(handle);
        if (state.Open == null) Start(state, actor, fragment.Start);
        state.Open.Fragments.Add(fragment);
        if (fragment.End > state.Open.End) state.Open.End = fragment.End;
    }

    /// <summary>Called after the outgoing fragment is closed, before the switch.</summary>
    public void OnSwitchAway(ulong from, double time, int code,
        int paramWordCount)
    {
        if (from == 2 || !_actors.TryGetValue(from, out var actor)) return;
        var state = StateOf(from);
        if (state.Open != null &&
            (state.Blocked || state.EndNow || state.EndNext))
        {
            Close(state, time, incomplete: false);
        }
        else if (state.Open != null && actor.IsIsr &&
                 (code == 0x034 || (code == 0x037 && paramWordCount == 1)))
        {
            // ISR exit / resume of the outer ISR: the inner ISR instance ends.
            Close(state, time, incomplete: false);
        }
        state.Blocked = false;
        state.EndNow = false;
        state.EndNext = false;
    }

    /// <summary>Called after the projector switched to a new current actor.</summary>
    public void OnSwitchTo(ulong to, double time, int code,
        int paramWordCount)
    {
        if (to == 2 || !_actors.TryGetValue(to, out var actor)) return;
        var state = StateOf(to);

        // Official rules: 0x033 ISR begin and 0x035 always start a new
        // instance; 0x037 starts one when the actor has no open instance,
        // was blocked, or ended; 0x034/0x036 resume the open instance.
        bool begin = code == 0x033 || code == 0x035;
        bool activate = code == 0x037 && paramWordCount >= 2;
        bool forceNew = begin || state.Open == null ||
            (activate && (state.Blocked || state.EndNow || state.EndNext));

        if (forceNew)
        {
            if (state.Open != null)
            {
                Close(state, time, incomplete: false);
            }
            double start = state.PendingReady.HasValue &&
                           state.PendingReady.Value <= time
                ? state.PendingReady.Value
                : time;
            Start(state, actor, start);
        }

        state.PendingReady = null;
        state.Blocked = false;
        state.EndNow = false;
        state.EndNext = false;
    }

    /// <summary>Closes still-open instances at the end of the trace.</summary>
    public void Finish(double time)
    {
        foreach (var state in _states.Values)
        {
            if (state.Open != null)
            {
                Close(state, time, incomplete: true);
            }
        }
        foreach (var actor in _actors.Values)
        {
            for (int i = 0; i < actor.Instances.Count; i++)
            {
                actor.Instances[i].Index = i;
            }
        }
    }

    private static void Start(State state, TraceActor actor, double start)
    {
        var instance = new TraceInstance
        {
            Actor = actor,
            Index = actor.Instances.Count,
            Start = start,
            End = start,
        };
        actor.Instances.Add(instance);
        state.Open = instance;
    }

    private static void Close(State state, double time, bool incomplete)
    {
        var instance = state.Open;
        state.Open = null;
        if (instance == null) return;
        if (instance.Fragments.Count == 0)
        {
            // A ready that never ran before the trace ended; no metrics to
            // show and it would distort the instance indices.
            instance.Actor.Instances.Remove(instance);
            return;
        }
        if (time > instance.End) instance.End = time;
        instance.Incomplete = incomplete;
    }
}
