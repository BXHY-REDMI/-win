using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace MagicControl.Services;

/// <summary>
/// Optional Windows-wide Apple modifier layout. Windows Scancode Map is machine-wide,
/// so this is explicitly not presented as a per-keyboard remapper.
/// </summary>
public static class AppleKeyboardLayoutService
{
    private const string RegistryPath = @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";
    private const string ValueName = "Scancode Map";
    private static string BackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MagicControl", "scancode-map-backup.json");

    public static bool IsAppleLayoutBackupAvailable => File.Exists(BackupPath);

    public static Process StartElevatedWorker(string command)
    {
        if (command is not ("--apply-apple-keymap" or "--restore-apple-keymap"))
            throw new ArgumentOutOfRangeException(nameof(command));

        var executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("Unable to locate the application executable.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        start.ArgumentList.Add(command);
        return Process.Start(start)
            ?? throw new InvalidOperationException("The elevated worker process could not be started.");
    }

    public static int RunElevatedWorker(string command)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryPath, writable: true)
                ?? throw new InvalidOperationException("Windows keyboard layout registry key is unavailable.");

            if (command == "--apply-apple-keymap")
            {
                if (!File.Exists(BackupPath))
                {
                    var valueExists = key.GetValueNames().Contains(ValueName, StringComparer.OrdinalIgnoreCase);
                    if (valueExists && key.GetValueKind(ValueName) != RegistryValueKind.Binary)
                        throw new InvalidOperationException("An existing Scancode Map uses an unsupported registry type; no change was made.");

                    var existing = valueExists
                        ? key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as byte[]
                        : null;
                    var backup = new BackupState(valueExists, existing is null ? null : Convert.ToBase64String(existing));
                    Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
                    var temp = BackupPath + ".tmp";
                    File.WriteAllText(temp, JsonSerializer.Serialize(backup));
                    File.Move(temp, BackupPath, overwrite: true);
                }

                key.SetValue(ValueName, CreateAppleModifierMap(), RegistryValueKind.Binary);
                return 0;
            }

            if (command == "--restore-apple-keymap")
            {
                if (!File.Exists(BackupPath))
                    throw new InvalidOperationException("No saved keyboard mapping backup exists.");

                var backup = JsonSerializer.Deserialize<BackupState>(File.ReadAllText(BackupPath))
                    ?? throw new InvalidDataException("Keyboard mapping backup is invalid.");

                if (backup.HadValue && !string.IsNullOrWhiteSpace(backup.Value))
                    key.SetValue(ValueName, Convert.FromBase64String(backup.Value), RegistryValueKind.Binary);
                else
                    key.DeleteValue(ValueName, throwOnMissingValue: false);

                File.Delete(BackupPath);
                return 0;
            }

            return 2;
        }
        catch
        {
            return 1;
        }
    }

    private static byte[] CreateAppleModifierMap()
    {
        // Swap left/right Windows and Alt keys. This affects every keyboard on this PC.
        var entries = new uint[]
        {
            0x00000005,
            0x0038E05B, // Left Win -> Left Alt
            0xE038E05C, // Right Win -> Right Alt
            0xE05B0038, // Left Alt -> Left Win
            0xE05CE038, // Right Alt -> Right Win
            0x00000000
        };

        var bytes = new byte[entries.Length * sizeof(uint)];
        Buffer.BlockCopy(entries, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private sealed record BackupState(bool HadValue, string? Value);
}
