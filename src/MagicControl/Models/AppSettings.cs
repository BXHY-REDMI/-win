namespace MagicControl.Models;

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool EnableGestureActions { get; set; } = false;
    public bool EnableSwipeNavigation { get; set; } = true;
    public bool InvertSwipeNavigation { get; set; }
    public bool EnableDesktopSwipeActions { get; set; } = true;
    public int GestureSensitivity { get; set; } = 5;
    public bool EnableSingleFingerTapClick { get; set; }
    public bool EnableTwoFingerTapRightClick { get; set; }
    public bool EnableThreeFingerTapMiddleClick { get; set; }
    public bool EnableA1644AppleModifierMap { get; set; }

    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MagicControl");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsPath);
            return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            // Corrupt or inaccessible preferences must not prevent the app from starting.
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(SettingsDirectory);
        var tempPath = SettingsPath + ".tmp";
        var json = System.Text.Json.JsonSerializer.Serialize(
            this,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsPath, overwrite: true);
    }
}
