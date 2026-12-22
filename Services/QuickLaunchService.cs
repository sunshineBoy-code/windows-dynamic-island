using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

public static class QuickLaunchService
{
    private static readonly string AppsFile = Path.Combine(SettingsService.DataDirectory, "apps.json");

    public static List<QuickAppItem> Load()
    {
        List<QuickAppItem> list;
        try
        {
            if (File.Exists(AppsFile))
            {
                var json = File.ReadAllText(AppsFile);
                var loaded = JsonSerializer.Deserialize<List<QuickAppItem>>(json);
                if (loaded != null && loaded.Count > 0)
                {
                    list = loaded;
                    PopulateIcons(list);
                    return list;
                }
            }
        }
        catch
        {
            // ignore
        }

        list =
        [
            new QuickAppItem { Name = "终端", ExecutablePath = "wt.exe", IconGlyph = "💻" },
            new QuickAppItem { Name = "资源管理器", ExecutablePath = "explorer.exe", IconGlyph = "📂" },
            new QuickAppItem { Name = "计算器", ExecutablePath = "calc.exe", IconGlyph = "🧮" },
            new QuickAppItem { Name = "记事本", ExecutablePath = "notepad.exe", IconGlyph = "📄" }
        ];
        PopulateIcons(list);
        return list;
    }

    public static void PopulateIcons(IEnumerable<QuickAppItem> items)
    {
        foreach (var item in items)
        {
            item.AppIcon = ExtractIcon(item.ExecutablePath);
        }
    }

    public static ImageSource? ExtractIcon(string exePath)
    {
        var resolved = ResolveExecutablePath(exePath);
        if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) return null;

        try
        {
            using var icon = Icon.ExtractAssociatedIcon(resolved);
            if (icon == null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveExecutablePath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;
        if (File.Exists(rawPath)) return rawPath;

        string[] searchDirs =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps")
        ];

        foreach (var dir in searchDirs)
        {
            var candidate = Path.Combine(dir, rawPath);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static void Save(IEnumerable<QuickAppItem> items)
    {
        try
        {
            Directory.CreateDirectory(SettingsService.DataDirectory);
            var json = JsonSerializer.Serialize(items.ToList(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(AppsFile, json);
        }
        catch
        {
            // ignore
        }
    }
}
