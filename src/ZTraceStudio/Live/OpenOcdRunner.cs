using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ZTraceStudio.Live;

/// <summary>
/// Starts the OpenOCD RTT server used by the F411RE TraceRecorder demo.
/// The control-block address and target config are fixed for that demo;
/// a later Settings page will make this configurable.
/// </summary>
public static class OpenOcdRunner
{
    public static (bool Started, Process Process) EnsureRunning(
        string host = "127.0.0.1", int port = 9090)
    {
        if (IsPortOpen(host, port)) return (false, null);

        string openocd = FindOpenOcd();
        if (openocd == null)
            throw new FileNotFoundException(
                "openocd.exe not found. Install the Zephyr SDK or add OpenOCD to PATH.");

        string config = Path.Combine(Path.GetTempPath(), "ztrace_rtt_demo.cfg");
        File.WriteAllText(config,
            "adapter speed 4000\n" +
            "init\n" +
            "rtt setup 0x20000110 0x1000 \"SEGGER RTT\"\n" +
            "rtt start\n" +
            // OpenOCD's 100 ms default drains only ~10 KB/s, while the
            // recorder writes ~100 KB/s, so most events are lost in the
            // 8 KB up buffer. 5 ms keeps this capture lossless.
            "rtt polling_interval 5\n" +
            $"rtt server start {port} 1\n");

        var stderr = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = openocd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            // stlink-dap (DAP-direct) is the reliable path on the Nucleo
            // ST-Link/V2-1; the legacy hla stlink driver can fail with
            // "read version failed" after a probe was killed mid-transfer.
            Arguments = "-f interface/stlink-dap.cfg -f target/stm32f4x.cfg " +
                        $"-f \"{config}\"",
        };
        var process = new Process { StartInfo = psi };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null) stderr.AppendLine(e.Data);
        };
        process.OutputDataReceived += (_, _) => { };
        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        for (int i = 0; i < 50; i++)
        {
            Thread.Sleep(200);
            if (process.HasExited) break;
            if (IsPortOpen(host, port)) return (true, process);
        }

        try { process.Kill(); } catch { }
        throw new InvalidOperationException(
            "OpenOCD RTT server did not start.\n" + stderr);
    }

    private static bool IsPortOpen(string host, int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(host, port);
            if (!task.Wait(300)) return false;
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static string FindOpenOcd()
    {
        string env = Environment.GetEnvironmentVariable("OPENOCD");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        string[] candidates =
        {
            @"D:\zephyr-sdk\hosttools\openocd\bin\openocd.exe",
            @"C:\Program Files\OpenOCD\bin\openocd.exe",
        };
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }

        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in path.Split(Path.PathSeparator))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), "openocd.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }
}
