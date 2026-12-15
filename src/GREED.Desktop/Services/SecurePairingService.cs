using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Authentication;
using GREED.Desktop.Models;
using GREED.Desktop.Protocol;

namespace GREED.Desktop.Services;

/// <summary>TLS 1.2+ pairing listener. Unknown identities require a one-time QR secret and explicit desktop approval.</summary>
public sealed class SecurePairingService : IAsyncDisposable
{
    public const int Port = 45872;
    private static readonly TimeSpan InvitationLifetime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan TrustPeriod = TimeSpan.FromDays(90);
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(45);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly SettingsService _settings;
    private readonly DeviceRepository _devices;
    private readonly DesktopCertificateService _certificateService;
    private readonly ConnectionManager _connections;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _approvals = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<int, Task> _clients = new();
    private int _clientId;
    private CancellationTokenSource? _shutdown;
    private TcpListener? _listener;
    private Task? _acceptTask;
    private X509Certificate2? _certificate;
    private PairingInvitation? _invitation;

    public event EventHandler<PendingPairingEventArgs>? PairingRequested;
    public event EventHandler<PairingSessionEventArgs>? SessionChanged;
    public bool IsListening => _listener is not null;

    public SecurePairingService(SettingsService settings, DeviceRepository devices, DesktopCertificateService certificateService, ConnectionManager connections)
    { _settings = settings; _devices = devices; _certificateService = certificateService; _connections = connections; }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null) return Task.CompletedTask;
        _certificate = _certificateService.GetOrCreate();
        _listener = new TcpListener(IPAddress.Any, Port);
        try { _listener.Start(20); }
        catch (SocketException ex) { _listener = null; throw new InvalidOperationException($"GREED could not open its secure pairing port {Port}. Close another GREED instance and check firewall policy.", ex); }
        _shutdown = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptTask = AcceptLoopAsync(_shutdown.Token);
        return Task.CompletedTask;
    }

    public PairingInvitation CreateInvitation(string? targetDeviceId = null)
    {
        if (_listener is null || _certificate is null) throw new InvalidOperationException("The secure pairing service is not listening yet.");
        var addresses = GetLocalAddresses();
        if (addresses.Length == 0) throw new InvalidOperationException("GREED could not find an active IPv4 network address. Connect this PC to Wi-Fi or a hotspot and try again.");
        var invitation = new PairingInvitation("greed.pairing", 1, _settings.Current.DesktopId, addresses, Port,
            DesktopCertificateService.Sha256Fingerprint(_certificate), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            DateTimeOffset.UtcNow.Add(InvitationLifetime), targetDeviceId);
        Interlocked.Exchange(ref _invitation, invitation);
        return invitation;
    }

    public void ResolvePairing(string requestId, bool approved)
    {
        if (_approvals.TryGetValue(requestId, out var approval)) approval.TrySetResult(approved);
    }

    public async Task StopAsync()
    {
        var listener = _listener; _listener = null;
        _shutdown?.Cancel(); listener?.Stop();
        if (_acceptTask is not null) try { await _acceptTask; } catch (OperationCanceledException) { } catch (SocketException) { }
        var sessions = _clients.Values.ToArray();
        try { await Task.WhenAll(sessions); } catch (OperationCanceledException) { } catch (Exception ex) { Serilog.Log.Debug(ex, "Some GREED sessions closed during shutdown"); }
        _shutdown?.Dispose(); _shutdown = null; _certificate?.Dispose(); _certificate = null; _invitation = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        var listener = _listener!;
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (SocketException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Pairing listener accept failed"); continue; }
            var id = Interlocked.Increment(ref _clientId);
            var task = HandleClientSafeAsync(client, ct);
            _clients[id] = task;
            _ = task.ContinueWith(_ => _clients.TryRemove(id, out var completed), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task HandleClientSafeAsync(TcpClient client, CancellationToken shutdown)
    {
        using (client)
        {
            var endpoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
            try { await HandleClientAsync(client, shutdown); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Secure GREED session from {Endpoint} ended", endpoint); }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken shutdown)
    {
        await using var network = client.GetStream();
        await using var tls = new SslStream(network, leaveInnerStreamOpen: false);
        using var tlsTimeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        tlsTimeout.CancelAfter(TimeSpan.FromSeconds(20));
        await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = _certificate,
            ClientCertificateRequired = false,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }, tlsTimeout.Token);

        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await WriteMessageAsync(tls, new PairingMessage("serverChallenge", DesktopId: _settings.Current.DesktopId,
            Nonce: nonce, ExpiresAtUtc: DateTimeOffset.UtcNow.AddSeconds(30)), tlsTimeout.Token);
        var hello = await ReadMessageAsync(tls, tlsTimeout.Token);
        if (hello.Type != "pairingRequest" || hello.Version != 1 || string.IsNullOrWhiteSpace(hello.DeviceId) ||
            string.IsNullOrWhiteSpace(hello.PublicKey) || string.IsNullOrWhiteSpace(hello.Signature))
        {
            await RejectAsync(tls, "invalid_pairing_request", "The pairing request is incomplete.", shutdown);
            throw new InvalidDataException("The GREED companion sent an incomplete pairing request.");
        }

        var deviceId = hello.DeviceId.Trim();
        if (deviceId.Length > 128) throw new InvalidDataException("The GREED device identifier is too long.");
        var publicKeyBytes = Convert.FromBase64String(hello.PublicKey);
        var signature = Convert.FromBase64String(hello.Signature);
        if (publicKeyBytes.Length is < 32 or > 2048 || signature.Length > 2048)
            throw new InvalidDataException("The GREED identity key has an invalid length.");
        var publicKeyFingerprint = Convert.ToHexString(SHA256.HashData(publicKeyBytes));
        using var identity = ECDsa.Create();
        identity.ImportSubjectPublicKeyInfo(publicKeyBytes, out var consumed);
        if (consumed != publicKeyBytes.Length || !identity.VerifyData(SignatureBody(nonce, deviceId, hello.Name, hello.Model), signature, HashAlgorithmName.SHA256))
        {
            await RejectAsync(tls, "identity_verification_failed", "The device identity signature could not be verified.", shutdown);
            throw new AuthenticationException("The device identity signature could not be verified.");
        }

        var currentInvitation = Volatile.Read(ref _invitation);
        var existing = (await _devices.GetDevicesAsync()).FirstOrDefault(d => d.Id == deviceId && d.Trusted);
        if (existing is not null)
        {
            if (existing.PublicKey is null || !CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(existing.PublicKey), publicKeyBytes))
            {
                await RejectAsync(tls, "identity_key_changed", "This trusted device is using a different identity key. Re-pair it on the desktop.", shutdown);
                throw new AuthenticationException("This device ID is already trusted with a different key. Revoke its old authorization before pairing again.");
            }
        }
        else
        {
            if (currentInvitation is null || currentInvitation.ExpiresAtUtc <= DateTimeOffset.UtcNow ||
                (currentInvitation.TargetDeviceId is not null && currentInvitation.TargetDeviceId != deviceId) ||
                string.IsNullOrWhiteSpace(hello.PairingToken) || !FixedTimeBase64Equals(currentInvitation.PairingToken, hello.PairingToken))
            {
                await RejectAsync(tls, "invitation_expired", "No valid one-time QR invitation matches this device.", shutdown);
                throw new AuthenticationException("No valid one-time pairing invitation matches this device. Create a fresh QR code and try again.");
            }
            var requestId = Guid.NewGuid().ToString("N");
            var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_approvals.TryAdd(requestId, approval)) throw new InvalidOperationException("Could not queue pairing approval.");
            try
            {
                var handler = PairingRequested;
                if (handler is null) throw new InvalidOperationException("No desktop approval handler is available.");
                handler(this, new PendingPairingEventArgs(requestId, deviceId, SafeName(hello.Name), SafeName(hello.Model), publicKeyFingerprint));
                using var approvalTimeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                approvalTimeout.CancelAfter(TimeSpan.FromSeconds(60));
                if (!await approval.Task.WaitAsync(approvalTimeout.Token))
                {
                    await RejectAsync(tls, "pairing_declined", "The desktop user declined this pairing request.", shutdown);
                    throw new AuthenticationException("Pairing was declined on the desktop.");
                }
            }
            finally { _approvals.TryRemove(requestId, out _); }
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _invitation, null, currentInvitation), currentInvitation))
            {
                await RejectAsync(tls, "invitation_used", "This QR invitation was already used. Create a new one.", shutdown);
                throw new AuthenticationException("The one-time pairing invitation was already consumed.");
            }
        }

        var remote = client.Client.RemoteEndPoint as IPEndPoint;
        var transport = remote is not null && IPAddress.IsLoopback(remote.Address) ? ConnectionKind.Usb : ConnectionKind.Wifi;
        using var sessionLifetime = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        sessionLifetime.CancelAfter(SessionLifetime);
        if (!_connections.TryRegister(deviceId, transport, sessionLifetime, out var refusal))
        {
            await RejectAsync(tls, "session_conflict", refusal ?? "A preferred transport is already active.", shutdown);
            throw new AuthenticationException(refusal ?? "A preferred transport is already connected.");
        }
        var device = new DeviceInfo(deviceId, SafeName(hello.Name), SafeName(hello.Model), SafeName(hello.DeviceType, "Android phone"),
            transport, "Connected", remote?.Address.ToString(), null, null, true, false, DateTimeOffset.UtcNow, hello.PublicKey);
        long historyId = 0;
        var completed = false;
        try
        {
            await _devices.SaveTrustedDeviceAsync(device, hello.PublicKey!, TrustPeriod, shutdown);
            historyId = await _devices.RecordConnectionStartAsync(deviceId, transport, shutdown);
            await WriteMessageAsync(tls, new PairingMessage("pairingAccepted", DesktopId: _settings.Current.DesktopId,
                Connection: transport.ToString(), ExpiresAtUtc: DateTimeOffset.UtcNow.Add(SessionLifetime), AutoConnect: existing?.AutoConnect ?? false), shutdown);
            SessionChanged?.Invoke(this, new PairingSessionEventArgs(device, true));
            completed = true;
            await RunSessionAsync(tls, sessionLifetime.Token);
        }
        finally
        {
            _connections.Remove(deviceId, sessionLifetime);
            if (historyId != 0) await _devices.RecordConnectionEndAsync(historyId, completed ? null : "Session ended unexpectedly", CancellationToken.None);
            if (completed) SessionChanged?.Invoke(this, new PairingSessionEventArgs(device with { Status = "Trusted" }, false));
        }
    }

    private static async Task RunSessionAsync(SslStream tls, CancellationToken ct)
    {
        var expires = DateTimeOffset.UtcNow.Add(SessionLifetime);
        while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < expires)
        {
            using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
            heartbeat.CancelAfter(HeartbeatTimeout);
            var message = await ReadMessageAsync(tls, heartbeat.Token);
            if (message.Type == "heartbeat")
                await WriteMessageAsync(tls, new PairingMessage("heartbeatAck", SentAtUtc: DateTimeOffset.UtcNow), ct);
            else if (message.Type == "status")
                await WriteMessageAsync(tls, new PairingMessage("statusAck", Connection: "Connected", SentAtUtc: DateTimeOffset.UtcNow), ct);
            else if (message.Type == "disconnect")
            {
                await WriteMessageAsync(tls, new PairingMessage("disconnected", SentAtUtc: DateTimeOffset.UtcNow), ct);
                break;
            }
            else await WriteMessageAsync(tls, new PairingMessage("error", Code: "unsupported_message", Message: "This Phase 2 session only supports heartbeat, status, and disconnect."), ct);
        }
    }

    private static async Task<PairingMessage> ReadMessageAsync(Stream stream, CancellationToken ct)
    {
        var prefix = new byte[4]; await ReadExactlyAsync(stream, prefix, ct);
        var length = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(prefix));
        if (length is < 2 or > 65536) throw new InvalidDataException("GREED protocol frame is outside the allowed size.");
        var bytes = new byte[length]; await ReadExactlyAsync(stream, bytes, ct);
        return JsonSerializer.Deserialize<PairingMessage>(bytes, Json) ?? throw new InvalidDataException("GREED protocol message was empty.");
    }

    private static async Task WriteMessageAsync(Stream stream, PairingMessage message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        if (bytes.Length > 65536) throw new InvalidDataException("GREED protocol message exceeds the frame limit.");
        var prefix = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(bytes.Length));
        await stream.WriteAsync(prefix, ct); await stream.WriteAsync(bytes, ct); await stream.FlushAsync(ct);
    }

    private static async Task RejectAsync(Stream stream, string code, string message, CancellationToken ct)
    {
        try { await WriteMessageAsync(stream, new PairingMessage("error", Code: code, Message: message), ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException) { }
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[read..], ct);
            if (count == 0) throw new EndOfStreamException("The GREED peer closed the connection.");
            read += count;
        }
    }

    private static byte[] SignatureBody(string nonce, string id, string? name, string? model) =>
        Encoding.UTF8.GetBytes($"GREED-PAIR-V1\n{nonce}\n{id}\n{SafeName(name)}\n{SafeName(model)}");

    private static bool FixedTimeBase64Equals(string expected, string supplied)
    {
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(expected), Convert.FromBase64String(supplied)); }
        catch (FormatException) { return false; }
    }

    private static string SafeName(string? value, string fallback = "Android device") =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim()[..Math.Min(value.Trim().Length, 128)];

    private static string[] GetLocalAddresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => { try { return n.GetIPProperties().UnicastAddresses; } catch (NetworkInformationException) { return []; } })
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
            .Select(a => a.Address.ToString()).Distinct(StringComparer.Ordinal).ToArray();
    }
}

public sealed class PairingSessionEventArgs(DeviceInfo device, bool connected) : EventArgs
{
    public DeviceInfo Device { get; } = device;
    public bool Connected { get; } = connected;
}
