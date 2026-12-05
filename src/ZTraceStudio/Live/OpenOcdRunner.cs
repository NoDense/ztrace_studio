using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ZTraceStudio.Live;

/// <summary>
/// Starts the OpenOCD RTT server used by the TraceRecorder demo. Defaults
/// match the F411RE setup; LiveConfigurationForm supplies an override.
/// </summary>
public static class OpenOcdRunner
{
    public static (bool Started, Process Process) EnsureRunning() =>
        EnsureRunning((LiveSettings)null);

    public static (bool Started, Process Process) EnsureRunning(
        string host, int port) =>
        EnsureRunning(new LiveSettings { Host = host, Port = port });

    public static (bool Started, Process Process) EnsureRunning(
        LiveSettings settings)
    {
        settings ??= new LiveSettings();
        string host = settings.Host;
        int port = settings.Port;
        if (LiveSettings.IsAutoAddress(settings.RttAddress) &&
            !settings.TryResolveAddress(out _, out string addressError))
        {
            throw new InvalidOperationException(addressError);
        }
        if (IsPortOpen(host, port)) return (false, null);

        bool localHost = string.Equals(host, "127.0.0.1",
                                StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(host, "localhost",
                                StringComparison.OrdinalIgnoreCase) ||
                         host == "::1";
        if (!localHost)
        {
            throw new InvalidOperationException(
                $"RTT server {host}:{port} is not reachable. " +
                "A non-local host requires OpenOCD to be started manually.");
        }

        string openocd = FindOpenOcd(settings.OpenOcdPath);
        if (openocd == null)
            throw new FileNotFoundException(
                "openocd.exe not found. Install the Zephyr SDK or add OpenOCD to PATH.");

        string config = Path.Combine(Path.GetTempPath(), "ztrace_rtt_demo.cfg");
        File.WriteAllText(config, BuildConfig(settings));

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
            Arguments = BuildArguments(settings, config),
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

    /// <summary>OpenOCD RTT config text (exposed for the probe/tests).</summary>
    public static string BuildConfig(LiveSettings settings)
    {
        settings ??= new LiveSettings();
        return
            $"adapter speed {settings.AdapterKhz}\n" +
            "init\n" +
            $"rtt setup {settings.GetRttAddress()} " +
            $"0x{settings.RttSize:X} \"SEGGER RTT\"\n" +
            "rtt start\n" +
            // OpenOCD's 100 ms default drains only ~10 KB/s, while the
            // recorder writes ~100 KB/s, so most events are lost in the
            // 8 KB up buffer. 5 ms keeps this capture lossless.
            $"rtt polling_interval {settings.PollingIntervalMs}\n" +
            $"rtt server start {settings.Port} {settings.Channel}\n";
    }

    public static string BuildArguments(LiveSettings settings,
        string configPath)
    {
        settings ??= new LiveSettings();
        return $"-f {settings.InterfaceConfig} " +
               $"-f {settings.TargetConfig} " +
               $"-f \"{configPath}\"";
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

    private static string FindOpenOcd(string configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return File.Exists(configuredPath) ? configuredPath : null;
        }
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
