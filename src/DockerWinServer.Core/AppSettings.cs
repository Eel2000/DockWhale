using System.Text.Json;

namespace DockerWinServer.Core;

public enum EngineChoice
{
    None,
    /// <summary>User chose to use a Docker engine that was already on the machine.</summary>
    Existing,
    /// <summary>The app installed the engine for the user.</summary>
    Installed,
    /// <summary>User dismissed the wizard (for example to connect to a remote endpoint).</summary>
    Skipped,
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public bool SetupCompleted { get; set; }
    public EngineChoice EngineChoice { get; set; }
    public string? Endpoint { get; set; }

    /// <summary>"system" (match Windows), "light" or "dark".</summary>
    public string Theme { get; set; } = "system";

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DockerWinServer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* corrupt or unreadable settings: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch { /* settings are a convenience; never crash on save */ }
    }
}
