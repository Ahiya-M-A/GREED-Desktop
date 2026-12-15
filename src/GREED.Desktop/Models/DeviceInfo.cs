namespace GREED.Desktop.Models;

public enum ConnectionKind { Wifi, Usb, Bluetooth }

public sealed record DeviceInfo(
    string Id,
    string Name,
    string Model,
    string DeviceType,
    ConnectionKind Connection,
    string Status,
    string? Address = null,
    string? Details = null,
    int? ServicePort = null,
    bool Trusted = false,
    bool AutoConnect = false,
    DateTimeOffset? LastConnectedUtc = null,
    string? PublicKey = null);
