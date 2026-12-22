using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

public static class ClipboardHistoryService
{
    private sealed class StoredEntry
    {
        public string Id { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public string TimeLabel { get; set; } = string.Empty;
        public string KindBadge { get; set; } = "文本";
        public bool IsPinned { get; set; }
        public string? ImagePath { get; set; }
    }

    private static readonly string BaseDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Pillux");

    private static readonly string LegacyHistoryFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WindowsDynamicIsland",
        "clipboard.json");

    private static readonly string HistoryFile = Path.Combine(BaseDir, "clipboard.json");
    private static readonly string ImageDir = Path.Combine(BaseDir, "clip_images");

    public static List<ClipboardEntry> Load()
    {
        var result = new List<ClipboardEntry>();
        try
        {
            var sourceFile = File.Exists(HistoryFile) ? HistoryFile : (File.Exists(LegacyHistoryFile) ? LegacyHistoryFile : null);
            if (sourceFile == null) return result;
            var json = File.ReadAllText(sourceFile);
            var raw = JsonSerializer.Deserialize<List<StoredEntry>>(json);
            if (raw == null) return result;

            foreach (var item in raw)
            {
                BitmapImage? thumb = null;
                if (!string.IsNullOrWhiteSpace(item.ImagePath))
                {
                    if (!File.Exists(item.ImagePath)) continue;
                    thumb = LoadBitmap(item.ImagePath, decodeWidth: 72);
                }

                result.Add(new ClipboardEntry
                {
                    Id = string.IsNullOrEmpty(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                    Content = item.Content,
                    Preview = item.Preview,
                    TimeLabel = item.TimeLabel,
                    KindBadge = item.KindBadge,
                    IsPinned = item.IsPinned,
                    ImagePath = item.ImagePath,
                    Thumbnail = thumb
                });
            }
        }
        catch
        {
            // ignore
        }
        return result;
    }

    public static void Save(IEnumerable<ClipboardEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            var dto = entries.Select(e => new StoredEntry
            {
                Id = e.Id,
                Content = e.Content,
                Preview = e.Preview,
                TimeLabel = e.TimeLabel,
                KindBadge = e.KindBadge,
                IsPinned = e.IsPinned,
                ImagePath = e.ImagePath
            }).ToList();

            var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(HistoryFile, json);
        }
        catch
        {
            // ignore
        }
    }

    public static (string? FilePath, BitmapImage? Thumbnail) SaveClipboardImage(BitmapSource source)
    {
        try
        {
            Directory.CreateDirectory(ImageDir);
            var fileName = $"clip_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.png";
            var fullPath = Path.Combine(ImageDir, fileName);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var fs = File.Open(fullPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }

            var thumb = LoadBitmap(fullPath, decodeWidth: 72);
            return (fullPath, thumb);
        }
        catch
        {
            return (null, null);
        }
    }

    public static BitmapImage? LoadPreviewImage(string path) => LoadBitmap(path, decodeWidth: 640);

    public static BitmapImage? LoadFullImage(string path) => LoadBitmap(path, decodeWidth: 0);

    public static void DeleteImageFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }

    private static BitmapImage? LoadBitmap(string path, int decodeWidth)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
