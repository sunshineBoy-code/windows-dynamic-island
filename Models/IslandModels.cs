using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace DynamicIsland.Models;

public sealed class MediaSnapshot
{
    public bool HasSession { get; init; }
    public string Title { get; init; } = "未在播放媒体";
    public string Artist { get; init; } = "打开音乐或浏览器视频即可联动";
    public bool IsPlaying { get; init; }
    public BitmapImage? Thumbnail { get; init; }
    public Color? AccentColor { get; init; }
    public double PositionSeconds { get; init; }
    public double DurationSeconds { get; init; }
}

public sealed class PowerSnapshot
{
    public int BatteryPercent { get; init; } = -1;
    public bool IsCharging { get; init; }
}

public sealed class AudioSnapshot
{
    public int VolumePercent { get; init; } = 50;
    public bool IsMuted { get; init; }
    public string DeviceName { get; init; } = string.Empty;
}

public sealed class ShelfItem
{
    private static readonly SolidColorBrush DefaultBadgeBg = Freeze(Color.FromArgb(60, 16, 185, 129));
    private static readonly SolidColorBrush DefaultBadgeFg = Freeze(Color.FromRgb(110, 231, 183));
    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Extension { get; init; } = "FILE";
    public string SizeText { get; init; } = string.Empty;
    public SolidColorBrush BadgeBackground { get; init; } = DefaultBadgeBg;
    public SolidColorBrush BadgeForeground { get; init; } = DefaultBadgeFg;
    public bool IsImageFile => Extension is "PNG" or "JPG" or "JPEG" or "BMP" or "WEBP";
    public bool IsFromDownload { get; init; }
    [JsonIgnore]
    public ImageSource? FileIcon { get; init; }
    [JsonIgnore]
    public bool HasFileIcon => FileIcon != null;
}

public sealed class QuickAppItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string IconGlyph { get; set; } = "🚀";

    [JsonIgnore]
    public ImageSource? AppIcon { get; set; }

    [JsonIgnore]
    public bool HasAppIcon => AppIcon != null;
}

public sealed class ProcessMemoryItem
{
    public string ProcessName { get; init; } = string.Empty;
    public int InstanceCount { get; init; }
    public double MemoryMb { get; init; }
    public double MemoryPercent { get; init; }
    public ImageSource? AppIcon { get; init; }
    public bool HasAppIcon => AppIcon != null;
    public string CountBadge => InstanceCount > 1 ? InstanceCount.ToString() : string.Empty;
    public bool HasMultiple => InstanceCount > 1;
    public string MemoryLabel => MemoryMb >= 1024 ? $"{MemoryMb / 1024.0:F2} GB" : $"{MemoryMb:F0} MB";
    public string PercentLabel => $"{MemoryPercent:F1}%";
    public double BarWidth => Math.Clamp(MemoryPercent * 5.2, 6, 160);
}

public sealed class TcpPortItem
{
    public int Port { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public int Pid { get; init; }
    public string PortLabel => $":{Port}";
}

public sealed class ClipboardEntry
{
    private static readonly SolidColorBrush PinnedBrush = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush UnpinnedBrush = Freeze(Color.FromRgb(142, 142, 147));
    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Content { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string TimeLabel { get; init; } = string.Empty;
    public string KindBadge { get; init; } = "文本";
    public bool IsPinned { get; set; }
    public string? ImagePath { get; init; }
    public List<string>? FilePaths { get; init; }
    public BitmapImage? Thumbnail { get; set; }

    public bool HasImage => Thumbnail != null;
    public bool HasFiles => FilePaths is { Count: > 0 };
    public string TypeIcon => KindBadge switch { "图片" => "🖼", "文件" => "📁", _ => "📄" };
    public string PinIcon => IsPinned ? "★" : "☆";
    public SolidColorBrush PinForeground => IsPinned ? PinnedBrush : UnpinnedBrush;
}

public sealed class PerfSnapshot
{
    public int CpuPercent { get; init; }
    public int MemoryPercent { get; init; }
    public double TotalMemoryGb { get; init; }
    public double UsedMemoryGb { get; init; }
    public double DownloadBytesPerSec { get; init; }
    public double UploadBytesPerSec { get; init; }
}
