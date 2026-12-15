using System.IO;
using System.Windows;
using GREED.Desktop.Services;
using GREED.Desktop.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace GREED.Desktop;

public partial class App : Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GREED");
        Directory.CreateDirectory(data);
        Log.Logger = new LoggerConfiguration().MinimumLevel.Information()
            .WriteTo.File(Path.Combine(data, "logs", "greed-.log"), rollingInterval: RollingInterval.Day)
            .CreateLogger();

        _host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices(services =>
            {
                services.AddSingleton(new AppPaths(data));
                services.AddSingleton<SettingsService>();
                services.AddSingleton<DeviceRepository>();
                services.AddSingleton<AdbDiscoveryService>();
                services.AddSingleton<WifiDiscoveryService>();
                services.AddSingleton<BluetoothDiscoveryService>();
                services.AddSingleton<DesktopCertificateService>();
                services.AddSingleton<ConnectionManager>();
                services.AddSingleton<SecurePairingService>();
                services.AddSingleton<MainWindow>();
            }).Build();
        await _host.StartAsync();
        var window = _host.Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            if (_host is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
            else (_host as IDisposable)?.Dispose();
        }
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}

public sealed record AppPaths(string DataDirectory);
