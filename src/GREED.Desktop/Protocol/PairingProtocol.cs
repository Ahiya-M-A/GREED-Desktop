using GREED.Desktop.Models;

namespace GREED.Desktop.Protocol;

public sealed record PairingInvitation(string Protocol, int Version, string DesktopId, string[] Addresses,
    int Port, string CertificateSha256, string PairingToken, DateTimeOffset ExpiresAtUtc, string? TargetDeviceId = null);

public sealed record PairingMessage(string Type, int Version = 1, string? DesktopId = null,
    string? DeviceId = null, string? Name = null, string? Model = null, string? DeviceType = null,
    string? PublicKey = null, string? Signature = null, string? PairingToken = null,
    string? Nonce = null, string? Connection = null, DateTimeOffset? ExpiresAtUtc = null,
    string? Code = null, string? Message = null, DateTimeOffset? SentAtUtc = null, bool? AutoConnect = null);

public sealed class PendingPairingEventArgs(string requestId, string deviceId, string name, string model, string fingerprint) : EventArgs
{
    public string RequestId { get; } = requestId;
    public string DeviceId { get; } = deviceId;
    public string Name { get; } = name;
    public string Model { get; } = model;
    public string PublicKeyFingerprint { get; } = fingerprint;
}

public sealed record PairingSession(string DeviceId, string Name, ConnectionKind Connection, DateTimeOffset StartedUtc);
