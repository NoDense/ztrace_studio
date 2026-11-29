using System;
using System.Threading;
using ZTraceStudio.Live;

internal static class RecordProbe
{
    private static void Main(string[] args)
    {
        var session = new RttLiveSession();
        session.Status += (_, message) => Console.WriteLine("status: " + message);
        session.Updated += (_, update) => Console.WriteLine(string.Format(
            "update: {0} records, {1} KB",
            update.Result.RecordCount, update.Bytes / 1024));

        session.Connect("127.0.0.1", 9090);
        Thread.Sleep(4000);

        session.StartRecording(args[0]);
        Console.WriteLine("recording to " + args[0]);
        Thread.Sleep(5000);
        session.StopRecording();
        Console.WriteLine("recording stopped");

        session.Dispose();
    }
}
