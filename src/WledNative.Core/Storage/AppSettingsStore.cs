using System.Text.Json;
using System.Text.Json.Serialization;

namespace WledNative.Core.Storage;

public sealed class SavedDevice
{
    public string Host { get; set; } = "";
    public string? Name { get; set; }
    /// <summary>MAC address, used to recognise a device whose IP changed.</summary>
    public string? Mac { get; set; }
}

public sealed class AppSettings
{
    public List<SavedDevice> Devices { get; set; } = [];
    public string? SelectedHost { get; set; }
    public bool AutoDiscover { get; set; } = true;
    public bool LivePreview { get; set; } = true;
    /// <summary>"Default", "Light" or "Dark".</summary>
    public string Theme { get; set; } = "Default";
    /// <summary>Optional override of where the app looks for updates (GitHub repo URL, https feed or folder).</summary>
    public string? UpdateUrl { get; set; }
}

/// <summary>Persists app settings as JSON in the per-user application data folder.</summary>
public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public AppSettingsStore(string? directory = null)
    {
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WledNative");
        FilePath = Path.Combine(directory, "settings.json");
    }

    public string FilePath { get; }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
