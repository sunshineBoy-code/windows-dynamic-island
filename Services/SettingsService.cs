using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace DynamicIsland.Services;

public sealed class AppSettings
{
    // 外观与收纳
    public string ThemePreset { get; set; } = "MacWhite"; // "MacWhite" | "MacStarlight" | "MacGraphite" | "Midnight"
    public bool AutoDockIdle { get; set; } = true;
    public int DockedBarWidth { get; set; } = 132;
    public int DockedBarHeight { get; set; } = 7;
    public int HoverExpandDelayMs { get; set; } = 120;
    public int LeaveCollapseDelayMs { get; set; } = 500;

    // 显示与行为
    public int MonitorIndex { get; set; } = 0;
    public bool HideOnFullscreen { get; set; } = true;

    // 全局快捷键: "Alt+I" | "Alt+Space" | "Ctrl+Alt+I" | "Ctrl+Shift+I" | "None"
    public string HotKeyPreset { get; set; } = "Alt+I";
    public bool EnableDirectHotKeys { get; set; } = true;

    // HUD 与弹窗提示开关
    public bool ShowCopyToast { get; set; } = true;
    public bool ShowSystemHud { get; set; } = true;
    public bool ShowAudioDeviceToast { get; set; } = true;
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;

    public static (uint Modifiers, uint VirtualKey, bool Enabled) ParseHotKey(string preset) => preset switch
    {
        "Alt+Space" => (0x0001u, 0x20u, true),              // MOD_ALT + VK_SPACE
        "Ctrl+Alt+I" => (0x0002u | 0x0001u, 0x49u, true),   // MOD_CONTROL | MOD_ALT + 'I'
        "Ctrl+Shift+I" => (0x0002u | 0x0004u, 0x49u, true), // MOD_CONTROL | MOD_SHIFT + 'I'
        "None" => (0u, 0u, false),
        _ => (0x0001u, 0x49u, true)                         // Alt+I
    };
}

public static class SettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Pillux";

    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Pillux");

    private static readonly string LegacyConfigFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WindowsDynamicIsland",
        "settings.json");

    private static readonly string ConfigFile = Path.Combine(ConfigDir, "settings.json");

    public static string DataDirectory => ConfigDir;

    public static AppSettings Load()
    {
        try
        {
            var sourceFile = File.Exists(ConfigFile) ? ConfigFile : (File.Exists(LegacyConfigFile) ? LegacyConfigFile : null);
            if (sourceFile != null)
            {
                var json = File.ReadAllText(sourceFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                Normalize(loaded);
                return loaded;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("加载配置文件失败，已回退默认配置", ex);
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Normalize(settings);
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            AppLogger.AtomicWriteText(ConfigFile, json);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("保存配置文件失败", ex);
        }
    }

    public static void Normalize(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.ThemePreset) ||
            s.ThemePreset is "Nebula" or "Aurora" or "Sunset" or "Ocean" or "Titanium" or "Sonoma")
        {
            s.ThemePreset = "MacWhite";
        }
        s.DockedBarWidth = Math.Clamp(s.DockedBarWidth, 80, 240);
        s.DockedBarHeight = Math.Clamp(s.DockedBarHeight, 4, 14);
        s.HoverExpandDelayMs = Math.Clamp(s.HoverExpandDelayMs, 50, 400);
        s.LeaveCollapseDelayMs = Math.Clamp(s.LeaveCollapseDelayMs, 250, 1200);
        if (string.IsNullOrWhiteSpace(s.HotKeyPreset)) s.HotKeyPreset = "Alt+I";
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var val = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(RunValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // ignore
        }
    }
}
