using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DynamicIsland.Models;
using DynamicIsland.Services;
using Microsoft.Win32;
using Brushes = System.Windows.Media.Brushes;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;
using Point = System.Windows.Point;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    private readonly MediaService _mediaService = new();
    private readonly AudioVisualizerService _visualizer = new();
    private readonly ObservableCollection<ShelfItem> _shelfItems = [];
    private readonly ObservableCollection<ClipboardEntry> _clipboardItems = [];
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _eqTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _leaveCollapseTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _toastHideTimer;
    private readonly DispatcherTimer _pomodoroTimer;

    private AppSettings _settings = new();
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _trayAutoDockItem;
    private Forms.ToolStripMenuItem? _trayAutoStartItem;
    private Forms.ToolStripMenuItem? _trayMonitorsItem;
    private nint _hwnd;

    private bool _isExpanded;
    private bool _isHudVisible;
    private bool _isToastVisible;
    private bool _toastHasDetail;
    private bool _isHiddenForFullscreen;
    private bool _updatingVolumeSlider;
    private bool _isDraggingOutFile;
    private bool _isDownloadingUpdate;
    private bool _micMuted;
    private Point _dragStartPoint;
    private string _activeTab = "media";

    private MediaSnapshot _media = new();
    private int? _lastVolume;
    private bool? _lastMuted;
    private bool? _lastCharging;
    private int? _lastBrightness;
    private string? _lastAudioDeviceName;

    private int _pomodoroSeconds = 25 * 60;
    private bool _pomodoroRunning;

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsService.Load();
        MenuAutoDockItem.IsChecked = _settings.AutoDockIdle;
        MenuAutoStartItem.IsChecked = SettingsService.IsAutoStartEnabled();

        ShelfItemsControl.ItemsSource = _shelfItems;
        ClipItemsControl.ItemsSource = _clipboardItems;
        LoadPersistedClipboard();
        UpdateTabHighlight();

        // 500ms 高频刷新：媒体进度插值、音量/亮度/电量/蓝牙音频设备检测
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await PollSystemAsync();

        // 60ms 实时 WASAPI 音频频谱驱动
        _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _eqTimer.Tick += (_, _) => TickEqualizer();

        _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.HoverExpandDelayMs) };
        _hoverExpandTimer.Tick += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        };

        _leaveCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.LeaveCollapseDelayMs) };
        _leaveCollapseTimer.Tick += (_, _) =>
        {
            _leaveCollapseTimer.Stop();
            if (!_isDraggingOutFile)
            {
                SetExpanded(false);
            }
        };

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.1) };
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            _isHudVisible = false;
            RefreshVisualState();
        };

        _toastHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _toastHideTimer.Tick += (_, _) =>
        {
            _toastHideTimer.Stop();
            _isToastVisible = false;
            RefreshVisualState();
        };

        _pomodoroTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pomodoroTimer.Tick += (_, _) => TickPomodoro();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionTopCenter();
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeInterop.HideFromAltTab(_hwnd);

        // 注册剪贴板监听与全局快捷键
        if (HwndSource.FromHwnd(_hwnd) is HwndSource source)
        {
            source.AddHook(WndProc);
            NativeInterop.AddClipboardFormatListener(_hwnd);
            RegisterConfiguredHotKey();
        }

        // 监听分辨率变化、外接屏插拔、休眠唤醒与锁屏解锁，自动重新居中
        SystemEvents.DisplaySettingsChanged += OnDisplayOrSessionChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        InitTrayIcon();
        _visualizer.Start();
        _pollTimer.Start();
        _eqTimer.Start();
        _ = PollSystemAsync();
    }

    private void RegisterConfiguredHotKey()
    {
        if (_hwnd == 0) return;
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId);
        var (mods, vk, enabled) = AppSettings.ParseHotKey(_settings.HotKeyPreset);
        if (enabled)
        {
            NativeInterop.RegisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId, mods, vk);
        }
    }

    private void OpenSettingsWindow()
    {
        SetExpanded(false);
        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            ApplyLiveSettings,
            () => _ = CheckUpdateAsync());
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplyLiveSettings(AppSettings updated)
    {
        _settings = updated;
        _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(_settings.HoverExpandDelayMs);
        _leaveCollapseTimer.Interval = TimeSpan.FromMilliseconds(_settings.LeaveCollapseDelayMs);
        MenuAutoDockItem.IsChecked = _settings.AutoDockIdle;
        if (_trayAutoDockItem != null) _trayAutoDockItem.Checked = _settings.AutoDockIdle;
        if (_trayAutoStartItem != null) _trayAutoStartItem.Checked = SettingsService.IsAutoStartEnabled();
        if (!_settings.HideOnFullscreen && _isHiddenForFullscreen)
        {
            _isHiddenForFullscreen = false;
            Show();
        }
        RegisterConfiguredHotKey();
        PositionTopCenter();
        RebuildTrayMonitorsMenu();
        RefreshVisualState();
    }

    private void OnDisplayOrSessionChanged(object? sender, EventArgs e) => ScheduleRecenter();
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) ScheduleRecenter();
    }
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) ScheduleRecenter();
    }

    private void ScheduleRecenter()
    {
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(350);
            PositionTopCenter();
            RebuildTrayMonitorsMenu();
        });
    }

    private void LoadPersistedClipboard()
    {
        var loaded = ClipboardHistoryService.Load();
        _clipboardItems.Clear();
        foreach (var item in loaded)
        {
            _clipboardItems.Add(item);
        }
        SortAndSaveClipboard(saveToDisk: false);
        RefreshClipboardVisibility();
    }

    private void SortAndSaveClipboard(bool saveToDisk = true)
    {
        var ordered = _clipboardItems
            .OrderByDescending(x => x.IsPinned)
            .ToList();
        _clipboardItems.Clear();
        foreach (var item in ordered)
        {
            _clipboardItems.Add(item);
        }
        if (saveToDisk)
        {
            ClipboardHistoryService.Save(_clipboardItems);
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeInterop.WmClipboardUpdate)
        {
            Dispatcher.BeginInvoke(HandleClipboardChanged);
        }
        else if (msg == NativeInterop.WmHotKey && wParam.ToInt32() == NativeInterop.ToggleIslandHotKeyId)
        {
            handled = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible)
                {
                    PositionTopCenter();
                    Show();
                }
                SetExpanded(!_isExpanded);
                if (_isExpanded) Activate();
            });
        }
        return nint.Zero;
    }

    private void HandleClipboardChanged()
    {
        try
        {
            string? textContent = null;
            string kind = "文本";
            string? imagePath = null;
            System.Windows.Media.Imaging.BitmapImage? imageThumb = null;

            if (Clipboard.ContainsText())
            {
                textContent = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(textContent)) return;
            }
            else if (Clipboard.ContainsImage())
            {
                var bmpSource = Clipboard.GetImage();
                if (bmpSource == null) return;
                var saved = ClipboardHistoryService.SaveClipboardImage(bmpSource);
                if (string.IsNullOrEmpty(saved.FilePath)) return;
                kind = "图片";
                imagePath = saved.FilePath;
                imageThumb = saved.Thumbnail;
                textContent = $"图片 ({bmpSource.PixelWidth}×{bmpSource.PixelHeight})";
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count == 0) return;
                kind = "文件";
                textContent = files.Count == 1
                    ? Path.GetFileName(files[0] ?? string.Empty)
                    : $"{Path.GetFileName(files[0] ?? string.Empty)} 等 {files.Count} 个文件";
            }
            else
            {
                return;
            }

            var preview = textContent.Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 36) preview = preview[..36] + "…";

            bool preservePinned = false;
            if (imagePath == null)
            {
                var existing = _clipboardItems.FirstOrDefault(x => x.ImagePath == null && x.Content == textContent);
                if (existing != null)
                {
                    preservePinned = existing.IsPinned;
                    _clipboardItems.Remove(existing);
                }
            }

            _clipboardItems.Insert(0, new ClipboardEntry
            {
                Content = textContent,
                Preview = preview,
                KindBadge = kind,
                TimeLabel = DateTime.Now.ToString("HH:mm"),
                IsPinned = preservePinned,
                ImagePath = imagePath,
                Thumbnail = imageThumb
            });

            // 最多保留 30 条未置顶记录
            while (_clipboardItems.Count > 35)
            {
                var victim = _clipboardItems.LastOrDefault(x => !x.IsPinned);
                if (victim == null) break;
                ClipboardHistoryService.DeleteImageFile(victim.ImagePath);
                _clipboardItems.Remove(victim);
            }

            SortAndSaveClipboard();
            RefreshClipboardVisibility();
            // 极简隐私提示：只显示“已复制”，不展示具体内容
            if (_settings.ShowCopyToast)
            {
                ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void ShowToast(string icon, string title, string detail, bool isAccentBlue, double durationSeconds = 2.0)
    {
        var accent = isAccentBlue ? Color.FromRgb(56, 189, 248) : Color.FromRgb(52, 211, 153);
        var badgeBg = isAccentBlue ? Color.FromArgb(46, 56, 189, 248) : Color.FromArgb(46, 52, 211, 153);

        ToastIconText.Text = icon;
        ToastIconText.Foreground = new SolidColorBrush(accent);
        ToastBadge.Background = new SolidColorBrush(badgeBg);
        ToastTitleText.Text = title;
        ToastTitleText.Foreground = new SolidColorBrush(accent);

        _toastHasDetail = !string.IsNullOrWhiteSpace(detail);
        ToastDetailText.Text = detail;
        ToastDetailText.Visibility = _toastHasDetail ? Visibility.Visible : Visibility.Collapsed;

        if (!_isExpanded)
        {
            _isHudVisible = false;
            _isToastVisible = true;
            _toastHideTimer.Stop();
            _toastHideTimer.Interval = TimeSpan.FromSeconds(durationSeconds);
            _toastHideTimer.Start();
            RefreshVisualState();
        }
    }

    private void PositionTopCenter()
    {
        var screens = Forms.Screen.AllScreens;
        if (screens.Length == 0)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
            Top = 0;
            return;
        }

        int idx = Math.Clamp(_settings.MonitorIndex, 0, screens.Length - 1);
        var targetScreen = screens[idx];
        var bounds = targetScreen.Bounds;

        // 正确转换不同显示器的物理像素到 WPF 逻辑 DPI 坐标
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var transform = source.CompositionTarget.TransformFromDevice;
            var topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
            var bottomRight = transform.Transform(new Point(bounds.Right, bounds.Bottom));
            var logicalWidth = bottomRight.X - topLeft.X;
            Left = topLeft.X + (logicalWidth - Width) / 2.0;
            Top = topLeft.Y;
        }
        else
        {
            Left = bounds.Left + (bounds.Width - Width) / 2.0;
            Top = bounds.Top;
        }
    }

    private void SelectMonitor(int index)
    {
        _settings.MonitorIndex = index;
        SettingsService.Save(_settings);
        PositionTopCenter();
        RebuildTrayMonitorsMenu();
    }

    private void InitTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("展开 / 收起面板", null, (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            SetExpanded(!_isExpanded);
        }));
        menu.Items.Add("⚙ 设置...", null, (_, _) => Dispatcher.Invoke(OpenSettingsWindow));

        _trayAutoDockItem = new Forms.ToolStripMenuItem("空闲自动收纳为顶部细条")
        {
            Checked = _settings.AutoDockIdle,
            CheckOnClick = true
        };
        _trayAutoDockItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _settings.AutoDockIdle = _trayAutoDockItem.Checked;
            MenuAutoDockItem.IsChecked = _settings.AutoDockIdle;
            SettingsService.Save(_settings);
            RefreshVisualState();
        });
        menu.Items.Add(_trayAutoDockItem);

        _trayAutoStartItem = new Forms.ToolStripMenuItem("开机自动启动")
        {
            Checked = SettingsService.IsAutoStartEnabled(),
            CheckOnClick = true
        };
        _trayAutoStartItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            SettingsService.SetAutoStart(_trayAutoStartItem.Checked);
            MenuAutoStartItem.IsChecked = _trayAutoStartItem.Checked;
        });
        menu.Items.Add(_trayAutoStartItem);

        _trayMonitorsItem = new Forms.ToolStripMenuItem("显示屏幕");
        menu.Items.Add(_trayMonitorsItem);
        RebuildTrayMonitorsMenu();

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("检查更新...", null, (_, _) => Dispatcher.Invoke(() => _ = CheckUpdateAsync()));
        menu.Items.Add("显示 / 隐藏灵动岛", null, (_, _) => Dispatcher.Invoke(() =>
        {
            if (IsVisible) Hide();
            else
            {
                PositionTopCenter();
                Show();
            }
        }));
        menu.Items.Add("重新居中", null, (_, _) => Dispatcher.Invoke(PositionTopCenter));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(ShutdownApp));

        menu.Opening += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_trayAutoStartItem != null) _trayAutoStartItem.Checked = SettingsService.IsAutoStartEnabled();
            RebuildTrayMonitorsMenu();
        });

        System.Drawing.Icon? icon = null;
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/icon.ico");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null)
            {
                icon = new System.Drawing.Icon(streamInfo.Stream);
            }
        }
        catch
        {
            icon = System.Drawing.SystemIcons.Application;
        }

        _trayIcon = new Forms.NotifyIcon
        {
            Text = $"Windows 灵动岛 v{UpdateService.GetCurrentVersionString()}",
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() =>
                {
                    if (!IsVisible) Show();
                    SetExpanded(!_isExpanded);
                });
            }
        };
    }

    private void RebuildTrayMonitorsMenu()
    {
        if (_trayMonitorsItem == null) return;
        _trayMonitorsItem.DropDownItems.Clear();
        var screens = Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            int captureIndex = i;
            var s = screens[i];
            var label = $"屏幕 {i + 1} ({s.Bounds.Width}×{s.Bounds.Height}){(s.Primary ? " [主屏]" : "")}";
            var item = new Forms.ToolStripMenuItem(label)
            {
                Checked = i == Math.Clamp(_settings.MonitorIndex, 0, Math.Max(0, screens.Length - 1))
            };
            item.Click += (_, _) => Dispatcher.Invoke(() => SelectMonitor(captureIndex));
            _trayMonitorsItem.DropDownItems.Add(item);
        }
    }

    private void IslandContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        MenuAutoDockItem.IsChecked = _settings.AutoDockIdle;
        MenuAutoStartItem.IsChecked = SettingsService.IsAutoStartEnabled();

        MenuMonitorsItem.Items.Clear();
        var screens = Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            int captureIndex = i;
            var s = screens[i];
            var mi = new MenuItem
            {
                Header = $"屏幕 {i + 1} ({s.Bounds.Width}×{s.Bounds.Height}){(s.Primary ? " [主屏]" : "")}",
                IsCheckable = true,
                IsChecked = i == Math.Clamp(_settings.MonitorIndex, 0, Math.Max(0, screens.Length - 1))
            };
            mi.Click += (_, _) => SelectMonitor(captureIndex);
            MenuMonitorsItem.Items.Add(mi);
        }
    }

    private async Task CheckUpdateAsync()
    {
        if (_isDownloadingUpdate) return;
        SetExpanded(false);
        ShowToast("↻", "检查更新", "正在连接 GitHub...", isAccentBlue: true, durationSeconds: 2.5);

        var result = await UpdateService.CheckForUpdateAsync();
        if (!result.Success)
        {
            ShowToast("!", "检查失败", result.ErrorMessage ?? "网络异常", isAccentBlue: true, durationSeconds: 2.4);
            return;
        }

        if (!result.HasUpdate)
        {
            ShowToast("✓", "已是最新", $"v{result.CurrentVersion}", isAccentBlue: false, durationSeconds: 2.0);
            return;
        }

        ShowToast("↑", "发现新版", $"v{result.LatestVersion}", isAccentBlue: true, durationSeconds: 2.5);
        var answer = MessageBox.Show(
            $"发现新版本 v{result.LatestVersion}（当前版本 v{result.CurrentVersion}）\n\n是否立即在应用内下载并启动更新安装？",
            "Windows 灵动岛 - 发现更新",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (answer != MessageBoxResult.Yes) return;

        if (!string.IsNullOrWhiteSpace(result.InstallerDownloadUrl))
        {
            _isDownloadingUpdate = true;
            var progress = new Progress<int>(pct =>
            {
                ShowHud("⬇", pct, HudStyle.Volume, autoHide: false);
            });

            ShowHud("⬇", 0, HudStyle.Volume, autoHide: false);
            var localExe = await UpdateService.DownloadInstallerAsync(result.InstallerDownloadUrl, progress);
            _isDownloadingUpdate = false;
            _isHudVisible = false;
            RefreshVisualState();

            if (!string.IsNullOrEmpty(localExe) && File.Exists(localExe))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(localExe) { UseShellExecute = true });
                    return;
                }
                catch
                {
                    // fallback to browser
                }
            }
            ShowToast("!", "下载失败", "已切换浏览器打开", isAccentBlue: true, durationSeconds: 2.2);
        }

        try
        {
            Process.Start(new ProcessStartInfo(result.ReleasePageUrl) { UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }

    private async Task PollSystemAsync()
    {
        // 1. 全屏避让检测
        var fullscreen = _settings.HideOnFullscreen && NativeInterop.IsFullscreenBusy();
        if (fullscreen && !_isHiddenForFullscreen)
        {
            _isHiddenForFullscreen = true;
            Hide();
            return;
        }
        if (!fullscreen && _isHiddenForFullscreen)
        {
            _isHiddenForFullscreen = false;
            PositionTopCenter();
            Show();
        }
        if (_isHiddenForFullscreen) return;

        // 2. 时钟
        IdleClockText.Text = DateTime.Now.ToString("HH:mm");

        // 3. 系统音量、音频设备（蓝牙耳机/外设）、电源、笔记本屏幕亮度、麦克风、网速/CPU
        var audio = NativeInterop.ReadAudioStatus();
        var power = NativeInterop.ReadPowerStatus();
        var brightness = NativeInterop.ReadScreenBrightness();
        var micMuted = NativeInterop.ReadMicMuted();
        var perf = NativeInterop.ReadPerfSnapshot();

        NetDownText.Text = $"↓ {FormatSpeed(perf.DownloadBytesPerSec)}";
        NetUpText.Text = $"↑ {FormatSpeed(perf.UploadBytesPerSec)}";
        CpuRamText.Text = $"CPU {perf.CpuPercent}% · RAM {perf.MemoryPercent}%";

        if (micMuted.HasValue)
        {
            _micMuted = micMuted.Value;
            UpdateMicButtonUi();
        }

        _updatingVolumeSlider = true;
        VolumeSlider.Value = audio.IsMuted ? 0 : audio.VolumePercent;
        VolValueText.Text = $"{(audio.IsMuted ? 0 : audio.VolumePercent)}%";
        VolIconText.Text = audio.IsMuted || audio.VolumePercent == 0 ? "🔇" : "🔊";
        _updatingVolumeSlider = false;

        if (power.BatteryPercent >= 0)
        {
            BatteryText.Visibility = Visibility.Visible;
            BatteryText.Text = $"{(power.IsCharging ? "⚡" : "🔋")} {power.BatteryPercent}%";
        }
        else
        {
            BatteryText.Visibility = Visibility.Collapsed;
        }

        // 蓝牙耳机 / 音频输出设备切换提示
        if (_settings.ShowAudioDeviceToast
            && !string.IsNullOrWhiteSpace(audio.DeviceName)
            && !string.IsNullOrWhiteSpace(_lastAudioDeviceName)
            && !string.Equals(audio.DeviceName, _lastAudioDeviceName, StringComparison.Ordinal))
        {
            var shortDev = audio.DeviceName.Length > 22 ? audio.DeviceName[..22] + "…" : audio.DeviceName;
            ShowToast("🎧", "已连接", shortDev, isAccentBlue: true, durationSeconds: 2.6);
        }
        else if (_settings.ShowSystemHud && _lastVolume.HasValue && (_lastVolume.Value != audio.VolumePercent || _lastMuted != audio.IsMuted))
        {
            ShowHud(audio.IsMuted ? "🔇" : "🔊", audio.IsMuted ? 0 : audio.VolumePercent, HudStyle.Volume);
        }
        else if (_settings.ShowSystemHud && brightness >= 0 && _lastBrightness.HasValue && _lastBrightness.Value != brightness)
        {
            ShowHud("☀", brightness, HudStyle.Brightness);
        }
        else if (_settings.ShowSystemHud && _lastCharging.HasValue && _lastCharging.Value != power.IsCharging && power.BatteryPercent >= 0)
        {
            ShowHud(power.IsCharging ? "⚡" : "🔋", power.BatteryPercent, HudStyle.Battery);
        }

        _lastAudioDeviceName = audio.DeviceName;
        _lastVolume = audio.VolumePercent;
        _lastMuted = audio.IsMuted;
        _lastCharging = power.IsCharging;
        if (brightness >= 0) _lastBrightness = brightness;

        // 4. Windows SMTC 媒体信息（带实时插值 + 专辑主题取色）
        _media = await _mediaService.GetSnapshotAsync();
        ApplyMediaUi();
        RefreshVisualState();
    }

    private void ApplyMediaUi()
    {
        CompactTitleText.Text = _media.Title;
        ExpandedTitleText.Text = _media.Title;
        ExpandedArtistText.Text = string.IsNullOrWhiteSpace(_media.Artist)
            ? "Windows 媒体会话"
            : _media.Artist;
        PlayPauseBtn.Content = _media.IsPlaying ? "⏸" : "▶";

        CompactAlbumImage.Source = _media.Thumbnail;
        ExpandedAlbumImage.Source = _media.Thumbnail;

        MediaPosText.Text = FormatDuration(_media.PositionSeconds);
        MediaDurText.Text = FormatDuration(_media.DurationSeconds);

        var trackWidth = MediaProgressTrack.ActualWidth > 10 ? MediaProgressTrack.ActualWidth : 396.0;
        var ratio = _media.DurationSeconds > 0
            ? Math.Clamp(_media.PositionSeconds / _media.DurationSeconds, 0, 1)
            : 0;
        MediaProgressFill.Width = Math.Round(ratio * trackWidth);

        // 动态应用专辑封面主题色到进度条与音律条
        if (_media.AccentColor is Color accent)
        {
            var lighter = Color.FromRgb(
                (byte)Math.Min(255, accent.R + 48),
                (byte)Math.Min(255, accent.G + 48),
                (byte)Math.Min(255, accent.B + 48));
            MediaProgressFill.Background = new LinearGradientBrush(accent, lighter, 0);
            EqBar1.Background = new SolidColorBrush(accent);
            EqBar2.Background = new SolidColorBrush(lighter);
        }
    }

    private enum HudStyle { Volume, Battery, Brightness }

    private void ShowHud(string icon, int percent, HudStyle style, bool autoHide = true)
    {
        if (_isExpanded && autoHide) return;

        HudIconText.Text = icon;
        HudPercentText.Text = $"{percent}%";
        HudProgressFill.Width = Math.Round((Math.Clamp(percent, 0, 100) / 100.0) * 140.0);
        HudProgressFill.Background = style switch
        {
            HudStyle.Battery => new LinearGradientBrush(Color.FromRgb(52, 211, 153), Color.FromRgb(45, 212, 191), 0),
            HudStyle.Brightness => new LinearGradientBrush(Color.FromRgb(251, 191, 36), Color.FromRgb(253, 224, 71), 0),
            _ => new LinearGradientBrush(Color.FromRgb(56, 189, 248), Color.FromRgb(167, 139, 250), 0)
        };

        _isToastVisible = false;
        _isHudVisible = true;
        _hudHideTimer.Stop();
        if (autoHide) _hudHideTimer.Start();
        RefreshVisualState();
    }

    private void RefreshVisualState()
    {
        if (_isExpanded)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            ToastView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;
            AnimateIsland(506, 256, new CornerRadius(26), topMargin: 8, isDockedBar: false);
            return;
        }

        ExpandedView.Visibility = Visibility.Collapsed;

        if (_isToastVisible)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            ToastView.Visibility = Visibility.Visible;
            AnimateIsland(_toastHasDetail ? 286 : 136, 38, new CornerRadius(19), topMargin: 8, isDockedBar: false);
            return;
        }

        ToastView.Visibility = Visibility.Collapsed;

        if (_isHudVisible)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Visible;
            AnimateIsland(246, 40, new CornerRadius(20), topMargin: 8, isDockedBar: false);
            return;
        }

        HudView.Visibility = Visibility.Collapsed;

        // 默认模式：不用时自动贴顶收纳为一条纤薄的黑色长方形
        if (_settings.AutoDockIdle)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            DockedBarView.Visibility = Visibility.Visible;

            if (_micMuted)
            {
                DockedAccentLine.Background = new SolidColorBrush(Color.FromRgb(244, 63, 94));
                DockedAccentLine.Width = 42;
            }
            else if (_media.HasSession && _media.IsPlaying)
            {
                var c1 = _media.AccentColor ?? Color.FromRgb(56, 189, 248);
                var c2 = Color.FromRgb(
                    (byte)Math.Min(255, c1.R + 55),
                    (byte)Math.Min(255, c1.G + 45),
                    (byte)Math.Min(255, c1.B + 55));
                DockedAccentLine.Background = new LinearGradientBrush(c1, c2, 0);
                DockedAccentLine.Width = 54;
            }
            else if (_pomodoroRunning)
            {
                DockedAccentLine.Background = new SolidColorBrush(Color.FromRgb(251, 146, 60));
                DockedAccentLine.Width = 44;
            }
            else
            {
                DockedAccentLine.Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
                DockedAccentLine.Width = 34;
            }

            double dockW = _settings.DockedBarWidth;
            double dockH = _settings.DockedBarHeight;
            double dockRadius = Math.Min(dockH, 8);
            AnimateIsland(dockW, dockH, new CornerRadius(0, 0, dockRadius, dockRadius), topMargin: 0, isDockedBar: true);
            return;
        }

        DockedBarView.Visibility = Visibility.Collapsed;

        if (_media.HasSession)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Visible;
            CompactTimerPill.Visibility = _pomodoroRunning ? Visibility.Visible : Visibility.Collapsed;
            CompactTimerText.Text = FormatDuration(_pomodoroSeconds);
            AnimateIsland(_pomodoroRunning ? 324 : 260, 40, new CornerRadius(20), topMargin: 8, isDockedBar: false);
            return;
        }

        CompactMediaView.Visibility = Visibility.Collapsed;
        IdleView.Visibility = Visibility.Visible;
        if (_pomodoroRunning)
        {
            IdleRightBadge.Text = $"🍅 {FormatDuration(_pomodoroSeconds)}";
            IdleRightBadge.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
            AnimateIsland(210, 38, new CornerRadius(19), topMargin: 8, isDockedBar: false);
        }
        else
        {
            IdleRightBadge.Text = "灵动岛";
            IdleRightBadge.Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255));
            AnimateIsland(166, 38, new CornerRadius(19), topMargin: 8, isDockedBar: false);
        }
    }

    private void AnimateIsland(double targetWidth, double targetHeight, CornerRadius targetRadius, double topMargin, bool isDockedBar)
    {
        var duration = TimeSpan.FromMilliseconds(240);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (Math.Abs(IslandBorder.Width - targetWidth) > 0.5)
        {
            IslandBorder.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = ease });
        }
        if (Math.Abs(IslandBorder.Height - targetHeight) > 0.5)
        {
            IslandBorder.BeginAnimation(HeightProperty, new DoubleAnimation(targetHeight, duration) { EasingFunction = ease });
        }

        var targetMargin = new Thickness(0, topMargin, 0, 0);
        if (Math.Abs(IslandBorder.Margin.Top - topMargin) > 0.5)
        {
            IslandBorder.BeginAnimation(MarginProperty, new ThicknessAnimation(targetMargin, duration) { EasingFunction = ease });
        }

        IslandBorder.CornerRadius = targetRadius;
        IslandBorder.BorderThickness = isDockedBar ? new Thickness(1, 0, 1, 1) : new Thickness(1);
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;
        _isExpanded = expanded;
        if (expanded)
        {
            _isHudVisible = false;
            _isToastVisible = false;
        }
        RefreshVisualState();
    }

    private void TickEqualizer()
    {
        if (CompactMediaView.Visibility != Visibility.Visible) return;

        if (!_media.IsPlaying)
        {
            EqBar1.Height = 3.5;
            EqBar2.Height = 5.5;
            EqBar3.Height = 3.5;
            EqBar4.Height = 4.5;
            return;
        }

        var levels = _visualizer.GetLevels();
        EqBar1.Height = 3 + levels[0] * 11;
        EqBar2.Height = 3 + levels[1] * 11;
        EqBar3.Height = 3 + levels[2] * 11;
        EqBar4.Height = 3 + levels[3] * 11;
    }

    private void TickPomodoro()
    {
        if (_pomodoroSeconds <= 1)
        {
            _pomodoroSeconds = 0;
            _pomodoroRunning = false;
            _pomodoroTimer.Stop();
            TimerToggleBtn.Content = "开始专注";
            ShowToast("🍅", "专注完成", "休息一下吧！", isAccentBlue: false, durationSeconds: 3.0);
        }
        else
        {
            _pomodoroSeconds--;
        }
        TimerBigText.Text = FormatDuration(_pomodoroSeconds);
        CompactTimerText.Text = FormatDuration(_pomodoroSeconds);
        if (!_isExpanded) RefreshVisualState();
    }

    private static string FormatDuration(double secs)
    {
        var safe = Math.Max(0, (int)Math.Floor(secs));
        return $"{safe / 60}:{safe % 60:D2}";
    }

    private void UpdateTabHighlight()
    {
        var activeBg = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        var activeFg = Brushes.White;
        var idleBg = Brushes.Transparent;
        var idleFg = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));

        TabMediaBtn.Background = _activeTab == "media" ? activeBg : idleBg;
        TabMediaBtn.Foreground = _activeTab == "media" ? activeFg : idleFg;
        TabClipBtn.Background = _activeTab == "clip" ? activeBg : idleBg;
        TabClipBtn.Foreground = _activeTab == "clip" ? activeFg : idleFg;
        TabShelfBtn.Background = _activeTab == "shelf" ? activeBg : idleBg;
        TabShelfBtn.Foreground = _activeTab == "shelf" ? activeFg : idleFg;
        TabTimerBtn.Background = _activeTab == "timer" ? activeBg : idleBg;
        TabTimerBtn.Foreground = _activeTab == "timer" ? activeFg : idleFg;

        MediaPanel.Visibility = _activeTab == "media" ? Visibility.Visible : Visibility.Collapsed;
        ClipboardPanel.Visibility = _activeTab == "clip" ? Visibility.Visible : Visibility.Collapsed;
        ShelfPanel.Visibility = _activeTab == "shelf" ? Visibility.Visible : Visibility.Collapsed;
        TimerPanel.Visibility = _activeTab == "timer" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void IslandBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _leaveCollapseTimer.Stop();
        if (!_isExpanded)
        {
            _hoverExpandTimer.Start();
        }
    }

    private void IslandBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverExpandTimer.Stop();
        if (_isExpanded && !_isDraggingOutFile)
        {
            _leaveCollapseTimer.Start();
        }
    }

    private void IslandBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isExpanded)
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        }
    }

    // 胶囊右键菜单事件
    private void MenuToggleExpand_Click(object sender, RoutedEventArgs e) => SetExpanded(!_isExpanded);
    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        OpenSettingsWindow();
    }
    private void MenuAutoDock_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoDockIdle = MenuAutoDockItem.IsChecked;
        if (_trayAutoDockItem != null) _trayAutoDockItem.Checked = _settings.AutoDockIdle;
        SettingsService.Save(_settings);
        RefreshVisualState();
    }
    private void MenuAutoStart_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.SetAutoStart(MenuAutoStartItem.IsChecked);
        if (_trayAutoStartItem != null) _trayAutoStartItem.Checked = MenuAutoStartItem.IsChecked;
    }
    private void MenuCheckUpdate_Click(object sender, RoutedEventArgs e) => _ = CheckUpdateAsync();
    private void MenuCenter_Click(object sender, RoutedEventArgs e) => PositionTopCenter();
    private void MenuHide_Click(object sender, RoutedEventArgs e) => Hide();
    private void MenuExit_Click(object sender, RoutedEventArgs e) => ShutdownApp();

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetExpanded(false);
    }

    private void TabMediaBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "media"; UpdateTabHighlight(); }
    private void TabClipBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "clip"; UpdateTabHighlight(); }
    private void TabShelfBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "shelf"; UpdateTabHighlight(); }
    private void TabTimerBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "timer"; UpdateTabHighlight(); }

    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("previous");
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("play_pause");
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("next");

    private async void MediaProgressTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_media.DurationSeconds <= 0 || MediaProgressTrack.ActualWidth <= 0) return;
        var pos = e.GetPosition(MediaProgressTrack);
        var ratio = Math.Clamp(pos.X / MediaProgressTrack.ActualWidth, 0, 1);
        var targetSecs = ratio * _media.DurationSeconds;
        await _mediaService.SeekAsync(targetSecs);
        MediaPosText.Text = FormatDuration(targetSecs);
        MediaProgressFill.Width = Math.Round(ratio * MediaProgressTrack.ActualWidth);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeSlider || !IsLoaded) return;
        var v = (int)Math.Round(e.NewValue);
        VolValueText.Text = $"{v}%";
        VolIconText.Text = v == 0 ? "🔇" : "🔊";
        NativeInterop.WriteSystemVolume(v);
    }

    // 剪贴板历史交互（支持文本与图片原图还原 + 置顶）
    private void ClipRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            var entry = _clipboardItems.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            try
            {
                if (!string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
                {
                    var fullImg = ClipboardHistoryService.LoadFullImage(entry.ImagePath);
                    if (fullImg != null) Clipboard.SetImage(fullImg);
                }
                else if (!string.IsNullOrEmpty(entry.Content))
                {
                    Clipboard.SetText(entry.Content);
                }
                SetExpanded(false);
                ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
            }
            catch
            {
                // ignore
            }
        }
    }

    private void PinClipItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var entry = _clipboardItems.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            entry.IsPinned = !entry.IsPinned;
            SortAndSaveClipboard();
        }
    }

    private void RemoveClipItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var found = _clipboardItems.FirstOrDefault(x => x.Id == id);
            if (found != null)
            {
                ClipboardHistoryService.DeleteImageFile(found.ImagePath);
                _clipboardItems.Remove(found);
                ClipboardHistoryService.Save(_clipboardItems);
            }
            RefreshClipboardVisibility();
        }
    }

    private void ClearClipBtn_Click(object sender, RoutedEventArgs e)
    {
        var unpinned = _clipboardItems.Where(x => !x.IsPinned).ToList();
        foreach (var item in unpinned)
        {
            ClipboardHistoryService.DeleteImageFile(item.ImagePath);
            _clipboardItems.Remove(item);
        }
        ClipboardHistoryService.Save(_clipboardItems);
        RefreshClipboardVisibility();
    }

    private void MicMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        var next = NativeInterop.ToggleMicMute();
        if (next.HasValue)
        {
            _micMuted = next.Value;
            UpdateMicButtonUi();
        }
    }

    private void UpdateMicButtonUi()
    {
        if (_micMuted)
        {
            MicMuteBtn.Content = "🔇 麦已静音";
            MicMuteBtn.Background = new SolidColorBrush(Color.FromArgb(65, 244, 63, 94));
            MicMuteBtn.Foreground = new SolidColorBrush(Color.FromRgb(253, 164, 175));
        }
        else
        {
            MicMuteBtn.Content = "🎤 麦克风";
            MicMuteBtn.Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
            MicMuteBtn.Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
        }
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec:F0} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
    }

    private void RefreshClipboardVisibility()
    {
        var hasItems = _clipboardItems.Count > 0;
        ClipEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ClipScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        TabClipBtn.Content = hasItems ? $"📋 剪贴板 ({_clipboardItems.Count})" : "📋 剪贴板";
    }

    private void TimerToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pomodoroRunning)
        {
            _pomodoroRunning = false;
            _pomodoroTimer.Stop();
            TimerToggleBtn.Content = "继续专注";
        }
        else
        {
            if (_pomodoroSeconds <= 0) _pomodoroSeconds = 25 * 60;
            _pomodoroRunning = true;
            _pomodoroTimer.Start();
            TimerToggleBtn.Content = "暂停";
        }
    }

    private void TimerResetBtn_Click(object sender, RoutedEventArgs e)
    {
        _pomodoroRunning = false;
        _pomodoroTimer.Stop();
        _pomodoroSeconds = 25 * 60;
        TimerBigText.Text = FormatDuration(_pomodoroSeconds);
        TimerToggleBtn.Content = "开始专注";
    }

    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _leaveCollapseTimer.Stop();
        _activeTab = "shelf";
        UpdateTabHighlight();
        SetExpanded(true);
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 139, 250));
    }

    private void Window_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        foreach (var path in paths)
        {
            if (_shelfItems.Any(i => string.Equals(i.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            var name = Path.GetFileName(path);
            var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(ext)) ext = Directory.Exists(path) ? "DIR" : "FILE";

            var sizeText = File.Exists(path) ? FormatSize(new FileInfo(path).Length) : "文件夹";
            var (bg, fg) = PickBadgePalette(ext);

            _shelfItems.Insert(0, new ShelfItem
            {
                FilePath = path,
                FileName = name,
                Extension = ext.Length > 4 ? ext[..4] : ext,
                SizeText = sizeText,
                BadgeBackground = bg,
                BadgeForeground = fg
            });
        }

        RefreshShelfVisibility();
    }

    // 文件暂存区支持直接拖出到微信 / 浏览器 / 桌面
    private void ShelfCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    private void ShelfCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDraggingOutFile) return;

        var currentPos = e.GetPosition(null);
        var diff = _dragStartPoint - currentPos;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (sender is FrameworkElement { Tag: string path } && (File.Exists(path) || Directory.Exists(path)))
        {
            try
            {
                _isDraggingOutFile = true;
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
            }
            catch
            {
                // ignore
            }
            finally
            {
                _isDraggingOutFile = false;
            }
        }
    }

    private void ShelfCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingOutFile) return;
        if (sender is FrameworkElement { Tag: string path } && !string.IsNullOrWhiteSpace(path))
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch
            {
                // ignore
            }
        }
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var found = _shelfItems.FirstOrDefault(x => x.Id == id);
            if (found != null) _shelfItems.Remove(found);
            RefreshShelfVisibility();
        }
    }

    private void ClearShelfBtn_Click(object sender, RoutedEventArgs e)
    {
        _shelfItems.Clear();
        RefreshShelfVisibility();
    }

    private void RefreshShelfVisibility()
    {
        var hasItems = _shelfItems.Count > 0;
        ShelfEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ShelfScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        TabShelfBtn.Content = hasItems ? $"📁 暂存区 ({_shelfItems.Count})" : "📁 暂存区";
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private static (SolidColorBrush Bg, SolidColorBrush Fg) PickBadgePalette(string ext) => ext switch
    {
        "PDF" => (new SolidColorBrush(Color.FromArgb(65, 244, 63, 94)), new SolidColorBrush(Color.FromRgb(253, 164, 175))),
        "PNG" or "JPG" or "JPEG" or "WEBP" or "SVG" => (new SolidColorBrush(Color.FromArgb(65, 14, 165, 233)), new SolidColorBrush(Color.FromRgb(125, 211, 252))),
        "ZIP" or "RAR" or "7Z" => (new SolidColorBrush(Color.FromArgb(65, 245, 158, 11)), new SolidColorBrush(Color.FromRgb(252, 211, 77))),
        _ => (new SolidColorBrush(Color.FromArgb(65, 16, 185, 129)), new SolidColorBrush(Color.FromRgb(110, 231, 183)))
    };

    private void ShutdownApp()
    {
        CleanupNative();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupNative()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayOrSessionChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        if (_hwnd != 0)
        {
            NativeInterop.RemoveClipboardFormatListener(_hwnd);
            NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId);
            _hwnd = 0;
        }
        _visualizer.Dispose();
        _trayIcon?.Dispose();
    }

    protected override void OnClosed(EventArgs e)
    {
        CleanupNative();
        base.OnClosed(e);
    }
}
