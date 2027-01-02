using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using ZTraceStudio.Psf;

namespace ZTraceStudio.Live;

public sealed class LiveTraceUpdate
{
    public PsfLoadResult Result;
    public int Bytes;
}

/// <summary>
/// Reads the PSF byte stream from an OpenOCD RTT server (channel 1) and
/// sends the TraceRecorder start/stop commands on the matching down channel.
/// The current implementation reparses the accumulated stream periodically
/// and keeps a rolling window of history so the cost stays bounded. It will
/// be replaced by an incremental parser.
/// </summary>
public sealed class RttLiveSession : IDisposable
{
    private static readonly byte[] Magic = { 0x00, 0x46, 0x53, 0x50 };

    // Bytes of the tail scanned for a new PSF header. A restarted session
    // writes its header at the current end of the stream; the RTT buffer
    // can only replay a few KB of older data before it.
    private const int HeaderScanWindow = 256 * 1024;

    // TraceRecorder host commands (trcStreamingRecorder.c): cmdCode=1
    // (CMD_SET_ACTIVE), param1=1 start / 0 stop, checksum = 0xFFFF - sum.
    private static readonly byte[] StartCommand =
        { 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0xFD, 0xFF };
    private static readonly byte[] StopCommand =
        { 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFE, 0xFF };

    private readonly object _gate = new();
    private readonly List<byte> _buffer = new();
    private readonly Dictionary<ulong, string> _actorNames = new();
    private readonly Dictionary<ulong, PsfActorInfo> _actorInfo = new();
    private readonly PsfLoadOptions _options;
    private readonly PsfRecordCache _recordCache = new();
    private readonly int _maxBufferBytes;
    private TcpClient _client;
    private NetworkStream _stream;
    private FileStream _recording;
    private bool _recordingIsAuto;
    private string _autoRecordDirectory;
    private string _lastRecordingPath;
    private DateTime _headerObservedUtc = DateTime.MinValue;
    private Thread _thread;
    private Thread _parseThread;
    private volatile bool _running;
    private volatile bool _started;
    private volatile bool _restartRequested;
    private int _sessionGeneration;
    private DateTime _lastCommandUtc;
    private DateTime _lastDataUtc;
    private DateTime _lastParseSuccessUtc;
    private string _lastParseError;
    private string _host = "127.0.0.1";
    private int _port = 9090;

    public RttLiveSession(int maxBufferBytes = 4 * 1024 * 1024,
        Func<ulong, string> functionSymbols = null)
    {
        _maxBufferBytes = maxBufferBytes;
        _options = new PsfLoadOptions
        {
            KeepLatestLabels = true,
            // The live view keeps a larger tail of the event stream; the
            // raw byte budget still bounds the full-reparse cost.
            MaxEventLabels = 30000,
            MaxLogEntries = 100000,
            KeepLatestLogEntries = true,
            RecordCache = _recordCache,
            FunctionSymbols = functionSymbols,
        };
    }

    public event EventHandler<LiveTraceUpdate> Updated;
    public event EventHandler<string> Status;

    public bool IsRunning => _running;

    public bool IsRecording
    {
        get
        {
            lock (_gate) return _recording != null;
        }
    }

    public string RecordingPath { get; private set; }

    /// <summary>
    /// Path of the most recently opened recording, preserved after
    /// StopRecording so the UI can hand it to TraceArchive after Disconnect.
    /// </summary>
    public string LastRecordingPath
    {
        get { lock (_gate) return _lastRecordingPath; }
    }

    /// <summary>Current PSF stream (header + retained history) for Save As.</summary>
    public byte[] GetSnapshot()
    {
        lock (_gate)
        {
            return _buffer.Count == 0 ? null : _buffer.ToArray();
        }
    }

