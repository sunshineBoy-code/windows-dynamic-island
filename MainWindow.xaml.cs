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
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    private readonly MediaService _mediaService = new();
    private readonly ObservableCollection<ShelfItem> _shelfItems = [];
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _eqTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _leaveCollapseTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _pomodoroTimer;
    private readonly Random _rng = new();

    private Forms.NotifyIcon? _trayIcon;
    private bool _isExpanded;
    private bool _isHudVisible;
    private bool _isHiddenForFullscreen;
    private bool _updatingVolumeSlider;
    private string _activeTab = "media";

    private MediaSnapshot _media = new();
    private int? _lastVolume;
    private bool? _lastMuted;
    private bool? _lastCharging;

    private int _pomodoroSeconds = 25 * 60;
    private bool _pomodoroRunning;

    public MainWindow()
    {
        InitializeComponent();
        ShelfItemsControl.ItemsSource = _shelfItems;
        UpdateTabHighlight();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _pollTimer.Tick += async (_, _) => await PollSystemAsync();

        _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _eqTimer.Tick += (_, _) => TickEqualizer();

        _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(190) };
        _hoverExpandTimer.Tick += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        };

        _leaveCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(580) };
        _leaveCollapseTimer.Tick += (_, _) =>
        {
            _leaveCollapseTimer.Stop();
            SetExpanded(false);
        };

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.1) };
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            _isHudVisible = false;
            RefreshVisualState();
        };

        _pomodoroTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pomodoroTimer.Tick += (_, _) => TickPomodoro();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionTopCenter();
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeInterop.HideFromAltTab(hwnd);

        InitTrayIcon();
        _pollTimer.Start();
        _eqTimer.Start();
        _ = PollSystemAsync();
    }

    private void PositionTopCenter()
    {
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
        Top = 0;
    }

    private void InitTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("展开 / 收起面板", null, (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            SetExpanded(!_isExpanded);
        }));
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
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(() =>
        {
            _trayIcon?.Dispose();
            System.Windows.Application.Current.Shutdown();
        }));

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
            Text = "Windows 灵动岛",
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

    private async Task PollSystemAsync()
    {
        // 1. 全屏避让检测
        var fullscreen = NativeInterop.IsFullscreenBusy();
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

        // 3. 系统音量 & 电源
        var audio = NativeInterop.ReadAudioStatus();
        var power = NativeInterop.ReadPowerStatus();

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

        if (_lastVolume.HasValue && (_lastVolume.Value != audio.VolumePercent || _lastMuted != audio.IsMuted))
        {
            ShowHud(audio.IsMuted ? "🔇" : "🔊", audio.IsMuted ? 0 : audio.VolumePercent, isBattery: false);
        }
        else if (_lastCharging.HasValue && _lastCharging.Value != power.IsCharging && power.BatteryPercent >= 0)
        {
            ShowHud(power.IsCharging ? "⚡" : "🔋", power.BatteryPercent, isBattery: true);
        }

        _lastVolume = audio.VolumePercent;
        _lastMuted = audio.IsMuted;
        _lastCharging = power.IsCharging;

        // 4. Windows SMTC 媒体信息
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

        var ratio = _media.DurationSeconds > 0
            ? Math.Clamp(_media.PositionSeconds / _media.DurationSeconds, 0, 1)
            : 0;
        MediaProgressFill.Width = Math.Round(ratio * 356.0);
    }

    private void ShowHud(string icon, int percent, bool isBattery)
    {
        if (_isExpanded) return;

        HudIconText.Text = icon;
        HudPercentText.Text = $"{percent}%";
        HudProgressFill.Width = Math.Round((Math.Clamp(percent, 0, 100) / 100.0) * 140.0);
        HudProgressFill.Background = isBattery
            ? new LinearGradientBrush(Color.FromRgb(52, 211, 153), Color.FromRgb(45, 212, 191), 0)
            : new LinearGradientBrush(Color.FromRgb(56, 189, 248), Color.FromRgb(167, 139, 250), 0);

        _isHudVisible = true;
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
        RefreshVisualState();
    }

    private void RefreshVisualState()
    {
        if (_isExpanded)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;
            AnimateIsland(468, 206, 26);
            return;
        }

        ExpandedView.Visibility = Visibility.Collapsed;

        if (_isHudVisible)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Visible;
            AnimateIsland(246, 40, 20);
            return;
        }

        HudView.Visibility = Visibility.Collapsed;

        if (_media.HasSession)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Visible;
            CompactTimerPill.Visibility = _pomodoroRunning ? Visibility.Visible : Visibility.Collapsed;
            CompactTimerText.Text = FormatDuration(_pomodoroSeconds);
            AnimateIsland(_pomodoroRunning ? 324 : 260, 40, 20);
            return;
        }

        CompactMediaView.Visibility = Visibility.Collapsed;
        IdleView.Visibility = Visibility.Visible;
        if (_pomodoroRunning)
        {
            IdleRightBadge.Text = $"🍅 {FormatDuration(_pomodoroSeconds)}";
            IdleRightBadge.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
            AnimateIsland(210, 38, 19);
        }
        else
        {
            IdleRightBadge.Text = "灵动岛";
            IdleRightBadge.Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255));
            AnimateIsland(166, 38, 19);
        }
    }

    private void AnimateIsland(double targetWidth, double targetHeight, double targetRadius)
    {
        var duration = TimeSpan.FromMilliseconds(280);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (Math.Abs(IslandBorder.Width - targetWidth) > 0.5)
        {
            IslandBorder.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = ease });
        }
        if (Math.Abs(IslandBorder.Height - targetHeight) > 0.5)
        {
            IslandBorder.BeginAnimation(HeightProperty, new DoubleAnimation(targetHeight, duration) { EasingFunction = ease });
        }

        IslandBorder.CornerRadius = new CornerRadius(targetRadius);
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;
        _isExpanded = expanded;
        if (expanded) _isHudVisible = false;
        RefreshVisualState();
    }

    private void TickEqualizer()
    {
        if (CompactMediaView.Visibility != Visibility.Visible) return;

        if (!_media.IsPlaying)
        {
            EqBar1.Height = 4;
            EqBar2.Height = 6;
            EqBar3.Height = 4;
            EqBar4.Height = 5;
            return;
        }

        EqBar1.Height = _rng.Next(4, 14);
        EqBar2.Height = _rng.Next(5, 14);
        EqBar3.Height = _rng.Next(4, 14);
        EqBar4.Height = _rng.Next(4, 14);
    }

    private void TickPomodoro()
    {
        if (_pomodoroSeconds <= 1)
        {
            _pomodoroSeconds = 0;
            _pomodoroRunning = false;
            _pomodoroTimer.Stop();
            TimerToggleBtn.Content = "开始专注";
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
        TabShelfBtn.Background = _activeTab == "shelf" ? activeBg : idleBg;
        TabShelfBtn.Foreground = _activeTab == "shelf" ? activeFg : idleFg;
        TabTimerBtn.Background = _activeTab == "timer" ? activeBg : idleBg;
        TabTimerBtn.Foreground = _activeTab == "timer" ? activeFg : idleFg;

        MediaPanel.Visibility = _activeTab == "media" ? Visibility.Visible : Visibility.Collapsed;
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
        if (_isExpanded)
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

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetExpanded(false);
    }

    private void TabMediaBtn_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "media";
        UpdateTabHighlight();
    }

    private void TabShelfBtn_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "shelf";
        UpdateTabHighlight();
    }

    private void TabTimerBtn_Click(object sender, RoutedEventArgs e)
    {
        _activeTab = "timer";
        UpdateTabHighlight();
    }

    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("previous");
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("play_pause");
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("next");

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeSlider || !IsLoaded) return;
        var v = (int)Math.Round(e.NewValue);
        VolValueText.Text = $"{v}%";
        VolIconText.Text = v == 0 ? "🔇" : "🔊";
        NativeInterop.WriteSystemVolume(v);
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
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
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
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;

        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] paths) return;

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

    private void ShelfCard_Click(object sender, MouseButtonEventArgs e)
    {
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

    protected override void OnClosed(EventArgs e)
    {
        _trayIcon?.Dispose();
        base.OnClosed(e);
    }
}
