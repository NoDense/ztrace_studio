using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace ZTraceStudio.Psf;

/// <summary>
/// Incrementally builds the .zti index for a live archive while the recorder
/// keeps appending. A small background thread tails the growing PSF through
/// PsfRecordStream; Disconnect calls <see cref="FinishAndSave"/> to feed the
/// final bytes and write a valid sidecar, so preview does not have to rescan
/// the whole capture. If it fails, TraceArchiveIndexStore rebuilds normally.
/// </summary>
public sealed class TraceArchiveLiveIndexer : IDisposable
{
    private static readonly object RegistryGate = new();
    private static readonly System.Collections.Generic.List<
        TraceArchiveLiveIndexer> Active = new();
    private readonly string _path;
    private readonly object _gate = new();
    private PsfRecordStream _stream;
    private TraceArchiveIndexBuilder _builder;
    private Thread _thread;
    private volatile bool _stopping;
    private Exception _error;
    private DateTime _lastPartialSaveUtc = DateTime.MinValue;
    private const int PartialSaveIntervalMs = 3000;

    private TraceArchiveLiveIndexer(string path, PsfRecordStream stream)
    {
        _path = path;
        _stream = stream;
        _builder = new TraceArchiveIndexBuilder(stream.Header,
            stream.Entries, stream.EventDataOffset);
        lock (RegistryGate) Active.Add(this);
    }

    /// <summary>
    /// Stops every still-live indexer for this PSF and finalises its .zti.
    /// This is the safety net for Disconnect: an indexer thread must never
    /// overwrite a finished index with a later Resume snapshot.
    /// </summary>
    public static void FinishAllForPath(string path)
    {
        System.Collections.Generic.List<TraceArchiveLiveIndexer> list;
        lock (RegistryGate)
        {
            list = Active.Where(i =>
                string.Equals(i._path, path, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        foreach (TraceArchiveLiveIndexer indexer in list)
        {
            try { indexer.FinishAndSave(); }
            catch { }
            finally { indexer.Dispose(); }
        }
    }

    /// <summary>
    /// Tries to open the growing capture. Null while the header/entry table is
    /// not yet complete (the next Live_Updated can retry).
    /// </summary>
    public static TraceArchiveLiveIndexer TryStart(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            PsfRecordStream stream = PsfRecordStream.Open(path);
            var indexer = new TraceArchiveLiveIndexer(path, stream);
            indexer._thread = new Thread(indexer.WorkLoop)
            {
                IsBackground = true,
                Name = "ZTrace live index",
            };
            indexer._thread.Start();
            return indexer;
        }
        catch (Exception ex) when (ex is IOException ||
                                   ex is InvalidOperationException ||
                                   ex is InvalidDataException ||
                                   ex is UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool IsFaulted
    {
        get { lock (_gate) return _error != null; }
    }

    private void WorkLoop()
    {
        while (!_stopping)
        {
            Thread.Sleep(250);
            if (_stopping) break;
            try
            {
                lock (_gate)
                {
                    if (_stopping) break;
                    _stream.ReadAvailable(_builder.Consume);
                    if (_builder.RecordCount > 0 &&
                        (DateTime.UtcNow - _lastPartialSaveUtc).TotalMilliseconds
                        >= PartialSaveIntervalMs)
                    {
                        try
                        {
                            TraceArchiveIndex snapshot =
                                _builder.CreateSnapshot(_stream.NextOffset,
                                    File.GetLastWriteTimeUtc(_path).Ticks);
                            if (snapshot != null)
                            {
                                TraceArchiveIndexStore.SaveIndex(_path, snapshot);
                                _lastPartialSaveUtc = DateTime.UtcNow;
                            }
                        }
                        catch (Exception ex) when (ex is IOException ||
                                                   ex is UnauthorizedAccessException)
                        {
                            // A snapshot is optional; Disconnect will retry
                            // the final save and a crash can still rebuild.
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException ||
                                       ex is InvalidOperationException ||
                                       ex is InvalidDataException ||
                                       ex is UnauthorizedAccessException)
            {
                lock (_gate) _error = ex;
                break;
            }
        }
    }

    /// <summary>
    /// Stops the worker, consumes the final bytes and atomically writes the
    /// validated sidecar for the now-closed PSF. Call after StopRecording.
    /// </summary>
    public TraceArchiveIndex FinishAndSave()
    {
        _stopping = true;
        try { _thread?.Join(3000); } catch { }
        lock (_gate)
        {
            if (_error != null)
                throw new InvalidOperationException(
                    "Live index build failed: " + _error.Message, _error);
            _stream.ReadAvailable(_builder.Consume);
            TraceArchiveIndex index = _builder.Finish();
            var file = new FileInfo(_path);
            file.Refresh();
            index.SourceLength = file.Length;
            index.SourceWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
            TraceArchiveIndexStore.SaveIndex(_path, index);
            return index;
        }
    }

    public void Dispose()
    {
        _stopping = true;
        try { _thread?.Join(3000); } catch { }
        _stream?.Dispose();
        _stream = null;
        lock (RegistryGate) Active.Remove(this);
    }
}