    /// <summary>
    /// Writes the current session (already received history plus everything
    /// that follows) to a .psf file. The buffer starts at a PSF header, so
    /// the file opens like a normal trace.
    /// </summary>
    public void StartRecording(string path)
    {
        lock (_gate)
        {
            if (_recording != null) return;
            var file = new FileStream(path, FileMode.Create,
                FileAccess.Write, FileShare.Read);
            if (_buffer.Count > 0)
            {
                file.Write(_buffer.ToArray(), 0, _buffer.Count);
            }
            _recording = file;
            RecordingPath = path;
            _lastRecordingPath = path;
            _recordingIsAuto = false;
        }
    }

    public void StopRecording()
    {
        FileStream file;
        lock (_gate)
        {
            file = _recording;
            _recording = null;
            _recordingIsAuto = false;
        }
        file?.Dispose();
        RecordingPath = null;
    }

    /// <summary>
    /// Arms the always-on live archive. The first valid PSF header (not
    /// leftover bytes from a previous session) starts a new .psf file in
    /// <paramref name="directory"/>; a later new header rotates to a fresh
    /// file instead of appending two sessions into one trace.
    /// </summary>
    public void EnableAutoRecording(string directory)
    {
        lock (_gate)
        {
            _autoRecordDirectory = string.IsNullOrWhiteSpace(directory)
                ? null
                : directory.Trim();
            TryStartAutoRecordingLocked();
        }
    }

    /// <summary>
    /// Stops future auto-archive rotation without closing the current file;
    /// the caller's normal StopRecording/Dispose closes that file. Called on
    /// Disconnect so a final read chunk cannot start a stray archive after
    /// the user already stopped the session.
    /// </summary>
    public void DisableAutoRecording()
    {
        lock (_gate)
        {
            _autoRecordDirectory = null;
        }
    }

