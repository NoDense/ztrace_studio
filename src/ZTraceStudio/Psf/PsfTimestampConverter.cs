using System;

namespace ZTraceStudio.Psf;

/// <summary>
/// Serialisable converter state at an archive checkpoint. Restoring it makes
/// timestamps in a sliced file match a continuous scan from the start.
/// </summary>
public sealed class PsfTimestampState
{
    public ulong Wraps { get; set; }
    public uint LastRaw { get; set; }
    public bool Seen { get; set; }
    public long OsTicks { get; set; }
    public long LastPeriodic { get; set; }
}

/// <summary>
/// PSF timestamp conversion. Official Tracealyzer selects a converter from
/// the header timer type:
///   1 free-running 32-bit increasing
///   2 free-running 32-bit decreasing
///   3 OS timer/tick increasing (24-bit HW counter + 8-bit OS tick count)
///   4 OS timer/tick decreasing
///   5 custom periodic timer increasing
///   6 custom periodic timer decreasing
/// The stream is chronological, so wrap tracking is incremental.
/// </summary>
public sealed class PsfTimestampConverter
{
    private readonly PsfTimestampConfig _config;
    private ulong _wraps;
    private uint _lastRaw;
    private bool _seen;
    private long _osTicks;
    private long _lastPeriodic;

    public PsfTimestampConverter(PsfTimestampConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        // Periodic custom timers start with no accumulated wraps; the
        // free-running and OS-timer modes carry a header wrap/tick count.
        _wraps = _config.Type == 5 || _config.Type == 6
            ? 0UL
            : _config.Wraparounds;
        _osTicks = _config.Wraparounds != 0
            ? _config.Wraparounds
            : _config.OsTickCount;
    }

    public bool Supported
    {
        get
        {
            if (_config.Type < 1 || _config.Type > 6) return false;
            if (_config.Type == 3 || _config.Type == 4)
            {
                return EffectiveFrequency > 0 && _config.Period > 0;
            }
            return EffectiveFrequency > 0;
        }
    }

    public PsfTimestampState CaptureState()
    {
        return new PsfTimestampState
        {
            Wraps = _wraps,
            LastRaw = _lastRaw,
            Seen = _seen,
            OsTicks = _osTicks,
            LastPeriodic = _lastPeriodic,
        };
    }

    public void RestoreState(PsfTimestampState state)
    {
        if (state == null) return;
        _wraps = state.Wraps;
        _lastRaw = state.LastRaw;
        _seen = state.Seen;
        _osTicks = state.OsTicks;
        _lastPeriodic = state.LastPeriodic;
    }

    /// <summary>Effective timer frequency (Hz), including OS-timer fallback.</summary>
    public double Frequency => EffectiveFrequency;

    private double EffectiveFrequency
    {
        get
        {
            if (_config.Frequency > 0) return _config.Frequency;
            if ((_config.Type == 3 || _config.Type == 4) &&
                _config.Period > 0 && _config.OsTickHz > 0)
            {
                return (double)_config.Period * _config.OsTickHz;
            }
            return 0;
        }
    }

    public double ToSeconds(uint raw)
    {
        double frequency = EffectiveFrequency;
        if (frequency <= 0) return raw;

        switch (_config.Type)
        {
            case 1:
                return FreeRunning(raw, frequency, decreasing: false);
            case 2:
                return FreeRunning(raw, frequency, decreasing: true);
            case 3:
                return OsTimer(raw, frequency, decreasing: false);
            case 4:
                return OsTimer(raw, frequency, decreasing: true);
            case 5:
                return Periodic(raw, frequency, decreasing: false);
            case 6:
                return Periodic(raw, frequency, decreasing: true);
            default:
                return raw;
        }
    }

    private double FreeRunning(uint raw, double frequency,
        bool decreasing)
    {
        if (_seen && (decreasing ? raw > _lastRaw : raw < _lastRaw))
        {
            _wraps++;
        }
        _seen = true;
        _lastRaw = raw;

        ulong value = decreasing
            ? uint.MaxValue - raw
            : raw;
        ulong ticks = (_wraps << 32) | value;
        return ticks / frequency;
    }

    /// <summary>
    /// OS-timer raw timestamps pack the low 24 bits of the hardware counter
    /// and the low 8 bits of the OS tick count. Reconstruct the full tick
    /// count from the header's initial count, then convert HW ticks.
    /// </summary>
    private double OsTimer(uint raw, double frequency, bool decreasing)
    {
        uint period = _config.Period == 0 ? 1u : _config.Period;
        uint low8 = raw >> 24;
        uint hardware = raw & 0xFFFFFF;

        long candidate = (_osTicks & ~0xFFL) | low8;
        if (candidate < _osTicks) candidate += 0x100;
        _osTicks = candidate;

        long hwTicks = decreasing
            ? (long)period - 1 - hardware
            : hardware;
        if (hwTicks < 0) hwTicks = 0;

        double ticks = (double)_osTicks * period + hwTicks;
        return ticks / frequency;
    }

    private double Periodic(uint raw, double frequency, bool decreasing)
    {
        uint period = _config.Period;
        if (period == 0)
        {
            // Invalid/missing period; treat it as a free-running counter
            // instead of dividing by zero.
            return FreeRunning(raw, frequency, decreasing);
        }

        uint value = raw % period;
        long timerValue = decreasing
            ? (long)period - 1 - value
            : value;

        if (_seen && timerValue < _lastPeriodic)
        {
            _wraps++;
        }
        _seen = true;
        _lastPeriodic = timerValue;

        double ticks = (double)_wraps * period + timerValue;
        return ticks / frequency;
    }
}
