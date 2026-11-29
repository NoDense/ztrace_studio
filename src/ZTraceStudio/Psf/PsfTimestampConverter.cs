using System;

namespace ZTraceStudio.Psf;

public sealed class PsfTimestampConverter
{
    private readonly PsfTimestampConfig _config;
    private uint _wraps;
    private uint _last;
    private bool _seen;

    public PsfTimestampConverter(PsfTimestampConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _wraps = config.Wraparounds;
    }

    public bool Supported => _config.Type == 1 && _config.Frequency > 0;

    public double ToSeconds(uint raw)
    {
        if (_config.Frequency == 0) return raw;

        if (_config.Type == 1)
        {
            if (_seen && raw < _last) _wraps++;
            _seen = true;
            _last = raw;
            ulong ticks = ((ulong)_wraps << 32) | raw;
            return ticks / (double)_config.Frequency;
        }

        // Decreasing timers: invert the raw value so the stream stays
        // monotonic. Other timer modes fall back to raw ticks.
        if (_config.Type == 2)
        {
            if (_seen && raw > _last) _wraps++;
            _seen = true;
            _last = raw;
            ulong ticks = ((ulong)_wraps << 32) | (uint.MaxValue - raw);
            return ticks / (double)_config.Frequency;
        }

        return raw / (double)_config.Frequency;
    }
}