    private void TryStartAutoRecordingLocked()
    {
        if (_recording != null || string.IsNullOrEmpty(_autoRecordDirectory))
            return;
        // Wait until the first snapshot parses. Handshake retries before that
        // emit several fresh headers; writing each one would leave tiny junk
        // segments before the real session begins.
        if (!_started) return;
        // A retry sent just before the first successful parse can still
        // deliver another header a few ms later. Wait for a short quiet
        // window; the buffer is still full from the header, so no data is lost.
        if ((DateTime.UtcNow - _headerObservedUtc).TotalMilliseconds < 400)
            return;
        if (_buffer.Count < 4 || !IsPsfHeaderAt(0)) return;

        try
        {
            Directory.CreateDirectory(_autoRecordDirectory);
            string path;
            do
            {
                path = Path.Combine(_autoRecordDirectory,
                    "ztrace_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") +
                    ".psf");
            } while (File.Exists(path));

            var file = new FileStream(path, FileMode.CreateNew,
                FileAccess.Write, FileShare.Read);
            if (_buffer.Count > 0)
                file.Write(_buffer.ToArray(), 0, _buffer.Count);
            _recording = file;
            RecordingPath = path;
            _lastRecordingPath = path;
            _recordingIsAuto = true;
            Status?.Invoke(this, "Auto archive: " + path);
        }
        catch (Exception ex)
        {
            _autoRecordDirectory = null;
            Status?.Invoke(this,
                "Auto archive disabled: " + ex.Message);
        }
    }

    public void Connect(string host, int port)
    {
        if (_running) return;
        _host = host;
        _port = port;
        _running = true;
        _thread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "RTT PSF reader",
        };
        _thread.Start();

        // Parsing is kept off the reader thread: a multi-megabyte reparse
        // takes long enough that stalls in the socket drain overflow the
        // RTT buffer and lose events.
        _parseThread = new Thread(ParseLoop)
        {
            IsBackground = true,
            Name = "RTT PSF parser",
        };
        _parseThread.Start();
    }

    private void ReadLoop()
    {
        int retryDelayMs = 1000;

        while (_running)
        {
            try
            {
                ConnectAndPump();
                retryDelayMs = 1000;
            }
            catch (Exception ex)
            {
                if (_running)
                {
                    Status?.Invoke(this, "RTT error: " + ex.Message);
                }
            }
            finally
            {
                try { _client?.Close(); } catch { }
                _client = null;
                _stream = null;
                if (_recording != null)
                {
                    StopRecording();
                    Status?.Invoke(this, "Recording stopped: connection lost");
                }
            }

            if (!_running) break;
            Status?.Invoke(this,
                $"RTT disconnected · reconnecting in {retryDelayMs / 1000}s");
            Thread.Sleep(retryDelayMs);
            retryDelayMs = Math.Min(retryDelayMs * 2, 5000);
        }
    }

    /// <summary>
    /// Runs one TCP connection until it is closed. Returns normally when the
    /// connection ends; throws when connecting fails. The caller reconnects.
    /// </summary>
    private void ConnectAndPump()
    {
        var client = new TcpClient { NoDelay = true };
        // Absorb parser pauses without back-pressuring OpenOCD's RTT
        // server, which would otherwise skip events in the target.
        client.ReceiveBufferSize = 4 * 1024 * 1024;
        client.Connect(_host, _port);
        client.ReceiveTimeout = 1000;
        client.SendTimeout = 1000;
        _client = client;
        _stream = client.GetStream();

        _started = false;
        _restartRequested = false;
        _lastDataUtc = DateTime.UtcNow;
        _lastParseSuccessUtc = DateTime.UtcNow;

        // The firmware runs TraceRecorder in START_FROM_HOST mode, so the
        // PSF header is emitted only once the recorder is started here.
        // Without this the RTT ring buffer has already overwritten it.
        // A start command is ignored while the recorder is already
        // running (e.g. a viewer crashed without sending stop), so stop
        // first to force a fresh session with a new header. OpenOCD can
        // drop everything written right after accept, so the handshake
        // is retried below until a header actually arrives.
        SendStartHandshake();
        Status?.Invoke(this,
            $"RTT connected {_host}:{_port} · start command sent");

        var stream = _stream;
        var chunk = new byte[64 * 1024];

        while (_running)
        {
            DateTime now = DateTime.UtcNow;
            if (!_started &&
                (now - _lastCommandUtc).TotalMilliseconds >= 1000)
            {
                SendStartHandshake();
            }

            // The target stopped streaming (board reset, recorder stopped).
            // OpenOCD keeps stale RTT buffer pointers on a long-lived
            // connection, so re-handshaking on the same socket is not
            // enough: drop the connection and let the caller reconnect.
            if (_started &&
                (now - _lastDataUtc).TotalMilliseconds > 2500)
            {
                _restartRequested = true;
            }
            if (_restartRequested)
            {
                Status?.Invoke(this,
                    "Target stopped streaming · reconnecting");
                return;
            }

            int read;
            try
            {
                read = stream.Read(chunk, 0, chunk.Length);
            }
            catch (IOException)
            {
                if (!_running) return;
                continue;
            }
            if (read <= 0) return;

            _lastDataUtc = DateTime.UtcNow;
            lock (_gate)
            {
                _buffer.AddRange(chunk.Take(read));
                if (_recording != null)
                {
                    try
                    {
                        _recording.Write(chunk, 0, read);
                    }
                    catch (IOException)
                    {
                        _recording.Dispose();
                        _recording = null;
                        RecordingPath = null;
                        _recordingIsAuto = false;
                        Status?.Invoke(this,
                            "Recording stopped: write failed");
                    }
                }
                TrimToLatestTrace();
                // Header may have arrived in this chunk, or a new session
                // may have just rotated the previous archive.
                TryStartAutoRecordingLocked();
            }
        }
    }

    private void ParseLoop()
    {
        while (_running)
        {
            Thread.Sleep(1000);
            if (!_running) break;

            // Start the archive on the next parse tick rather than right
            // after the first successful parse. A pending start-handshake
            // retry can still deliver a fresh header milliseconds later;
            // waiting lets TrimToLatestTrace pick that final header so we
            // do not leave a tiny duplicate prefix archive behind.
            lock (_gate) TryStartAutoRecordingLocked();

            // The socket can stay open while the PSF stream is unusable
            // (mid-stream attach, corrupted session). Force a new handshake.
            if (_started &&
                (DateTime.UtcNow - _lastParseSuccessUtc).TotalSeconds > 3)
            {
                _restartRequested = true;
                Status?.Invoke(this,
                    "Trace stream lost · reconnecting");
            }

            ParseSnapshot();
        }
    }

    private void SendStartHandshake()
    {
        _lastCommandUtc = DateTime.UtcNow;
        try
        {
            _stream?.Write(StopCommand, 0, StopCommand.Length);
            _stream?.Write(StartCommand, 0, StartCommand.Length);
        }
        catch
        {
            // Connection is gone; the read loop reports it.
        }
    }

    private void ParseSnapshot()
    {
        byte[] data;
        Dictionary<ulong, string> names;
        Dictionary<ulong, PsfActorInfo> actors;
        int generation;
        lock (_gate)
        {
            if (_buffer.Count < 0x48) return;
            data = _buffer.ToArray();
            names = new Dictionary<ulong, string>(_actorNames);
            actors = new Dictionary<ulong, PsfActorInfo>(_actorInfo);
            generation = _sessionGeneration;
        }

        try
        {
            _options.ActorNameCache = names;
            _options.ActorCache = actors;
            var result = PsfTraceLoader.Load(data, "live.psf", _options);
            bool stale;
            lock (_gate)
            {
                stale = generation != _sessionGeneration;
                if (!stale)
                {
                    foreach (var pair in result.ActorNames)
                    {
                        _actorNames[pair.Key] = pair.Value;
                    }
                    foreach (var pair in result.ActorInfo)
                    {
                        _actorInfo[pair.Key] = pair.Value;
                    }
                }
            }
            if (stale) return;
            bool wasStarted = _started;
            _started = true;
            if (!wasStarted) _headerObservedUtc = DateTime.UtcNow;
            _lastParseSuccessUtc = DateTime.UtcNow;
            _lastParseError = null;
            Updated?.Invoke(this, new LiveTraceUpdate
            {
                Result = result,
                Bytes = data.Length,
            });

            if (data.Length > _maxBufferBytes)
            {
                TrimHistory();
            }
        }
        catch (Exception ex)
        {
            // The stream can end in the middle of the header/entry table or
            // an event. Wait for the next read and try again, but surface a
            // persistent error so a malformed stream is not silently ignored.
            if (_lastParseError != ex.Message)
            {
                _lastParseError = ex.Message;
                Status?.Invoke(this, "PSF parse waiting: " + ex.Message);
            }
        }
    }

    private void TrimToLatestTrace()
    {
        // A new session (board reset, or our start command) emits a fresh PSF
        // header. Drop everything before the last valid header so the parser
        // always sees a single header + event stream. Bytes before the header
        // may be leftovers from an earlier session still sitting in the RTT
        // buffer, which is why the beginning of the buffer is not trusted.
        int lowest = Math.Max(0, _buffer.Count - HeaderScanWindow);
        for (int i = _buffer.Count - Magic.Length; i >= lowest; i--)
        {
            if (!IsPsfHeaderAt(i)) continue;
            if (i > 0)
            {
                _buffer.RemoveRange(0, i);
                _headerObservedUtc = DateTime.UtcNow;
                _sessionGeneration++;
                // Threads of a restarted session are new objects; names and
                // metadata from the previous one must not leak into them.
                _actorNames.Clear();
                _actorInfo.Clear();
                if (_recording != null)
                {
                    bool wasAuto = _recordingIsAuto;
                    _recording.Dispose();
                    _recording = null;
                    RecordingPath = null;
                    _recordingIsAuto = false;
                    if (!wasAuto)
                    {
                        Status?.Invoke(this,
                            "Recording stopped: new trace session started");
                    }
                }
            }
            return;
        }
    }

    /// <summary>
    /// Drops old event records while keeping the PSF header and entry table,
    /// so a full reparse stays bounded no matter how long the session runs.
    /// The cut is made on a record boundary; the sequence-gap detector
    /// restarts at the first retained record.
    /// </summary>
    private void TrimHistory()
    {
        byte[] data;
        int generation;
        lock (_gate)
        {
            data = _buffer.ToArray();
            generation = _sessionGeneration;
        }

        int eventDataOffset;
        int cut;
        int wrapsAtCut;
        try
        {
            var document = PsfReader.Parse(data);
            eventDataOffset = document.EventDataOffset;
            int keepFrom = data.Length -
                           Math.Max(0x10000, _maxBufferBytes / 2);
            cut = FindCut(document, keepFrom, out wrapsAtCut);

            lock (_gate)
            {
                // The buffer only grows; a shorter buffer means a new session
                // header was trimmed in meanwhile, so the offsets are stale.
                if (generation != _sessionGeneration ||
                    _buffer.Count < data.Length ||
                    cut <= eventDataOffset || _buffer.Count <= cut)
                {
                    return;
                }
                for (int j = 0; j < Magic.Length; j++)
                {
                    if (_buffer[j] != Magic[j]) return;
                }

                _buffer.RemoveRange(eventDataOffset, cut - eventDataOffset);
                PatchWraparound(unchecked(document.Header.Timestamp.Wraparounds +
                                          (uint)wrapsAtCut));
            }
        }
        catch
        {
            // Keep the current buffer and retry after the next parse.
        }
    }

    /// <summary>
    /// Finds the first record at or after <paramref name="minOffset"/> and
    /// counts timestamp-counter wraps since the session start, so the cut
    /// stream keeps absolute timestamps (see <see cref="PatchWraparound"/>).
    /// </summary>
    private static int FindCut(PsfDocument document, int minOffset,
        out int wraps)
    {
        wraps = 0;
        uint previous = 0;
        bool seen = false;
        foreach (var record in document.ReadRecords())
        {
            if (seen && record.RawTimestamp < previous)
            {
                wraps++;
            }
            if (record.Offset >= minOffset)
            {
                return (int)record.Offset;
            }
            previous = record.RawTimestamp;
            seen = true;
        }
        return -1;
    }

    private void PatchWraparound(uint value)
    {
        // Timestamp block starts at header offset 32; wraparounds is its
        // fourth word (type, frequency/period, period/frequency, wraps).
        const int wrapOffset = 32 + 12;
        if (_buffer.Count < wrapOffset + 4) return;
        _buffer[wrapOffset + 0] = (byte)value;
        _buffer[wrapOffset + 1] = (byte)(value >> 8);
        _buffer[wrapOffset + 2] = (byte)(value >> 16);
        _buffer[wrapOffset + 3] = (byte)(value >> 24);
    }

    private bool IsPsfHeaderAt(int index)
    {
        // Require a full header before trusting the magic; the version field
        // must also be a supported PSF version so event data that happens to
        // contain the magic cannot truncate the stream.
        if (index + 0x48 > _buffer.Count) return false;
        for (int j = 0; j < Magic.Length; j++)
        {
            if (_buffer[index + j] != Magic[j]) return false;
        }
        int version = _buffer[index + 4] | (_buffer[index + 5] << 8);
        return version >= 10 && version <= 14;
    }

    public void Dispose()
    {
        _running = false;
        lock (_gate)
        {
            _autoRecordDirectory = null;
        }
        try
        {
            _stream?.Write(StopCommand, 0, StopCommand.Length);
        }
        catch
        {
            // Best effort; the recorder will also be restarted by the next
            // start command.
        }
        try { _client?.Close(); } catch { }
        try { _thread?.Join(1500); } catch { }
        try { _parseThread?.Join(1500); } catch { }
        try { StopRecording(); } catch { }
        _thread = null;
        _parseThread = null;
        _client = null;
        _stream = null;
    }
}
