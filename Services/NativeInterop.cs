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

    public const int WmClipboardUpdate = 0x031D;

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
                IsMuted = device.AudioEndpointVolume.Mute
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
