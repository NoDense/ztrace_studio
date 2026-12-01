using System;
using System.IO;

namespace ZTraceStudio.Psf;

public static class PsfTraceLoader
{
    public static PsfLoadResult Load(string path,
        PsfLoadOptions options = null)
    {
        byte[] data = File.ReadAllBytes(path);
        PsfLoadResult result = Load(data, Path.GetFileName(path), options);
        result.Trace.SourcePath = Path.GetFullPath(path);
        return result;
    }

    public static PsfLoadResult Load(byte[] data, string name,
        PsfLoadOptions options = null)
    {
        bool snapshotByName = name != null &&
            name.EndsWith(".psfs", StringComparison.OrdinalIgnoreCase);
        bool flatMagic = PsfSnapshotReader.HasFlatMagic(data);
        bool snapshot;
        if (snapshotByName)
        {
            snapshot = PsfSnapshotReader.TryLocate(data, out _, out _);
        }
        else
        {
            snapshot = !flatMagic &&
                PsfSnapshotReader.TryLocate(data, out _, out _);
        }

        PsfDocument document = snapshot
            ? PsfSnapshotReader.Read(data)
            : PsfReader.Parse(data);

        var projector = new PsfDemoTraceProjector();
        PsfLoadResult result = projector.Project(document,
            options ?? new PsfLoadOptions(), name);
        result.RawBytes = data;
        result.Snapshot = document.Snapshot;
        return result;
    }
}
