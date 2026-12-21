using System.Management;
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

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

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
    public const uint ModAlt = 0x0001;
    public const uint VkI = 0x49;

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
                // 2 = QUNS_BUSY, 3 = QUNS_RUNNING_D3D_FULL_SCREEN
                return state == 2 || state == 3;
            }
        }
        catch
        {
            // ignore
        }
        return false;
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

    private static bool _brightnessUnsupported;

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
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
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
            return new AudioSnapshot();
        }
    }

    public static void WriteSystemVolume(int percent)
    {
        try
        {
            var clamped = Math.Clamp(percent, 0, 100);
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
            if (clamped > 0 && device.AudioEndpointVolume.Mute)
            {
                device.AudioEndpointVolume.Mute = false;
            }
        }
        catch
        {
            // ignore
        }
    }
}
