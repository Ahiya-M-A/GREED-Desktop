using GREED.Desktop.Models;
using System.Collections.Concurrent;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace GREED.Desktop.Services;

/// <summary>Enumerates actual Windows Bluetooth paired devices. Pairing remains a Windows Settings operation in Phase 1.</summary>
public sealed class BluetoothDiscoveryService
{
    public async Task<IReadOnlyList<DeviceInfo>> ScanPairedAsync(bool includeUnpaired = false, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!includeUnpaired)
            {
                var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
                var devices = await DeviceInformation.FindAllAsync(selector, new[] { "System.Devices.Aep.DeviceAddress" });
                cancellationToken.ThrowIfCancellationRequested();
                return devices.Select(ToDevice).ToArray();
            }

            var found = new ConcurrentDictionary<string, DeviceInformation>(StringComparer.Ordinal);
            var watcher = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(false),
                new[] { "System.Devices.Aep.DeviceAddress" });
            watcher.Added += (_sender, device) => found[device.Id] = device;
            watcher.Updated += (_sender, update) => { if (found.TryGetValue(update.Id, out var device)) device.Update(update); };
            watcher.Removed += (_sender, update) => found.TryRemove(update.Id, out _);
            watcher.Start();
            try { await Task.Delay(TimeSpan.FromSeconds(6), cancellationToken); }
            finally { if (watcher.Status == DeviceWatcherStatus.Started || watcher.Status == DeviceWatcherStatus.EnumerationCompleted) watcher.Stop(); }
            cancellationToken.ThrowIfCancellationRequested();
            var paired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                new[] { "System.Devices.Aep.DeviceAddress" });
            foreach (var device in paired) found[device.Id] = device;
            return found.Values.Select(ToDevice).ToArray();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Serilog.Log.Error(ex, "Bluetooth enumeration failed"); throw new InvalidOperationException("Windows could not enumerate Bluetooth devices. Check that Bluetooth is enabled.", ex); }
    }

    private static DeviceInfo ToDevice(DeviceInformation d) => new(d.Id, d.Name, d.Name, "Bluetooth device", ConnectionKind.Bluetooth,
        d.Pairing.IsPaired ? "Paired" : "Pairing required",
        d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var address) ? address?.ToString() : null,
        d.Pairing.IsPaired ? "Bluetooth is paired in Windows; an authenticated GREED Bluetooth channel requires the companion service." : "Pair through Windows Bluetooth and approve the pairing prompt.");

    public async Task<string> PairAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        try
        {
            var device = await DeviceInformation.CreateFromIdAsync(deviceId);
            cancellationToken.ThrowIfCancellationRequested();
            if (device is null) throw new InvalidOperationException("Windows no longer sees this Bluetooth device. Scan again.");
            if (device.Pairing.IsPaired) return "Already paired in Windows.";
            var result = await device.Pairing.PairAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return result.Status switch
            {
                DevicePairingResultStatus.Paired => "Bluetooth device paired. The GREED Mobile companion must support the GREED RFCOMM service before data sessions can start.",
                DevicePairingResultStatus.AlreadyPaired => "Already paired in Windows.",
                DevicePairingResultStatus.AuthenticationTimeout => "Bluetooth pairing timed out. Keep both devices discoverable and try again.",
                _ => $"Windows did not pair the device: {result.Status}."
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Serilog.Log.Error(ex, "Bluetooth pairing failed"); throw new InvalidOperationException("Windows could not pair this Bluetooth device. Check that Bluetooth is enabled and approve any Windows prompt.", ex); }
    }
}
