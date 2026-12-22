using NAudio.Wave;

namespace DynamicIsland.Services;

/// <summary>
/// 按需启停的 WASAPI Loopback 频谱服务：仅在紧凑媒体播放可见时运行，收纳或暂停立即停止零耗电。
/// </summary>
public sealed class AudioVisualizerService : IDisposable
{
    private WasapiLoopbackCapture? _capture;
    private readonly float[] _bars = new float[4];
    private readonly object _lock = new();
    private DateTime _lastDataUtc = DateTime.MinValue;
    private volatile bool _started;

    public bool IsRunning => _started;

    public void Start()
    {
        if (_started) return;
        lock (_lock)
        {
            if (_started) return;
            try
            {
                _capture = new WasapiLoopbackCapture();
                _capture.DataAvailable += OnDataAvailable;
                _capture.RecordingStopped += (_, _) => _started = false;
                _capture.StartRecording();
                _started = true;
            }
            catch
            {
                _started = false;
            }
        }
    }

    public void Stop()
    {
        if (!_started && _capture == null) return;
        lock (_lock)
        {
            try
            {
                _capture?.StopRecording();
                _capture?.Dispose();
            }
            catch
            {
                // ignore
            }
            _capture = null;
            _started = false;
            Array.Clear(_bars);
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded < 16 || _capture == null) return;
        if (_capture.WaveFormat.BitsPerSample != 32) return;

        int sampleCount = e.BytesRecorded / 4;
        int chunkSize = Math.Max(1, sampleCount / 4);

        lock (_lock)
        {
            for (int b = 0; b < 4; b++)
            {
                int start = b * chunkSize;
                int end = Math.Min(sampleCount, start + chunkSize);
                double sumSq = 0;
                int n = 0;
                for (int i = start; i < end; i += 4)
                {
                    float sample = BitConverter.ToSingle(e.Buffer, i * 4);
                    sumSq += sample * sample;
                    n++;
                }
                float rms = n > 0 ? (float)Math.Sqrt(sumSq / n) : 0f;
                float energy = Math.Clamp((float)Math.Pow(rms * 5.2, 0.72), 0f, 1f);
                _bars[b] = energy > _bars[b]
                    ? _bars[b] * 0.35f + energy * 0.65f
                    : _bars[b] * 0.72f + energy * 0.28f;
            }
            _lastDataUtc = DateTime.UtcNow;
        }
    }

    public void CopyLevels(float[] destination)
    {
        if (destination.Length < 4) return;
        lock (_lock)
        {
            if ((DateTime.UtcNow - _lastDataUtc).TotalMilliseconds > 280)
            {
                for (int i = 0; i < 4; i++) _bars[i] *= 0.6f;
            }
            destination[0] = _bars[0];
            destination[1] = _bars[1];
            destination[2] = _bars[2];
            destination[3] = _bars[3];
        }
    }

    public void Dispose() => Stop();
}
