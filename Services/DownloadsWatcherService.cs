using System.IO;
using System.IO.Compression;

namespace DynamicIsland.Services;

/// <summary>
/// 监听用户「下载」文件夹，浏览器下载完成后自动触发通知；同时提供多文件一键打包 ZIP 能力。
/// </summary>
public sealed class DownloadsWatcherService : IDisposable
{
    private static readonly HashSet<string> TempExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".tmp", ".download", ".opdownload", ".partial"
    };

    private FileSystemWatcher? _watcher;
    private readonly Action<string> _onFileReady;
    private readonly Dictionary<string, DateTime> _recentEvents = new(StringComparer.OrdinalIgnoreCase);

    public DownloadsWatcherService(Action<string> onFileReady)
    {
        _onFileReady = onFileReady;
    }

    public void Start()
    {
        var downloadsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        if (!Directory.Exists(downloadsDir)) return;

        try
        {
            _watcher = new FileSystemWatcher(downloadsDir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _watcher.Created += (_, e) => HandlePath(e.FullPath);
            _watcher.Renamed += (_, e) => HandlePath(e.FullPath);
        }
        catch
        {
            // ignore
        }
    }

    private void HandlePath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return;
        var ext = Path.GetExtension(fullPath);
        if (TempExtensions.Contains(ext)) return;
        var name = Path.GetFileName(fullPath);
        if (name.StartsWith('.') || name.StartsWith("~$")) return;

        lock (_recentEvents)
        {
            var now = DateTime.UtcNow;
            if (_recentEvents.Count > 64)
            {
                var expired = _recentEvents.Where(kv => (now - kv.Value).TotalSeconds > 30).Select(kv => kv.Key).ToList();
                foreach (var key in expired) _recentEvents.Remove(key);
            }
            if (_recentEvents.TryGetValue(fullPath, out var last) && (now - last).TotalSeconds < 4)
                return;
            _recentEvents[fullPath] = now;
        }

        _ = Task.Run(async () =>
        {
            // 等待文件写入完成释放占用
            await Task.Delay(700);
            if (!File.Exists(fullPath)) return;
            _onFileReady(fullPath);
        });
    }

    public static string? PackFilesToZip(IEnumerable<string> paths)
    {
        var validFiles = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (validFiles.Count == 0) return null;

        try
        {
            var outDir = Path.Combine(SettingsService.DataDirectory, "archives");
            Directory.CreateDirectory(outDir);
            var zipPath = Path.Combine(outDir, $"Pillux_{DateTime.Now:MMdd_HHmmss}.zip");

            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in validFiles)
            {
                var entryName = Path.GetFileName(file);
                if (!usedNames.Add(entryName))
                {
                    entryName = $"{Path.GetFileNameWithoutExtension(file)}_{Guid.NewGuid().ToString("N")[..4]}{Path.GetExtension(file)}";
                }
                archive.CreateEntryFromFile(file, entryName, CompressionLevel.Fastest);
            }
            return zipPath;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }
}
