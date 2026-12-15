using System.ComponentModel;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GREED.Desktop.Models;
using GREED.Desktop.Protocol;
using GREED.Desktop.Services;
using QRCoder;

namespace GREED.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly SettingsService _settings;
    private readonly DeviceRepository _devices;
    private readonly AdbDiscoveryService _adb;
    private readonly WifiDiscoveryService _wifi;
    private readonly BluetoothDiscoveryService _bluetooth;
    private readonly SecurePairingService _pairing;
    private readonly ConnectionManager _connectionManager;
    private readonly List<DeviceInfo> _discovered = [];
    private StackPanel? _deviceResults;
    private Window? _inviteWindow;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _wifiScanning;
    private bool _loaded;
    private string _page = "Dashboard";

    private static readonly string[] Pages = ["Dashboard", "Connect Device", "Phone to PC", "PC to Phone", "Screen Mirroring", "Webcam", "Microphone", "File Transfer", "My Devices", "Connection History", "Settings", "About GREED"];

    public MainWindow(SettingsService settings, DeviceRepository devices, AdbDiscoveryService adb, WifiDiscoveryService wifi,
        BluetoothDiscoveryService bluetooth, SecurePairingService pairing, ConnectionManager connectionManager)
    {
        InitializeComponent();
        _settings = settings; _devices = devices; _adb = adb; _wifi = wifi; _bluetooth = bluetooth;
        _pairing = pairing; _connectionManager = connectionManager;
        BuildNavigation();
        _refreshTimer.Tick += async (_, _) => { if (_loaded && _settings.Current.AutoDiscovery) await ScanWifiAsync(false); };
        NetworkChange.NetworkAddressChanged += NetworkAddressChanged;
        _pairing.PairingRequested += PairingRequested;
        _pairing.SessionChanged += SessionChanged;
        _connectionManager.ConnectionsChanged += ConnectionsChanged;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _settings.LoadAsync();
            await _devices.InitializeAsync();
            await _pairing.StartAsync();
            Width = Math.Clamp(_settings.Current.WindowWidth, MinWidth, 2200);
            Height = Math.Clamp(_settings.Current.WindowHeight, MinHeight, 1400);
            _loaded = true;
            ShowPage("Dashboard");
            _refreshTimer.Start();
            if (_settings.Current.AutoDiscovery) _ = ScanWifiAsync(false);
            StatusText.Text = $"Secure pairing ready · port {SecurePairingService.Port}";
        }
        catch (Exception ex) { ShowError("GREED could not initialize its local data store.", ex); }
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        _loaded = false; _refreshTimer.Stop(); NetworkChange.NetworkAddressChanged -= NetworkAddressChanged;
        _pairing.PairingRequested -= PairingRequested; _pairing.SessionChanged -= SessionChanged;
        _connectionManager.ConnectionsChanged -= ConnectionsChanged;
        _settings.Current.WindowWidth = Width;
        _settings.Current.WindowHeight = Height;
        try { await _settings.SaveAsync(); } catch (Exception ex) { Serilog.Log.Error(ex, "Settings save on exit failed"); }
    }

    private void BuildNavigation()
    {
        foreach (var page in Pages)
        {
            var button = new Button { Content = page, Tag = page, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(190, 193, 201)), Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(13, 11, 8, 11) };
            button.Click += (_, _) => ShowPage(page);
            Navigation.Children.Add(button);
        }
    }

    private void ShowPage(string page)
    {
        _page = page;
        PageTitle.Text = page;
        PageContent.Children.Clear();
        switch (page)
        {
            case "Dashboard": BuildDashboard(); break;
            case "Connect Device": BuildConnectPage(); break;
            case "My Devices": BuildDevicesPage(); break;
            case "Connection History": _ = BuildHistoryPageAsync(); break;
            case "Settings": BuildSettingsPage(); break;
            case "About GREED": AddInfo("GREED Desktop\nConnect Everything. Control Everywhere.", ".NET 10 · Windows 10 and 11\nPhase 1 foundation"); break;
            default: AddInfo($"{page} requires the GREED Mobile companion or a later development phase.", "Module not available yet"); break;
        }
        foreach (Button b in Navigation.Children) b.Background = Equals(b.Tag, page) ? new SolidColorBrush(Color.FromRgb(48, 43, 73)) : Brushes.Transparent;
    }

    private void BuildDashboard()
    {
        var active = _connectionManager.ActiveConnections;
        var connected = active.Count;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(MetricCard("Active connections", connected.ToString(), connected == 0 ? "No device is currently connected." : "Authenticated sessions only."));
        row.Children.Add(MetricCard("Discovered devices", _discovered.Count.ToString(), "Only devices found through system discovery."));
        row.Children.Add(MetricCard("Connection", connected == 0 ? "Offline" : string.Join(", ", active.Values.Distinct()), "Wi-Fi is preferred, then USB, then Bluetooth."));
        PageContent.Children.Add(row);
        var hero = Card(); hero.Margin = new Thickness(0, 18, 0, 16);
        hero.Children.Add(Text("Your devices, connected.", 24, true));
        hero.Children.Add(Text("Discover Android devices on your local network, by USB, or from Windows Bluetooth pairing.", 14, false, "#A0A4AE"));
        var connect = new Button { Content = "Connect a device", Width = 155, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
        connect.Click += (_, _) => ShowPage("Connect Device"); hero.Children.Add(connect); PageContent.Children.Add(hero);
        PageContent.Children.Add(Text("Quick actions", 18, true));
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var name in new[] { "Connect Phone", "Remote Desktop", "Screen Mirroring", "Start Webcam", "Start Microphone", "File Transfer" })
        {
            var target = name == "Connect Phone" ? "Connect Device" : name switch { "Remote Desktop" => "PC to Phone", "Screen Mirroring" => "Screen Mirroring", "Start Webcam" => "Webcam", "Start Microphone" => "Microphone", _ => "File Transfer" };
            var b = new Button { Content = name, Background = new SolidColorBrush(Color.FromRgb(34, 37, 44)), Margin = new Thickness(0, 4, 9, 4), Padding = new Thickness(16, 13, 16, 13) };
            b.Click += (_, _) => ShowPage(target); actions.Children.Add(b);
        }
        PageContent.Children.Add(actions);
        if (_discovered.Count == 0) AddInfo("No devices discovered yet. Connect a phone to this network or by USB, then scan.", "Ready when you are");
        else { PageContent.Children.Add(Text("Recently discovered", 18, true)); AddDeviceList(_discovered); }
        StatusText.Text = connected == 0 ? "No active connection" : $"{connected} active connection(s)";
    }

    private void BuildConnectPage()
    {
        var intro = Card(); intro.Children.Add(Text("Discover and pair Android devices", 20, true));
        intro.Children.Add(Text("Local network discovery works without internet. Discovery never grants trust; every new device must complete the signed TLS pairing flow and receive explicit approval here.", 13, false, "#A0A4AE")); PageContent.Children.Add(intro);
        var cards = new WrapPanel { Margin = new Thickness(0, 10, 0, 12) };
        var wifi = Card(); wifi.Width = 300; wifi.Margin = new Thickness(0, 8, 12, 0);
        wifi.Children.Add(Text("WI-FI / HOTSPOT", 16, true)); wifi.Children.Add(Text("Broadcast + multicast discovery on active local IPv4 networks.", 12, false, "#A0A4AE"));
        wifi.Children.Add(ActionButton("Scan network", async () => await ScanWifiAsync(true)));
        var manual = new TextBox { Name = "ManualIp", Text = "", ToolTip = "Android device IPv4 address", Height = 34, Margin = new Thickness(0, 10, 0, 2), Padding = new Thickness(9, 7, 9, 7), Background = new SolidColorBrush(Color.FromRgb(25, 27, 32)), Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(58, 60, 68)) };
        wifi.Children.Add(Text("Manual IP discovery", 12, true)); wifi.Children.Add(manual);
        wifi.Children.Add(ActionButton("Search this IP", async () => await ScanManualIpAsync(manual.Text)));
        wifi.Children.Add(ActionButton("Show QR pairing invitation", async () => await ShowInvitationAsync(null), true));
        cards.Children.Add(wifi);

        var usb = Card(); usb.Width = 300; usb.Margin = new Thickness(0, 8, 12, 0);
        usb.Children.Add(Text("USB", 16, true)); usb.Children.Add(Text("ADB detection, authorization status, reverse tunnel and GREED Mobile launch.", 12, false, "#A0A4AE"));
        usb.Children.Add(Text("ADB: checking…", 11, false, "#A0A4AE"));
        usb.Children.Add(ActionButton("Detect USB devices", async () => await ScanUsbAsync()));
        usb.Children.Add(ActionButton("Connect selected USB device", async () => await ConnectUsbAsync()));
        usb.Children.Add(Text("Enable Developer options → USB debugging, unlock the phone, then accept Android’s authorization prompt.", 10, false, "#A0A4AE"));
        cards.Children.Add(usb);

        var bt = Card(); bt.Width = 300; bt.Margin = new Thickness(0, 8, 12, 0);
        bt.Children.Add(Text("BLUETOOTH", 16, true)); bt.Children.Add(Text("Find Windows paired and recently available Bluetooth devices. Pairing is handled by Windows.", 12, false, "#A0A4AE"));
        bt.Children.Add(ActionButton("Search Bluetooth devices", async () => await ScanBluetoothAsync()));
        bt.Children.Add(Text("Bluetooth control requires the companion’s GREED RFCOMM endpoint. No high-bandwidth streams use Bluetooth.", 10, false, "#A0A4AE"));
        cards.Children.Add(bt);
        PageContent.Children.Add(cards);
        var results = Card(); results.Children.Add(Text("Discovered devices", 18, true));
        _deviceResults = new StackPanel(); results.Children.Add(_deviceResults); PageContent.Children.Add(results);
        RenderDiscoveredDevices();
        _ = UpdateAdbStatusAsync(usb);
    }

    private async Task ScanWifiAsync(bool report)
    {
        if (_wifiScanning || !_loaded) return;
        _wifiScanning = true;
        RenderIfVisible();
        try
        {
            var found = await _wifi.ScanAsync(); Merge(found, ConnectionKind.Wifi); RenderIfVisible();
            if (report) ShowToast(found.Count == 0 ? "No GREED discovery responses arrived. Start GREED Mobile on the same network." : $"Found {found.Count} Wi-Fi device(s).");
        }
        catch (Exception ex) { if (report) ShowError("Wi-Fi discovery failed.", ex); else Serilog.Log.Warning(ex, "Automatic Wi-Fi scan could not run"); }
        finally { _wifiScanning = false; if (_page == "Connect Device") RenderDiscoveredDevices(); }
    }
    private async Task ScanUsbAsync()
    {
        try { var found = await _adb.ScanAsync(); Merge(found, ConnectionKind.Usb); RenderIfVisible(); ShowToast(found.Count == 0 ? "No USB devices found. Unauthorized devices appear with an authorization status." : $"Found {found.Count} USB device(s)."); }
        catch (Exception ex) { ShowError("USB device scan failed.", ex); }
    }
    private async Task ScanBluetoothAsync()
    {
        try { var found = await _bluetooth.ScanPairedAsync(true); Merge(found, ConnectionKind.Bluetooth); RenderIfVisible(); ShowToast($"Found {found.Count} Bluetooth device(s)."); }
        catch (Exception ex) { ShowError("Bluetooth discovery failed.", ex); }
    }

    private async Task ScanManualIpAsync(string address)
    {
        try { var found = await _wifi.ScanAsync(TimeSpan.FromSeconds(3), address); Merge(found, ConnectionKind.Wifi); RenderIfVisible(); ShowToast(found.Count == 0 ? "No GREED response from that IP and discovery port." : $"Found {found.Count} device(s) at the requested address."); }
        catch (Exception ex) { ShowError("Manual IP discovery failed.", ex); }
    }

    private async Task UpdateAdbStatusAsync(StackPanel card)
    {
        var status = await _adb.GetStatusAsync();
        await Dispatcher.InvokeAsync(() =>
        {
            if (card.Children.OfType<TextBlock>().FirstOrDefault(x => x.Text.StartsWith("ADB:", StringComparison.Ordinal)) is { } label)
                label.Text = $"ADB: {status}";
        });
    }

    private async Task ConnectUsbAsync(string? serial = null)
    {
        var device = _discovered.FirstOrDefault(d => d.Connection == ConnectionKind.Usb && d.Status == "Available" && (serial is null || serial == d.Id));
        if (device is null) { ShowToast("Scan USB and select an authorized Android device first."); return; }
        try
        {
            var invitation = _pairing.CreateInvitation();
            await _adb.PrepareCompanionAsync(device.Id);
            ShowInvitation(invitation, $"Connect {device.Name} over USB");
        }
        catch (Exception ex) { ShowError("USB connection could not be prepared.", ex); }
    }

    private async Task ShowInvitationAsync(string? targetDeviceId)
    {
        try { ShowInvitation(_pairing.CreateInvitation(targetDeviceId), "Pair GREED Mobile"); }
        catch (Exception ex) { ShowError("Could not create a secure pairing invitation.", ex); }
        await Task.CompletedTask;
    }

    private void ShowInvitation(PairingInvitation invitation, string title)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(invitation, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        using var generator = new QRCodeGenerator();
        using var code = generator.CreateQrCode(json, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(code).GetGraphic(7);
        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
        using (var stream = new MemoryStream(png))
        {
            bitmap.BeginInit(); bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
        }
        var window = new Window { Title = title, Owner = this, Width = 410, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(25, 27, 32)), Foreground = Brushes.White, ResizeMode = ResizeMode.NoResize };
        _inviteWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_inviteWindow, window)) _inviteWindow = null; };
        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(Text("Scan with GREED Mobile", 20, true));
        content.Children.Add(Text("The short-lived QR code pins this desktop’s TLS certificate and authorizes only the device shown on the Connect page. Approve the request on this PC when it arrives.", 12, false, "#A0A4AE"));
        content.Children.Add(new Image { Source = bitmap, Width = 260, Height = 260, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 10) });
        content.Children.Add(Text($"Desktop: {string.Join(", ", invitation.Addresses)}:{invitation.Port}", 11, false, "#A0A4AE"));
        content.Children.Add(Text($"Expires: {invitation.ExpiresAtUtc.LocalDateTime:t} (3 minutes)", 11, false, "#A0A4AE"));
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Width = 90 };
        close.Click += (_, _) => window.Close(); content.Children.Add(close); window.Content = content; window.ShowDialog();
    }

    private void Merge(IEnumerable<DeviceInfo> devices, ConnectionKind transport)
    {
        var incoming = devices.ToList();
        var ids = incoming.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var active = _connectionManager.ActiveConnections;
        _discovered.RemoveAll(d => d.Connection == transport && !ids.Contains(d.Id) && !active.ContainsKey(d.Id));
        foreach (var d in incoming)
        {
            var index = _discovered.FindIndex(x => x.Id == d.Id);
            var currentStatus = active.ContainsKey(d.Id) ? "Connected" : d.Status;
            var current = d with { Status = currentStatus };
            if (index < 0) _discovered.Add(current);
            else if (ConnectionManager.Priority(d.Connection) >= ConnectionManager.Priority(_discovered[index].Connection)) _discovered[index] = current;
        }
    }

    private void RenderIfVisible()
    {
        if (_page == "Connect Device") RenderDiscoveredDevices();
        else if (_page == "Dashboard") ShowPage("Dashboard");
    }

    private void RenderDiscoveredDevices()
    {
        if (_deviceResults is null) return;
        _deviceResults.Children.Clear();
        if (_discovered.Count == 0) { _deviceResults.Children.Add(Text(_wifiScanning ? "Searching local networks…" : "No devices discovered. Start GREED Mobile and scan again.", 12, false, "#A0A4AE")); return; }
        foreach (var device in _discovered.OrderBy(d => ConnectionManager.Priority(d.Connection)).ThenBy(d => d.Name))
        {
            var row = new DockPanel { Margin = new Thickness(0, 7, 0, 4) };
            var details = new StackPanel(); details.Children.Add(Text($"{device.Name}  ·  {device.Status}", 14, true));
            details.Children.Add(Text($"{device.Model} · {device.Connection} · {device.Address ?? "No IP"}", 11, false, "#A0A4AE"));
            row.Children.Add(details);
            var action = device.Connection switch
            {
                ConnectionKind.Wifi when _connectionManager.ActiveConnections.ContainsKey(device.Id) => ActionButton("Disconnect", async () => { _connectionManager.Disconnect(device.Id); await Task.Delay(150); RenderDiscoveredDevices(); }),
                ConnectionKind.Wifi => ActionButton("Pair / Connect", async () => await ShowInvitationAsync(device.Id)),
                ConnectionKind.Usb when device.Status == "Available" => ActionButton("Connect", async () => await ConnectUsbAsync(device.Id)),
                ConnectionKind.Usb => ActionButton("Authorization help", async () => ShowToast("Unlock Android and accept the USB debugging prompt.")),
                _ => ActionButton(device.Status == "Paired" ? "Paired in Windows" : "Pair in Windows", async () => await PairBluetoothAsync(device))
            };
            DockPanel.SetDock(action, Dock.Right); row.Children.Add(action);
            _deviceResults.Children.Add(row);
            var divider = new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(48, 51, 59)) }; _deviceResults.Children.Add(divider);
        }
    }

    private async Task PairBluetoothAsync(DeviceInfo device)
    {
        if (device.Status == "Paired") { ShowToast("Bluetooth is paired in Windows; GREED RFCOMM needs GREED Mobile support."); return; }
        try { var message = await _bluetooth.PairAsync(device.Id); await ScanBluetoothAsync(); ShowToast(message); }
        catch (Exception ex) { ShowError("Bluetooth pairing failed.", ex); }
    }

    private void BuildDevicesPage() => _ = LoadSavedDevicesAsync();
    private async Task LoadSavedDevicesAsync()
    {
        try
        {
            var saved = await _devices.GetDevicesAsync();
            if (_page != "My Devices") return;
            PageContent.Children.Clear(); PageContent.Children.Add(Text("Trusted and previously paired devices", 18, true));
            if (saved.Count == 0) { AddInfo("Devices appear after an unknown device completes signed TLS pairing and is approved here.", "No saved devices"); return; }
            foreach (var device in saved)
            {
                var card = Card(); card.Margin = new Thickness(0, 8, 0, 3);
                card.Children.Add(Text(device.Name, 15, true));
                card.Children.Add(Text($"{device.Model} · {device.Id}\n{device.Connection} · {device.Address ?? "No IP saved"}\nLast connected: {device.LastConnectedUtc?.ToLocalTime().ToString("g") ?? "Never"} · {(device.Trusted ? "Trusted" : "Authorization expired or revoked")}", 11, false, "#A0A4AE"));
                var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                if (_connectionManager.ActiveConnections.ContainsKey(device.Id))
                    actions.Children.Add(ActionButton("Disconnect", async () => { _connectionManager.Disconnect(device.Id); await Task.Delay(150); await LoadSavedDevicesAsync(); }));
                else actions.Children.Add(ActionButton("Pair / connect", async () => await ShowInvitationAsync(device.Id)));
                actions.Children.Add(ActionButton("Rename", async () => await RenameDeviceAsync(device)));
                actions.Children.Add(ActionButton("Revoke trust", async () => await RevokeDeviceTrustAsync(device)));
                var auto = new CheckBox { Content = "Auto-connect", IsChecked = device.AutoConnect, Foreground = Brushes.White, Margin = new Thickness(10, 7, 4, 3), VerticalAlignment = VerticalAlignment.Center };
                auto.Checked += async (_, _) => await SetAutoConnectAsync(device.Id, true);
                auto.Unchecked += async (_, _) => await SetAutoConnectAsync(device.Id, false);
                actions.Children.Add(auto);
                actions.Children.Add(ActionButton("Remove device", async () => await RemoveDeviceAsync(device)));
                card.Children.Add(actions); PageContent.Children.Add(card);
            }
        }
        catch (Exception ex) { ShowError("Could not load the device manager.", ex); }
    }

    private async Task BuildHistoryPageAsync()
    {
        try
        {
            var rows = await _devices.GetConnectionHistoryAsync();
            if (_page != "Connection History") return;
            PageContent.Children.Clear(); PageContent.Children.Add(Text("Recent sessions", 18, true));
            if (rows.Count == 0) { AddInfo("An entry is added after a secure session is authenticated.", "No connection history"); return; }
            foreach (var row in rows)
                AddInfo($"{row.DeviceName} · {row.Connection} · {row.ConnectedUtc.ToLocalTime():g}",
                    row.DisconnectedUtc is null ? "Session active" : $"Ended {row.DisconnectedUtc.Value.ToLocalTime():g}{(string.IsNullOrWhiteSpace(row.Error) ? "" : " · " + row.Error)}");
        }
        catch (Exception ex) { ShowError("Could not load connection history.", ex); }
    }

    private async Task RenameDeviceAsync(DeviceInfo device)
    {
        var name = PromptForText("Rename device", "Device name", device.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try { await _devices.RenameDeviceAsync(device.Id, name.Trim()); await LoadSavedDevicesAsync(); }
        catch (Exception ex) { ShowError("Device name could not be saved.", ex); }
    }
    private async Task SetAutoConnectAsync(string id, bool enabled)
    {
        try { await _devices.SetAutoConnectAsync(id, enabled); }
        catch (Exception ex) { ShowError("Auto-connect preference could not be saved.", ex); }
    }
    private async Task RevokeDeviceTrustAsync(DeviceInfo device)
    {
        if (MessageBox.Show(this, $"Revoke GREED Mobile authorization for {device.Name}? It must be approved again before reconnecting.", "Revoke trusted device", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _connectionManager.Disconnect(device.Id);
        try { await _devices.RevokeTrustAsync(device.Id); await LoadSavedDevicesAsync(); }
        catch (Exception ex) { ShowError("Device authorization could not be revoked.", ex); }
    }
    private async Task RemoveDeviceAsync(DeviceInfo device)
    {
        if (MessageBox.Show(this, $"Remove {device.Name} and its local connection history? This also removes its saved authorization.", "Remove device", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _connectionManager.Disconnect(device.Id);
        try { await _devices.RemoveDeviceAsync(device.Id); await LoadSavedDevicesAsync(); }
        catch (Exception ex) { ShowError("Device could not be removed.", ex); }
    }

    private string? PromptForText(string title, string label, string current)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 380, Height = 190, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(25, 27, 32)), Foreground = Brushes.White, ResizeMode = ResizeMode.NoResize };
        var panel = new StackPanel { Margin = new Thickness(18) }; panel.Children.Add(Text(label, 13, true));
        var input = new TextBox { Text = current, Margin = new Thickness(0, 6, 0, 12), Padding = new Thickness(8), Background = new SolidColorBrush(Color.FromRgb(34, 37, 44)), Foreground = Brushes.White };
        panel.Children.Add(input); var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = "Save", Width = 80, IsDefault = true, Margin = new Thickness(6, 0, 0, 0) }; save.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true, Background = new SolidColorBrush(Color.FromRgb(48, 51, 59)) };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons); dialog.Content = panel;
        return dialog.ShowDialog() == true ? input.Text : null;
    }

    private void BuildSettingsPage()
    {
        var c = Card(); c.Children.Add(Text("General", 18, true));
        var auto = new CheckBox { Content = "Automatically scan Wi-Fi for GREED devices at startup", IsChecked = _settings.Current.AutoDiscovery, Foreground = Brushes.White, Margin = new Thickness(0, 14, 0, 12) };
        c.Children.Add(auto);
        var theme = new ComboBox { Width = 180, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Dark" }, SelectedIndex = 0, Margin = new Thickness(0, 3, 0, 12) };
        c.Children.Add(Text("Theme", 13, false, "#A0A4AE")); c.Children.Add(theme);
        var save = new Button { Content = "Save settings", HorizontalAlignment = HorizontalAlignment.Left };
        save.Click += async (_, _) => { _settings.Current.AutoDiscovery = auto.IsChecked == true; if (_settings.Current.AutoDiscovery) _refreshTimer.Start(); else _refreshTimer.Stop(); try { await _settings.SaveAsync(); ShowToast("Settings saved."); } catch (Exception ex) { ShowError("Settings could not be saved.", ex); } };
        c.Children.Add(save); PageContent.Children.Add(c);
        AddInfo("Connection, streaming, and security preferences will be added with their corresponding modules.", "Phase 1 settings");
    }

    private void AddDeviceList(IEnumerable<DeviceInfo> devices, StackPanel? target = null)
    {
        target ??= PageContent;
        var list = devices.ToList();
        if (list.Count == 0) { var empty = Card(); empty.Margin = new Thickness(0, 8, 0, 0); empty.Children.Add(Text("No devices discovered", 15, true)); empty.Children.Add(Text("Run a scan to check your network, USB connections, or paired Bluetooth devices.", 12, false, "#A0A4AE")); target.Children.Add(empty); return; }
        foreach (var d in list)
        {
            var card = Card(); card.Margin = new Thickness(0, 8, 0, 0);
            var line = new DockPanel(); var detail = Text($"{d.Name}  ·  {d.Status}", 15, true); line.Children.Add(detail);
            var kind = Text($"{d.Connection}   {d.Address}", 12, false, "#A0A4AE"); DockPanel.SetDock(kind, Dock.Right); line.Children.Add(kind); card.Children.Add(line);
            card.Children.Add(Text($"{d.Model} · {d.DeviceType}{(string.IsNullOrWhiteSpace(d.Details) ? "" : " · " + d.Details)}", 12, false, "#A0A4AE")); target.Children.Add(card);
        }
    }

    private StackPanel MetricCard(string title, string value, string description)
    {
        var c = Card(); c.Width = 230; c.Margin = new Thickness(0, 0, 12, 0); c.Children.Add(Text(title, 12, false, "#A0A4AE")); c.Children.Add(Text(value, 26, true)); c.Children.Add(Text(description, 11, false, "#A0A4AE")); return c;
    }
    private StackPanel Card() => new() { Background = new SolidColorBrush(Color.FromRgb(34, 37, 44)), Margin = new Thickness(0, 0, 0, 8) };
    private TextBlock Text(string value, double size, bool bold, string? color = null) => new() { Text = value, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = color is null ? Brushes.White : (Brush)new BrushConverter().ConvertFromString(color)!, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
    private void AddInfo(string title, string description)
    {
        var card = Card(); card.Margin = new Thickness(0, 9, 0, 0); card.Children.Add(Text(title, 17, true)); card.Children.Add(Text(description, 13, false, "#A0A4AE")); PageContent.Children.Add(card);
    }
    private void ShowToast(string message) { StatusText.Text = message; StatusDot.Fill = new SolidColorBrush(Color.FromRgb(118, 87, 255)); }
    private void ShowError(string message, Exception ex)
    {
        Serilog.Log.Error(ex, "{Message}", message);
        MessageBox.Show(this, $"{message}\n\n{ex.Message}", "GREED", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private Button ActionButton(string label, Func<Task> action, bool secondary = false)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left,
            Background = secondary ? new SolidColorBrush(Color.FromRgb(48, 51, 59)) : new SolidColorBrush(Color.FromRgb(118, 87, 255)),
            Margin = new Thickness(0, 7, 8, 0), Padding = new Thickness(12, 8, 12, 8) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { ShowError($"{label} failed.", ex); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private void NetworkAddressChanged(object? sender, EventArgs e)
    {
        if (!_loaded) return;
        Dispatcher.BeginInvoke(new Action(() => { if (_loaded && _settings.Current.AutoDiscovery) _ = ScanWifiAsync(false); }));
    }

    private void PairingRequested(object? sender, PendingPairingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _inviteWindow?.Close();
            var decision = MessageBox.Show(this,
                $"Approve this new GREED Mobile device?\n\nName: {e.Name}\nModel: {e.Model}\nDevice ID: {e.DeviceId}\nIdentity fingerprint: {e.PublicKeyFingerprint}\n\nThe device will be trusted for 90 days and can reconnect without another QR scan.",
                "Approve secure device pairing", MessageBoxButton.YesNo, MessageBoxImage.Question);
            _pairing.ResolvePairing(e.RequestId, decision == MessageBoxResult.Yes);
        }));
    }

    private void SessionChanged(object? sender, PairingSessionEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var index = _discovered.FindIndex(d => d.Id == e.Device.Id);
            if (e.Connected)
            {
                if (index >= 0) _discovered[index] = e.Device;
                else _discovered.Add(e.Device);
                ShowToast($"Secure {e.Device.Connection} session established with {e.Device.Name}.");
            }
            else
            {
                if (index >= 0) _discovered[index] = _discovered[index] with { Status = "Trusted" };
                ShowToast($"Disconnected from {e.Device.Name}.");
            }
            if (_page == "Connect Device") RenderDiscoveredDevices();
            if (_page == "My Devices") _ = LoadSavedDevicesAsync();
            if (_page == "Dashboard") ShowPage("Dashboard");
        }));
    }

    private void ConnectionsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var active = _connectionManager.ActiveConnections;
            StatusText.Text = active.Count == 0 ? "No active connection" : string.Join(" · ", active.Values.Distinct().Select(x => $"{x} active"));
            StatusDot.Fill = new SolidColorBrush(active.Count == 0 ? Color.FromRgb(160, 164, 174) : Color.FromRgb(34, 197, 94));
        }));
    }
}
