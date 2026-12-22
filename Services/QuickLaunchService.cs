using System.IO;
using System.Text.Json;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

public static class QuickLaunchService
{
    private static readonly string AppsFile = Path.Combine(SettingsService.DataDirectory, "apps.json");

    public static List<QuickAppItem> Load()
    {
        try
        {
            if (File.Exists(AppsFile))
            {
                var json = File.ReadAllText(AppsFile);
                var loaded = JsonSerializer.Deserialize<List<QuickAppItem>>(json);
                if (loaded != null && loaded.Count > 0) return loaded;
            }
        }
        catch
        {
            // ignore
        }

        return
        [
            new QuickAppItem { Name = "终端", ExecutablePath = "wt.exe", IconGlyph = "💻" },
            new QuickAppItem { Name = "资源管理器", ExecutablePath = "explorer.exe", IconGlyph = "📂" },
            new QuickAppItem { Name = "计算器", ExecutablePath = "calc.exe", IconGlyph = "🧮" },
            new QuickAppItem { Name = "记事本", ExecutablePath = "notepad.exe", IconGlyph = "📄" }
        ];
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
