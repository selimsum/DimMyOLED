using System.Text.Json;
using Microsoft.Win32;

namespace DimMyOLED;

internal sealed class AppSettings
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DimMyOLED";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DimMyOLED");

    public static string SettingsFilePath => Path.Combine(SettingsDirectory, "settings.json");

    public bool Enabled { get; set; } = true;
    public string? PreferredMonitorId { get; set; } = null;
    public int NormalDimPercent { get; set; } = 70;
    public double LingerDelaySeconds { get; set; } = 1.5;
    public bool DeepBlackoutEnabled { get; set; } = true;
    public int DeepBlackoutPercent { get; set; } = 98;
    public int DeepBlackoutTimeoutMinutes { get; set; } = 3;
    public bool SmartKeyboardWakeEnabled { get; set; } = true;
    public bool FullscreenBypassEnabled { get; set; } = true;
    public bool TaskbarCutoutEnabled { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;

    public void Clamp()
    {
        if (string.IsNullOrWhiteSpace(PreferredMonitorId) ||
            string.Equals(PreferredMonitorId, "AUTO", StringComparison.OrdinalIgnoreCase))
        {
            PreferredMonitorId = null;
        }

        NormalDimPercent = Math.Clamp(NormalDimPercent, 10, 95);
        LingerDelaySeconds = Math.Clamp(Math.Round(LingerDelaySeconds, 1), 0.2, 15.0);
        DeepBlackoutPercent = Math.Clamp(DeepBlackoutPercent, 80, 100);
        DeepBlackoutTimeoutMinutes = Math.Clamp(DeepBlackoutTimeoutMinutes, 1, 60);
    }

    public static AppSettings CreateDefaults()
    {
        var defaults = new AppSettings();
        defaults.Clamp();
        return defaults;
    }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Clamp();
        return copy;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Clamp();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if file is unreadable or corrupt.
        }

        return CreateDefaults();
    }

    public void Save()
    {
        Clamp();
        Directory.CreateDirectory(SettingsDirectory);
        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(SettingsFilePath, json);
    }

    public bool TrySave(out string? errorMessage)
    {
        try
        {
            Save();
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Could not save settings to disk ({ex.Message}).";
            return false;
        }
    }

    public void SyncStartWithWindows() => _ = SyncStartWithWindows(out _);

    public bool SyncStartWithWindows(out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath, writable: true);
            if (key is null)
            {
                errorMessage = "Could not update Windows startup entry (permission denied or restricted policy).";
                return false;
            }

            if (StartWithWindows)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    errorMessage = "Could not determine executable path for Windows startup entry.";
                    return false;
                }
                key.SetValue(RunValueName, $"\"{exePath}\" --minimized");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            errorMessage = "Could not update Windows startup entry (permission denied or restricted policy).";
            return false;
        }
    }
}
