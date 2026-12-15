using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GREED.Desktop.Models;

namespace GREED.Desktop.Services;

/// <summary>Broadcast/multicast GREED discovery that remains compatible with v1 multicast advertisers.</summary>
public sealed class WifiDiscoveryService
{
    public const int Port = 45871;
    public const string MulticastGroup = "239.255.45.71";
    private static readonly SemaphoreSlim ScanLock = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<DeviceInfo>> ScanAsync(TimeSpan? duration = null, string? manualAddress = null, CancellationToken cancellationToken = default)
    {
        await ScanLock.WaitAsync(cancellationToken);
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.EnableBroadcast = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            var multicast = IPAddress.Parse(MulticastGroup);
            udp.JoinMulticastGroup(multicast);
            var scanId = Guid.NewGuid().ToString("N");
            var request = JsonSerializer.SerializeToUtf8Bytes(new DiscoveryMessage(
                "greed.local", 1, "discover", scanId, Environment.MachineName, Port), Json);
            var endpoints = manualAddress is null ? GetBroadcastEndpoints().ToList() : [new IPEndPoint(ParseAddress(manualAddress), Port)];
            endpoints.Add(new IPEndPoint(multicast, Port));
            foreach (var endpoint in endpoints.DistinctBy(x => x.ToString()))
            {
                try { await udp.SendAsync(request, endpoint, cancellationToken); }
                catch (SocketException ex) { Serilog.Log.Debug(ex, "Discovery request to {Endpoint} was not sent", endpoint); }
            }

            var found = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            using var scan = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            scan.CancelAfter(duration ?? TimeSpan.FromSeconds(4));
            try
            {
                while (!scan.IsCancellationRequested)
                {
                    var packet = await udp.ReceiveAsync(scan.Token);
                    if (packet.Buffer.Length is 0 or > 1400) continue;
                    DiscoveryMessage? payload;
                    try { payload = JsonSerializer.Deserialize<DiscoveryMessage>(packet.Buffer, Json); }
                    catch (JsonException) { continue; }
                    if (payload is null || payload.Protocol != "greed.local" || payload.Version != 1 ||
                        payload.MessageType is not (null or "device" or "advertisement" or "response") ||
                        string.IsNullOrWhiteSpace(payload.DeviceId) || payload.DeviceId.Length > 128 || payload.DeviceId == scanId) continue;
                    var id = payload.DeviceId.Trim();
                    found[id] = new(id, Safe(payload.Name, "GREED device"), Safe(payload.Model, "Unknown model"),
                        Safe(payload.DeviceType, "Android phone"), ConnectionKind.Wifi, "Discovered",
                        packet.RemoteEndPoint.Address.ToString(), payload.ServicePort is > 0 and <= 65535 ? "Pairing required." : "Companion pairing endpoint was not advertised.",
                        payload.ServicePort is > 0 and <= 65535 ? payload.ServicePort : null);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            catch (SocketException ex) when (!cancellationToken.IsCancellationRequested)
            { Serilog.Log.Warning(ex, "Wi-Fi discovery receive failed"); throw new InvalidOperationException("Network discovery was interrupted. Check local network permissions and firewall settings.", ex); }
            finally { try { udp.DropMulticastGroup(multicast); } catch (SocketException) { } }
            return found.Values.ToArray();
        }
        catch (SocketException ex)
        {
            Serilog.Log.Warning(ex, "Wi-Fi discovery socket could not bind");
            throw new InvalidOperationException("Could not listen for local network devices. Another GREED instance may be scanning, or Windows Firewall may be blocking discovery.", ex);
        }
        finally { ScanLock.Release(); }
    }

    private static IPAddress ParseAddress(string value)
    {
        if (!IPAddress.TryParse(value.Trim(), out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("Enter a valid IPv4 address for manual device discovery.", nameof(value));
        return address;
    }

    private static IEnumerable<IPEndPoint> GetBroadcastEndpoints()
    {
        var endpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
        {
            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); } catch (NetworkInformationException) { continue; }
            foreach (var unicast in props.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask is not null))
            {
                var address = unicast.Address.GetAddressBytes(); var mask = unicast.IPv4Mask!.GetAddressBytes();
                var broadcast = new IPAddress(address.Zip(mask, (a, m) => (byte)(a | ~m)).ToArray());
                var endpoint = new IPEndPoint(broadcast, Port);
                if (endpoints.Add(endpoint.ToString())) yield return endpoint;
            }
        }
        var global = new IPEndPoint(IPAddress.Broadcast, Port);
        if (endpoints.Add(global.ToString())) yield return global;
    }

    private static string Safe(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim()[..Math.Min(value.Trim().Length, 128)];
    private sealed record DiscoveryMessage(string Protocol, int Version, string? MessageType = null, string? DeviceId = null,
        string? Name = null, int? ReplyPort = null, string? Model = null, string? DeviceType = null, int? ServicePort = null);
}
