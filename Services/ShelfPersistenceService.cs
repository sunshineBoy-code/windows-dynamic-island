using System.IO;
using System.Text.Json;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

/// <summary>
/// 文件暂存区（Shelf）持久化服务，重启后自动恢复仍存在的暂存文件/文件夹。
/// </summary>
public static class ShelfPersistenceService
{
    private sealed class StoredShelfItem
    {
        public string FilePath { get; set; } = string.Empty;
        public bool IsFromDownload { get; set; }
    }

    private static readonly string ShelfFile = Path.Combine(SettingsService.DataDirectory, "shelf.json");

    public static List<(string FilePath, bool IsFromDownload)> Load()
    {
        var result = new List<(string, bool)>();
        try
        {
            if (!File.Exists(ShelfFile)) return result;
            var json = File.ReadAllText(ShelfFile);
            var raw = JsonSerializer.Deserialize<List<StoredShelfItem>>(json);
            if (raw == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in raw)
            {
                if (string.IsNullOrWhiteSpace(item.FilePath)) continue;
                if (!File.Exists(item.FilePath) && !Directory.Exists(item.FilePath)) continue;
                if (!seen.Add(item.FilePath)) continue;
                result.Add((item.FilePath, item.IsFromDownload));
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("加载文件暂存区失败", ex);
        }
        return result;
    }

    public static void Save(IEnumerable<ShelfItem> items)
    {
        try
        {
            var dto = items.Select(x => new StoredShelfItem
            {
                FilePath = x.FilePath,
                IsFromDownload = x.IsFromDownload
            }).ToList();

            var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            AppLogger.AtomicWriteText(ShelfFile, json);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("保存文件暂存区失败", ex);
        }
    }
}
