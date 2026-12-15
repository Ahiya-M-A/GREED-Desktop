using System.Collections.Concurrent;
using GREED.Desktop.Models;

namespace GREED.Desktop.Services;

/// <summary>Tracks one live channel per paired device and enforces Wi-Fi, USB, Bluetooth preference.</summary>
public sealed class ConnectionManager
{
    private readonly ConcurrentDictionary<string, Lease> _active = new(StringComparer.Ordinal);
    public event EventHandler? ConnectionsChanged;

    public IReadOnlyDictionary<string, ConnectionKind> ActiveConnections =>
        _active.ToDictionary(pair => pair.Key, pair => pair.Value.Kind, StringComparer.Ordinal);

    public void Disconnect(string deviceId)
    {
        if (_active.TryGetValue(deviceId, out var lease)) lease.Lifetime.Cancel();
    }

    public bool TryRegister(string deviceId, ConnectionKind kind, CancellationTokenSource lifetime, out string? reason)
    {
        reason = null;
        while (true)
        {
            if (!_active.TryGetValue(deviceId, out var current))
            {
                if (_active.TryAdd(deviceId, new Lease(kind, lifetime))) { ConnectionsChanged?.Invoke(this, EventArgs.Empty); return true; }
                continue;
            }
            if (Priority(current.Kind) >= Priority(kind))
            {
                reason = $"An equal or higher priority {current.Kind} session is already active.";
                return false;
            }
            if (_active.TryUpdate(deviceId, new Lease(kind, lifetime), current))
            {
                current.Lifetime.Cancel();
                ConnectionsChanged?.Invoke(this, EventArgs.Empty);
                return true;
            }
        }
    }

    public void Remove(string deviceId, CancellationTokenSource lifetime)
    {
        if (_active.TryGetValue(deviceId, out var current) && ReferenceEquals(current.Lifetime, lifetime) &&
            _active.TryRemove(new KeyValuePair<string, Lease>(deviceId, current)))
            ConnectionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public static int Priority(ConnectionKind kind) => kind switch { ConnectionKind.Wifi => 3, ConnectionKind.Usb => 2, _ => 1 };
    private sealed record Lease(ConnectionKind Kind, CancellationTokenSource Lifetime);
}
