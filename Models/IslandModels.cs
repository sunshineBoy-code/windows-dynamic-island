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
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Extension { get; init; } = "FILE";
    public string SizeText { get; init; } = string.Empty;
    public SolidColorBrush BadgeBackground { get; init; } = new(Color.FromArgb(60, 16, 185, 129));
    public SolidColorBrush BadgeForeground { get; init; } = new(Color.FromRgb(110, 231, 183));
}

public sealed class ClipboardEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Content { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string TimeLabel { get; init; } = string.Empty;
    public string KindBadge { get; init; } = "文本";
    public bool IsPinned { get; set; }
    public string? ImagePath { get; init; }
    public BitmapImage? Thumbnail { get; set; }

    public bool HasImage => Thumbnail != null;
    public string PinIcon => IsPinned ? "📌" : "📍";
    public SolidColorBrush PinForeground => IsPinned
        ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
        : new SolidColorBrush(Color.FromArgb(110, 255, 255, 255));
}

public sealed class PerfSnapshot
{
    public int CpuPercent { get; init; }
    public int MemoryPercent { get; init; }
    public double DownloadBytesPerSec { get; init; }
    public double UploadBytesPerSec { get; init; }
}
