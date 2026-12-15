using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using GREED.Desktop.Models;

namespace GREED.Desktop.Services;

public sealed class AdbDiscoveryService
{
    public async Task<string> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var adb = FindAdb();
        if (adb is null) return "ADB not found";
        try { var result = await RunAdbAsync(adb, ["version"], cancellationToken); return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "ADB available"; }
        catch (Exception ex) { Serilog.Log.Warning(ex, "ADB status check failed"); return "ADB unavailable"; }
    }

    public async Task<IReadOnlyList<DeviceInfo>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var adb = FindAdb();
        if (adb is null) throw new InvalidOperationException("ADB was not found. Install Android Platform Tools and add adb.exe to PATH, then scan again.");
        try
        {
            var result = await RunAdbAsync(adb, ["devices", "-l"], cancellationToken);
            if (result.ExitCode != 0) throw new InvalidOperationException($"ADB scan failed: {result.Error.Trim()}");
            return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(ParseLine).Where(x => x is not null).Cast<DeviceInfo>().ToArray();
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        { Serilog.Log.Error(ex, "ADB discovery failed"); throw new InvalidOperationException("Could not scan USB devices. Check the USB cable and Android USB debugging authorization.", ex); }
    }

    public async Task PrepareCompanionAsync(string serial, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial)) throw new ArgumentException("Select an Android USB device first.", nameof(serial));
        var adb = FindAdb() ?? throw new InvalidOperationException("ADB was not found. Install Android Platform Tools and add adb.exe to PATH.");
        var found = await ScanAsync(cancellationToken);
        var device = found.FirstOrDefault(x => x.Id == serial);
        if (device is null) throw new InvalidOperationException("The USB device disconnected. Scan again after reconnecting it.");
        if (device.Status != "Available") throw new InvalidOperationException("USB debugging is not authorized. Unlock the phone and accept its USB debugging authorization prompt.");
        var reverse = await RunAdbAsync(adb, ["-s", serial, "reverse", $"tcp:{SecurePairingService.Port}", $"tcp:{SecurePairingService.Port}"], cancellationToken);
        if (reverse.ExitCode != 0) throw new InvalidOperationException($"ADB could not prepare the USB channel: {reverse.Error.Trim()}");
        var launch = await RunAdbAsync(adb, ["-s", serial, "shell", "monkey", "-p", "com.greed.remote", "1"], cancellationToken);
        if (launch.ExitCode != 0 || launch.Output.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The USB tunnel is ready, but GREED Mobile is not installed or has no launchable activity on this device.");
    }

    private static DeviceInfo? ParseLine(string line)
    {
        var match = Regex.Match(line.Trim(), @"^(\S+)\s+(device|unauthorized|offline)(.*)$");
        if (!match.Success) return null;
        var id = match.Groups[1].Value;
        var state = match.Groups[2].Value;
        var rest = match.Groups[3].Value;
        var model = Regex.Match(rest, @"model:(\S+)").Groups[1].Value;
        if (string.IsNullOrWhiteSpace(model)) model = "Android device";
        return new(id, model.Replace('_', ' '), model.Replace('_', ' '), "Android phone", ConnectionKind.Usb,
            state == "device" ? "Available" : state == "unauthorized" ? "Authorization required" : "Offline", id,
            state == "unauthorized" ? "Unlock the phone and accept the USB debugging prompt." : null);
    }

    private static string? FindAdb()
    {
        var fromPath = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(p => Path.Combine(p, OperatingSystem.IsWindows() ? "adb.exe" : "adb"))
            .FirstOrDefault(File.Exists);
        if (fromPath is not null) return fromPath;
        var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ?? Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrWhiteSpace(sdk))
        {
            var candidate = Path.Combine(sdk, "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static async Task<AdbResult> RunAdbAsync(string adb, IEnumerable<string> arguments, CancellationToken ct)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo(adb) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync(ct); var errorTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return new(await outputTask, await errorTask, process.ExitCode);
    }

    private sealed record AdbResult(string Output, string Error, int ExitCode);
}
