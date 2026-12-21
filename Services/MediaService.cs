using System.IO;
using System.Windows.Media.Imaging;
using DynamicIsland.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _lastTrackKey;
    private BitmapImage? _cachedThumb;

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
            if (session == null) return new MediaSnapshot();

            var props = await session.TryGetMediaPropertiesAsync();
            var title = props?.Title ?? string.Empty;
            var artist = props?.Artist ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist))
            {
                return new MediaSnapshot();
            }

            var playback = session.GetPlaybackInfo();
            var isPlaying = playback?.PlaybackStatus ==
                            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var timeline = session.GetTimelineProperties();
            var pos = timeline?.Position.TotalSeconds ?? 0;
            var dur = timeline?.EndTime.TotalSeconds ?? 0;

            var trackKey = $"{title}||{artist}";
            if (trackKey != _lastTrackKey)
            {
                _lastTrackKey = trackKey;
                _cachedThumb = await LoadThumbnailAsync(props?.Thumbnail);
            }

            return new MediaSnapshot
            {
                HasSession = true,
                Title = title,
                Artist = artist,
                IsPlaying = isPlaying,
                Thumbnail = _cachedThumb,
                PositionSeconds = Math.Max(0, pos),
                DurationSeconds = Math.Max(0, dur)
            };
        }
        catch
        {
            return new MediaSnapshot();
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
