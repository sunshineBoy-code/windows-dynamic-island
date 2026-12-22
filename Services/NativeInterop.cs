using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DynamicIsland.Models;
using NAudio.CoreAudioApi;

namespace DynamicIsland.Services;

public static class NativeInterop
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out PowerStatusStruct status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(nint hProcess);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>
    /// 按目标物理坐标所在显示器独立查询 Per-Monitor DPI 缩放比，解决多屏异构 DPI 偏移问题。
    /// </summary>
    public static (double ScaleX, double ScaleY) GetMonitorDpiScale(int physicalX, int physicalY)
    {
        try
        {
            var hMon = MonitorFromPoint(new NativePoint { X = physicalX, Y = physicalY }, 2u); // MONITOR_DEFAULTTONEAREST
            if (hMon != 0 && GetDpiForMonitor(hMon, 0 /* MDT_EFFECTIVE_DPI */, out var dpiX, out var dpiY) == 0 && dpiX > 0 && dpiY > 0)
            {
                return (dpiX / 96.0, dpiY / 96.0);
            }
        }
        catch
        {
            // ignore
        }
        return (1.0, 1.0);
    }

    public static void BringWindowToFront(nint hwnd)
    {
        if (hwnd == 0) return;
        ShowWindow(hwnd, 9); // SW_RESTORE
        SetForegroundWindow(hwnd);
    }

    /// <summary>
    /// 安全清理空闲工作集内存（释放未使用的物理内存页，零风险不杀进程）。
    /// </summary>
    public static int TrimSystemMemory()
    {
        int trimmedCount = 0;
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id <= 4) continue;
                    if (EmptyWorkingSet(proc.Handle)) trimmedCount++;
                }
                catch { }
                finally { proc.Dispose(); }
            }
        }
        catch { }
        return trimmedCount;
    }

    // 仅用于全屏 QUNS_BUSY 判定（包含微信/QQ 截图遮罩）
    private static readonly HashSet<string> ScreenshotAndOverlayProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScreenClippingHost", "SnippingTool", "Snipaste", "PixPin", "ShareX",
        "WeChat", "Weixin", "QQ", "FSCapture", "Greenshot", "Flameshot"
    };

    // 仅用于防止展开态收起的纯截图工具进程（绝不包含 Pillux 自身或常规聊天窗口）
    private static readonly HashSet<string> DedicatedScreenshotProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScreenClippingHost", "SnippingTool", "Snipaste", "PixPin", "ShareX",
        "FSCapture", "Greenshot", "Flameshot"
    };

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AddClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RemoveClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(nint hWnd, int id);

    public const int WmClipboardUpdate = 0x031D;
    public const int WmHotKey = 0x0312;
    public const int ToggleIslandHotKeyId = 0x4101;
    public const int ClipDirectHotKeyId = 0x4102;
    public const int NotesDirectHotKeyId = 0x4103;
    public const uint ModAlt = 0x0001;
    public const uint ModShift = 0x0004;
    public const uint VkI = 0x49;
    public const uint VkV = 0x56;
    public const uint VkN = 0x4E;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatusStruct
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    public static void HideFromAltTab(nint hwnd)
    {
        if (hwnd == 0) return;
        var current = GetWindowLongPtr64(hwnd, GwlExStyle);
        SetWindowLongPtr64(hwnd, GwlExStyle, current | WsExToolWindow);
    }

    public static bool IsFullscreenBusy()
    {
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0)
            {
                // 3 = QUNS_RUNNING_D3D_FULL_SCREEN（真正的全屏游戏）
                if (state == 3) return true;
                // 2 = QUNS_BUSY：排除常见截图工具全屏遮罩，避免截图时闪烁隐藏
                if (state == 2)
                {
                    if (IsForegroundScreenshotTool()) return false;
                    return true;
                }
            }
        }
        catch
        {
            // ignore
        }
        return false;
    }

    public static bool IsForegroundScreenshotTool()
    {
        return IsForegroundProcessIn(ScreenshotAndOverlayProcesses);
    }

    public static bool IsForegroundDedicatedScreenshotTool()
    {
        return IsForegroundProcessIn(DedicatedScreenshotProcesses);
    }

    private static bool IsForegroundProcessIn(HashSet<string> set)
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == 0) return false;
            GetWindowThreadProcessId(fg, out var pid);
            if (pid == 0) return false;
            using var proc = Process.GetProcessById((int)pid);
            return set.Contains(proc.ProcessName);
        }
        catch
        {
            return false;
        }
    }

    public static PowerSnapshot ReadPowerStatus()
    {
        if (!GetSystemPowerStatus(out var raw))
        {
            return new PowerSnapshot();
        }

        int pct = raw.BatteryLifePercent <= 100 ? raw.BatteryLifePercent : -1;
        return new PowerSnapshot
        {
            BatteryPercent = pct,
            IsCharging = raw.AcLineStatus == 1
        };
    }

    private static readonly object AudioLock = new();
    private static MMDeviceEnumerator? _sharedEnumerator;
    private static bool _brightnessUnsupported;

    private static MMDeviceEnumerator GetAudioEnumerator()
    {
        _sharedEnumerator ??= new MMDeviceEnumerator();
        return _sharedEnumerator;
    }

    public static int ReadScreenBrightness()
    {
        if (_brightnessUnsupported) return -1;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ManagementScope(@"\\.\root\WMI"),
                new ObjectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness"));
            using var results = searcher.Get();
            foreach (var obj in results)
            {
                if (obj["CurrentBrightness"] != null)
                {
                    return Convert.ToInt32(obj["CurrentBrightness"]);
                }
            }
            _brightnessUnsupported = true;
        }
        catch
        {
            _brightnessUnsupported = true;
        }
        return -1;
    }

    public static AudioSnapshot ReadAudioStatus()
    {
        lock (AudioLock)
        {
            try
            {
                using var device = GetAudioEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var vol = (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
                return new AudioSnapshot
                {
                    VolumePercent = Math.Clamp(vol, 0, 100),
                    IsMuted = device.AudioEndpointVolume.Mute,
                    DeviceName = device.FriendlyName ?? string.Empty
                };
            }
            catch
            {
                _sharedEnumerator?.Dispose();
                _sharedEnumerator = null;
                return new AudioSnapshot();
            }
        }
    }

    public static void WriteSystemVolume(int percent)
    {
        lock (AudioLock)
        {
            try
            {
                var clamped = Math.Clamp(percent, 0, 100);
                using var device = GetAudioEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
                if (clamped > 0 && device.AudioEndpointVolume.Mute)
                {
                    device.AudioEndpointVolume.Mute = false;
                }
            }
            catch
            {
                _sharedEnumerator?.Dispose();
                _sharedEnumerator = null;
            }
        }
    }

    public static bool? ReadMicMuted()
    {
        lock (AudioLock)
        {
            try
            {
                using var device = GetAudioEnumerator().GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                return device.AudioEndpointVolume.Mute;
            }
            catch
            {
                return null;
            }
        }
    }

    public static bool? ToggleMicMute()
    {
        lock (AudioLock)
        {
            try
            {
                using var device = GetAudioEnumerator().GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                var next = !device.AudioEndpointVolume.Mute;
                device.AudioEndpointVolume.Mute = next;
                return next;
            }
            catch
            {
                return null;
            }
        }
    }

    private static ulong _prevIdle;
    private static ulong _prevKernel;
    private static ulong _prevUser;
    private static long _prevNetRx;
    private static long _prevNetTx;
    private static DateTime _prevPerfTime = DateTime.MinValue;

    public static PerfSnapshot ReadPerfSnapshot()
    {
        int cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            if (_prevKernel > 0 || _prevUser > 0)
            {
                var idleDiff = idle - _prevIdle;
                var totalDiff = (kernel - _prevKernel) + (user - _prevUser);
                if (totalDiff > 0)
                {
                    cpu = (int)Math.Clamp(Math.Round((1.0 - (double)idleDiff / totalDiff) * 100.0), 0, 100);
                }
            }
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
        }

        int mem = 0;
        double totalGb = 0, usedGb = 0;
        var memStatus = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref memStatus))
        {
            mem = (int)Math.Clamp(memStatus.dwMemoryLoad, 0, 100);
            totalGb = memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            usedGb = (memStatus.ullTotalPhys - memStatus.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
        }

        long totalRx = 0, totalTx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                var stats = nic.GetIPStatistics();
                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;
            }
        }
        catch
        {
            // ignore
        }

        double downBps = 0, upBps = 0;
        var now = DateTime.UtcNow;
        if (_prevPerfTime != DateTime.MinValue)
        {
            var secs = (now - _prevPerfTime).TotalSeconds;
            if (secs > 0.1)
            {
                downBps = Math.Max(0, (totalRx - _prevNetRx) / secs);
                upBps = Math.Max(0, (totalTx - _prevNetTx) / secs);
            }
        }
        _prevNetRx = totalRx;
        _prevNetTx = totalTx;
        _prevPerfTime = now;

        return new PerfSnapshot
        {
            CpuPercent = cpu,
            MemoryPercent = mem,
            TotalMemoryGb = totalGb,
            UsedMemoryGb = usedGb,
            DownloadBytesPerSec = downBps,
            UploadBytesPerSec = upBps
        };
    }
}
