using System.IO;
using System.Text.Json;

namespace GREED.Desktop.Services;

public sealed class SettingsService(AppPaths paths)
{
    private readonly string _file = Path.Combine(paths.DataDirectory, "settings.json");
    public AppSettings Current { get; private set; } = new();

    public async Task LoadAsync()
    {
        try
        {
            if (File.Exists(_file))
                Current = JsonSerializer.Deserialize<AppSettings>(await File.ReadAllTextAsync(_file)) ?? new();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Could not load settings; defaults are active"); }
    }

    public async Task SaveAsync()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            await File.WriteAllTextAsync(_file, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Serilog.Log.Error(ex, "Could not save settings"); throw; }
    }
}

public sealed class AppSettings
{
    public string DesktopId { get; set; } = Guid.NewGuid().ToString("D");
    public string Theme { get; set; } = "Dark";
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 820;
    public bool AutoDiscovery { get; set; } = true;
    public string DownloadFolder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
