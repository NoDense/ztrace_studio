using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using ZTraceStudio.Live;

internal static class RecoveryProbe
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

        Console.WriteLine("--- target reset ---");
        ResetTarget();

        Thread.Sleep(12000);
        Console.WriteLine("--- done ---");
        session.Dispose();
    }

    private static void ResetTarget()
    {
        try
        {
            using (var client = new TcpClient())
            {
                client.Connect("127.0.0.1", 4444);
                client.ReceiveTimeout = 1000;
                NetworkStream stream = client.GetStream();
                Thread.Sleep(200);
                try
                {
                    var warmup = new byte[4096];
                    stream.Read(warmup, 0, warmup.Length);
                }
                catch (Exception)
                {
                }

                byte[] command = Encoding.ASCII.GetBytes("reset run\n");
                stream.Write(command, 0, command.Length);
                Thread.Sleep(500);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("reset failed: " + ex.Message);
        }
    }
}
