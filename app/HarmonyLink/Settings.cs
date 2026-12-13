using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace HarmonyLink;

/// <summary>User-visible preferences, persisted as JSON under %LOCALAPPDATA%\HarmonyLink.</summary>
public sealed class AppSettings
{
    public string DisplayName { get; set; } = DefaultName();
    public string SaveFolder { get; set; } = DefaultFolder();
    public bool AutoStart { get; set; } = true;

    public static string DefaultFolder()
    {
        // E: first, then D:, then C: — but only a drive we can actually create the folder on.
        foreach (var root in new[] { "E:\\", "D:\\", "C:\\" })
        {
            try
            {
                var drive = new System.IO.DriveInfo(root);
                if (!drive.IsReady) continue;
                var path = System.IO.Path.Combine(drive.RootDirectory.FullName, "华为分享");
                System.IO.Directory.CreateDirectory(path);
                return path;
            }
            catch (Exception)
            {
                // unavailable or read-only; fall through to the next choice
            }
        }

        var fallback = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "华为分享");
        try
        {
            System.IO.Directory.CreateDirectory(fallback);
        }
        catch (Exception)
        {
            // last resort: leave the path, the worker will fall back on its own
        }

        return fallback;
    }

    public static string DefaultName()
    {
        var name = Environment.MachineName;
        return string.IsNullOrWhiteSpace(name) ? "HarmonyLink" : name;
    }
}

public static class SettingsStore
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "HarmonyLink";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Folder
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("HARMONYLINK_HOME");
            if (!string.IsNullOrEmpty(custom)) return custom;
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarmonyLink");
            return folder;
        }
    }

    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                if (settings is not null)
                {
                    if (string.IsNullOrWhiteSpace(settings.DisplayName)) settings.DisplayName = AppSettings.DefaultName();
                    if (string.IsNullOrWhiteSpace(settings.SaveFolder)) settings.SaveFolder = AppSettings.DefaultFolder();
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            App.Log("settings: load failed: " + ex.Message);
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception ex)
        {
            App.Log("settings: save failed: " + ex.Message);
        }

        SetAutoStart(settings.AutoStart);
    }

    /// <summary>Register (or remove) the executable from HKCU\...\Run.</summary>
    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null) return;
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue(RunValue, "\"" + exe + "\" --background");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            App.Log("settings: autostart failed: " + ex.Message);
        }
    }
}
