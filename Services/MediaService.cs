using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Color = System.Windows.Media.Color;

namespace DynamicIsland.Services;

public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _lastTrackKey;
    private BitmapImage? _cachedThumb;
    private Color? _cachedAccent;

    // 用于平滑插值：记录上次从 SMTC 收到的原始 Position 快照与本地接收时间
    private double _lastRawPos = -1;
    private DateTimeOffset _lastRawUpdatedTime = DateTimeOffset.MinValue;
    private DateTimeOffset _localSyncAnchor = DateTimeOffset.UtcNow;
    private double _anchoredPos;

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> GetManagerAsync()
    {
        if (_manager != null) return _manager;
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch
        {
            _manager = null;
        }
        return _manager;
    }

    public async Task<MediaSnapshot> GetSnapshotAsync()
    {
        try
        {
            var manager = await GetManagerAsync();
            var session = manager?.GetCurrentSession();
            if (session == null)
            {
                ResetTracking();
                return new MediaSnapshot();
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var title = props?.Title ?? string.Empty;
            var artist = props?.Artist ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist))
            {
                ResetTracking();
                return new MediaSnapshot();
            }

            var playback = session.GetPlaybackInfo();
            var isPlaying = playback?.PlaybackStatus ==
                            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var trackKey = $"{title}||{artist}";
            var trackChanged = trackKey != _lastTrackKey;
            if (trackChanged)
            {
                _lastTrackKey = trackKey;
                _cachedThumb = await LoadThumbnailAsync(props?.Thumbnail);
                _cachedAccent = _cachedThumb != null ? ExtractAccentColor(_cachedThumb) : null;
                _lastRawPos = -1;
                _lastRawUpdatedTime = DateTimeOffset.MinValue;
                _anchoredPos = 0;
                _localSyncAnchor = DateTimeOffset.UtcNow;
            }

            var timeline = session.GetTimelineProperties();
            var dur = Math.Max(0, timeline?.EndTime.TotalSeconds ?? 0);
            var pos = ComputeInterpolatedPosition(timeline, isPlaying, dur);

            return new MediaSnapshot
            {
                HasSession = true,
                Title = title,
                Artist = artist,
                IsPlaying = isPlaying,
                Thumbnail = _cachedThumb,
                AccentColor = _cachedAccent,
                PositionSeconds = pos,
                DurationSeconds = dur
            };
        }
        catch
        {
            return new MediaSnapshot();
        }
    }

    /// <summary>
    /// 汽水音乐、网易云、Chrome 等播放器不会每秒刷新 SMTC Position，
    /// 而是仅在切歌/暂停/拖动进度条时更新 Position 与 LastUpdatedTime。
    /// 这里结合 LastUpdatedTime 与本地锚点时钟进行精准插值推算。
    /// </summary>
    private double ComputeInterpolatedPosition(
        GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline,
        bool isPlaying,
        double durationSecs)
    {
        if (timeline == null) return 0;

        var rawPos = Math.Max(0, timeline.Position.TotalSeconds);
        var updatedAt = timeline.LastUpdatedTime;
        var now = DateTimeOffset.UtcNow;

        bool snapshotChanged =
            Math.Abs(rawPos - _lastRawPos) > 0.05 ||
            updatedAt != _lastRawUpdatedTime;

        if (snapshotChanged)
        {
            _lastRawPos = rawPos;
            _lastRawUpdatedTime = updatedAt;

            // 如果播放器提供了合理的 LastUpdatedTime（在过去 6 小时内），先补偿从快照到现在的流逝时间
            if (isPlaying && updatedAt.Year > 2000)
            {
                var elapsedSinceUpdate = (now - updatedAt).TotalSeconds;
                if (elapsedSinceUpdate >= 0 && elapsedSinceUpdate < 21600)
                {
                    _anchoredPos = rawPos + elapsedSinceUpdate;
                }
                else
                {
                    _anchoredPos = rawPos;
                }
            }
            else
            {
                _anchoredPos = rawPos;
            }
            _localSyncAnchor = now;
        }

        double computed = ComputePositionFromAnchor(_anchoredPos, _localSyncAnchor, now, isPlaying, durationSecs);
        if (!isPlaying)
        {
            // 暂停状态固定在当前锚点
            _anchoredPos = computed;
            _localSyncAnchor = now;
        }
        return computed;
    }

    public static double ComputePositionFromAnchor(
        double anchoredPos,
        DateTimeOffset anchorUtc,
        DateTimeOffset nowUtc,
        bool isPlaying,
        double durationSecs)
    {
        double computed = anchoredPos;
        if (isPlaying)
        {
            computed += Math.Max(0, (nowUtc - anchorUtc).TotalSeconds);
        }

        if (durationSecs > 0)
        {
            computed = Math.Clamp(computed, 0, durationSecs);
        }
        return Math.Max(0, computed);
    }

    private void ResetTracking()
    {
        _lastTrackKey = null;
        _cachedThumb = null;
        _cachedAccent = null;
        _lastRawPos = -1;
        _anchoredPos = 0;
    }

    private static Color? ExtractAccentColor(BitmapSource source)
    {
        try
        {
            var formatted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            if (w <= 0 || h <= 0) return null;

            int stride = w * 4;
            var pixels = new byte[stride * h];
            formatted.CopyPixels(pixels, stride, 0);

            double sumR = 0, sumG = 0, sumB = 0, weightSum = 0;
            int stepY = Math.Max(1, h / 16);
            int stepX = Math.Max(1, w / 16);

            for (int y = 0; y < h; y += stepY)
            {
                for (int x = 0; x < w; x += stepX)
                {
                    int idx = y * stride + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];

                    int max = Math.Max(r, Math.Max(g, b));
                    int min = Math.Min(r, Math.Min(g, b));
                    if (max < 55) continue; // 过滤过暗像素

                    double sat = max == 0 ? 0 : (double)(max - min) / max;
                    double weight = 0.2 + sat * 2.5;
                    sumR += r * weight;
                    sumG += g * weight;
                    sumB += b * weight;
                    weightSum += weight;
                }
            }

            if (weightSum <= 0) return null;
            byte avgR = (byte)Math.Clamp(sumR / weightSum, 80, 255);
            byte avgG = (byte)Math.Clamp(sumG / weightSum, 80, 255);
            byte avgB = (byte)Math.Clamp(sumB / weightSum, 80, 255);
            return Color.FromRgb(avgR, avgG, avgB);
        }
        catch
        {
            return null;
        }
    }

    public async Task SeekAsync(double targetSeconds)
    {
        try
        {
            var manager = await GetManagerAsync();
            var session = manager?.GetCurrentSession();
            if (session == null) return;

            var ticks = (long)(Math.Max(0, targetSeconds) * TimeSpan.TicksPerSecond);
            await session.TryChangePlaybackPositionAsync(ticks);
            _anchoredPos = Math.Max(0, targetSeconds);
            _localSyncAnchor = DateTimeOffset.UtcNow;
        }
        catch
        {
            // ignore
        }
    }

    public async Task SendCommandAsync(string command)
    {
        try
        {
            var manager = await GetManagerAsync();
            var session = manager?.GetCurrentSession();
            if (session == null) return;

            switch (command)
            {
                case "play_pause":
                    await session.TryTogglePlayPauseAsync();
                    break;
                case "next":
                    await session.TrySkipNextAsync();
                    break;
                case "previous":
                    await session.TrySkipPreviousAsync();
                    break;
            }
        }
        catch
        {
            // ignore
        }
    }

    private static async Task<BitmapImage?> LoadThumbnailAsync(IRandomAccessStreamReference? streamRef)
    {
        if (streamRef == null) return null;
        try
        {
            using var winrtStream = await streamRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var mem = new MemoryStream();
            await netStream.CopyToAsync(mem);
            mem.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = mem;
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
