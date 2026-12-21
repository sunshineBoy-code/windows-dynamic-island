using NAudio.Wave;

namespace DynamicIsland.Services;

/// <summary>
/// 基于 WASAPI Loopback 捕获系统混音音频，实时生成 4 通道平滑频谱能量（0.0 ~ 1.0）。
/// </summary>
public sealed class AudioVisualizerService : IDisposable
{
    private WasapiLoopbackCapture? _capture;
    private readonly float[] _bars = new float[4];
    private readonly object _lock = new();
    private DateTime _lastDataUtc = DateTime.MinValue;
    private bool _started;

    public void Start()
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

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded < 16 || _capture == null) return;

        int bytesPerSample = _capture.WaveFormat.BitsPerSample / 8;
        if (bytesPerSample != 4) return; // WASAPI loopback 默认 IEEE Float 32-bit

        int sampleCount = e.BytesRecorded / 4;
        int chunkSize = Math.Max(1, sampleCount / 4);
        var energies = new float[4];

        for (int b = 0; b < 4; b++)
        {
            int start = b * chunkSize;
            int end = Math.Min(sampleCount, start + chunkSize);
            double sumSq = 0;
            int n = 0;
            for (int i = start; i < end; i += 2)
            {
                float sample = BitConverter.ToSingle(e.Buffer, i * 4);
                sumSq += sample * sample;
                n++;
            }
            float rms = n > 0 ? (float)Math.Sqrt(sumSq / n) : 0f;
            // 放大微弱声音并做非线性压缩，视觉更灵动
            energies[b] = Math.Clamp((float)Math.Pow(rms * 5.2, 0.72), 0f, 1f);
        }

        lock (_lock)
        {
            for (int i = 0; i < 4; i++)
            {
                // 上升快、回落平滑
                _bars[i] = energies[i] > _bars[i]
                    ? _bars[i] * 0.35f + energies[i] * 0.65f
                    : _bars[i] * 0.72f + energies[i] * 0.28f;
            }
            _lastDataUtc = DateTime.UtcNow;
        }
    }

    public float[] GetLevels()
    {
        lock (_lock)
        {
            if ((DateTime.UtcNow - _lastDataUtc).TotalMilliseconds > 280)
            {
                for (int i = 0; i < 4; i++)
                {
                    _bars[i] *= 0.6f;
                }
            }
            return [_bars[0], _bars[1], _bars[2], _bars[3]];
        }
    }

    public void Dispose()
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
    }
}
