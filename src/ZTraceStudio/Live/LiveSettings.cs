using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace ZTraceStudio.Live;

/// <summary>
/// Live RTT/OpenOCD capture configuration. Defaults match the F411RE
/// TraceRecorder demo; the Live Configuration dialog persists changes to
/// %APPDATA%\ZTraceStudio\live-settings.json (official Tracealyzer keeps
/// this in its per-trace recorder settings, documented simplification).
/// </summary>
public sealed class LiveSettings
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 9090;
    public int Channel { get; set; } = 1;
    /// <summary>"auto" (or empty) resolves from <see cref="FirmwareElf"/>.</summary>
    public string RttAddress { get; set; } = "0x20000110";
    /// <summary>Zephyr zephyr.elf used when RTT address is auto.</summary>
    public string FirmwareElf { get; set; } = "";
    /// <summary>
    /// Folder for always-on live PSF capture and its derived sidecar files.
    /// Empty asks the user once at Connect. Keeping it next to the PSF also
    /// keeps the cache off the system SSD.
    /// </summary>
    public string CaptureDirectory { get; set; } = "";
    public int RttSize { get; set; } = 0x1000;
    public int AdapterKhz { get; set; } = 4000;
    public int PollingIntervalMs { get; set; } = 5;
    /// <summary>Live RTT ring buffer budget in MB (2..16).</summary>
    public int BufferMb { get; set; } = 4;
    public string InterfaceConfig { get; set; } = "interface/stlink-dap.cfg";
    public string TargetConfig { get; set; } = "target/stm32f4x.cfg";
    /// <summary>Empty selects the bundled/SDK/PATH OpenOCD.</summary>
    public string OpenOcdPath { get; set; } = "";

    public LiveSettings Clone() => (LiveSettings)MemberwiseClone();

    /// <summary>
    /// Returns the configured RTT address, resolving _SEGGER_RTT from the
    /// firmware ELF when the address is "auto" or empty.
    /// </summary>
    public string GetRttAddress()
    {
        if (!IsAutoAddress(RttAddress)) return (RttAddress ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(FirmwareElf) &&
            ElfSymbolReader.TryFindSymbol(FirmwareElf, "_SEGGER_RTT",
                out ulong value, out _))
        {
            return "0x" + value.ToString("X");
        }
        return (RttAddress ?? "").Trim();
    }

    public bool TryResolveAddress(out string address, out string error)
    {
        address = GetRttAddress();
        error = "";
        if (!IsAutoAddress(RttAddress))
        {
            return address.Length > 0;
        }
        if (string.IsNullOrWhiteSpace(FirmwareElf) ||
            !File.Exists(FirmwareElf))
        {
            error = "Auto RTT address needs a firmware ELF file.";
            return false;
        }
        if (!ElfSymbolReader.TryFindSymbol(FirmwareElf, "_SEGGER_RTT",
                out ulong value, out error))
        {
            return false;
        }
        address = "0x" + value.ToString("X");
        return true;
    }

    public static bool IsAutoAddress(string address) =>
        string.IsNullOrWhiteSpace(address) ||
        string.Equals(address.Trim(), "auto",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Validates the fields the OpenOCD RTT server needs.</summary>
    public static bool Validate(LiveSettings settings, out string error)
    {
        error = "";
        if (settings == null)
        {
            error = "No live configuration.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            error = "Host is required.";
            return false;
        }
        if (settings.Port < 1 || settings.Port > 65535)
        {
            error = "Port must be between 1 and 65535.";
            return false;
        }
        if (settings.Channel < 0 || settings.Channel > 15)
        {
            error = "RTT channel must be between 0 and 15.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(settings.FirmwareElf) &&
            !File.Exists(settings.FirmwareElf))
        {
            error = "Configured firmware ELF was not found.";
            return false;
        }
        if (!settings.TryResolveAddress(out string address, out error))
        {
            return false;
        }
        string hex = address.StartsWith("0x",
            StringComparison.OrdinalIgnoreCase)
            ? address.Substring(2)
            : address;
        if (hex.Length == 0 ||
            !ulong.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out _))
        {
            error = "RTT control block address must be hexadecimal.";
            return false;
        }
        if (settings.RttSize < 0x100 || settings.RttSize > 0x100000)
        {
            error = "RTT search size must be between 0x100 and 0x100000.";
            return false;
        }
        if (settings.AdapterKhz < 100 || settings.AdapterKhz > 50000)
        {
            error = "Adapter speed must be between 100 and 50000 kHz.";
            return false;
        }
        if (settings.PollingIntervalMs < 1 ||
            settings.PollingIntervalMs > 1000)
        {
            error = "RTT polling interval must be between 1 and 1000 ms.";
            return false;
        }
        if (settings.BufferMb < 2 || settings.BufferMb > 16)
        {
            error = "Capture buffer must be between 2 and 16 MB.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(settings.InterfaceConfig) ||
            string.IsNullOrWhiteSpace(settings.TargetConfig))
        {
            error = "OpenOCD interface and target configs are required.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(settings.OpenOcdPath) &&
            !File.Exists(settings.OpenOcdPath))
        {
            error = "Configured openocd.exe was not found.";
            return false;
        }
        return true;
    }
}

public static class LiveSettingsStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio", "live-settings.json");

    public static string StorePath => FilePath;

    public static LiveSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new LiveSettings();
            var settings = JsonConvert.DeserializeObject<LiveSettings>(
                File.ReadAllText(FilePath));
            return settings ?? new LiveSettings();
        }
        catch
        {
            return new LiveSettings();
        }
    }

    public static void Save(LiveSettings settings)
    {
        if (settings == null) return;
        try
        {
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(settings,
                Formatting.Indented));
            File.Copy(temp, FilePath, true);
            File.Delete(temp);
        }
        catch
        {
            // Configuration is best-effort, like the other stores.
        }
    }
}
